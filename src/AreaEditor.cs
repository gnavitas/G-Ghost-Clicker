using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace GhostClick
{
    /// <summary>Transparent target overlay for moving and freely resizing a click rectangle.</summary>
    internal sealed class AreaEditor : Window
    {
        private readonly TargetWindowInfo _target;
        private readonly Action<int, int, int, int> _apply;
        private Canvas _canvas;
        private Border _area;
        private Border _toolbar;
        private TextBlock _sizeLabel;
        private readonly Rectangle[] _handles = new Rectangle[8];
        private double _scaleX = 1;
        private double _scaleY = 1;
        private double _clientWidth;
        private double _clientHeight;
        private double _left;
        private double _top;
        private double _width;
        private double _height;
        private double _startLeft;
        private double _startTop;
        private double _startWidth;
        private double _startHeight;
        private Point _dragStart;
        private int _dragMode = -1; // 0 move; 1–8: TL,T,TR,R,BR,B,BL,L

        public AreaEditor(TargetWindowInfo target, int centerX, int centerY, int width, int height, Action<int, int, int, int> apply)
        {
            _target = target;
            _apply = apply;
            _width = Math.Max(20, width);
            _height = Math.Max(20, height);
            _left = centerX - _width / 2.0;
            _top = centerY - _height / 2.0;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = true;
            Focusable = true;

            BuildOverlay();
            SourceInitialized += PositionOverTarget;
            PreviewKeyDown += OnEditorKeyDown;
        }

        private void BuildOverlay()
        {
            _canvas = new Canvas { Background = Brushes.Transparent };
            _area = new Border
            {
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Color.FromArgb(38, 56, 189, 248)),
                Cursor = Cursors.SizeAll
            };
            _area.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                BeginDrag(0, e);
            };
            _area.MouseMove += OnDragMove;
            _area.MouseLeftButtonUp += EndDrag;
            _canvas.Children.Add(_area);

            // Corner handles, then top/right/bottom/left edge handles.
            for (int i = 0; i < _handles.Length; i++)
            {
                int mode = i + 1;
                bool diagonal = mode == 1 || mode == 3 || mode == 5 || mode == 7;
                Cursor handleCursor = (mode == 1 || mode == 5) ? Cursors.SizeNWSE
                    : ((mode == 3 || mode == 7) ? Cursors.SizeNESW
                    : ((mode == 4 || mode == 8) ? Cursors.SizeWE : Cursors.SizeNS));
                Rectangle handle = new Rectangle
                {
                    Width = 14,
                    Height = 14,
                    Fill = Brushes.White,
                    Stroke = new SolidColorBrush(Color.FromRgb(14, 165, 233)),
                    StrokeThickness = 2,
                    Cursor = handleCursor,
                    Tag = i + 1
                };
                handle.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
                {
                    BeginDrag((int)((Rectangle)s).Tag, e);
                };
                handle.MouseMove += OnDragMove;
                handle.MouseLeftButtonUp += EndDrag;
                _handles[i] = handle;
                _canvas.Children.Add(handle);
            }

            _toolbar = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(242, 17, 17, 20)),
                BorderBrush = new SolidColorBrush(Color.FromRgb(56, 189, 248)),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8, 5, 8, 5)
            };
            StackPanel tools = new StackPanel { Orientation = Orientation.Horizontal };
            _sizeLabel = new TextBlock { Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            Button done = new Button { Content = "Done", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 4, 0) };
            done.Click += delegate { ApplyAndClose(); };
            Button cancel = new Button { Content = "Cancel", Padding = new Thickness(8, 2, 8, 2) };
            cancel.Click += delegate { DialogResult = false; Close(); };
            tools.Children.Add(_sizeLabel);
            tools.Children.Add(done);
            tools.Children.Add(cancel);
            _toolbar.Child = tools;
            _canvas.Children.Add(_toolbar);
            Content = _canvas;
            Loaded += delegate
            {
                UpdateVisual();
                Focus();
                Keyboard.Focus(this);
            };
        }

        private void PositionOverTarget(object sender, EventArgs e)
        {
            NativeMethods.RECT client;
            if (!NativeMethods.GetClientRect(_target.TargetHwnd, out client)) return;
            NativeMethods.POINT origin = new NativeMethods.POINT(0, 0);
            if (!NativeMethods.ClientToScreen(_target.TargetHwnd, ref origin)) return;
            HwndSource source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (source != null && source.CompositionTarget != null)
            {
                Matrix matrix = source.CompositionTarget.TransformFromDevice;
                _scaleX = matrix.M11;
                _scaleY = matrix.M22;
            }
            _clientWidth = client.Width;
            _clientHeight = client.Height;
            Width = Math.Max(100, _clientWidth * _scaleX);
            Height = Math.Max(100, _clientHeight * _scaleY);
            Left = origin.X * _scaleX;
            Top = origin.Y * _scaleY;
            _canvas.Width = Width;
            _canvas.Height = Height;
            _width = Math.Min(_width, _clientWidth);
            _height = Math.Min(_height, _clientHeight);
            ClampArea();
            UpdateVisual();
        }

        private void UpdateVisual()
        {
            if (_canvas == null) return;
            double l = _left * _scaleX;
            double t = _top * _scaleY;
            double w = _width * _scaleX;
            double h = _height * _scaleY;
            _area.Width = w;
            _area.Height = h;
            Canvas.SetLeft(_area, l);
            Canvas.SetTop(_area, t);

            double[] xs = { l, l + w / 2, l + w, l + w, l + w, l + w / 2, l, l };
            double[] ys = { t, t, t, t + h / 2, t + h, t + h, t + h, t + h / 2 };
            for (int i = 0; i < _handles.Length; i++)
            {
                Canvas.SetLeft(_handles[i], xs[i] - 7);
                Canvas.SetTop(_handles[i], ys[i] - 7);
            }
            _sizeLabel.Text = string.Format("{0} × {1} px", (int)Math.Round(_width), (int)Math.Round(_height));

            // Keep actions attached to the area, inside the target window, and
            // above the selection handles so they stay easy to reach and click.
            double toolbarWidth = _toolbar.ActualWidth;
            double toolbarHeight = _toolbar.ActualHeight;
            double maxX = Math.Max(6, _canvas.ActualWidth - toolbarWidth - 6);
            double maxY = Math.Max(6, _canvas.ActualHeight - toolbarHeight - 6);
            double toolbarX = l + w - toolbarWidth;
            double toolbarY = t + h - toolbarHeight;
            if (w < toolbarWidth) toolbarX = l;
            if (h < toolbarHeight) toolbarY = t + h + 6;
            Canvas.SetLeft(_toolbar, Math.Max(6, Math.Min(toolbarX, maxX)));
            Canvas.SetTop(_toolbar, Math.Max(6, Math.Min(toolbarY, maxY)));
        }

        private void BeginDrag(int mode, MouseButtonEventArgs e)
        {
            _dragMode = mode;
            _dragStart = e.GetPosition(_canvas);
            _startLeft = _left;
            _startTop = _top;
            _startWidth = _width;
            _startHeight = _height;
            ((UIElement)e.Source).CaptureMouse();
            e.Handled = true;
        }

        private void OnDragMove(object sender, MouseEventArgs e)
        {
            if (_dragMode < 0 || e.LeftButton != MouseButtonState.Pressed) return;
            Point p = e.GetPosition(_canvas);
            double dx = (p.X - _dragStart.X) / _scaleX;
            double dy = (p.Y - _dragStart.Y) / _scaleY;
            if (_dragMode == 0)
            {
                _left = Snap(Math.Max(0, Math.Min(_clientWidth - _startWidth, _startLeft + dx)), _clientWidth - _startWidth);
                _top = Snap(Math.Max(0, Math.Min(_clientHeight - _startHeight, _startTop + dy)), _clientHeight - _startHeight);
                _width = _startWidth;
                _height = _startHeight;
            }
            else
            {
                ResizeFromHandle(_dragMode, dx, dy);
            }
            UpdateVisual();
            e.Handled = true;
        }

        private void ResizeFromHandle(int mode, double dx, double dy)
        {
            double left = _startLeft;
            double top = _startTop;
            double right = left + _startWidth;
            double bottom = top + _startHeight;
            bool movesLeft = mode == 1 || mode == 7 || mode == 8;
            bool movesRight = mode == 3 || mode == 4 || mode == 5;
            bool movesTop = mode == 1 || mode == 2 || mode == 3;
            bool movesBottom = mode == 5 || mode == 6 || mode == 7;

            if (movesLeft) left = Math.Max(0, Math.Min(right - 20, Snap(_startLeft + dx, 0)));
            if (movesRight) right = Math.Min(_clientWidth, Math.Max(left + 20, Snap(_startLeft + _startWidth + dx, _clientWidth)));
            if (movesTop) top = Math.Max(0, Math.Min(bottom - 20, Snap(_startTop + dy, 0)));
            if (movesBottom) bottom = Math.Min(_clientHeight, Math.Max(top + 20, Snap(_startTop + _startHeight + dy, _clientHeight)));

            _left = left;
            _top = top;
            _width = Math.Max(20, right - left);
            _height = Math.Max(20, bottom - top);
        }

        private static double Snap(double value, double edge)
        {
            if (Math.Abs(value) <= 10) return 0;
            if (Math.Abs(value - edge) <= 10) return edge;
            return value;
        }

        private void ClampArea()
        {
            _width = Math.Max(20, Math.Min(_clientWidth, _width));
            _height = Math.Max(20, Math.Min(_clientHeight, _height));
            _left = Math.Max(0, Math.Min(_clientWidth - _width, _left));
            _top = Math.Max(0, Math.Min(_clientHeight - _height, _top));
        }

        private void EndDrag(object sender, MouseButtonEventArgs e)
        {
            if (_dragMode < 0) return;
            ((UIElement)e.Source).ReleaseMouseCapture();
            _dragMode = -1;
            e.Handled = true;
        }

        private void OnEditorKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                DialogResult = false;
                Close();
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                ApplyAndClose();
                e.Handled = true;
            }
        }

        private void ApplyAndClose()
        {
            _apply((int)Math.Round(_left + _width / 2), (int)Math.Round(_top + _height / 2), (int)Math.Round(_width), (int)Math.Round(_height));
            DialogResult = true;
            Close();
        }
    }
}
