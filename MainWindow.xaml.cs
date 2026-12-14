using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace ToshiaScroll
{
    /// <summary>
    /// Transparent strip desktop mascot window scrolling a sprite across the top of the taskbar.
    /// </summary>
    public partial class MainWindow : Window
    {
        private enum MascotState
        {
            Normal,
            Startled,
            Fleeing,
        }

        private const string CharacterResourceUri = "pack://application:,,,/Assets/character.png";
        private const double MaxFrameDeltaSeconds = 0.1;
        private const double StartledDurationSeconds = 0.28;
        private const double FleeBadgeDurationSeconds = 0.60;
        private const int DragThresholdPx = 6;

        private readonly Stopwatch _frameTimer = new Stopwatch();
        private readonly Random _random = new Random();
        private readonly AppSettings _settings;

        private double _spriteSize;
        private double _speedPxPerSec;
        private double _stripWidth;
        private double _currentX;
        private double _currentDpiScale = 1.0;

        private bool _isPaused;
        private bool _isTopmost;
        private bool _isClickThrough;
        private bool _isClosing;
        private bool _isUpdatingLayout;

        private MascotState _state = MascotState.Normal;
        private double _stateElapsed;

        private bool _isLeftMouseDown;
        private bool _isDraggingResize;
        private Drawing.Point _dragStartScreenPoint;
        private double _dragStartSize;

        private Forms.Screen? _currentScreen;
        private IntPtr _hwnd;

        private Drawing.Icon? _trayIcon;
        private Forms.NotifyIcon? _notifyIcon;
        private Forms.ContextMenuStrip? _trayMenu;
        private Forms.ToolStripMenuItem? _trayPauseItem;
        private Forms.ToolStripMenuItem? _trayTopmostItem;
        private Forms.ToolStripMenuItem? _trayClickThroughItem;

        private SettingsWindow? _settingsWindow;

        public MainWindow()
        {
            InitializeComponent();

            _settings = AppSettings.Load();
            _spriteSize = _settings.SpriteSize;
            _speedPxPerSec = _settings.SpeedPxPerSec;
            _isTopmost = _settings.IsTopmost;
            _isClickThrough = _settings.IsClickThrough;
            Topmost = _isTopmost;

            LoadSpriteImage();
            InitializeTrayIcon();
            SyncTrayMenuStates();

            _currentScreen = ResolveInitialScreen();
            ApplyMonitorLayout(resetPosition: true);

            Loaded += OnLoaded;
            SystemParameters.StaticPropertyChanged += OnSystemParametersPropertyChanged;
            SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            _hwnd = new WindowInteropHelper(this).Handle;
            ApplyWindowStyles();
            ApplyMonitorLayout(resetPosition: true);
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            if (!_isUpdatingLayout && !_isClosing)
            {
                ApplyMonitorLayout(resetPosition: false);
            }
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            _frameTimer.Restart();
            CompositionTarget.Rendering += OnRendering;
        }

        private void LoadSpriteImage()
        {
            BitmapImage bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(CharacterResourceUri, UriKind.Absolute);
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();

            SpriteImage.Source = bitmap;
        }

        private Drawing.Icon? CreateTrayIconFromResource()
        {
            var resourceInfo = Application.GetResourceStream(new Uri(CharacterResourceUri, UriKind.Absolute));
            if (resourceInfo == null)
            {
                return null;
            }

            using var stream = resourceInfo.Stream;
            using var sourceBitmap = new Drawing.Bitmap(stream);
            using var iconBitmap = new Drawing.Bitmap(32, 32, Drawing.Imaging.PixelFormat.Format32bppArgb);
            using (var graphics = Drawing.Graphics.FromImage(iconBitmap))
            {
                graphics.InterpolationMode = Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                graphics.SmoothingMode = Drawing.Drawing2D.SmoothingMode.HighQuality;
                graphics.PixelOffsetMode = Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                graphics.Clear(Drawing.Color.Transparent);
                graphics.DrawImage(sourceBitmap, 0, 0, 32, 32);
            }

            IntPtr hIcon = iconBitmap.GetHicon();
            try
            {
                using Drawing.Icon tempIcon = Drawing.Icon.FromHandle(hIcon);
                return (Drawing.Icon)tempIcon.Clone();
            }
            finally
            {
                NativeMethods.DestroyIcon(hIcon);
            }
        }

        private void InitializeTrayIcon()
        {
            _trayIcon = CreateTrayIconFromResource();
            _trayMenu = new Forms.ContextMenuStrip();

            var settingsItem = new Forms.ToolStripMenuItem("設定...");
            settingsItem.Font = new Drawing.Font(settingsItem.Font, Drawing.FontStyle.Bold);
            settingsItem.Click += (_, _) => OpenSettingsWindow();
            _trayMenu.Items.Add(settingsItem);

            _trayPauseItem = new Forms.ToolStripMenuItem();
            _trayPauseItem.Click += (_, _) => SetPaused(!_isPaused);
            _trayMenu.Items.Add(_trayPauseItem);

            _trayTopmostItem = new Forms.ToolStripMenuItem("常に最前面") { CheckOnClick = false };
            _trayTopmostItem.Click += (_, _) => SetTopmost(!_isTopmost);
            _trayMenu.Items.Add(_trayTopmostItem);

            _trayClickThroughItem = new Forms.ToolStripMenuItem("クリックスルー") { CheckOnClick = false };
            _trayClickThroughItem.Click += (_, _) => SetClickThrough(!_isClickThrough);
            _trayMenu.Items.Add(_trayClickThroughItem);

            _trayMenu.Items.Add(new Forms.ToolStripSeparator());

            var exitItem = new Forms.ToolStripMenuItem("終了");
            exitItem.Click += (_, _) => ExitApp();
            _trayMenu.Items.Add(exitItem);

            _notifyIcon = new Forms.NotifyIcon
            {
                Icon = _trayIcon ?? Drawing.SystemIcons.Application,
                Text = "ToshiaScroll (デスクトップマスコット)",
                ContextMenuStrip = _trayMenu,
                Visible = true,
            };
            _notifyIcon.DoubleClick += (_, _) => OpenSettingsWindow();
        }

        private void SyncTrayMenuStates()
        {
            if (_trayPauseItem != null)
            {
                _trayPauseItem.Text = _isPaused ? "再開" : "一時停止";
            }
            if (_trayTopmostItem != null)
            {
                _trayTopmostItem.Checked = _isTopmost;
            }
            if (_trayClickThroughItem != null)
            {
                _trayClickThroughItem.Checked = _isClickThrough;
            }
        }

        private void SyncSettingsWindow()
        {
            _settingsWindow?.SyncFromMainWindow(
                _settings.RandomMonitor,
                GetEffectiveDeviceName(),
                _spriteSize,
                _speedPxPerSec,
                _isPaused,
                _isTopmost,
                _isClickThrough);
        }

        private string GetEffectiveDeviceName()
        {
            if (!string.IsNullOrEmpty(_settings.MonitorDeviceName))
            {
                return _settings.MonitorDeviceName;
            }
            return _currentScreen?.DeviceName ?? Forms.Screen.PrimaryScreen?.DeviceName ?? string.Empty;
        }

        private void OpenSettingsWindow()
        {
            if (_settingsWindow == null)
            {
                _settingsWindow = new SettingsWindow(
                    OnSettingsMonitorModeChanged,
                    OnSettingsSizeChanged,
                    OnSettingsSpeedChanged,
                    SetPaused,
                    SetTopmost,
                    SetClickThrough,
                    ExitApp);

                _settingsWindow.Closed += (_, _) => _settingsWindow = null;
                SyncSettingsWindow();
                _settingsWindow.Show();
                _settingsWindow.Activate();
            }
            else
            {
                SyncSettingsWindow();
                if (_settingsWindow.WindowState == WindowState.Minimized)
                {
                    _settingsWindow.WindowState = WindowState.Normal;
                }
                _settingsWindow.Activate();
            }
        }

        private void OnSettingsMonitorModeChanged(bool randomMonitor, string deviceName)
        {
            _settings.RandomMonitor = randomMonitor;
            if (!string.IsNullOrEmpty(deviceName))
            {
                _settings.MonitorDeviceName = deviceName;
            }
            _settings.Save();

            if (!randomMonitor)
            {
                _currentScreen = ResolveScreenByDeviceName(_settings.MonitorDeviceName);
                ApplyMonitorLayout(resetPosition: true);
            }
        }

        private void OnSettingsSizeChanged(double size)
        {
            double clamped = Math.Clamp(size, AppSettings.MinSpriteSize, AppSettings.MaxSpriteSize);
            double oldSize = _spriteSize;
            double centerX = _currentX + oldSize * 0.5;

            _spriteSize = clamped;
            _settings.SpriteSize = clamped;
            _currentX = centerX - clamped * 0.5;
            _settings.Save();

            ApplyMonitorLayout(resetPosition: false);
        }

        private void OnSettingsSpeedChanged(double speed)
        {
            _speedPxPerSec = Math.Clamp(speed, AppSettings.MinSpeed, AppSettings.MaxSpeed);
            _settings.SpeedPxPerSec = _speedPxPerSec;
            _settings.Save();
        }

        private void SetPaused(bool paused)
        {
            _isPaused = paused;
            if (!_isPaused)
            {
                _frameTimer.Restart();
            }
            SyncTrayMenuStates();
            SyncSettingsWindow();
        }

        private void SetTopmost(bool topmost)
        {
            _isTopmost = topmost;
            _settings.IsTopmost = topmost;
            _settings.Save();
            Topmost = topmost;
            SyncTrayMenuStates();
            SyncSettingsWindow();
        }

        private void SetClickThrough(bool clickThrough)
        {
            _isClickThrough = clickThrough;
            _settings.IsClickThrough = clickThrough;
            _settings.Save();
            ApplyWindowStyles();
            SyncTrayMenuStates();
            SyncSettingsWindow();
        }

        private void ApplyWindowStyles()
        {
            NativeMethods.ApplyOverlayStyles(_hwnd, _isClickThrough);
        }

        private Forms.Screen? ResolveInitialScreen()
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens;
            if (screens.Length == 0)
            {
                return null;
            }

            if (_settings.RandomMonitor)
            {
                return screens[_random.Next(screens.Length)];
            }

            return ResolveScreenByDeviceName(_settings.MonitorDeviceName);
        }

        private static Forms.Screen? ResolveScreenByDeviceName(string deviceName)
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens;
            if (screens.Length == 0)
            {
                return null;
            }

            if (!string.IsNullOrEmpty(deviceName))
            {
                Forms.Screen? match = Array.Find(
                    screens,
                    s => string.Equals(s.DeviceName, deviceName, StringComparison.OrdinalIgnoreCase));
                if (match != null)
                {
                    return match;
                }
            }

            return Forms.Screen.PrimaryScreen ?? screens[0];
        }

        private Forms.Screen? EnsureCurrentScreenValid()
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens;
            if (screens.Length == 0)
            {
                return null;
            }

            if (_currentScreen != null)
            {
                Forms.Screen? refreshed = Array.Find(
                    screens,
                    s => string.Equals(s.DeviceName, _currentScreen.DeviceName, StringComparison.OrdinalIgnoreCase));
                if (refreshed != null)
                {
                    return refreshed;
                }
            }

            return _settings.RandomMonitor
                ? screens[_random.Next(screens.Length)]
                : ResolveScreenByDeviceName(_settings.MonitorDeviceName);
        }

        private Forms.Screen? PickNextRandomScreen()
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens;
            if (screens.Length <= 1)
            {
                return screens.FirstOrDefault();
            }

            string? currentDevice = _currentScreen?.DeviceName;
            List<Forms.Screen> candidates = screens
                .Where(s => !string.Equals(s.DeviceName, currentDevice, StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (candidates.Count == 0)
            {
                return screens[_random.Next(screens.Length)];
            }

            return candidates[_random.Next(candidates.Count)];
        }

        private void ApplyMonitorLayout(bool resetPosition)
        {
            if (_isUpdatingLayout)
            {
                return;
            }

            _isUpdatingLayout = true;
            try
            {
                _currentScreen = EnsureCurrentScreenValid();
                Drawing.Rectangle workArea = _currentScreen?.WorkingArea
                    ?? new Drawing.Rectangle(0, 0, (int)SystemParameters.PrimaryScreenWidth, (int)SystemParameters.PrimaryScreenHeight);

                double dpiScale = NativeMethods.GetMonitorDpiScale(workArea);
                _currentDpiScale = dpiScale;

                double workWidthDip = workArea.Width / dpiScale;
                double workHeightDip = workArea.Height / dpiScale;
                double headroomDip = Math.Max(56.0, Math.Round(_spriteSize * 0.50));
                double totalHeightDip = Math.Min(workHeightDip * 0.95, _spriteSize + headroomDip);

                int physHeight = Math.Max(1, (int)Math.Round(totalHeightDip * dpiScale));
                int physTop = workArea.Bottom - physHeight;

                if (_hwnd != IntPtr.Zero)
                {
                    NativeMethods.SetWindowBoundsPhysical(_hwnd, workArea.Left, physTop, workArea.Width, physHeight);
                }
                else
                {
                    Left = workArea.Left / dpiScale;
                    Top = physTop / dpiScale;
                    Width = workWidthDip;
                    Height = totalHeightDip;
                }

                _stripWidth = workWidthDip;
                ScrollCanvas.Width = _stripWidth;
                ScrollCanvas.Height = totalHeightDip;

                SpriteHost.Width = _spriteSize;
                SpriteHost.Height = _spriteSize;
                SpriteImage.Width = _spriteSize;
                SpriteImage.Height = _spriteSize;
                Canvas.SetTop(SpriteHost, totalHeightDip - _spriteSize);

                if (resetPosition || _currentX > _stripWidth || _currentX < -_spriteSize)
                {
                    _currentX = _stripWidth;
                }

                SpriteTransform.X = _currentX;
            }
            finally
            {
                _isUpdatingLayout = false;
            }
        }

        private void OnSpriteMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_isClickThrough)
            {
                return;
            }

            _isLeftMouseDown = true;
            _isDraggingResize = false;
            _dragStartScreenPoint = Forms.Control.MousePosition;
            _dragStartSize = _spriteSize;
            SpriteImage.CaptureMouse();
            e.Handled = true;
        }

        private void OnSpriteMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isLeftMouseDown)
            {
                return;
            }

            Drawing.Point currentPt = Forms.Control.MousePosition;
            int dx = currentPt.X - _dragStartScreenPoint.X;
            int dy = currentPt.Y - _dragStartScreenPoint.Y;

            if (!_isDraggingResize)
            {
                if ((dx * dx + dy * dy) < DragThresholdPx * DragThresholdPx)
                {
                    return;
                }

                _isDraggingResize = true;
                SpriteImage.Cursor = Cursors.SizeNS;
                ResizeBadgeText.Text = $"{_spriteSize:0} px";
                ResizeBadge.Visibility = Visibility.Visible;
            }

            double deltaPx = -dy + dx * 0.5;
            double newSize = Math.Clamp(
                Math.Round(_dragStartSize + (deltaPx / _currentDpiScale)),
                AppSettings.MinSpriteSize,
                AppSettings.MaxSpriteSize);

            ApplyLiveResize(newSize);
        }

        private void ApplyLiveResize(double newSize)
        {
            if (Math.Abs(newSize - _spriteSize) < 0.5)
            {
                ResizeBadgeText.Text = $"{_spriteSize:0} px";
                return;
            }

            double oldSize = _spriteSize;
            double centerX = _currentX + oldSize * 0.5;

            _spriteSize = newSize;
            _settings.SpriteSize = newSize;
            _currentX = centerX - newSize * 0.5;

            ApplyMonitorLayout(resetPosition: false);
            ResizeBadgeText.Text = $"{_spriteSize:0} px";
            SyncSettingsWindow();
        }

        private void OnSpriteMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (!_isLeftMouseDown)
            {
                return;
            }

            bool wasDragging = _isDraggingResize;
            ResetDragState();
            if (SpriteImage.IsMouseCaptured)
            {
                SpriteImage.ReleaseMouseCapture();
            }

            if (wasDragging)
            {
                _settings.Save();
                SyncSettingsWindow();
            }
            else
            {
                TriggerStartledFlee();
            }

            e.Handled = true;
        }

        private void OnSpriteLostMouseCapture(object sender, MouseEventArgs e)
        {
            if (!_isLeftMouseDown && !_isDraggingResize)
            {
                return;
            }

            bool wasDragging = _isDraggingResize;
            ResetDragState();

            if (wasDragging)
            {
                _settings.Save();
                SyncSettingsWindow();
            }
        }

        private void ResetDragState()
        {
            _isLeftMouseDown = false;
            _isDraggingResize = false;
            SpriteImage.Cursor = Cursors.Hand;
            ResizeBadge.Visibility = Visibility.Collapsed;
        }

        private void OnSpriteMouseRightButtonUp(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            OpenSettingsWindow();
        }

        private void TriggerStartledFlee()
        {
            if (_isPaused)
            {
                _isPaused = false;
                SyncTrayMenuStates();
                SyncSettingsWindow();
            }

            _state = MascotState.Startled;
            _stateElapsed = 0.0;
            StartledBadge.Visibility = Visibility.Visible;
            _frameTimer.Restart();
        }

        private void ResetMascotAnimationState()
        {
            _state = MascotState.Normal;
            _stateElapsed = 0.0;
            SpriteScale.ScaleX = 1.0;
            SpriteScale.ScaleY = 1.0;
            SpriteRotate.Angle = 0.0;
            SpriteTransform.Y = 0.0;
            StartledBadge.Visibility = Visibility.Collapsed;
        }

        private void HandleLoopWrap()
        {
            ResetMascotAnimationState();

            if (_settings.RandomMonitor && Forms.Screen.AllScreens.Length > 1)
            {
                _currentScreen = PickNextRandomScreen();
                ApplyMonitorLayout(resetPosition: true);
                return;
            }

            _currentX += _stripWidth + _spriteSize;
            if (_currentX > _stripWidth || _currentX < -_spriteSize)
            {
                _currentX = _stripWidth;
            }

            SpriteTransform.X = _currentX;
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            double dt = _frameTimer.Elapsed.TotalSeconds;
            _frameTimer.Restart();

            if (_isPaused || _isLeftMouseDown || _stripWidth <= 0)
            {
                return;
            }

            if (dt > MaxFrameDeltaSeconds)
            {
                dt = MaxFrameDeltaSeconds;
            }

            switch (_state)
            {
                case MascotState.Startled:
                {
                    _stateElapsed += dt;
                    double t = Math.Min(1.0, _stateElapsed / StartledDurationSeconds);
                    double wave = Math.Sin(t * Math.PI);

                    SpriteTransform.X = _currentX + Math.Sin(t * Math.PI * 6.0) * 4.0;
                    SpriteTransform.Y = -wave * (_spriteSize * 0.22);
                    SpriteScale.ScaleX = 1.0 + 0.08 * wave;
                    SpriteScale.ScaleY = 1.0 - 0.06 * wave;

                    if (_stateElapsed >= StartledDurationSeconds)
                    {
                        _state = MascotState.Fleeing;
                        _stateElapsed = 0.0;
                        SpriteScale.ScaleX = 1.0;
                        SpriteScale.ScaleY = 1.0;
                    }
                    break;
                }

                case MascotState.Fleeing:
                {
                    _stateElapsed += dt;
                    double fleeSpeed = Math.Max(_speedPxPerSec * 4.5, 650.0) * (1.0 + Math.Min(_stateElapsed * 0.5, 0.8));
                    _currentX -= fleeSpeed * dt;

                    SpriteRotate.Angle = -8.0;
                    SpriteTransform.X = _currentX;
                    SpriteTransform.Y = -Math.Abs(Math.Sin(_stateElapsed * 26.0)) * (_spriteSize * 0.08);
                    if (_stateElapsed >= FleeBadgeDurationSeconds)
                    {
                        StartledBadge.Visibility = Visibility.Collapsed;
                    }

                    if (_currentX <= -_spriteSize)
                    {
                        HandleLoopWrap();
                    }
                    break;
                }

                default:
                {
                    _currentX -= _speedPxPerSec * dt;
                    if (_currentX <= -_spriteSize)
                    {
                        HandleLoopWrap();
                    }
                    else
                    {
                        SpriteTransform.X = _currentX;
                    }
                    break;
                }
            }
        }

        private void OnSystemParametersPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (_isClosing)
            {
                return;
            }

            if (e.PropertyName == nameof(SystemParameters.WorkArea))
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (!_isClosing)
                    {
                        ApplyMonitorLayout(resetPosition: false);
                    }
                }));
            }
        }

        private void OnDisplaySettingsChanged(object? sender, EventArgs e)
        {
            if (_isClosing)
            {
                return;
            }

            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (!_isClosing)
                {
                    ApplyMonitorLayout(resetPosition: false);
                    SyncSettingsWindow();
                }
            }));
        }

        private void ExitApp()
        {
            Close();
        }

        protected override void OnClosed(EventArgs e)
        {
            _isClosing = true;

            CompositionTarget.Rendering -= OnRendering;
            Loaded -= OnLoaded;
            SystemParameters.StaticPropertyChanged -= OnSystemParametersPropertyChanged;
            SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;

            if (_settingsWindow != null)
            {
                _settingsWindow.Close();
                _settingsWindow = null;
            }

            if (_notifyIcon != null)
            {
                _notifyIcon.Visible = false;
                _notifyIcon.Dispose();
                _notifyIcon = null;
            }

            _trayMenu?.Dispose();
            _trayMenu = null;

            _trayIcon?.Dispose();
            _trayIcon = null;

            base.OnClosed(e);
        }
    }
}
