using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace GhostClick
{
    public class MainWindow : Window
    {
        private const int HOTKEY_PLAY_ID = 1001;
        private const int HOTKEY_REC_ID = 1002;
        private const int HOTKEY_MACRO_ID = 1003;

        // Ultra-minimal matte dark palette
        private static readonly Brush BgWindow = Hex("#111114");
        private static readonly Brush BgSurface = Hex("#18181D");
        private static readonly Brush BgInput = Hex("#0D0D10");
        private static readonly Brush BgActive = Hex("#2A2A32");
        private static readonly Brush BorderSubtle = Hex("#24242A");
        private static readonly Brush BorderFocus = Hex("#38BDF8");
        private static readonly Brush TextPrimary = Hex("#F4F4F5");
        private static readonly Brush TextSecondary = Hex("#A1A1AA");
        private static readonly Brush TextMuted = Hex("#6B6B74");
        private static readonly Brush AccentBlue = Hex("#0EA5E9");
        private static readonly Brush AccentRed = Hex("#EF4444");
        private static readonly Brush AccentGreen = Hex("#22C55E");
        private static readonly Brush AccentAmber = Hex("#F59E0B");

        private readonly PlaybackEngine _engine = new PlaybackEngine();
        private readonly InputRecorder _recorder = new InputRecorder();
        private readonly WindowPicker _picker;
        private readonly DispatcherTimer _healthTimer;

        private TargetWindowInfo _target;
        private List<MacroEvent> _macroEvents = new List<MacroEvent>();
        private AutoClickSettings _clickSettings = new AutoClickSettings();
        private int _activeTab; // 0 = Auto, 1 = Macro
        private bool _capturingKey;
        private HwndSource _hwndSource;
        private bool _hotkeysRegistered;
        private uint _autoHotkey = NativeMethods.VK_F6;
        // Keep the legacy F6 behavior by sharing it across tabs until the user
        // chooses a separate Macro hotkey in Keys.
        private uint _macroHotkey = NativeMethods.VK_F6;
        private uint _recordHotkey = NativeMethods.VK_F7;
        private string _hotkeyCapture;
        private bool _playingMacro;
        private TextBlock _hotkeyPrompt;
        private ImageSource _logoImage;

        // Header & target
        private TextBlock _targetText;
        private Button _pickBtn;
        private Button _pinBtn;
        private Button _settingsBtn;

        // Tabs
        private Button _tabAutoBtn;
        private Button _tabMacroBtn;
        private StackPanel _autoPanel;
        private StackPanel _macroPanel;

        // Auto panel
        private Button _btnLeft;
        private Button _btnRight;
        private Button _btnMiddle;
        private Button _btnKeyMode;
        private Grid _patternRow;
        private Button _singlePatternBtn;
        private Button _multiPatternBtn;
        private Button _areaPatternBtn;
        private int _clickPatternMode;
        private int _areaPickStep;
        private int _areaFirstX;
        private int _areaFirstY;
        private Grid _pointRow;
        private TextBlock _pointLabel;
        private TextBlock _pointText;
        private Button _setPointBtn;
        private Button _clearPointBtn;
        private Grid _keyRow;
        private Button _keyCaptureBtn;
        private TextBox _intervalBox;
        private CheckBox _autoLoopCheck;
        private TextBox _autoRepeatBox;
        private Button _autoStartBtn;

        // Macro panel
        private TextBlock _macroSummaryText;
        private Button _clearMacroBtn;
        private Button _recBtn;
        private Button _openBtn;
        private Button _saveBtn;
        private TextBox _speedBox;
        private CheckBox _macroLoopCheck;
        private TextBox _macroRepeatBox;
        private Button _macroPlayBtn;

        // Footer
        private Ellipse _statusDot;
        private TextBlock _statusText;

        public MainWindow()
        {
            _picker = new WindowPicker(Dispatcher);

            Title = "G+ Ghost Clicker";
            _logoImage = LoadEmbeddedLogo();
            if (_logoImage != null)
            {
                Icon = _logoImage;
            }

            Width = 276;
            SizeToContent = SizeToContent.Height;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ResizeMode = ResizeMode.CanMinimize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Topmost = true;
            FontFamily = new FontFamily("Segoe UI");

            BuildUi();
            WireEvents();
            RefreshTargetUi();
            RefreshActionSelector();
            RefreshClickPatternUi();
            RefreshPointUi();
            RefreshKeyButtonUi();
            RefreshMacroSummary();
            RefreshActionButtons();
            SwitchTab(0);
            SetStatus("Ready", TextMuted);

            _healthTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
            _healthTimer.Interval = TimeSpan.FromMilliseconds(900);
            _healthTimer.Tick += OnHealthTick;
            _healthTimer.Start();
        }

        private static ImageSource LoadEmbeddedLogo()
        {
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream stream = asm.GetManifestResourceStream("GhostClick.logo.png"))
                {
                    if (stream == null) return null;
                    BitmapImage bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.StreamSource = stream;
                    bmp.EndInit();
                    bmp.Freeze();
                    return bmp;
                }
            }
            catch
            {
                return null;
            }
        }

        private static Brush Hex(string hex)
        {
            return (SolidColorBrush)new BrushConverter().ConvertFromString(hex);
        }

        private void BuildUi()
        {
            Border outer = new Border
            {
                Background = BgWindow,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(11),
                Margin = new Thickness(8),
                Padding = new Thickness(12, 10, 12, 10)
            };

            System.Windows.Media.Effects.DropShadowEffect shadow = new System.Windows.Media.Effects.DropShadowEffect();
            shadow.BlurRadius = 14;
            shadow.ShadowDepth = 2;
            shadow.Opacity = 0.42;
            shadow.Color = Colors.Black;
            outer.Effect = shadow;

            StackPanel root = new StackPanel();
            outer.Child = root;
            Content = outer;

            // Header (compact, draggable)
            Grid header = new Grid { Margin = new Thickness(0, 0, 0, 10), Background = Brushes.Transparent };
            header.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (e.ButtonState == MouseButtonState.Pressed) DragMove();
            };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titleStack = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Background mode only — never steals focus or moves your cursor"
            };
            if (_logoImage != null)
            {
                Image logo = new Image
                {
                    Source = _logoImage,
                    Width = 16,
                    Height = 16,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(logo, BitmapScalingMode.HighQuality);
                titleStack.Children.Add(logo);
            }
            titleStack.Children.Add(new TextBlock
            {
                Text = "G+ Ghost Clicker",
                Foreground = TextPrimary,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            });
            header.Children.Add(titleStack);

            StackPanel winControls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _pinBtn = MakeIconButton("•", "Always on top: On", 20, 20, true);
            _pinBtn.FontSize = 16;
            _pinBtn.Padding = new Thickness(0, 0, 0, 2);
            Button minBtn = MakeIconButton("–", "Minimize", 20, 20, false);
            Button closeBtn = MakeIconButton("×", "Close", 20, 20, false);
            _settingsBtn = MakeButton("⚙", BgSurface, TextSecondary, 24, 20);
            _settingsBtn.FontSize = 12;
            _settingsBtn.ToolTip = "Hotkey settings";
            _settingsBtn.Margin = new Thickness(0, 0, 4, 0);
            _settingsBtn.Click += OnShowHotkeySettings;
            _pinBtn.Click += OnTogglePin;
            minBtn.Click += delegate { WindowState = WindowState.Minimized; };
            closeBtn.Click += delegate { Close(); };
            winControls.Children.Add(_pinBtn);
            winControls.Children.Add(_settingsBtn);
            winControls.Children.Add(minBtn);
            winControls.Children.Add(closeBtn);
            Grid.SetColumn(winControls, 1);
            header.Children.Add(winControls);
            root.Children.Add(header);

            // Single-line compact target selector
            Border targetBar = new Border
            {
                Background = BgSurface,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(9, 4, 4, 4),
                Margin = new Thickness(0, 0, 0, 8)
            };
            Grid targetGrid = new Grid();
            targetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            targetGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _targetText = new TextBlock
            {
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(0, 0, 6, 0)
            };
            targetGrid.Children.Add(_targetText);

            _pickBtn = MakeButton("◎", BgActive, TextPrimary, 26, 22);
            _pickBtn.FontSize = 14;
            _pickBtn.ToolTip = "Pick a window or control";
            _pickBtn.Click += OnPickWindowClick;
            Grid.SetColumn(_pickBtn, 1);
            targetGrid.Children.Add(_pickBtn);
            targetBar.Child = targetGrid;
            root.Children.Add(targetBar);

            // Minimal segmented mode tabs
            Border tabTrack = new Border
            {
                Background = BgSurface,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(2),
                Margin = new Thickness(0, 0, 0, 9)
            };
            Grid tabGrid = new Grid();
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            tabGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _tabAutoBtn = MakeButton("Auto", Brushes.Transparent, TextMuted, double.NaN, 22);
            _tabMacroBtn = MakeButton("Macro", Brushes.Transparent, TextMuted, double.NaN, 22);
            _tabAutoBtn.FontSize = 11;
            _tabMacroBtn.FontSize = 11;
            _tabAutoBtn.FontWeight = FontWeights.Medium;
            _tabMacroBtn.FontWeight = FontWeights.Medium;
            _tabAutoBtn.Click += delegate { SwitchTab(0); };
            _tabMacroBtn.Click += delegate { SwitchTab(1); };
            tabGrid.Children.Add(_tabAutoBtn);
            Grid.SetColumn(_tabMacroBtn, 1);
            tabGrid.Children.Add(_tabMacroBtn);
            tabTrack.Child = tabGrid;
            root.Children.Add(tabTrack);

            // Panels
            _autoPanel = BuildAutoPanel();
            _macroPanel = BuildMacroPanel();
            root.Children.Add(_autoPanel);
            root.Children.Add(_macroPanel);

            // Tiny status footer
            Grid footer = new Grid { Margin = new Thickness(2, 8, 2, 0) };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _statusDot = new Ellipse
            {
                Width = 5,
                Height = 5,
                Fill = TextMuted,
                Margin = new Thickness(0, 1, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            _statusText = new TextBlock
            {
                Foreground = TextMuted,
                FontSize = 10,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            footer.Children.Add(_statusDot);
            Grid.SetColumn(_statusText, 1);
            footer.Children.Add(_statusText);
            root.Children.Add(footer);

            // Minimal subtle credit links
            StackPanel creditBar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0)
            };
            creditBar.Children.Add(MakeCreditLink("gnavitas.site", "https://gnavitas.site"));
            creditBar.Children.Add(new TextBlock
            {
                Text = "  ·  ",
                Foreground = Hex("#42424A"),
                FontSize = 9.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            creditBar.Children.Add(MakeCreditLink("github/gnavitas", "https://github.com/gnavitas"));
            root.Children.Add(creditBar);
        }

        private StackPanel BuildAutoPanel()
        {
            StackPanel panel = new StackPanel();

            // Action row: L | R | M | Key
            Grid actRow = MakeRow(0, 7);
            actRow.Children.Add(MakeLabel("Action"));
            Border seg = new Border
            {
                Background = BgInput,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(2),
                HorizontalAlignment = HorizontalAlignment.Right
            };
            StackPanel segStack = new StackPanel { Orientation = Orientation.Horizontal };
            _btnLeft = MakeSeg("L", 28);
            _btnRight = MakeSeg("R", 28);
            _btnMiddle = MakeSeg("M", 28);
            _btnKeyMode = MakeSeg("Key", 38);
            _btnLeft.Click += delegate { StopKeyCapture(); _clickSettings.IsKeyMode = false; _clickSettings.Button = MouseButtonType.Left; RefreshActionSelector(); };
            _btnRight.Click += delegate { StopKeyCapture(); _clickSettings.IsKeyMode = false; _clickSettings.Button = MouseButtonType.Right; RefreshActionSelector(); };
            _btnMiddle.Click += delegate { StopKeyCapture(); _clickSettings.IsKeyMode = false; _clickSettings.Button = MouseButtonType.Middle; RefreshActionSelector(); };
            _btnKeyMode.Click += delegate { _clickSettings.IsKeyMode = true; RefreshActionSelector(); };
            segStack.Children.Add(_btnLeft);
            segStack.Children.Add(_btnRight);
            segStack.Children.Add(_btnMiddle);
            segStack.Children.Add(_btnKeyMode);
            seg.Child = segStack;
            Grid.SetColumn(seg, 1);
            actRow.Children.Add(seg);
            panel.Children.Add(actRow);

            _patternRow = MakeRow(0, 6);
            _patternRow.Children.Add(MakeLabel("Pattern"));
            StackPanel patternStack = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _singlePatternBtn = MakeSeg("One", 39);
            _multiPatternBtn = MakeSeg("List", 39);
            _areaPatternBtn = MakeSeg("Area", 39);
            _singlePatternBtn.Click += delegate { _clickPatternMode = 0; _clickSettings.UseArea = false; RefreshClickPatternUi(); };
            _multiPatternBtn.Click += delegate { _clickPatternMode = 1; _clickSettings.UseArea = false; RefreshClickPatternUi(); };
            _areaPatternBtn.Click += delegate { _clickPatternMode = 2; _clickSettings.UseArea = true; RefreshClickPatternUi(); };
            patternStack.Children.Add(_singlePatternBtn);
            patternStack.Children.Add(_multiPatternBtn);
            patternStack.Children.Add(_areaPatternBtn);
            Grid.SetColumn(patternStack, 1);
            _patternRow.Children.Add(patternStack);
            panel.Children.Add(_patternRow);

            // Point row (mouse mode)
            _pointRow = MakeRow(0, 7);
            _pointLabel = MakeLabel("Point");
            _pointRow.Children.Add(_pointLabel);
            StackPanel ptRight = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _pointText = new TextBlock
            {
                Foreground = TextMuted,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 7, 0)
            };
            _setPointBtn = MakeButton("◎", BgSurface, TextPrimary, 27, 22);
            _setPointBtn.FontSize = 13;
            _setPointBtn.ToolTip = "Set point or area";
            _setPointBtn.Click += OnPickPointClick;

            _clearPointBtn = MakeButton("×", BgSurface, TextSecondary, 20, 22);
            _clearPointBtn.FontSize = 11;
            _clearPointBtn.Margin = new Thickness(4, 0, 0, 0);
            _clearPointBtn.ToolTip = "Clear point selection";
            _clearPointBtn.Click += delegate { ClearClickPoints(); };

            ptRight.Children.Add(_pointText);
            ptRight.Children.Add(_setPointBtn);
            ptRight.Children.Add(_clearPointBtn);
            Grid.SetColumn(ptRight, 1);
            _pointRow.Children.Add(ptRight);
            panel.Children.Add(_pointRow);

            // Key row (keyboard mode)
            _keyRow = MakeRow(0, 7);
            _keyRow.Children.Add(MakeLabel("Key"));
            _keyCaptureBtn = MakeButton("A", BgSurface, TextPrimary, 92, 22);
            _keyCaptureBtn.FontSize = 11;
            _keyCaptureBtn.FontWeight = FontWeights.Medium;
            _keyCaptureBtn.HorizontalAlignment = HorizontalAlignment.Right;
            _keyCaptureBtn.ToolTip = "Click, then press any key (right-click to cancel)";
            _keyCaptureBtn.Click += OnKeyCaptureClick;
            _keyCaptureBtn.MouseRightButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (_capturingKey)
                {
                    StopKeyCapture();
                    SetStatus("Key capture cancelled", TextMuted);
                    e.Handled = true;
                }
            };
            Grid.SetColumn(_keyCaptureBtn, 1);
            _keyRow.Children.Add(_keyCaptureBtn);
            panel.Children.Add(_keyRow);

            // Compact inline timing + loop row
            Grid timingRow = MakeRow(0, 10);
            StackPanel leftTiming = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            leftTiming.Children.Add(MakeLabel("Every"));
            _intervalBox = MakeTextBox("100", 48);
            _intervalBox.Margin = new Thickness(6, 0, 4, 0);
            leftTiming.Children.Add(_intervalBox);
            leftTiming.Children.Add(new TextBlock
            {
                Text = "ms",
                Foreground = TextMuted,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center
            });
            timingRow.Children.Add(leftTiming);

            StackPanel rightLoop = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            _autoLoopCheck = MakeCheckBox("↻", true);
            _autoLoopCheck.ToolTip = "Loop continuously";
            _autoRepeatBox = MakeTextBox("100", 40);
            _autoRepeatBox.Margin = new Thickness(6, 0, 0, 0);
            _autoRepeatBox.Visibility = Visibility.Collapsed;
            _autoLoopCheck.Checked += delegate { _autoRepeatBox.Visibility = Visibility.Collapsed; };
            _autoLoopCheck.Unchecked += delegate { _autoRepeatBox.Visibility = Visibility.Visible; };
            rightLoop.Children.Add(_autoLoopCheck);
            rightLoop.Children.Add(_autoRepeatBox);
            Grid.SetColumn(rightLoop, 1);
            timingRow.Children.Add(rightLoop);
            panel.Children.Add(timingRow);

            // Primary action
            _autoStartBtn = MakeButton("Start", Hex("#09090B"), Brushes.White, double.NaN, 31);
            _autoStartBtn.BorderBrush = Hex("#E4E4E7");
            _autoStartBtn.BorderThickness = new Thickness(1);
            _autoStartBtn.FontWeight = FontWeights.SemiBold;
            _autoStartBtn.FontSize = 12;
            _autoStartBtn.Click += OnToggleAutoPlayback;
            panel.Children.Add(_autoStartBtn);

            return panel;
        }

        private StackPanel BuildMacroPanel()
        {
            StackPanel panel = new StackPanel();

            // Minimal inline summary row
            Grid sumRow = MakeRow(0, 7);
            _macroSummaryText = new TextBlock
            {
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            sumRow.Children.Add(_macroSummaryText);

            _clearMacroBtn = MakeButton("Clear", Brushes.Transparent, TextMuted, 38, 18);
            _clearMacroBtn.FontSize = 10.5;
            _clearMacroBtn.Click += OnClearMacro;
            Grid.SetColumn(_clearMacroBtn, 1);
            _clearMacroBtn.HorizontalAlignment = HorizontalAlignment.Right;
            sumRow.Children.Add(_clearMacroBtn);
            panel.Children.Add(sumRow);

            // Rec | Load | Save row
            Grid btnRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.4, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(5) });
            btnRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(0.8, GridUnitType.Star) });

            _recBtn = MakeButton("Rec  F7", BgSurface, TextPrimary, double.NaN, 26);
            _recBtn.FontSize = 11;
            _recBtn.FontWeight = FontWeights.Medium;
            _recBtn.Click += OnToggleRecord;

            _openBtn = MakeButton("Load", BgSurface, TextSecondary, double.NaN, 26);
            _openBtn.FontSize = 10.5;
            _openBtn.Click += OnLoadMacro;

            _saveBtn = MakeButton("Save", BgSurface, TextSecondary, double.NaN, 26);
            _saveBtn.FontSize = 10.5;
            _saveBtn.Click += OnSaveMacro;

            Grid.SetColumn(_recBtn, 0);
            Grid.SetColumn(_openBtn, 2);
            Grid.SetColumn(_saveBtn, 4);
            btnRow.Children.Add(_recBtn);
            btnRow.Children.Add(_openBtn);
            btnRow.Children.Add(_saveBtn);
            panel.Children.Add(btnRow);

            // Inline speed + loop row
            Grid optRow = MakeRow(0, 10);
            StackPanel speedLeft = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            speedLeft.Children.Add(MakeLabel("Speed"));
            _speedBox = MakeTextBox("1.0", 38);
            _speedBox.Margin = new Thickness(6, 0, 3, 0);
            speedLeft.Children.Add(_speedBox);
            speedLeft.Children.Add(new TextBlock
            {
                Text = "×",
                Foreground = TextMuted,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            });
            optRow.Children.Add(speedLeft);

            StackPanel loopRight = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
            _macroLoopCheck = MakeCheckBox("↻", true);
            _macroLoopCheck.ToolTip = "Loop continuously";
            _macroRepeatBox = MakeTextBox("1", 34);
            _macroRepeatBox.Margin = new Thickness(6, 0, 0, 0);
            _macroRepeatBox.Visibility = Visibility.Collapsed;
            _macroLoopCheck.Checked += delegate { _macroRepeatBox.Visibility = Visibility.Collapsed; };
            _macroLoopCheck.Unchecked += delegate { _macroRepeatBox.Visibility = Visibility.Visible; };
            loopRight.Children.Add(_macroLoopCheck);
            loopRight.Children.Add(_macroRepeatBox);
            Grid.SetColumn(loopRight, 1);
            optRow.Children.Add(loopRight);
            panel.Children.Add(optRow);

            // Play button
            _macroPlayBtn = MakeButton("Play", Hex("#09090B"), Brushes.White, double.NaN, 31);
            _macroPlayBtn.BorderBrush = Hex("#E4E4E7");
            _macroPlayBtn.BorderThickness = new Thickness(1);
            _macroPlayBtn.FontWeight = FontWeights.SemiBold;
            _macroPlayBtn.FontSize = 12;
            _macroPlayBtn.Click += OnToggleMacroPlayback;
            panel.Children.Add(_macroPlayBtn);

            return panel;
        }

        private static Grid MakeRow(double top, double bottom)
        {
            Grid g = new Grid { Margin = new Thickness(0, top, 0, bottom) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        private static TextBlock MakeLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                Foreground = TextSecondary,
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static TextBox MakeTextBox(string initial, double width)
        {
            TextBox tb = new TextBox
            {
                Text = initial,
                Width = width,
                Height = 22,
                Background = BgInput,
                Foreground = TextPrimary,
                CaretBrush = TextPrimary,
                BorderBrush = BorderSubtle,
                BorderThickness = new Thickness(1),
                FontSize = 11,
                VerticalContentAlignment = VerticalAlignment.Center,
                HorizontalContentAlignment = HorizontalAlignment.Center,
                Padding = new Thickness(3, 0, 3, 0)
            };

            ControlTemplate tpl = new ControlTemplate(typeof(TextBox));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5));
            FrameworkElementFactory sv = new FrameworkElementFactory(typeof(ScrollViewer));
            sv.Name = "PART_ContentHost";
            sv.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(sv);
            tpl.VisualTree = bd;

            Trigger focusTrig = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
            focusTrig.Setters.Add(new Setter(Border.BorderBrushProperty, BorderFocus, "bd"));
            tpl.Triggers.Add(focusTrig);
            tb.Template = tpl;
            return tb;
        }

        private static CheckBox MakeCheckBox(string text, bool isChecked)
        {
            CheckBox cb = new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                Foreground = TextSecondary,
                FontSize = 11,
                VerticalContentAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };

            ControlTemplate tpl = new ControlTemplate(typeof(CheckBox));
            FrameworkElementFactory sp = new FrameworkElementFactory(typeof(StackPanel));
            sp.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            sp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory box = new FrameworkElementFactory(typeof(Border));
            box.Name = "box";
            box.SetValue(WidthProperty, 13.0);
            box.SetValue(HeightProperty, 13.0);
            box.SetValue(Border.CornerRadiusProperty, new CornerRadius(3.5));
            box.SetValue(Border.BackgroundProperty, BgInput);
            box.SetValue(Border.BorderBrushProperty, BorderSubtle);
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
            box.SetValue(MarginProperty, new Thickness(0, 0, 5, 0));
            box.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);

            FrameworkElementFactory mark = new FrameworkElementFactory(typeof(System.Windows.Shapes.Path));
            mark.Name = "mark";
            mark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M 2.3,6.6 L 5.1,9.4 L 10.4,3.3"));
            mark.SetValue(Shape.StrokeProperty, Brushes.White);
            mark.SetValue(Shape.StrokeThicknessProperty, 1.7);
            mark.SetValue(Shape.StrokeStartLineCapProperty, PenLineCap.Round);
            mark.SetValue(Shape.StrokeEndLineCapProperty, PenLineCap.Round);
            mark.SetValue(Shape.StrokeLineJoinProperty, PenLineJoin.Round);
            mark.SetValue(VisibilityProperty, Visibility.Collapsed);
            box.AppendChild(mark);

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);

            sp.AppendChild(box);
            sp.AppendChild(cp);
            tpl.VisualTree = sp;

            Trigger checkedTrig = new Trigger { Property = ToggleButton.IsCheckedProperty, Value = true };
            checkedTrig.Setters.Add(new Setter(Border.BackgroundProperty, AccentBlue, "box"));
            checkedTrig.Setters.Add(new Setter(Border.BorderBrushProperty, AccentBlue, "box"));
            checkedTrig.Setters.Add(new Setter(VisibilityProperty, Visibility.Visible, "mark"));
            tpl.Triggers.Add(checkedTrig);

            Trigger hoverTrig = new Trigger { Property = IsMouseOverProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(Border.BorderBrushProperty, BorderFocus, "box"));
            tpl.Triggers.Add(hoverTrig);

            cb.Template = tpl;
            return cb;
        }

        private static Button MakeButton(string text, Brush bg, Brush fg, double width, double height)
        {
            Button btn = new Button
            {
                Content = text,
                Background = bg,
                Foreground = fg,
                Height = height,
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(0),
                FontSize = 11
            };
            if (!double.IsNaN(width)) btn.Width = width;

            ControlTemplate tpl = new ControlTemplate(typeof(Button));
            FrameworkElementFactory bd = new FrameworkElementFactory(typeof(Border));
            bd.Name = "bd";
            bd.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
            bd.SetValue(Border.CornerRadiusProperty, new CornerRadius(5.5));
            bd.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(BorderBrushProperty));
            bd.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(BorderThicknessProperty));

            FrameworkElementFactory cp = new FrameworkElementFactory(typeof(ContentPresenter));
            cp.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            cp.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            bd.AppendChild(cp);
            tpl.VisualTree = bd;

            Trigger hoverTrig = new Trigger { Property = IsMouseOverProperty, Value = true };
            hoverTrig.Setters.Add(new Setter(Border.OpacityProperty, 0.85, "bd"));
            tpl.Triggers.Add(hoverTrig);

            Trigger disTrig = new Trigger { Property = IsEnabledProperty, Value = false };
            disTrig.Setters.Add(new Setter(OpacityProperty, 0.42));
            tpl.Triggers.Add(disTrig);

            btn.Template = tpl;
            return btn;
        }

        private static Button MakeIconButton(string text, string tooltip, double width, double height, bool accent)
        {
            Button btn = MakeButton(text, Brushes.Transparent, accent ? AccentBlue : TextMuted, width, height);
            btn.ToolTip = tooltip;
            btn.FontSize = 13;
            return btn;
        }

        private static TextBlock MakeCreditLink(string label, string url)
        {
            Brush normal = Hex("#52525B");
            Brush hover = Hex("#38BDF8");
            TextBlock link = new TextBlock
            {
                Text = label,
                Foreground = normal,
                FontSize = 9.5,
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = url
            };
            link.MouseEnter += delegate { link.Foreground = hover; };
            link.MouseLeave += delegate { link.Foreground = normal; };
            link.MouseLeftButtonUp += delegate
            {
                try
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                }
                catch { }
            };
            return link;
        }

        private static Button MakeSeg(string text, double width)
        {
            Button btn = MakeButton(text, Brushes.Transparent, TextMuted, width, 20);
            btn.FontSize = 10.5;
            btn.FontWeight = FontWeights.Medium;
            return btn;
        }

        private void WireEvents()
        {
            SourceInitialized += OnSourceInitialized;
            Closing += OnWindowClosing;
            PreviewKeyDown += OnPreviewKeyDown;

            _engine.Stopped += OnPlaybackStopped;
            _engine.ProgressChanged += OnPlaybackProgress;
            _recorder.EventCountChanged += OnRecorderCountChanged;
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            IntPtr hwnd = new WindowInteropHelper(this).Handle;
            _hwndSource = HwndSource.FromHwnd(hwnd);
            if (_hwndSource != null)
            {
                _hwndSource.AddHook(WndProc);
                RegisterConfiguredHotkeys();
            }
        }

        private void UnregisterConfiguredHotkeys(IntPtr hwnd)
        {
            NativeMethods.UnregisterHotKey(hwnd, HOTKEY_PLAY_ID);
            NativeMethods.UnregisterHotKey(hwnd, HOTKEY_MACRO_ID);
            NativeMethods.UnregisterHotKey(hwnd, HOTKEY_REC_ID);
        }

        private void RegisterConfiguredHotkeys()
        {
            if (_hwndSource == null) return;
            IntPtr hwnd = _hwndSource.Handle;
            UnregisterConfiguredHotkeys(hwnd);
            bool a = NativeMethods.RegisterHotKey(hwnd, HOTKEY_PLAY_ID, NativeMethods.MOD_NOREPEAT, _autoHotkey);
            bool m = _macroHotkey == _autoHotkey || NativeMethods.RegisterHotKey(hwnd, HOTKEY_MACRO_ID, NativeMethods.MOD_NOREPEAT, _macroHotkey);
            bool r = NativeMethods.RegisterHotKey(hwnd, HOTKEY_REC_ID, NativeMethods.MOD_NOREPEAT, _recordHotkey);
            _hotkeysRegistered = a || m || r;
            if (!a || !m || !r) SetStatus("Hotkey in use — use buttons", AccentAmber);
        }

        private static string HotkeyName(uint vk)
        {
            return KeyInterop.KeyFromVirtualKey((int)vk).ToString();
        }

        private string HotkeySettingsText()
        {
            return "Auto: " + HotkeyName(_autoHotkey) + "    Macro: " + HotkeyName(_macroHotkey) + "    Record: " + HotkeyName(_recordHotkey);
        }

        private void OnShowHotkeySettings(object sender, RoutedEventArgs e)
        {
            Window dialog = new Window
            {
                Title = "Hotkey settings", Owner = this, WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Width = 300, Height = 190, ResizeMode = ResizeMode.NoResize, Background = BgWindow,
                WindowStyle = WindowStyle.ToolWindow, ShowInTaskbar = false
            };
            StackPanel content = new StackPanel { Margin = new Thickness(14) };
            _hotkeyPrompt = new TextBlock { Text = HotkeySettingsText(), Foreground = TextPrimary, Margin = new Thickness(0, 0, 0, 12), FontSize = 11 };
            content.Children.Add(_hotkeyPrompt);
            AddHotkeySetting(content, dialog, "Auto play / stop", "auto");
            AddHotkeySetting(content, dialog, "Macro play / stop", "macro");
            AddHotkeySetting(content, dialog, "Macro record / stop", "record");
            dialog.Height = 190;
            dialog.Content = content;
            dialog.PreviewKeyDown += OnPreviewKeyDown;
            dialog.ShowDialog();
            _hotkeyPrompt = null;
        }

        private void AddHotkeySetting(Panel panel, Window dialog, string label, string mode)
        {
            Button button = MakeButton("Set " + label, BgSurface, TextPrimary, double.NaN, 27);
            button.Margin = new Thickness(0, 2, 0, 2);
            button.Click += delegate
            {
                _hotkeyCapture = mode;
                _capturingKey = true;
                _hotkeyPrompt.Text = "Press a key for " + label + "...";
                dialog.Activate();
            };
            panel.Children.Add(button);
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == NativeMethods.WM_HOTKEY && !_capturingKey)
            {
                int id = wParam.ToInt32();
                if (id == HOTKEY_PLAY_ID)
                {
                    if (_macroHotkey == _autoHotkey && _activeTab == 1) OnToggleMacroPlayback(null, null);
                    else OnToggleAutoPlayback(null, null);
                    handled = true;
                }
                else if (id == HOTKEY_MACRO_ID)
                {
                    OnToggleMacroPlayback(null, null);
                    handled = true;
                }
                else if (id == HOTKEY_REC_ID)
                {
                    OnToggleRecord(null, null);
                    handled = true;
                }
            }
            return IntPtr.Zero;
        }

        private void OnWindowClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _healthTimer.Stop();
            _picker.Dispose();
            _recorder.Dispose();
            _engine.Dispose();

            if (_hotkeysRegistered && _hwndSource != null)
            {
                IntPtr hwnd = _hwndSource.Handle;
                UnregisterConfiguredHotkeys(hwnd);
            }
        }

        private void OnTogglePin(object sender, RoutedEventArgs e)
        {
            Topmost = !Topmost;
            _pinBtn.Foreground = Topmost ? AccentBlue : TextMuted;
            _pinBtn.ToolTip = Topmost ? "Always on top: On" : "Always on top: Off";
        }

        private void SwitchTab(int index)
        {
            StopKeyCapture();
            _activeTab = index;
            _autoPanel.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed;
            _macroPanel.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed;

            _tabAutoBtn.Background = index == 0 ? BgActive : Brushes.Transparent;
            _tabAutoBtn.Foreground = index == 0 ? TextPrimary : TextMuted;
            _tabMacroBtn.Background = index == 1 ? BgActive : Brushes.Transparent;
            _tabMacroBtn.Foreground = index == 1 ? TextPrimary : TextMuted;
        }

        private void RefreshTargetUi()
        {
            if (_target == null || _target.TargetHwnd == IntPtr.Zero)
            {
                _targetText.Text = "Pick a window...";
                _targetText.Foreground = TextMuted;
                _targetText.ToolTip = null;
            }
            else
            {
                string label = _target.IsChild && !string.IsNullOrWhiteSpace(_target.ClassName)
                    ? string.Format("{0}  ·  {1}", _target.ProcessName, _target.ClassName)
                    : _target.DisplayName;
                _targetText.Text = label;
                _targetText.Foreground = TextPrimary;
                _targetText.ToolTip = string.Format("{0}\n{1}", _target.RootTitle, _target.Subtitle);
            }
        }

        private void RefreshActionSelector()
        {
            bool keyMode = _clickSettings.IsKeyMode;
            bool isL = !keyMode && _clickSettings.Button == MouseButtonType.Left;
            bool isR = !keyMode && _clickSettings.Button == MouseButtonType.Right;
            bool isM = !keyMode && _clickSettings.Button == MouseButtonType.Middle;

            _btnLeft.Background = isL ? BgActive : Brushes.Transparent;
            _btnLeft.Foreground = isL ? TextPrimary : TextMuted;
            _btnRight.Background = isR ? BgActive : Brushes.Transparent;
            _btnRight.Foreground = isR ? TextPrimary : TextMuted;
            _btnMiddle.Background = isM ? BgActive : Brushes.Transparent;
            _btnMiddle.Foreground = isM ? TextPrimary : TextMuted;
            _btnKeyMode.Background = keyMode ? BgActive : Brushes.Transparent;
            _btnKeyMode.Foreground = keyMode ? TextPrimary : TextMuted;

            _pointRow.Visibility = keyMode ? Visibility.Collapsed : Visibility.Visible;
            _patternRow.Visibility = keyMode ? Visibility.Collapsed : Visibility.Visible;
            _keyRow.Visibility = keyMode ? Visibility.Visible : Visibility.Collapsed;
        }

        private void RefreshClickPatternUi()
        {
            _clickSettings.UseArea = _clickPatternMode == 2;
            _singlePatternBtn.Background = _clickPatternMode == 0 ? BgActive : Brushes.Transparent;
            _multiPatternBtn.Background = _clickPatternMode == 1 ? BgActive : Brushes.Transparent;
            _areaPatternBtn.Background = _clickPatternMode == 2 ? BgActive : Brushes.Transparent;
            _singlePatternBtn.Foreground = _clickPatternMode == 0 ? TextPrimary : TextMuted;
            _multiPatternBtn.Foreground = _clickPatternMode == 1 ? TextPrimary : TextMuted;
            _areaPatternBtn.Foreground = _clickPatternMode == 2 ? TextPrimary : TextMuted;

            if (_clickPatternMode == 0)
            {
                _pointLabel.Text = "Point";
                _setPointBtn.Content = "◎";
                _pointText.Visibility = Visibility.Visible;
                if (_clickSettings.UsePinnedPoint)
                {
                    _pointText.Text = string.Format("{0}, {1}", _clickSettings.PointX, _clickSettings.PointY);
                    _pointText.Foreground = TextPrimary;
                    _clearPointBtn.Visibility = Visibility.Visible;
                }
                else
                {
                    _pointText.Text = "Center";
                    _pointText.Foreground = TextMuted;
                    _clearPointBtn.Visibility = Visibility.Collapsed;
                }
            }
            else if (_clickPatternMode == 1)
            {
                _pointLabel.Text = "Points";
                _setPointBtn.Content = "+";
                _pointText.Visibility = Visibility.Visible;
                _pointText.Text = string.Format("{0} saved", _clickSettings.Points.Count);
                _pointText.Foreground = _clickSettings.Points.Count == 0 ? TextMuted : TextPrimary;
                _clearPointBtn.Visibility = _clickSettings.Points.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            }
            else if (_clickPatternMode == 2)
            {
                _pointLabel.Text = "Area";
                _setPointBtn.Content = "▭";
                _setPointBtn.ToolTip = "Set or resize rectangle area";
                _pointText.Visibility = Visibility.Visible;
                _pointText.Text = _clickSettings.HasArea
                    ? string.Format("{0} × {1}", Math.Abs(_clickSettings.AreaRight - _clickSettings.AreaLeft), Math.Abs(_clickSettings.AreaBottom - _clickSettings.AreaTop))
                    : "Not set";
                _pointText.Foreground = _clickSettings.HasArea ? TextPrimary : TextMuted;
                _clearPointBtn.Visibility = _clickSettings.HasArea ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private void RefreshPointUi()
        {
            RefreshClickPatternUi();
        }

        private void RefreshKeyButtonUi()
        {
            if (_capturingKey)
            {
                _keyCaptureBtn.Content = "Press key...";
                _keyCaptureBtn.Background = BgActive;
                _keyCaptureBtn.BorderBrush = BorderFocus;
                _keyCaptureBtn.BorderThickness = new Thickness(1);
                _keyCaptureBtn.Foreground = AccentBlue;
            }
            else
            {
                _keyCaptureBtn.Content = string.IsNullOrEmpty(_clickSettings.KeyLabel) ? "A" : _clickSettings.KeyLabel;
                _keyCaptureBtn.Background = BgSurface;
                _keyCaptureBtn.BorderBrush = BorderSubtle;
                _keyCaptureBtn.BorderThickness = new Thickness(1);
                _keyCaptureBtn.Foreground = TextPrimary;
            }
        }

        private void OnKeyCaptureClick(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning || _recorder.IsRecording) return;

            if (_capturingKey)
            {
                StopKeyCapture();
                SetStatus("Ready", TextMuted);
                return;
            }

            _capturingKey = true;
            RefreshKeyButtonUi();
            Focus();
            SetStatus("Press any key  ·  right-click cancels", AccentBlue);
        }

        private void StopKeyCapture()
        {
            if (!_capturingKey) return;
            _capturingKey = false;
            RefreshKeyButtonUi();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (!_capturingKey) return;

            Key key = (e.Key == Key.System) ? e.SystemKey : e.Key;
            uint vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            if (vk == 0)
            {
                e.Handled = true;
                return;
            }

            if (_hotkeyCapture != null)
            {
                _autoHotkey = _hotkeyCapture == "auto" ? vk : _autoHotkey;
                _macroHotkey = _hotkeyCapture == "macro" ? vk : _macroHotkey;
                _recordHotkey = _hotkeyCapture == "record" ? vk : _recordHotkey;
                _hotkeyCapture = null;
                _capturingKey = false;
                RegisterConfiguredHotkeys();
                if (_hotkeyPrompt != null) _hotkeyPrompt.Text = HotkeySettingsText();
                RefreshActionButtons();
                SetStatus("Hotkey saved", AccentGreen);
                e.Handled = true;
                return;
            }

            _clickSettings.VkCode = vk;
            _clickSettings.ScanCode = NativeMethods.MapVirtualKey(vk, NativeMethods.MAPVK_VK_TO_VSC);
            _clickSettings.IsExtended = NativeMethods.IsExtendedKey(vk);
            _clickSettings.KeyLabel = FormatKeyLabel(key);
            StopKeyCapture();
            SetStatus("Key set to " + _clickSettings.KeyLabel, AccentGreen);
            e.Handled = true;
        }

        private static string FormatKeyLabel(Key key)
        {
            switch (key)
            {
                case Key.D0: return "0";
                case Key.D1: return "1";
                case Key.D2: return "2";
                case Key.D3: return "3";
                case Key.D4: return "4";
                case Key.D5: return "5";
                case Key.D6: return "6";
                case Key.D7: return "7";
                case Key.D8: return "8";
                case Key.D9: return "9";
                case Key.Return: return "Enter";
                case Key.Back: return "Backspace";
                case Key.Capital: return "CapsLock";
                case Key.Escape: return "Esc";
                case Key.LeftCtrl: return "LCtrl";
                case Key.RightCtrl: return "RCtrl";
                case Key.LeftShift: return "LShift";
                case Key.RightShift: return "RShift";
                case Key.LeftAlt: return "LAlt";
                case Key.RightAlt: return "RAlt";
                case Key.OemPlus: return "+";
                case Key.OemMinus: return "-";
                case Key.OemComma: return ",";
                case Key.OemPeriod: return ".";
                case Key.OemQuestion: return "/";
                case Key.OemSemicolon: return ";";
                case Key.OemQuotes: return "'";
                case Key.OemOpenBrackets: return "[";
                case Key.OemCloseBrackets: return "]";
                case Key.OemPipe: return "\\";
                case Key.OemTilde: return "`";
                default: return key.ToString();
            }
        }

        private void RefreshMacroSummary()
        {
            if (_macroEvents == null || _macroEvents.Count == 0)
            {
                _macroSummaryText.Text = "No macro";
                _macroSummaryText.Foreground = TextMuted;
                _macroSummaryText.ToolTip = "Press Rec F7 and interact with target window";
                _clearMacroBtn.Visibility = Visibility.Collapsed;
                return;
            }

            MacroStats stats = MacroStats.Compute(_macroEvents);
            double secs = stats.DurationMs / 1000.0;
            _macroSummaryText.Text = string.Format("{0} events  ·  {1:0.0}s", stats.TotalEvents, secs);
            _macroSummaryText.Foreground = TextPrimary;
            _macroSummaryText.ToolTip = string.Format("{0} clicks · {1} drags · {2} keys", stats.Clicks, stats.Drags, stats.Keys);
            _clearMacroBtn.Visibility = Visibility.Visible;
        }

        private void RefreshActionButtons()
        {
            bool running = _engine.IsRunning;
            bool recording = _recorder.IsRecording;

            bool autoRunning = running && !_playingMacro;
            bool macroRunning = running && _playingMacro;
            _autoStartBtn.Content = autoRunning ? "Stop  " + HotkeyName(_autoHotkey) : "Start  " + HotkeyName(_autoHotkey);
            _autoStartBtn.Background = autoRunning ? AccentRed : Hex("#09090B");
            _autoStartBtn.IsEnabled = !recording;

            _macroPlayBtn.Content = macroRunning ? "Stop  " + HotkeyName(_macroHotkey) : "Play  " + HotkeyName(_macroHotkey);
            _macroPlayBtn.Background = macroRunning ? AccentRed : Hex("#09090B");
            _macroPlayBtn.IsEnabled = !recording;

            _recBtn.Content = recording ? "Stop  " + HotkeyName(_recordHotkey) : "Rec  " + HotkeyName(_recordHotkey);
            _recBtn.Background = recording ? AccentRed : BgSurface;
            _recBtn.Foreground = recording ? Brushes.White : TextPrimary;
            _recBtn.IsEnabled = !running;

            _pickBtn.IsEnabled = !running && !recording;
            _setPointBtn.IsEnabled = !running && !recording;
            _keyCaptureBtn.IsEnabled = !running && !recording;
            _clearMacroBtn.IsEnabled = !running && !recording;
            _openBtn.IsEnabled = !running && !recording;
            _saveBtn.IsEnabled = !running && !recording;
        }

        private void SetStatus(string text, Brush dotColor)
        {
            _statusText.Text = text;
            _statusDot.Fill = dotColor;
        }

        private void OnPickWindowClick(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning || _recorder.IsRecording) return;
            StopKeyCapture();

            SetStatus("Click target  ·  Esc cancels", AccentBlue);
            _picker.BeginPickWindow(delegate(PickerResult result)
            {
                if (result.Cancelled || result.Target == null)
                {
                    SetStatus("Cancelled", TextMuted);
                    return;
                }

                _target = result.Target;
                // Use the exact point the user picked as the initial Auto mouse
                // location; the center of a window is often not interactive.
                _clickSettings.UsePinnedPoint = true;
                _clickSettings.PointX = result.ClientX;
                _clickSettings.PointY = result.ClientY;
                _clickSettings.Points.Clear();
                _clickSettings.UseArea = false;
                _clickSettings.HasArea = false;
                _clickPatternMode = 0;
                RefreshClickPatternUi();
                RefreshTargetUi();
                RefreshPointUi();
                if (NativeMethods.IsIconic(_target.RootHwnd))
                {
                    SetStatus("Target is minimized", AccentAmber);
                }
                else
                {
                    SetStatus("Target locked", AccentGreen);
                }
            });
        }

        private void OnPickPointClick(object sender, RoutedEventArgs e)
        {
            if (_target == null || !NativeMethods.IsWindow(_target.TargetHwnd))
            {
                SetStatus("Pick a target first", AccentAmber);
                return;
            }
            if (NativeMethods.IsIconic(_target.RootHwnd))
            {
                SetStatus("Unminimize target first", AccentAmber);
                return;
            }

            if (_clickPatternMode == 2)
            {
                if (_clickSettings.HasArea) OpenAreaEditor();
                else
                {
                    _areaPickStep = 0;
                    PickSquareCorner();
                }
                return;
            }
            SetStatus(_clickPatternMode == 1 ? "Click point to add  ·  Esc cancels" : "Click spot  ·  Esc cancels", AccentBlue);
            _picker.BeginPickPoint(_target, delegate(PickerResult result)
            {
                if (result.Cancelled)
                {
                    SetStatus("Cancelled", TextMuted);
                    return;
                }
                if (_clickPatternMode == 1)
                {
                    _clickSettings.Points.Add(new ClickPoint(result.ClientX, result.ClientY));
                    SetStatus(string.Format("Added point {0}", _clickSettings.Points.Count), AccentGreen);
                }
                else
                {
                    _clickSettings.UsePinnedPoint = true;
                    _clickSettings.PointX = result.ClientX;
                    _clickSettings.PointY = result.ClientY;
                    SetStatus(string.Format("Point: {0}, {1}", result.ClientX, result.ClientY), AccentGreen);
                }
                RefreshClickPatternUi();
            });
        }

        private void PickSquareCorner()
        {
            string prompt = _areaPickStep == 0 ? "Pick first rectangle corner  ·  Esc cancels" : "Pick opposite rectangle corner  ·  Esc cancels";
            SetStatus(prompt, AccentBlue);
            _picker.BeginPickPoint(_target, delegate(PickerResult result)
            {
                if (result.Cancelled)
                {
                    _areaPickStep = 0;
                    SetStatus("Cancelled", TextMuted);
                    return;
                }
                if (_areaPickStep == 0)
                {
                    _areaFirstX = result.ClientX;
                    _areaFirstY = result.ClientY;
                    _areaPickStep = 1;
                    PickSquareCorner();
                    return;
                }
                _clickSettings.AreaLeft = Math.Min(_areaFirstX, result.ClientX);
                _clickSettings.AreaTop = Math.Min(_areaFirstY, result.ClientY);
                _clickSettings.AreaRight = Math.Max(_areaFirstX, result.ClientX);
                _clickSettings.AreaBottom = Math.Max(_areaFirstY, result.ClientY);
                _clickSettings.AreaRight = Math.Max(_clickSettings.AreaRight, _clickSettings.AreaLeft + 20);
                _clickSettings.AreaBottom = Math.Max(_clickSettings.AreaBottom, _clickSettings.AreaTop + 20);
                _clickSettings.HasArea = true;
                _areaPickStep = 0;
                RefreshClickPatternUi();
                SetStatus("Rectangle area set", AccentGreen);
                OpenAreaEditor();
            });
        }

        private void OpenAreaEditor()
        {
            if (_target == null || !_clickSettings.HasArea) return;
            int width = Math.Max(20, _clickSettings.AreaRight - _clickSettings.AreaLeft);
            int height = Math.Max(20, _clickSettings.AreaBottom - _clickSettings.AreaTop);
            int centerX = _clickSettings.AreaLeft + width / 2;
            int centerY = _clickSettings.AreaTop + height / 2;
            AreaEditor editor = new AreaEditor(_target, centerX, centerY, width, height, delegate(int x, int y, int w, int h)
            {
                _clickSettings.AreaLeft = x - w / 2;
                _clickSettings.AreaTop = y - h / 2;
                _clickSettings.AreaRight = _clickSettings.AreaLeft + w;
                _clickSettings.AreaBottom = _clickSettings.AreaTop + h;
                _clickSettings.HasArea = true;
                RefreshClickPatternUi();
                SetStatus("Rectangle area updated", AccentGreen);
            });
            editor.ShowDialog();
        }

        private void ClearClickPoints()
        {
            if (_clickPatternMode == 0)
            {
                _clickSettings.UsePinnedPoint = false;
            }
            else if (_clickPatternMode == 1)
            {
                _clickSettings.Points.Clear();
            }
            else
            {
                _clickSettings.HasArea = false;
            }
            RefreshClickPatternUi();
        }

        private void OnToggleRecord(object sender, RoutedEventArgs e)
        {
            if (_engine.IsRunning) return;
            StopKeyCapture();

            if (_recorder.IsRecording)
            {
                _macroEvents = _recorder.Stop();
                SwitchTab(1);
                RefreshMacroSummary();
                RefreshActionButtons();
                SetStatus(string.Format("Saved {0} events", _macroEvents.Count), AccentGreen);
                return;
            }

            if (_target == null || !NativeMethods.IsWindow(_target.TargetHwnd))
            {
                SetStatus("Pick a target first", AccentAmber);
                return;
            }

            SwitchTab(1);
            if (_recorder.Start(_target))
            {
                RefreshActionButtons();
                SetStatus("Recording...  F7 to stop", AccentRed);
            }
            else
            {
                SetStatus("Hook failed", AccentRed);
            }
        }

        private void OnRecorderCountChanged(int count)
        {
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                if (_recorder.IsRecording)
                {
                    SetStatus(string.Format("Recording  ·  {0}  (F7 stop)", count), AccentRed);
                }
            }));
        }

        private void OnTogglePlayback(object sender, RoutedEventArgs e)
        {
            if (_activeTab == 0) OnToggleAutoPlayback(sender, e);
            else OnToggleMacroPlayback(sender, e);
        }

        private void OnToggleAutoPlayback(object sender, RoutedEventArgs e)
        {
            TogglePlayback(false);
        }

        private void OnToggleMacroPlayback(object sender, RoutedEventArgs e)
        {
            TogglePlayback(true);
        }

        private void TogglePlayback(bool macroMode)
        {
            if (_recorder.IsRecording) return;
            StopKeyCapture();

            if (_engine.IsRunning)
            {
                _engine.Stop();
                SetStatus("Stopping...", TextMuted);
                return;
            }

            if (_target == null || !NativeMethods.IsWindow(_target.TargetHwnd))
            {
                SetStatus("Pick a target first", AccentAmber);
                return;
            }

            bool started;
            if (!macroMode)
            {
                if (!_clickSettings.IsKeyMode && _clickPatternMode == 1 && _clickSettings.Points.Count == 0)
                {
                    SetStatus("Add at least one point", AccentAmber);
                    return;
                }
                if (!_clickSettings.IsKeyMode && _clickPatternMode == 2 && !_clickSettings.HasArea)
                {
                    SetStatus("Set the rectangle area first", AccentAmber);
                    return;
                }
                int interval;
                if (!int.TryParse(_intervalBox.Text.Trim(), out interval) || interval < 5)
                {
                    interval = 50;
                    _intervalBox.Text = "50";
                }
                int repeat;
                if (!int.TryParse(_autoRepeatBox.Text.Trim(), out repeat) || repeat < 1)
                {
                    repeat = 1;
                    _autoRepeatBox.Text = "1";
                }

                _clickSettings.IntervalMs = interval;
                _clickSettings.InfiniteLoop = (_autoLoopCheck.IsChecked == true);
                _clickSettings.RepeatCount = repeat;

                started = _engine.StartAutoClick(_target, _clickSettings);
                _playingMacro = false;
            }
            else
            {
                if (_macroEvents == null || _macroEvents.Count == 0)
                {
                    SetStatus("Record or load a macro", AccentAmber);
                    return;
                }

                double speed;
                if (!double.TryParse(_speedBox.Text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out speed) || speed < 0.1)
                {
                    speed = 1.0;
                    _speedBox.Text = "1.0";
                }
                int loops;
                if (!int.TryParse(_macroRepeatBox.Text.Trim(), out loops) || loops < 1)
                {
                    loops = 1;
                    _macroRepeatBox.Text = "1";
                }

                bool useForegroundKeyboard = HasModifierChord(_macroEvents);
                if (useForegroundKeyboard)
                    NativeMethods.SetForegroundWindow(_target.RootHwnd);
                started = _engine.StartMacro(
                    _target,
                    _macroEvents,
                    speed,
                    _macroLoopCheck.IsChecked == true,
                    loops,
                    useForegroundKeyboard);
                _playingMacro = true;
            }

            if (started)
            {
                RefreshActionButtons();
                bool minimized = NativeMethods.IsIconic(_target.RootHwnd);
                SetStatus(minimized ? "Running (target minimized)" : "Running  ·  " + HotkeyName(macroMode ? _macroHotkey : _autoHotkey) + " stop", minimized ? AccentAmber : AccentGreen);
            }
            else
            {
                SetStatus("Could not start", AccentRed);
            }
        }

        private static bool HasModifierChord(IList<MacroEvent> events)
        {
            bool hasModifier = false;
            bool hasOtherKey = false;
            for (int i = 0; i < events.Count; i++)
            {
                MacroEvent ev = events[i];
                if (ev.Type != MacroEventType.KeyDown) continue;
                if (ev.VkCode == NativeMethods.VK_SHIFT || ev.VkCode == NativeMethods.VK_CONTROL || ev.VkCode == NativeMethods.VK_MENU ||
                    ev.VkCode == 0xA0 || ev.VkCode == 0xA1 || // Left / right Shift
                    ev.VkCode == 0xA2 || ev.VkCode == 0xA3 || // Left / right Ctrl
                    ev.VkCode == 0xA4 || ev.VkCode == 0xA5)   // Left / right Alt
                    hasModifier = true;
                else
                    hasOtherKey = true;
            }
            return hasModifier && hasOtherKey;
        }

        private void OnPlaybackProgress(long count)
        {
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                if (_engine.IsRunning)
                {
                    string unit = _playingMacro
                        ? "loops"
                        : (_clickSettings.IsKeyMode ? "presses" : "clicks");
                    SetStatus(string.Format("Running  ·  {0} {1}", count, unit), AccentGreen);
                }
            }));
        }

        private void OnPlaybackStopped(object sender, PlaybackStoppedEventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate()
            {
                RefreshActionButtons();
                SetStatus(e.Reason, e.IsError ? AccentAmber : TextMuted);
            }));
        }

        private void OnClearMacro(object sender, RoutedEventArgs e)
        {
            _macroEvents = new List<MacroEvent>();
            RefreshMacroSummary();
            SetStatus("Cleared", TextMuted);
        }

        private void OnSaveMacro(object sender, RoutedEventArgs e)
        {
            if (_macroEvents == null || _macroEvents.Count == 0)
            {
                SetStatus("Nothing to save", AccentAmber);
                return;
            }

            SaveFileDialog dlg = new SaveFileDialog();
            dlg.Filter = "G+ Ghost Clicker Macro (*.json)|*.json";
            dlg.DefaultExt = "json";
            dlg.FileName = "macro.json";
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                MacroData data = new MacroData();
                data.TargetProcess = _target != null ? _target.ProcessName : "";
                data.TargetTitle = _target != null ? _target.RootTitle : "";
                data.Events = _macroEvents;

                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                File.WriteAllText(dlg.FileName, js.Serialize(data));
                SetStatus("Saved " + System.IO.Path.GetFileName(dlg.FileName), AccentGreen);
            }
            catch (Exception ex)
            {
                SetStatus("Save failed: " + ex.Message, AccentRed);
            }
        }

        private void OnLoadMacro(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dlg = new OpenFileDialog();
            dlg.Filter = "G+ Ghost Clicker Macro (*.json)|*.json";
            if (dlg.ShowDialog(this) != true) return;

            try
            {
                string json = File.ReadAllText(dlg.FileName);
                JavaScriptSerializer js = new JavaScriptSerializer();
                js.MaxJsonLength = int.MaxValue;
                MacroData data = js.Deserialize<MacroData>(json);
                if (data == null || data.Events == null)
                {
                    SetStatus("Invalid macro file", AccentRed);
                    return;
                }
                _macroEvents = data.Events;
                RefreshMacroSummary();
                SetStatus("Loaded " + System.IO.Path.GetFileName(dlg.FileName), AccentGreen);
            }
            catch (Exception ex)
            {
                SetStatus("Load failed: " + ex.Message, AccentRed);
            }
        }

        private void OnHealthTick(object sender, EventArgs e)
        {
            if (_engine.IsRunning || _recorder.IsRecording || _picker.IsActive) return;
            if (_target != null && _target.TargetHwnd != IntPtr.Zero && !NativeMethods.IsWindow(_target.TargetHwnd))
            {
                _target = null;
                RefreshTargetUi();
                SetStatus("Target closed", AccentAmber);
            }
        }
    }
}
