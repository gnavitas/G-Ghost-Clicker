using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace GhostClick
{
    /// <summary>
    /// Dispatches input strictly via Win32 PostMessage to the target HWND.
    /// Never moves the real cursor, never calls SendInput, never steals focus.
    /// </summary>
    public class BackgroundSender
    {
        private readonly object _sync = new object();
        private bool _leftDown;
        private bool _rightDown;
        private bool _middleDown;
        private int _lastX;
        private int _lastY;
        private readonly HashSet<uint> _keysDown = new HashSet<uint>();
        private readonly Dictionary<uint, KeyMeta> _keyMeta = new Dictionary<uint, KeyMeta>();
        public bool UseForegroundKeyboard { get; set; }


        private struct KeyMeta
        {
            public uint ScanCode;
            public bool IsExtended;
        }

        public bool LastAccessDenied { get; private set; }
        public bool LastTargetInvalid { get; private set; }

        public void ResetStatus()
        {
            LastAccessDenied = false;
            LastTargetInvalid = false;
        }

        private bool PostChecked(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam)
        {
            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                LastTargetInvalid = true;
                return false;
            }

            bool ok = NativeMethods.PostMessage(hwnd, msg, wParam, lParam);
            if (!ok)
            {
                int err = Marshal.GetLastWin32Error();
                if (err == NativeMethods.ERROR_ACCESS_DENIED)
                {
                    LastAccessDenied = true;
                }
            }
            return ok;
        }

        private IntPtr ResolveTargetChild(TargetWindowInfo target, int targetClientX, int targetClientY)
        {
            if (target == null || target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd))
            {
                LastTargetInvalid = true;
                return IntPtr.Zero;
            }
            // If user picked a specific child window (e.g., Paint canvas or Notepad edit),
            // post directly to it so background occlusion never redirects clicks.
            if (target.IsChild)
            {
                return target.TargetHwnd;
            }
            // If user picked a root window, resolve deepest child at client point using
            // ChildWindowFromPointEx (Z-order independent, works behind Valorant).
            NativeMethods.POINT pt = new NativeMethods.POINT(targetClientX, targetClientY);
            if (!NativeMethods.ClientToScreen(target.TargetHwnd, ref pt))
            {
                return target.TargetHwnd;
            }
            IntPtr child = NativeMethods.DeepChildFromScreenPoint(target.TargetHwnd, pt);
            return child != IntPtr.Zero ? child : target.TargetHwnd;
        }

        private NativeMethods.POINT ToChildClient(IntPtr sourceHwnd, IntPtr childHwnd, int x, int y)
        {
            NativeMethods.POINT pt = new NativeMethods.POINT(x, y);
            if (sourceHwnd == childHwnd)
            {
                return pt;
            }
            NativeMethods.ClientToScreen(sourceHwnd, ref pt);
            NativeMethods.ScreenToClient(childHwnd, ref pt);
            return pt;
        }

        private int BuildCurrentMouseFlags(int recordedModFlags)
        {
            int flags = recordedModFlags & (NativeMethods.MK_SHIFT | NativeMethods.MK_CONTROL);
            if (_leftDown) flags |= NativeMethods.MK_LBUTTON;
            if (_rightDown) flags |= NativeMethods.MK_RBUTTON;
            if (_middleDown) flags |= NativeMethods.MK_MBUTTON;
            return flags;
        }

        public bool SendClick(TargetWindowInfo target, int x, int y, MouseButtonType button)
        {
            IntPtr hwnd = ResolveTargetChild(target, x, y);
            if (hwnd == IntPtr.Zero) return false;

            NativeMethods.POINT pt = ToChildClient(target.TargetHwnd, hwnd, x, y);
            IntPtr lParam = NativeMethods.MakeMouseLParam(pt.X, pt.Y);

            uint downMsg;
            uint upMsg;
            int btnFlag;
            GetButtonMessages(button, out downMsg, out upMsg, out btnFlag);

            bool ok = PostChecked(hwnd, NativeMethods.WM_MOUSEMOVE, IntPtr.Zero, lParam);
            ok = PostChecked(hwnd, downMsg, new IntPtr(btnFlag), lParam) && ok;
            ok = PostChecked(hwnd, upMsg, IntPtr.Zero, lParam) && ok;
            return ok;
        }

        public bool SendKeyTap(TargetWindowInfo target, uint vkCode, uint scanCode, bool isExtended)
        {
            if (target == null || target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd))
            {
                LastTargetInvalid = true;
                return false;
            }

            IntPtr downParam = NativeMethods.MakeKeyLParam(vkCode, scanCode, isExtended, false);
            IntPtr upParam = NativeMethods.MakeKeyLParam(vkCode, scanCode, isExtended, true);
            bool ok = PostChecked(target.TargetHwnd, NativeMethods.WM_KEYDOWN, new IntPtr((int)vkCode), downParam);
            ok = PostChecked(target.TargetHwnd, NativeMethods.WM_KEYUP, new IntPtr((int)vkCode), upParam) && ok;
            return ok;
        }

        public bool SendEvent(TargetWindowInfo target, MacroEvent ev)
        {
            if (target == null || ev == null) return false;
            if (!NativeMethods.IsWindow(target.TargetHwnd))
            {
                LastTargetInvalid = true;
                return false;
            }

            switch (ev.Type)
            {
                case MacroEventType.MouseMove:
                {
                    IntPtr hwnd = ResolveTargetChild(target, ev.X, ev.Y);
                    if (hwnd == IntPtr.Zero) return false;
                    NativeMethods.POINT pt = ToChildClient(target.TargetHwnd, hwnd, ev.X, ev.Y);
                    int flags;
                    lock (_sync)
                    {
                        _lastX = ev.X;
                        _lastY = ev.Y;
                        flags = BuildCurrentMouseFlags(ev.ModFlags);
                    }
                    return PostChecked(hwnd, NativeMethods.WM_MOUSEMOVE, new IntPtr(flags), NativeMethods.MakeMouseLParam(pt.X, pt.Y));
                }

                case MacroEventType.MouseDown:
                {
                    IntPtr hwnd = ResolveTargetChild(target, ev.X, ev.Y);
                    if (hwnd == IntPtr.Zero) return false;
                    NativeMethods.POINT pt = ToChildClient(target.TargetHwnd, hwnd, ev.X, ev.Y);
                    IntPtr lParam = NativeMethods.MakeMouseLParam(pt.X, pt.Y);

                    uint downMsg, upMsg;
                    int btnFlag;
                    GetButtonMessages(ev.Button, out downMsg, out upMsg, out btnFlag);

                    int preFlags;
                    int downFlags;
                    lock (_sync)
                    {
                        _lastX = ev.X;
                        _lastY = ev.Y;
                        preFlags = BuildCurrentMouseFlags(ev.ModFlags);
                        SetButtonState(ev.Button, true);
                        downFlags = BuildCurrentMouseFlags(ev.ModFlags);
                    }

                    PostChecked(hwnd, NativeMethods.WM_MOUSEMOVE, new IntPtr(preFlags), lParam);
                    return PostChecked(hwnd, downMsg, new IntPtr(downFlags), lParam);
                }

                case MacroEventType.MouseUp:
                {
                    IntPtr hwnd = ResolveTargetChild(target, ev.X, ev.Y);
                    if (hwnd == IntPtr.Zero) return false;
                    NativeMethods.POINT pt = ToChildClient(target.TargetHwnd, hwnd, ev.X, ev.Y);
                    IntPtr lParam = NativeMethods.MakeMouseLParam(pt.X, pt.Y);

                    uint downMsg, upMsg;
                    int btnFlag;
                    GetButtonMessages(ev.Button, out downMsg, out upMsg, out btnFlag);

                    int upFlags;
                    lock (_sync)
                    {
                        _lastX = ev.X;
                        _lastY = ev.Y;
                        SetButtonState(ev.Button, false);
                        upFlags = BuildCurrentMouseFlags(ev.ModFlags);
                    }

                    return PostChecked(hwnd, upMsg, new IntPtr(upFlags), lParam);
                }

                case MacroEventType.MouseWheel:
                {
                    IntPtr hwnd = ResolveTargetChild(target, ev.X, ev.Y);
                    if (hwnd == IntPtr.Zero) return false;
                    // WM_MOUSEWHEEL lParam expects SCREEN coordinates
                    NativeMethods.POINT screenPt = new NativeMethods.POINT(ev.X, ev.Y);
                    NativeMethods.ClientToScreen(target.TargetHwnd, ref screenPt);
                    int flags;
                    lock (_sync)
                    {
                        flags = BuildCurrentMouseFlags(ev.ModFlags);
                    }
                    return PostChecked(
                        hwnd,
                        NativeMethods.WM_MOUSEWHEEL,
                        NativeMethods.MakeWheelWParam(ev.WheelDelta, flags),
                        NativeMethods.MakeMouseLParam(screenPt.X, screenPt.Y));
                }

                case MacroEventType.KeyDown:
                {
                    IntPtr hwnd = target.TargetHwnd;
                    IntPtr lParam = NativeMethods.MakeKeyLParam(ev.VkCode, ev.ScanCode, ev.IsExtended, false);
                    lock (_sync)
                    {
                        _keysDown.Add(ev.VkCode);
                        KeyMeta meta;
                        meta.ScanCode = ev.ScanCode;
                        meta.IsExtended = ev.IsExtended;
                        _keyMeta[ev.VkCode] = meta;
                    }
                    if (UseForegroundKeyboard) return SendKeyboardInput(ev.VkCode, ev.ScanCode, ev.IsExtended, false);
                    // Post WM_KEYDOWN only — standard Windows message loops call TranslateMessage()
                    // to generate WM_CHAR automatically (posting both causes double characters).
                    return PostChecked(hwnd, NativeMethods.WM_KEYDOWN, new IntPtr((int)ev.VkCode), lParam);
                }

                case MacroEventType.KeyUp:
                {
                    IntPtr hwnd = target.TargetHwnd;
                    IntPtr lParam = NativeMethods.MakeKeyLParam(ev.VkCode, ev.ScanCode, ev.IsExtended, true);
                    lock (_sync)
                    {
                        _keysDown.Remove(ev.VkCode);
                    }
                    if (UseForegroundKeyboard) return SendKeyboardInput(ev.VkCode, ev.ScanCode, ev.IsExtended, true);
                    return PostChecked(hwnd, NativeMethods.WM_KEYUP, new IntPtr((int)ev.VkCode), lParam);
                }

                default:
                    return true;
            }
        }

        /// <summary>
        /// Releases any mouse buttons or keys that were still pressed when playback stopped.
        /// </summary>
        public void ReleaseAll(TargetWindowInfo target)
        {
            if (target == null || target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd))
            {
                lock (_sync)
                {
                    _leftDown = false;
                    _rightDown = false;
                    _middleDown = false;
                    _keysDown.Clear();
                    _keyMeta.Clear();
                }
                return;
            }

            bool relLeft, relRight, relMiddle;
            int lx, ly;
            List<KeyValuePair<uint, KeyMeta>> keysToRelease = new List<KeyValuePair<uint, KeyMeta>>();

            lock (_sync)
            {
                relLeft = _leftDown;
                relRight = _rightDown;
                relMiddle = _middleDown;
                lx = _lastX;
                ly = _lastY;
                _leftDown = false;
                _rightDown = false;
                _middleDown = false;

                foreach (uint vk in _keysDown)
                {
                    KeyMeta meta;
                    if (!_keyMeta.TryGetValue(vk, out meta))
                    {
                        meta = new KeyMeta();
                    }
                    keysToRelease.Add(new KeyValuePair<uint, KeyMeta>(vk, meta));
                }
                _keysDown.Clear();
                _keyMeta.Clear();
            }

            if (relLeft || relRight || relMiddle)
            {
                IntPtr hwnd = ResolveTargetChild(target, lx, ly);
                if (hwnd != IntPtr.Zero)
                {
                    NativeMethods.POINT pt = ToChildClient(target.TargetHwnd, hwnd, lx, ly);
                    IntPtr lParam = NativeMethods.MakeMouseLParam(pt.X, pt.Y);
                    if (relLeft) NativeMethods.PostMessage(hwnd, NativeMethods.WM_LBUTTONUP, IntPtr.Zero, lParam);
                    if (relRight) NativeMethods.PostMessage(hwnd, NativeMethods.WM_RBUTTONUP, IntPtr.Zero, lParam);
                    if (relMiddle) NativeMethods.PostMessage(hwnd, NativeMethods.WM_MBUTTONUP, IntPtr.Zero, lParam);
                }
            }

            for (int i = 0; i < keysToRelease.Count; i++)
            {
                uint vk = keysToRelease[i].Key;
                KeyMeta meta = keysToRelease[i].Value;
                if (UseForegroundKeyboard)
                {
                    SendKeyboardInput(vk, meta.ScanCode, meta.IsExtended, true);
                    continue;
                }
                IntPtr lParam = NativeMethods.MakeKeyLParam(vk, meta.ScanCode, meta.IsExtended, true);
                NativeMethods.PostMessage(target.TargetHwnd, NativeMethods.WM_KEYUP, new IntPtr((int)vk), lParam);
            }
        }

        private static bool SendKeyboardInput(uint vk, uint scan, bool extended, bool keyUp)
        {
            NativeMethods.INPUT input = new NativeMethods.INPUT();
            input.type = NativeMethods.INPUT_KEYBOARD;
            input.U.ki.wVk = (ushort)vk;
            input.U.ki.wScan = (ushort)scan;
            input.U.ki.dwFlags = (keyUp ? NativeMethods.KEYEVENTF_KEYUP : 0) | (extended ? NativeMethods.KEYEVENTF_EXTENDEDKEY : 0);
            return NativeMethods.SendInput(1, new NativeMethods.INPUT[] { input }, Marshal.SizeOf(typeof(NativeMethods.INPUT))) == 1;
        }

        private void SetButtonState(MouseButtonType button, bool down)
        {
            if (button == MouseButtonType.Left) _leftDown = down;
            else if (button == MouseButtonType.Right) _rightDown = down;
            else if (button == MouseButtonType.Middle) _middleDown = down;
        }

        private static void GetButtonMessages(MouseButtonType button, out uint downMsg, out uint upMsg, out int btnFlag)
        {
            switch (button)
            {
                case MouseButtonType.Right:
                    downMsg = NativeMethods.WM_RBUTTONDOWN;
                    upMsg = NativeMethods.WM_RBUTTONUP;
                    btnFlag = NativeMethods.MK_RBUTTON;
                    break;
                case MouseButtonType.Middle:
                    downMsg = NativeMethods.WM_MBUTTONDOWN;
                    upMsg = NativeMethods.WM_MBUTTONUP;
                    btnFlag = NativeMethods.MK_MBUTTON;
                    break;
                default:
                    downMsg = NativeMethods.WM_LBUTTONDOWN;
                    upMsg = NativeMethods.WM_LBUTTONUP;
                    btnFlag = NativeMethods.MK_LBUTTON;
                    break;
            }
        }
    }
}
