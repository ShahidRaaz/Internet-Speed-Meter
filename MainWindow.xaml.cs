using System;
using System.Linq;
using System.Net.NetworkInformation;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;

namespace InternetSpeedMeter
{
    public partial class MainWindow : Window
    {
        private DispatcherTimer? _speedTimer;
        private DispatcherTimer? _taskbarTrackTimer;
        private long _lastBytesReceived;
        private long _lastBytesSent;
        private DateTime _lastCheckTime;
        private bool _lastDownActive = false;
        private bool _lastUpActive = false;
        private bool _isLightTheme = false;

        // Drag state
        private Point _dragStartPoint;
        private bool _isDragging = false;
        private bool _hasDragged = false;

        // Session cumulative & persistent daily/monthly usage tracker
        private long _totalDownBytes = 0;
        private long _totalUpBytes = 0;
        private readonly UsageTracker _usageTracker = new();

        private SettingsWindow? _settingsWindow;

        // Connection type tracking
        private enum ConnectionType { None, Wifi, Ethernet, Usb, Bluetooth }
        private ConnectionType _lastConnectionType = ConnectionType.Wifi;

        // Theme colors
        private Color _downColor;
        private Color _upColor;
        private Brush _downTextBrush = Brushes.White;
        private Brush _upTextBrush = Brushes.LightGray;

        // Activity threshold: 1 KB/s
        private const double ACTIVE_THRESHOLD_BYTES = 1024.0;

        public MainWindow()
        {
            InitializeComponent();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;

            ApplyToolWindowStyle();
            AttachToTaskbar();
            ApplyThemeColors();
            UpdateTaskbarPositionAndVisibility();

            // Start 16ms (60 FPS) taskbar tracking timer for instant Auto-Hide & Alignment updates
            _taskbarTrackTimer = new DispatcherTimer(DispatcherPriority.Render)
            {
                Interval = TimeSpan.FromMilliseconds(16)
            };
            _taskbarTrackTimer.Tick += (s, args) => UpdateTaskbarPositionAndVisibility();
            _taskbarTrackTimer.Start();

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;

            InitNetworkCounters();

            _speedTimer = new DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(1)
            };
            _speedTimer.Tick += SpeedTimer_Tick;
            _speedTimer.Start();
        }

        private void Window_Closed(object? sender, EventArgs e)
        {
            _usageTracker.Save();
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;

            _taskbarTrackTimer?.Stop();
            _speedTimer?.Stop();
            DetachTaskbarHooks();

            Environment.Exit(0);
        }

        private void BadgeToolTip_Opened(object sender, RoutedEventArgs e)
        {
            if (sender is ToolTip tt && PresentationSource.FromVisual(tt) is HwndSource hwndSource && hwndSource.Handle != IntPtr.Zero)
            {
                _tooltipHwnd = hwndSource.Handle;
                SetWindowPos(_tooltipHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }

        private void BadgeToolTip_Closed(object sender, RoutedEventArgs e)
        {
            _tooltipHwnd = IntPtr.Zero;
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            Dispatcher.Invoke(() =>
            {
                ApplyThemeColors();
                UpdateTaskbarPositionAndVisibility();
            });
        }

        private static bool CheckSystemUsesLightTheme()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                if (key?.GetValue("SystemUsesLightTheme") is int val)
                {
                    return val == 1;
                }
            }
            catch { }
            return false;
        }

        private void ApplyThemeColors()
        {
            _isLightTheme = CheckSystemUsesLightTheme();
            TaskbarContextMenu?.ApplyTheme(_isLightTheme);

            if (_isLightTheme)
            {
                // ==================== WINDOWS 11 OFFICIAL LIGHT THEME ====================
                _downColor = Color.FromRgb(0x00, 0x67, 0xC0);
                _upColor = Color.FromRgb(0x10, 0x7C, 0x10);
                _downTextBrush = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
                _upTextBrush = new SolidColorBrush(Color.FromRgb(0x5C, 0x5C, 0x5C));

                Resources["TaskbarHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x75, 0xFF, 0xFF, 0xFF));

                if (MainBadge?.ToolTip is ToolTip ttLight)
                {
                    ttLight.Background = Brushes.White;
                    ttLight.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
                    ttLight.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xE5));
                }
            }
            else
            {
                // ==================== WINDOWS 11 OFFICIAL DARK THEME ====================
                _downColor = Color.FromRgb(0x4C, 0xC2, 0xFF);
                _upColor = Color.FromRgb(0x6C, 0xCB, 0x5F);
                _downTextBrush = Brushes.White;
                _upTextBrush = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));

                Resources["TaskbarHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x0F, 0x00, 0x00, 0x00));

                if (MainBadge?.ToolTip is ToolTip ttDark)
                {
                    ttDark.Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
                    ttDark.Foreground = Brushes.White;
                    ttDark.BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x38));
                }
            }

            var downBrush = new SolidColorBrush(_downColor);
            var upBrush = new SolidColorBrush(_upColor);

            DownArrowPath.Fill = downBrush;
            DownSymbolText.Foreground = downBrush;
            DownSpeedText.Foreground = _downTextBrush;

            UpArrowPath.Fill = upBrush;
            UpSymbolText.Foreground = upBrush;
            UpSpeedText.Foreground = _upTextBrush;

            WifiIconPath.Fill = _downTextBrush;
            EthernetIconPath.Fill = _downTextBrush;
            UsbIconPath.Fill = _downTextBrush;
            UsbIconStroke.Stroke = _downTextBrush;
            BluetoothIconPath.Stroke = _downTextBrush;

            UpdateArrowActive(DownArrowPath, _lastDownActive, immediate: true);
            UpdateArrowActive(UpArrowPath, _lastUpActive, immediate: true);
        }

        private void InitNetworkCounters()
        {
            _lastBytesReceived = 0;
            _lastBytesSent = 0;

            try
            {
                var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(ni => ni.OperationalStatus == OperationalStatus.Up &&
                                 ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                 ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .ToArray();

                foreach (var ni in interfaces)
                {
                    var stats = ni.GetIPv4Statistics();
                    _lastBytesReceived += stats.BytesReceived;
                    _lastBytesSent += stats.BytesSent;
                }

                UpdateConnectionIcon(DetectConnectionType(interfaces));
            }
            catch { }

            _lastCheckTime = DateTime.UtcNow;
        }

        private void SpeedTimer_Tick(object? sender, EventArgs e)
        {
            EnsureTopmost();

            long currentBytesRecv = 0;
            long currentBytesSent = 0;
            ConnectionType activeConn = ConnectionType.None;

            try
            {
                var interfaces = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(ni => ni.OperationalStatus == OperationalStatus.Up &&
                                 ni.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                 ni.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .ToArray();

                foreach (var ni in interfaces)
                {
                    var stats = ni.GetIPv4Statistics();
                    currentBytesRecv += stats.BytesReceived;
                    currentBytesSent += stats.BytesSent;
                }

                activeConn = DetectConnectionType(interfaces);
            }
            catch
            {
                return;
            }

            if (activeConn != _lastConnectionType)
            {
                _lastConnectionType = activeConn;
                UpdateConnectionIcon(activeConn);
            }

            DateTime now = DateTime.UtcNow;
            double elapsedSeconds = (now - _lastCheckTime).TotalSeconds;
            if (elapsedSeconds <= 0.2) return;

            long diffRecv = Math.Max(0, currentBytesRecv - _lastBytesReceived);
            long diffSent = Math.Max(0, currentBytesSent - _lastBytesSent);

            _totalDownBytes += diffRecv;
            _totalUpBytes += diffSent;
            _usageTracker.AddUsage(diffRecv, diffSent);

            double downBytesPerSec = diffRecv / elapsedSeconds;
            double upBytesPerSec = diffSent / elapsedSeconds;

            _lastBytesReceived = currentBytesRecv;
            _lastBytesSent = currentBytesSent;
            _lastCheckTime = now;

            DownSpeedText.Text = FormatSpeed(downBytesPerSec);
            UpSpeedText.Text = FormatSpeed(upBytesPerSec);

            bool isDownActive = downBytesPerSec >= ACTIVE_THRESHOLD_BYTES;
            bool isUpActive = upBytesPerSec >= ACTIVE_THRESHOLD_BYTES;

            if (isDownActive != _lastDownActive)
            {
                _lastDownActive = isDownActive;
                UpdateArrowActive(DownArrowPath, isDownActive);
            }

            if (isUpActive != _lastUpActive)
            {
                _lastUpActive = isUpActive;
                UpdateArrowActive(UpArrowPath, isUpActive);
            }
        }

        private void UpdateArrowActive(UIElement path, bool isActive, bool immediate = false)
        {
            double idleOpacity = _isLightTheme ? 0.30 : 0.25;
            double targetOpacity = isActive ? 1.0 : idleOpacity;

            if (immediate)
            {
                path.BeginAnimation(UIElement.OpacityProperty, null);
                path.Opacity = targetOpacity;
                return;
            }

            var anim = new DoubleAnimation(targetOpacity, TimeSpan.FromMilliseconds(200));
            path.BeginAnimation(UIElement.OpacityProperty, anim);
        }

        private static ConnectionType DetectConnectionType(NetworkInterface[] interfaces)
        {
            if (interfaces.Length == 0) return ConnectionType.None;

            NetworkInterface? best = null;
            int bestScore = -1;

            foreach (var ni in interfaces)
            {
                string name = ni.Name ?? "";
                string desc = ni.Description ?? "";
                string combined = $"{name} {desc}";

                bool isVirtual = combined.Contains("Virtual", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("vEthernet", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("VMware", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("VirtualBox", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("Hyper-V", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("WSL", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("TAP-", StringComparison.OrdinalIgnoreCase) ||
                                 combined.Contains("Wintun", StringComparison.OrdinalIgnoreCase);

                bool hasGateway = false;
                try
                {
                    hasGateway = ni.GetIPProperties().GatewayAddresses.Any(g => g.Address != null);
                }
                catch { }

                int score = (isVirtual ? 0 : 10) + (hasGateway ? 20 : 0);
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211 ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                    ni.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet)
                {
                    score += 5;
                }

                if (score > bestScore)
                {
                    bestScore = score;
                    best = ni;
                }
            }

            if (best == null) return ConnectionType.None;

            string info = $"{best.Name} {best.Description}";
            if (info.Contains("Bluetooth", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("Personal Area Network", StringComparison.OrdinalIgnoreCase))
            {
                return ConnectionType.Bluetooth;
            }

            if (info.Contains("USB", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("RNDIS", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("Remote NDIS", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("Android", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("Apple Mobile", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("iPhone", StringComparison.OrdinalIgnoreCase) ||
                info.Contains("Tether", StringComparison.OrdinalIgnoreCase) ||
                best.NetworkInterfaceType == NetworkInterfaceType.Wwanpp ||
                best.NetworkInterfaceType == NetworkInterfaceType.Wwanpp2)
            {
                return ConnectionType.Usb;
            }

            if (best.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
            {
                return ConnectionType.Wifi;
            }

            if (best.NetworkInterfaceType == NetworkInterfaceType.Ethernet ||
                best.NetworkInterfaceType == NetworkInterfaceType.GigabitEthernet ||
                best.NetworkInterfaceType == NetworkInterfaceType.FastEthernetT ||
                best.NetworkInterfaceType == NetworkInterfaceType.FastEthernetFx)
            {
                return ConnectionType.Ethernet;
            }

            return ConnectionType.Wifi;
        }

        private static string GetConnectionTypeLabel(ConnectionType type) => type switch
        {
            ConnectionType.Wifi => "Wi-Fi",
            ConnectionType.Ethernet => "Ethernet",
            ConnectionType.Usb => "USB Tethering",
            ConnectionType.Bluetooth => "Bluetooth",
            _ => "Offline"
        };

        private void UpdateConnectionIcon(ConnectionType type)
        {
            WifiIconPath.Visibility = (type == ConnectionType.Wifi || type == ConnectionType.None) ? Visibility.Visible : Visibility.Collapsed;
            WifiIconPath.Opacity = type == ConnectionType.None ? 0.30 : 1.0;

            EthernetIconPath.Visibility = type == ConnectionType.Ethernet ? Visibility.Visible : Visibility.Collapsed;
            UsbIconGroup.Visibility = type == ConnectionType.Usb ? Visibility.Visible : Visibility.Collapsed;
            BluetoothIconPath.Visibility = type == ConnectionType.Bluetooth ? Visibility.Visible : Visibility.Collapsed;
        }

        private static string FormatSpeed(double bytesPerSec)
        {
            if (bytesPerSec < 1024) return $"{bytesPerSec:0} B/s";
            if (bytesPerSec < 1024 * 1024) return $"{bytesPerSec / 1024.0:0.0} KB/s";
            if (bytesPerSec < 1024 * 1024 * 1024) return $"{bytesPerSec / (1024.0 * 1024.0):0.0} MB/s";
            return $"{bytesPerSec / (1024.0 * 1024.0 * 1024.0):0.00} GB/s";
        }

        private void MainBadge_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _dragStartPoint = e.GetPosition(this);
            _isDragging = false;
            _hasDragged = false;
        }

        private void MainBadge_PreviewMouseMove(object sender, MouseEventArgs e)
        {
            if (e.LeftButton == MouseButtonState.Pressed && !_isDragging)
            {
                Point current = e.GetPosition(this);
                if (Math.Abs(current.X - _dragStartPoint.X) > 4 || Math.Abs(current.Y - _dragStartPoint.Y) > 4)
                {
                    _isDragging = true;
                    _hasDragged = true;
                    _isCustomPositioned = true;
                    try
                    {
                        this.DragMove();
                    }
                    catch { }
                    finally
                    {
                        _isDragging = false;
                    }
                }
            }
        }

        private void MainBadge_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_hasDragged)
            {
                _hasDragged = false;
                return;
            }

            OpenOrToggleSettings();
        }

        private void SettingsMenuItem_Click(object? sender, EventArgs e)
        {
            OpenOrToggleSettings();
        }

        private void OpenOrToggleSettings()
        {
            if (_settingsWindow != null && _settingsWindow.IsLoaded)
            {
                if (!_settingsWindow.IsClosing)
                {
                    _settingsWindow.CloseWithAnimation();
                }
                return;
            }

            int alignment = _currentAlignment >= 0 ? _currentAlignment : GetTaskbarAlignment();
            string connLabel = GetConnectionTypeLabel(_lastConnectionType);
            _settingsWindow = new SettingsWindow(_isLightTheme, _totalDownBytes, _totalUpBytes, alignment, connLabel, _usageTracker);

            double targetLeft = this.Left;
            double anchorBottom = this.Top - 8;

            double screenWidth = SystemParameters.PrimaryScreenWidth;
            if (targetLeft + _settingsWindow.Width > screenWidth - 10)
            {
                targetLeft = screenWidth - _settingsWindow.Width - 10;
            }
            if (targetLeft < 10) targetLeft = 10;

            _settingsWindow.Left = targetLeft;
            _settingsWindow.AnchorBottom = anchorBottom;
            _settingsWindow.Top = anchorBottom - 430;
            _settingsWindow.Closed += (s, args) => _settingsWindow = null;
            _settingsWindow.Show();
            _settingsWindow.Activate();
        }

        private void ExitMenuItem_Click(object? sender, EventArgs e)
        {
            Environment.Exit(0);
        }
    }
}
