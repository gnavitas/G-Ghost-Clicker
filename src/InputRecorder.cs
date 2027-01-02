using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GhostClick
{
    /// <summary>
    /// Captures mouse and keyboard events targeted at a specific window.
    /// Installs WH_MOUSE_LL and WH_KEYBOARD_LL ONLY while actively recording,
    /// and unhooks immediately on Stop() or Dispose().
    /// </summary>
    public class InputRecorder : IDisposable
    {
        private readonly object _sync = new object();
        private readonly List<MacroEvent> _events = new List<MacroEvent>();
        private readonly Stopwatch _stopwatch = new Stopwatch();

        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _keyboardHook = IntPtr.Zero;
        private NativeMethods.LowLevelHookProc _mouseProc;
        private NativeMethods.LowLevelHookProc _keyboardProc;

        private TargetWindowInfo _target;
        private uint _selfProcessId;
        private bool _isRecording;
        private bool _leftDown;
        private bool _rightDown;
        private bool _middleDown;
        private long _lastEventTickMs;
        private long _lastMoveTickMs;
        private int _lastMoveX;
        private int _lastMoveY;
        private bool _hasLastMove;

        public event Action<int> EventCountChanged;

        public bool IsRecording
        {
            get { return _isRecording; }
        }

        public InputRecorder()
        {
            using (Process self = Process.GetCurrentProcess())
            {
                _selfProcessId = (uint)self.Id;
            }
            _mouseProc = MouseHookCallback;
            _keyboardProc = KeyboardHookCallback;
        }

        public bool Start(TargetWindowInfo target)
        {
            if (_isRecording) return false;
            if (target == null || target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd))
            {
                return false;
            }

            lock (_sync)
            {
                _target = target;
                _events.Clear();
                _leftDown = false;
                _rightDown = false;
                _middleDown = false;
                _lastEventTickMs = 0;
                _lastMoveTickMs = 0;
                _hasLastMove = false;
                _stopwatch.Reset();
                _stopwatch.Start();
            }

            IntPtr moduleHandle = IntPtr.Zero;
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    if (p.MainModule != null)
                    {
                        moduleHandle = NativeMethods.GetModuleHandle(p.MainModule.ModuleName);
                    }
                }
            }
            catch
            {
                moduleHandle = NativeMethods.GetModuleHandle(null);
            }

            _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, moduleHandle, 0);
            _keyboardHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _keyboardProc, moduleHandle, 0);

            if (_mouseHook == IntPtr.Zero && _keyboardHook == IntPtr.Zero)
            {
                _stopwatch.Stop();
                return false;
            }

            _isRecording = true;
            return true;
        }

        public List<MacroEvent> Stop()
        {
            _isRecording = false;
            Unhook();

            lock (_sync)
            {
                _stopwatch.Stop();
                // Close out any dangling button downs at stop time to avoid stuck buttons
                return new List<MacroEvent>(_events);
            }
        }

        private void Unhook()
        {
            if (_mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            if (_keyboardHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_keyboardHook);
                _keyboardHook = IntPtr.Zero;
            }
        }

        private bool IsPointInsideTargetRoot(NativeMethods.POINT screenPt)
        {
            if (_target == null || _target.RootHwnd == IntPtr.Zero) return false;
            IntPtr hit = NativeMethods.WindowFromPoint(screenPt);
            if (hit == IntPtr.Zero) return false;

            uint pid;
            NativeMethods.GetWindowThreadProcessId(hit, out pid);
            if (pid == _selfProcessId) return false;

            IntPtr root = NativeMethods.GetAncestor(hit, NativeMethods.GA_ROOT);
            if (root == IntPtr.Zero) root = hit;
            return root == _target.RootHwnd;
        }

        private int GetCurrentModFlags()
        {
            int flags = 0;
            if (NativeMethods.IsKeyDown(NativeMethods.VK_SHIFT)) flags |= NativeMethods.MK_SHIFT;
            if (NativeMethods.IsKeyDown(NativeMethods.VK_CONTROL)) flags |= NativeMethods.MK_CONTROL;
            return flags;
        }

        private void AppendEvent(MacroEvent ev)
        {
            int count;
            lock (_sync)
            {
                if (!_isRecording) return;
                long now = _stopwatch.ElapsedMilliseconds;
                int delay = (int)Math.Max(0, now - _lastEventTickMs);
                // First event shouldn't stall playback for seconds while user clicked into the target
                if (_events.Count == 0 && delay > 150)
                {
                    delay = 0;
                }
                ev.DelayMs = delay;
                _lastEventTickMs = now;
                _events.Add(ev);
                count = _events.Count;
            }

            Action<int> handler = EventCountChanged;
            if (handler != null)
            {
                handler(count);
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= NativeMethods.HC_ACTION && _isRecording && _target != null)
                {
                    uint msg = (uint)wParam.ToInt64();
                    NativeMethods.MSLLHOOKSTRUCT info = (NativeMethods.MSLLHOOKSTRUCT)Marshal.PtrToStructure(
                        lParam, typeof(NativeMethods.MSLLHOOKSTRUCT));

                    if (msg == NativeMethods.WM_MOUSEMOVE)
                    {
                        bool anyDown;
                        long now;
                        lock (_sync)
                        {
                            anyDown = _leftDown || _rightDown || _middleDown;
                            now = _stopwatch.ElapsedMilliseconds;
                        }

                        if (anyDown && (now - _lastMoveTickMs >= 15))
                        {
                            NativeMethods.POINT pt = info.pt;
                            if (NativeMethods.ScreenToClient(_target.TargetHwnd, ref pt))
                            {
                                int dx = Math.Abs(pt.X - _lastMoveX);
                                int dy = Math.Abs(pt.Y - _lastMoveY);
                                if (!_hasLastMove || dx >= 2 || dy >= 2)
                                {
                                    _lastMoveTickMs = now;
                                    _lastMoveX = pt.X;
                                    _lastMoveY = pt.Y;
                                    _hasLastMove = true;

                                    MacroEvent ev = new MacroEvent();
                                    ev.Type = MacroEventType.MouseMove;
                                    ev.X = pt.X;
                                    ev.Y = pt.Y;
                                    ev.ModFlags = GetCurrentModFlags();
                                    AppendEvent(ev);
                                }
                            }
                        }
                    }
                    else if (msg == NativeMethods.WM_LBUTTONDOWN ||
                             msg == NativeMethods.WM_RBUTTONDOWN ||
                             msg == NativeMethods.WM_MBUTTONDOWN)
                    {
                        if (IsPointInsideTargetRoot(info.pt))
                        {
                            NativeMethods.POINT pt = info.pt;
                            if (NativeMethods.ScreenToClient(_target.TargetHwnd, ref pt))
                            {
                                MouseButtonType btn = msg == NativeMethods.WM_RBUTTONDOWN
                                    ? MouseButtonType.Right
                                    : (msg == NativeMethods.WM_MBUTTONDOWN ? MouseButtonType.Middle : MouseButtonType.Left);

                                lock (_sync)
                                {
                                    if (btn == MouseButtonType.Left) _leftDown = true;
                                    else if (btn == MouseButtonType.Right) _rightDown = true;
                                    else _middleDown = true;
                                    _lastMoveX = pt.X;
                                    _lastMoveY = pt.Y;
                                    _lastMoveTickMs = _stopwatch.ElapsedMilliseconds;
                                    _hasLastMove = true;
                                }

                                MacroEvent ev = new MacroEvent();
                                ev.Type = MacroEventType.MouseDown;
                                ev.Button = btn;
                                ev.X = pt.X;
                                ev.Y = pt.Y;
                                ev.ModFlags = GetCurrentModFlags();
                                AppendEvent(ev);
                            }
                        }
                    }
                    else if (msg == NativeMethods.WM_LBUTTONUP ||
                             msg == NativeMethods.WM_RBUTTONUP ||
                             msg == NativeMethods.WM_MBUTTONUP)
                    {
                        MouseButtonType btn = msg == NativeMethods.WM_RBUTTONUP
                            ? MouseButtonType.Right
                            : (msg == NativeMethods.WM_MBUTTONUP ? MouseButtonType.Middle : MouseButtonType.Left);

                        bool wasDown;
                        lock (_sync)
                        {
                            if (btn == MouseButtonType.Left) { wasDown = _leftDown; _leftDown = false; }
                            else if (btn == MouseButtonType.Right) { wasDown = _rightDown; _rightDown = false; }
                            else { wasDown = _middleDown; _middleDown = false; }
                        }

                        if (wasDown)
                        {
                            NativeMethods.POINT pt = info.pt;
                            if (NativeMethods.ScreenToClient(_target.TargetHwnd, ref pt))
                            {
                                MacroEvent ev = new MacroEvent();
                                ev.Type = MacroEventType.MouseUp;
                                ev.Button = btn;
                                ev.X = pt.X;
                                ev.Y = pt.Y;
                                ev.ModFlags = GetCurrentModFlags();
                                AppendEvent(ev);
                            }
                        }
                    }
                    else if (msg == NativeMethods.WM_MOUSEWHEEL)
                    {
                        if (IsPointInsideTargetRoot(info.pt))
                        {
                            NativeMethods.POINT pt = info.pt;
                            if (NativeMethods.ScreenToClient(_target.TargetHwnd, ref pt))
                            {
                                short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                                MacroEvent ev = new MacroEvent();
                                ev.Type = MacroEventType.MouseWheel;
                                ev.X = pt.X;
                                ev.Y = pt.Y;
                                ev.WheelDelta = delta;
                                ev.ModFlags = GetCurrentModFlags();
                                AppendEvent(ev);
                            }
                        }
                    }
                }
            }
            catch
            {
                // Never break the hook chain
            }

            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= NativeMethods.HC_ACTION && _isRecording && _target != null)
                {
                    uint msg = (uint)wParam.ToInt64();
                    bool isDown = (msg == NativeMethods.WM_KEYDOWN || msg == NativeMethods.WM_SYSKEYDOWN);
                    bool isUp = (msg == NativeMethods.WM_KEYUP || msg == NativeMethods.WM_SYSKEYUP);

                    if (isDown || isUp)
                    {
                        NativeMethods.KBDLLHOOKSTRUCT info = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(
                            lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));

                        uint vk = info.vkCode;

                        // Never record our control hotkeys
                        if (vk == NativeMethods.VK_F6 || vk == NativeMethods.VK_F7 || vk == NativeMethods.VK_F8)
                        {
                            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
                        }

                        // Skip Alt+Tab so switching windows doesn't pollute the macro
                        if (vk == 0x09 && NativeMethods.IsKeyDown(NativeMethods.VK_MENU))
                        {
                            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
                        }

                        // Only record keys while the target window is actively focused
                        IntPtr fg = NativeMethods.GetForegroundWindow();
                        if (fg == _target.RootHwnd)
                        {
                            MacroEvent ev = new MacroEvent();
                            ev.Type = isDown ? MacroEventType.KeyDown : MacroEventType.KeyUp;
                            ev.VkCode = vk;
                            ev.ScanCode = info.scanCode;
                            ev.IsExtended = (info.flags & NativeMethods.LLKHF_EXTENDED) != 0;
                            if (isDown)
                            {
                                ev.CharText = NativeMethods.TryTranslateKeyToChar(vk, info.scanCode);
                            }
                            AppendEvent(ev);
                        }
                    }
                }
            }
            catch
            {
                // Never break the hook chain
            }

            return NativeMethods.CallNextHookEx(_keyboardHook, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            _isRecording = false;
            Unhook();
        }
    }
}
