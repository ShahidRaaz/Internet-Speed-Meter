using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;

namespace InternetSpeedMeter
{
    public partial class MainWindow : Window
    {
        // Taskbar alignment, Widgets status, System Tray width, and Auto-Hide tracking
        private int _currentAlignment = -1;
        private bool _lastWidgetsEnabled = true;
        private double _cachedTrayWidth = -1;
        private DateTime _lastTrayMeasureTime = DateTime.MinValue;
        private DateTime _lastAlignmentCheckTime = DateTime.MinValue;
        private DateTime _cursorLeftTaskbarTime = DateTime.MinValue;
        private DateTime _taskbarShownTime = DateTime.MinValue;
        private bool _isAutoHideEnabled = false;
        private bool _isCustomPositioned = false;

        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _taskbarHwnd = IntPtr.Zero;
        private IntPtr _tooltipHwnd = IntPtr.Zero;
        private IntPtr _winEventHook = IntPtr.Zero;
        private IntPtr _locationEventHook = IntPtr.Zero;
        private WinEventDelegate? _winEventDelegate;

        // Win32 constants & structs
        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct APPBARDATA
        {
            public int cbSize;
            public IntPtr hWnd;
            public uint uCallbackMessage;
            public uint uEdge;
            public RECT rc;
            public IntPtr lParam;
        }

        private const int ABM_GETSTATE = 0x00000004;
        private const int ABS_AUTOHIDE = 0x00000001;

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        private const int GWL_STYLE = -16;
        private const int GWL_EXSTYLE = -20;
        private const int GWLP_HWNDPARENT = -8;
        private const long WS_CAPTION = 0x00C00000L;
        private const int WS_EX_TOOLWINDOW = 0x00000080;
        private const uint MONITOR_DEFAULTTOPRIMARY = 1;
        private const uint MONITOR_DEFAULTTONEAREST = 2;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;
        private const int QUNS_BUSY = 2;
        private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
        private const int QUNS_PRESENTATION_MODE = 4;

        private static readonly IntPtr HWND_TOPMOST = new IntPtr(-1);
        private const uint SWP_NOMOVE = 0x0002;
        private const uint SWP_NOSIZE = 0x0001;
        private const uint SWP_NOACTIVATE = 0x0010;
        private const int SW_HIDE = 0;
        private const int SW_SHOWNOACTIVATE = 4;

        private const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        private const uint EVENT_OBJECT_LOCATIONCHANGE = 0x800B;
        private const uint WINEVENT_OUTOFCONTEXT = 0;

        private delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string? lpszClass, string? lpszWindow);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out RECT pvAttribute, int cbAttribute);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int pquns);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("shell32.dll")]
        private static extern IntPtr SHAppBarMessage(int dwMessage, ref APPBARDATA pData);

        [DllImport("user32.dll")]
        private static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        private static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern int GetWindowLong32(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        private static IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr64(hWnd, nIndex) : (IntPtr)GetWindowLong32(hWnd, nIndex);
        }

        private static IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong)
        {
            return IntPtr.Size == 8 ? SetWindowLongPtr64(hWnd, nIndex, dwNewLong) : (IntPtr)SetWindowLong32(hWnd, nIndex, (int)dwNewLong);
        }

        private void ApplyToolWindowStyle()
        {
            long exStyle = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
            exStyle |= WS_EX_TOOLWINDOW;
            SetWindowLongPtr(_hwnd, GWL_EXSTYLE, (IntPtr)exStyle);
        }

        private void AttachToTaskbar()
        {
            _taskbarHwnd = FindWindow("Shell_TrayWnd", null);
            if (_taskbarHwnd != IntPtr.Zero)
            {
                SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, _taskbarHwnd);
            }

            EnsureTopmost();

            _winEventDelegate = WinEventProc;
            _winEventHook = SetWinEventHook(
                EVENT_SYSTEM_FOREGROUND, EVENT_SYSTEM_FOREGROUND,
                IntPtr.Zero, _winEventDelegate, 0, 0, WINEVENT_OUTOFCONTEXT);

            if (_taskbarHwnd != IntPtr.Zero)
            {
                uint tid = GetWindowThreadProcessId(_taskbarHwnd, out uint pid);
                if (pid != 0)
                {
                    _locationEventHook = SetWinEventHook(
                        EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE,
                        IntPtr.Zero, _winEventDelegate, pid, tid, WINEVENT_OUTOFCONTEXT);
                }
            }
        }

        private void DetachTaskbarHooks()
        {
            if (_winEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_winEventHook);
                _winEventHook = IntPtr.Zero;
            }

            if (_locationEventHook != IntPtr.Zero)
            {
                UnhookWinEvent(_locationEventHook);
                _locationEventHook = IntPtr.Zero;
            }
        }

        private void WinEventProc(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime)
        {
            UpdateTaskbarPositionAndVisibility();
            EnsureTopmost();
        }

        private void EnsureTopmost()
        {
            if (_hwnd != IntPtr.Zero && this.Visibility == Visibility.Visible)
            {
                SetWindowPos(_hwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                if (_tooltipHwnd != IntPtr.Zero && IsWindow(_tooltipHwnd))
                {
                    SetWindowPos(_tooltipHwnd, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
                }
            }
        }

        private static bool CheckTaskbarAutoHideState()
        {
            try
            {
                var abd = new APPBARDATA { cbSize = Marshal.SizeOf(typeof(APPBARDATA)) };
                int state = SHAppBarMessage(ABM_GETSTATE, ref abd).ToInt32();
                return (state & ABS_AUTOHIDE) != 0;
            }
            catch { }
            return false;
        }

        private static int GetTaskbarAlignment()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                if (key?.GetValue("TaskbarAl") is int val)
                {
                    return val;
                }
            }
            catch { }
            return 1;
        }

        private static bool IsWidgetsEnabled()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced");
                if (key?.GetValue("TaskbarDa") is int val)
                {
                    return val == 1;
                }
            }
            catch { }
            return true;
        }

        private double GetSystemTrayWidth(double dpiScaleX)
        {
            if (_taskbarHwnd != IntPtr.Zero)
            {
                IntPtr hTray = FindWindowEx(_taskbarHwnd, IntPtr.Zero, "TrayNotifyWnd", null);
                if (hTray != IntPtr.Zero && GetWindowRect(hTray, out RECT tr))
                {
                    double w = (tr.Right - tr.Left) / dpiScaleX;
                    if (w >= 60 && w <= 650) return w;
                }

                if (GetWindowRect(_taskbarHwnd, out RECT tbRect))
                {
                    IntPtr hChild = IntPtr.Zero;
                    double maxRightWidth = 0;
                    while ((hChild = FindWindowEx(_taskbarHwnd, hChild, null, null)) != IntPtr.Zero)
                    {
                        if (GetWindowRect(hChild, out RECT cr))
                        {
                            if (Math.Abs(cr.Right - tbRect.Right) <= 8 && cr.Right > cr.Left)
                            {
                                double cw = (cr.Right - cr.Left) / dpiScaleX;
                                if (cw > maxRightWidth && cw <= 650)
                                {
                                    maxRightWidth = cw;
                                }
                            }
                        }
                    }
                    if (maxRightWidth >= 60) return maxRightWidth;
                }
            }

            RefreshTrayWidthAsync();
            return _cachedTrayWidth >= 60 ? _cachedTrayWidth : 220.0;
        }

        private void RefreshTrayWidthAsync()
        {
            if ((DateTime.UtcNow - _lastTrayMeasureTime).TotalSeconds < 5) return;
            _lastTrayMeasureTime = DateTime.UtcNow;

            Task.Run(() =>
            {
                try
                {
                    var root = AutomationElement.RootElement;
                    var taskbar = root.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
                    if (taskbar != null)
                    {
                        var tray = taskbar.FindFirst(TreeScope.Descendants, new OrCondition(
                            new PropertyCondition(AutomationElement.AutomationIdProperty, "SystemTrayFrame"),
                            new PropertyCondition(AutomationElement.ClassNameProperty, "TrayNotifyWnd"),
                            new PropertyCondition(AutomationElement.LocalizedControlTypeProperty, "system tray")
                        ));

                        if (tray != null)
                        {
                            var rect = tray.Current.BoundingRectangle;
                            if (rect.Width >= 60 && rect.Width <= 650)
                            {
                                _cachedTrayWidth = rect.Width;
                            }
                        }
                    }
                }
                catch { }
            });
        }

        private void ApplyAlignmentPosition(double screenWidthDIP, double dpiScaleX)
        {
            double widgetWidth = this.ActualWidth > 0 ? this.ActualWidth : 110.0;
            bool widgetsEnabled = IsWidgetsEnabled();
            double trayWidth = GetSystemTrayWidth(dpiScaleX);

            if (_currentAlignment == 1)
            {
                this.Left = widgetsEnabled ? 165 : 12;
            }
            else
            {
                double trayLeft = screenWidthDIP - trayWidth;
                if (widgetsEnabled)
                {
                    double widgetsContainerWidth = 150.0;
                    this.Left = Math.Max(200, trayLeft - widgetsContainerWidth - widgetWidth - 20);
                }
                else
                {
                    this.Left = Math.Max(200, trayLeft - widgetWidth - 10);
                }
            }
        }

        private bool IsFullscreenAppActive()
        {
            try
            {
                IntPtr fgHwnd = GetForegroundWindow();
                if (fgHwnd == IntPtr.Zero || fgHwnd == _hwnd || fgHwnd == _taskbarHwnd)
                {
                    return false;
                }

                if (_settingsWindow != null && _settingsWindow.IsLoaded)
                {
                    IntPtr settingsHwnd = new WindowInteropHelper(_settingsWindow).Handle;
                    if (fgHwnd == settingsHwnd) return false;
                }

                if (!IsWindowVisible(fgHwnd) || IsIconic(fgHwnd))
                {
                    return false;
                }

                var cls = new StringBuilder(64);
                if (GetClassName(fgHwnd, cls, cls.Capacity) > 0)
                {
                    string className = cls.ToString();
                    if (className == "Progman" || className == "WorkerW" ||
                        className == "Shell_TrayWnd" || className == "Shell_SecondaryTrayWnd")
                    {
                        return false;
                    }
                }

                IntPtr taskbarMon = _taskbarHwnd != IntPtr.Zero
                    ? MonitorFromWindow(_taskbarHwnd, MONITOR_DEFAULTTOPRIMARY)
                    : MonitorFromWindow(_hwnd, MONITOR_DEFAULTTOPRIMARY);
                IntPtr fgMon = MonitorFromWindow(fgHwnd, MONITOR_DEFAULTTONEAREST);
                if (fgMon != taskbarMon)
                {
                    return false;
                }

                if (SHQueryUserNotificationState(out int quns) == 0)
                {
                    if (quns == QUNS_RUNNING_D3D_FULL_SCREEN || quns == QUNS_PRESENTATION_MODE || quns == QUNS_BUSY)
                    {
                        return true;
                    }
                }

                MONITORINFO mi = new MONITORINFO();
                mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                if (GetMonitorInfo(taskbarMon, ref mi))
                {
                    RECT fgRect;
                    int hr = DwmGetWindowAttribute(fgHwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out fgRect, Marshal.SizeOf(typeof(RECT)));
                    if (hr != 0 && !GetWindowRect(fgHwnd, out fgRect))
                    {
                        return false;
                    }

                    bool coversMonitor = fgRect.Left <= mi.rcMonitor.Left &&
                                         fgRect.Top <= mi.rcMonitor.Top &&
                                         fgRect.Right >= mi.rcMonitor.Right &&
                                         fgRect.Bottom >= mi.rcMonitor.Bottom;

                    if (coversMonitor)
                    {
                        bool isMaximizedWithCaption = IsZoomed(fgHwnd) &&
                            ((GetWindowLongPtr(fgHwnd, GWL_STYLE).ToInt64() & WS_CAPTION) == WS_CAPTION);
                        if (!isMaximizedWithCaption)
                        {
                            return true;
                        }
                    }
                }
            }
            catch { }

            return false;
        }

        private void UpdateTaskbarPositionAndVisibility()
        {
            if (_isDragging) return;

            if (_taskbarHwnd == IntPtr.Zero || !IsWindow(_taskbarHwnd))
            {
                _taskbarHwnd = FindWindow("Shell_TrayWnd", null);
                if (_taskbarHwnd != IntPtr.Zero)
                {
                    SetWindowLongPtr(_hwnd, GWLP_HWNDPARENT, _taskbarHwnd);
                }
            }

            var dpi = VisualTreeHelper.GetDpi(this);
            double dpiScaleX = dpi.DpiScaleX;
            double dpiScaleY = dpi.DpiScaleY;
            double screenHeightDIP = SystemParameters.PrimaryScreenHeight;
            double screenWidthDIP = SystemParameters.PrimaryScreenWidth;

            RECT taskbarRect;
            if (_taskbarHwnd != IntPtr.Zero && GetWindowRect(_taskbarHwnd, out taskbarRect))
            {
                int taskbarHeight = taskbarRect.Bottom - taskbarRect.Top;
                int monitorBottom = (int)Math.Round(screenHeightDIP * dpiScaleY);

                try
                {
                    MONITORINFO mi = new MONITORINFO();
                    mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
                    IntPtr hMon = MonitorFromWindow(_taskbarHwnd, MONITOR_DEFAULTTOPRIMARY);
                    if (hMon != IntPtr.Zero && GetMonitorInfo(hMon, ref mi))
                    {
                        monitorBottom = mi.rcMonitor.Bottom;
                    }
                }
                catch { }

                double defaultTaskbarHeightDIP = 48.0;
                double expectedTaskbarHeight = defaultTaskbarHeightDIP * dpiScaleY;
                int restingPhysicalTop = (int)Math.Round(monitorBottom - expectedTaskbarHeight);

                double restingTopDIP = screenHeightDIP - defaultTaskbarHeightDIP;
                this.Top = restingTopDIP + (defaultTaskbarHeightDIP - this.Height) / 2;

                int effectiveTop = taskbarRect.Top;
                if (DwmGetWindowAttribute(_taskbarHwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT dwmRect, Marshal.SizeOf(typeof(RECT))) == 0)
                {
                    effectiveTop = Math.Max(effectiveTop, dwmRect.Top);
                }

                bool isTaskbarHidden = (effectiveTop > restingPhysicalTop + 1) || (taskbarHeight < (int)expectedTaskbarHeight - 1);
                bool isFullscreen = IsFullscreenAppActive();
                bool isPopupOrSettingsOpen =
                    (TaskbarContextMenu != null && TaskbarContextMenu.IsOpen) ||
                    (_settingsWindow != null && _settingsWindow.IsLoaded && !_settingsWindow.IsClosing);

                if (_isAutoHideEnabled && !isFullscreen && GetCursorPos(out POINT cursorPt))
                {
                    if (isPopupOrSettingsOpen)
                    {
                        _cursorLeftTaskbarTime = DateTime.MinValue;
                        isTaskbarHidden = false;
                    }
                    else if (cursorPt.Y >= restingPhysicalTop - 2)
                    {
                        _cursorLeftTaskbarTime = DateTime.MinValue;
                    }
                    else if (!isTaskbarHidden)
                    {
                        // Cursor is above the taskbar; Win11 DirectComposition takes ~250ms before updating GetWindowRect.
                        // Hide promptly once cursor leaves and taskbar isn't focused.
                        IntPtr fgHwnd = GetForegroundWindow();
                        bool isTaskbarFocused = fgHwnd == _taskbarHwnd || fgHwnd == _hwnd;
                        if (!isTaskbarFocused)
                        {
                            if (_cursorLeftTaskbarTime == DateTime.MinValue)
                            {
                                _cursorLeftTaskbarTime = DateTime.UtcNow;
                            }
                            if ((DateTime.UtcNow - _cursorLeftTaskbarTime).TotalMilliseconds >= 120)
                            {
                                isTaskbarHidden = true;
                            }
                        }
                    }
                }

                if (isTaskbarHidden || isFullscreen)
                {
                    _taskbarShownTime = DateTime.MinValue;
                    if (_hwnd != IntPtr.Zero) ShowWindow(_hwnd, SW_HIDE);
                    if (this.Visibility != Visibility.Hidden)
                    {
                        this.Visibility = Visibility.Hidden;
                        this.Opacity = 0.0;
                    }

                    if (MainBadge.ToolTip is ToolTip tt && tt.IsOpen)
                    {
                        tt.IsOpen = false;
                    }

                    if (isFullscreen && _settingsWindow != null && _settingsWindow.IsLoaded && !_settingsWindow.IsClosing)
                    {
                        _settingsWindow.CloseWithAnimation();
                    }
                    return;
                }
                else
                {
                    if (this.Visibility != Visibility.Visible)
                    {
                        if (_isAutoHideEnabled && !isPopupOrSettingsOpen)
                        {
                            if (_taskbarShownTime == DateTime.MinValue)
                            {
                                _taskbarShownTime = DateTime.UtcNow;
                                return;
                            }
                            if ((DateTime.UtcNow - _taskbarShownTime).TotalMilliseconds < 200)
                            {
                                return;
                            }
                        }

                        this.Opacity = 1.0;
                        this.Visibility = Visibility.Visible;
                    }
                }
            }
            else
            {
                double workBottom = SystemParameters.WorkArea.Bottom;
                double taskbarHeight = Math.Max(40, screenHeightDIP - workBottom);
                this.Top = workBottom + (taskbarHeight - this.Height) / 2;

                if (this.Visibility != Visibility.Visible)
                {
                    this.Opacity = 1.0;
                    this.Visibility = Visibility.Visible;
                }
            }

            DateTime now = DateTime.UtcNow;
            if (_currentAlignment < 0 || (now - _lastAlignmentCheckTime).TotalMilliseconds >= 250)
            {
                _lastAlignmentCheckTime = now;
                _isAutoHideEnabled = CheckTaskbarAutoHideState();
                int alignment = GetTaskbarAlignment();
                bool widgetsEnabled = IsWidgetsEnabled();

                if (alignment != _currentAlignment || widgetsEnabled != _lastWidgetsEnabled)
                {
                    _currentAlignment = alignment;
                    _lastWidgetsEnabled = widgetsEnabled;
                    _isCustomPositioned = false;
                }

                if (!_isCustomPositioned)
                {
                    ApplyAlignmentPosition(screenWidthDIP, dpiScaleX);
                }
            }

            EnsureTopmost();
        }
    }
}
