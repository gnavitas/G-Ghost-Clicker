using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace GhostClick
{
    public enum PickMode
    {
        Window,
        Point
    }

    public class PickerResult
    {
        public bool Cancelled { get; set; }
        public TargetWindowInfo Target { get; set; }
        public int ClientX { get; set; }
        public int ClientY { get; set; }
    }

    /// <summary>
    /// Shows a lightweight click-through highlight border around the hovered window
    /// (or target window during point pick) and intercepts the single confirmation click.
    /// </summary>
    public class WindowPicker : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly uint _selfProcessId;
        private Window _overlay;
        private Border _border;
        private TextBlock _badgeText;
        private Border _badge;
        private DispatcherTimer _timer;
        private IntPtr _mouseHook = IntPtr.Zero;
        private IntPtr _kbHook = IntPtr.Zero;
        private NativeMethods.LowLevelHookProc _mouseProc;
        private NativeMethods.LowLevelHookProc _kbProc;

        private PickMode _mode;
        private TargetWindowInfo _pointTarget;
        private Action<PickerResult> _callback;
        private bool _active;
        private bool _finishing;
        private IntPtr _lastHighlighted = IntPtr.Zero;

        public bool IsActive { get { return _active; } }

        public WindowPicker(Dispatcher dispatcher)
        {
            _dispatcher = dispatcher;
            using (Process self = Process.GetCurrentProcess())
            {
                _selfProcessId = (uint)self.Id;
            }
            _mouseProc = MouseHookCallback;
            _kbProc = KeyboardHookCallback;
        }

        public void BeginPickWindow(Action<PickerResult> callback)
        {
            Begin(PickMode.Window, null, callback);
        }

        public void BeginPickPoint(TargetWindowInfo target, Action<PickerResult> callback)
        {
            if (target == null || target.TargetHwnd == IntPtr.Zero || !NativeMethods.IsWindow(target.TargetHwnd))
            {
                return;
            }
            Begin(PickMode.Point, target, callback);
        }

        private void Begin(PickMode mode, TargetWindowInfo pointTarget, Action<PickerResult> callback)
        {
            if (_active) Cancel();

            _mode = mode;
            _pointTarget = pointTarget;
            _callback = callback;
            _active = true;
            _finishing = false;
            _lastHighlighted = IntPtr.Zero;

            CreateOverlay();

            IntPtr mod = GetModuleHandleSafe();
            _mouseHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_MOUSE_LL, _mouseProc, mod, 0);
            _kbHook = NativeMethods.SetWindowsHookEx(NativeMethods.WH_KEYBOARD_LL, _kbProc, mod, 0);

            _timer = new DispatcherTimer(DispatcherPriority.Render, _dispatcher);
            _timer.Interval = TimeSpan.FromMilliseconds(25);
            _timer.Tick += OnTimerTick;
            _timer.Start();
            UpdateOverlay();
        }

        private static IntPtr GetModuleHandleSafe()
        {
            try
            {
                using (Process p = Process.GetCurrentProcess())
                {
                    if (p.MainModule != null)
                    {
                        return NativeMethods.GetModuleHandle(p.MainModule.ModuleName);
                    }
                }
            }
            catch { }
            return NativeMethods.GetModuleHandle(null);
        }

        private void CreateOverlay()
        {
            _overlay = new Window();
            _overlay.WindowStyle = WindowStyle.None;
            _overlay.AllowsTransparency = true;
            _overlay.Background = Brushes.Transparent;
            _overlay.Topmost = true;
            _overlay.ShowInTaskbar = false;
            _overlay.ShowActivated = false;
            _overlay.ResizeMode = ResizeMode.NoResize;

            Grid root = new Grid();

            _border = new Border();
            _border.BorderThickness = new Thickness(2.5);
            _border.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            _border.Background = new SolidColorBrush(Color.FromArgb(24, 56, 189, 248));
            _border.CornerRadius = new CornerRadius(3);
            root.Children.Add(_border);

            _badge = new Border();
            _badge.Background = new SolidColorBrush(Color.FromArgb(230, 15, 23, 42));
            _badge.BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248));
            _badge.BorderThickness = new Thickness(1);
            _badge.CornerRadius = new CornerRadius(4);
            _badge.Padding = new Thickness(7, 3, 7, 3);
            _badge.HorizontalAlignment = HorizontalAlignment.Left;
            _badge.VerticalAlignment = VerticalAlignment.Top;
            _badge.Margin = new Thickness(6, 6, 0, 0);

            _badgeText = new TextBlock();
            _badgeText.Foreground = new SolidColorBrush(Color.FromRgb(226, 232, 240));
            _badgeText.FontFamily = new FontFamily("Segoe UI");
            _badgeText.FontSize = 11;
            _badge.Child = _badgeText;
            root.Children.Add(_badge);

            _overlay.Content = root;
            _overlay.SourceInitialized += delegate(object s, EventArgs e)
            {
                IntPtr hwnd = new WindowInteropHelper(_overlay).Handle;
                int ex = NativeMethods.GetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE);
                ex |= NativeMethods.WS_EX_LAYERED | NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW;
                NativeMethods.SetWindowLong(hwnd, NativeMethods.GWL_EXSTYLE, ex);
            };

            _overlay.Width = 100;
            _overlay.Height = 60;
            _overlay.Left = -10000;
            _overlay.Top = -10000;
            _overlay.Show();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_active || _finishing) return;
            UpdateOverlay();
        }

        private void UpdateOverlay()
        {
            if (_overlay == null) return;

            NativeMethods.POINT pt;
            if (!NativeMethods.GetCursorPos(out pt)) return;

            IntPtr hwnd = (_mode == PickMode.Point && _pointTarget != null)
                ? _pointTarget.TargetHwnd
                : NativeMethods.GetDeepWindowAtScreenPoint(pt, _selfProcessId);

            if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd))
            {
                MoveOverlay(-10000, -10000, 10, 10);
                _lastHighlighted = IntPtr.Zero;
                return;
            }

            NativeMethods.RECT rect;
            if (!NativeMethods.GetWindowRect(hwnd, out rect) || rect.Width <= 0 || rect.Height <= 0)
            {
                return;
            }

            MoveOverlay(rect.Left, rect.Top, rect.Width, rect.Height);

            if (_mode == PickMode.Point)
            {
                NativeMethods.POINT c = pt;
                NativeMethods.ScreenToClient(hwnd, ref c);
                _badgeText.Text = string.Format("Click spot: {0}, {1}   (Esc to cancel)", c.X, c.Y);
            }
            else if (hwnd != _lastHighlighted)
            {
                _lastHighlighted = hwnd;
                string proc = NativeMethods.GetProcessName(hwnd);
                string cls = NativeMethods.GetWindowClassName(hwnd);
                _badgeText.Text = string.Format("{0}  [{1}]   (Click to pick · Esc)", proc, cls);
            }
        }

        private void MoveOverlay(int x, int y, int w, int h)
        {
            IntPtr hwnd = new WindowInteropHelper(_overlay).Handle;
            if (hwnd != IntPtr.Zero)
            {
                NativeMethods.SetWindowPos(
                    hwnd,
                    NativeMethods.HWND_TOPMOST,
                    x, y, w, h,
                    NativeMethods.SWP_NOACTIVATE);
            }
        }

        private IntPtr MouseHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= NativeMethods.HC_ACTION && _active && !_finishing)
                {
                    uint msg = (uint)wParam.ToInt64();
                    if (msg == NativeMethods.WM_LBUTTONDOWN)
                    {
                        NativeMethods.MSLLHOOKSTRUCT info = (NativeMethods.MSLLHOOKSTRUCT)Marshal.PtrToStructure(
                            lParam, typeof(NativeMethods.MSLLHOOKSTRUCT));

                        _finishing = true;
                        NativeMethods.POINT pt = info.pt;

                        PickerResult result = new PickerResult();
                        if (_mode == PickMode.Point && _pointTarget != null)
                        {
                            NativeMethods.POINT c = pt;
                            NativeMethods.ScreenToClient(_pointTarget.TargetHwnd, ref c);
                            result.Target = _pointTarget;
                            result.ClientX = c.X;
                            result.ClientY = c.Y;
                        }
                        else
                        {
                            IntPtr picked = NativeMethods.GetDeepWindowAtScreenPoint(pt, _selfProcessId);
                            if (picked == IntPtr.Zero)
                            {
                                result.Cancelled = true;
                            }
                            else
                            {
                                result.Target = TargetWindowInfo.FromHwnd(picked);
                                NativeMethods.POINT client = pt;
                                if (NativeMethods.ScreenToClient(picked, ref client))
                                {
                                    result.ClientX = client.X;
                                    result.ClientY = client.Y;
                                }
                            }
                        }

                        _dispatcher.BeginInvoke(new Action(delegate()
                        {
                            Finish(result);
                        }));

                        // Swallow the click so it doesn't paint a dot or click a button in the target app
                        return new IntPtr(1);
                    }
                    if (msg == NativeMethods.WM_RBUTTONDOWN)
                    {
                        _finishing = true;
                        PickerResult cancel = new PickerResult();
                        cancel.Cancelled = true;
                        _dispatcher.BeginInvoke(new Action(delegate()
                        {
                            Finish(cancel);
                        }));
                        return new IntPtr(1);
                    }
                }
            }
            catch { }

            return NativeMethods.CallNextHookEx(_mouseHook, nCode, wParam, lParam);
        }

        private IntPtr KeyboardHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            try
            {
                if (nCode >= NativeMethods.HC_ACTION && _active && !_finishing)
                {
                    uint msg = (uint)wParam.ToInt64();
                    if (msg == NativeMethods.WM_KEYDOWN)
                    {
                        NativeMethods.KBDLLHOOKSTRUCT info = (NativeMethods.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(
                            lParam, typeof(NativeMethods.KBDLLHOOKSTRUCT));

                        if (info.vkCode == NativeMethods.VK_ESCAPE)
                        {
                            _finishing = true;
                            PickerResult cancel = new PickerResult();
                            cancel.Cancelled = true;
                            _dispatcher.BeginInvoke(new Action(delegate()
                            {
                                Finish(cancel);
                            }));
                            return new IntPtr(1);
                        }
                    }
                }
            }
            catch { }

            return NativeMethods.CallNextHookEx(_kbHook, nCode, wParam, lParam);
        }

        public void Cancel()
        {
            if (!_active) return;
            PickerResult cancel = new PickerResult();
            cancel.Cancelled = true;
            Finish(cancel);
        }

        private void Finish(PickerResult result)
        {
            _active = false;
            _finishing = false;

            if (_mouseHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_mouseHook);
                _mouseHook = IntPtr.Zero;
            }
            if (_kbHook != IntPtr.Zero)
            {
                NativeMethods.UnhookWindowsHookEx(_kbHook);
                _kbHook = IntPtr.Zero;
            }
            if (_timer != null)
            {
                _timer.Stop();
                _timer = null;
            }
            if (_overlay != null)
            {
                _overlay.Close();
                _overlay = null;
            }

            Action<PickerResult> cb = _callback;
            _callback = null;
            if (cb != null)
            {
                cb(result);
            }
        }

        public void Dispose()
        {
            Cancel();
        }
    }
}
