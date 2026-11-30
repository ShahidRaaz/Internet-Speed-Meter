using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;

namespace InternetSpeedMeter
{
    public partial class SettingsWindow : Window
    {
        private const string RUN_REG_KEY = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string APP_NAME = "InternetSpeedMeter";
        private bool _initialStartupChecked = false;
        private bool _isClosing = false;
        private readonly UsageTracker _usageTracker;
        private DateTime _selectedDate = DateTime.Today;
        private DateTime _calendarDisplayMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        private DateTime _selectedMonth = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        private int _pickerYear = DateTime.Today.Year;

        private const int GWLP_HWNDPARENT = -8;

        [DllImport("user32.dll", SetLastError = true)]
        private static extern IntPtr FindWindow(string lpClassName, string? lpWindowName);

        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern int SetWindowLong32(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr64(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

        public bool IsClosing => _isClosing;
        public double AnchorBottom { get; set; }

        public SettingsWindow(
            bool isLightTheme,
            long totalDownBytes,
            long totalUpBytes,
            int alignment,
            string connectionType,
            UsageTracker usageTracker)
        {
            InitializeComponent();
            _usageTracker = usageTracker;

            ApplyTheme(isLightTheme);

            // Session Usage
            SessionDownText.Text = FormatBytes(totalDownBytes);
            SessionUpText.Text = FormatBytes(totalUpBytes);

            // Date Filter default = Today
            UpdateFilteredDateUsage(DateTime.Today);
            RenderCalendarDays();

            // Month Filter default = This Month
            MonthPickerYearText.Text = _pickerYear.ToString();
            NextYearBtn.IsEnabled = _pickerYear < DateTime.Today.Year;
            UpdateFilteredMonthUsage(_selectedMonth);

            // Network & Taskbar Status
            ConnectionText.Text = connectionType;
            AlignmentText.Text = alignment == 1 ? "Center" : "Left";
            ThemeText.Text = isLightTheme ? "Light" : "Dark";

            // Check startup status
            CheckStartupStatus();
        }

        private void Window_Loaded(object sender, RoutedEventArgs e)
        {
            // Attach to Shell_TrayWnd as an owned window so auto-hide taskbar stays raised while Settings is active
            try
            {
                IntPtr hwnd = new WindowInteropHelper(this).Handle;
                IntPtr taskbarHwnd = FindWindow("Shell_TrayWnd", null);
                if (hwnd != IntPtr.Zero && taskbarHwnd != IntPtr.Zero)
                {
                    if (IntPtr.Size == 8)
                        SetWindowLongPtr64(hwnd, GWLP_HWNDPARENT, taskbarHwnd);
                    else
                        SetWindowLong32(hwnd, GWLP_HWNDPARENT, taskbarHwnd.ToInt32());
                }
            }
            catch { }

            if (AnchorBottom > 0 && this.ActualHeight > 0)
            {
                this.Top = AnchorBottom - this.ActualHeight;
            }
            PlayOpenAnimation();

            // Close dialog automatically if user clicks elsewhere (ignore while popups are open)
            this.Deactivated += (s, args) =>
            {
                if (CalendarPopup.IsOpen || MonthPopup.IsOpen) return;
                CloseWithAnimation();
            };

            SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
        }

        private void PlayOpenAnimation()
        {
            var slideUp = new DoubleAnimation(28, 0, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            var fadeIn = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };

            SheetTransform.BeginAnimation(TranslateTransform.YProperty, slideUp);
            DialogBorder.BeginAnimation(UIElement.OpacityProperty, fadeIn);
        }

        public void CloseWithAnimation()
        {
            if (_isClosing) return;
            _isClosing = true;
            CalendarPopup.IsOpen = false;
            MonthPopup.IsOpen = false;

            var slideDown = new DoubleAnimation(0, 24, TimeSpan.FromMilliseconds(150))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };
            var fadeOut = new DoubleAnimation(DialogBorder.Opacity, 0, TimeSpan.FromMilliseconds(140))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
            };

            fadeOut.Completed += (s, e) =>
            {
                try { this.Close(); } catch { }
            };

            SheetTransform.BeginAnimation(TranslateTransform.YProperty, slideDown);
            DialogBorder.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        }

        protected override void OnClosed(EventArgs e)
        {
            base.OnClosed(e);
            SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        }

        private void OnUserPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.General || e.Category == UserPreferenceCategory.Color)
            {
                Dispatcher.Invoke(() =>
                {
                    bool isLight = CheckSystemUsesLightTheme();
                    ApplyTheme(isLight);
                    ThemeText.Text = isLight ? "Light" : "Dark";
                });
            }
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

        private void DateFilterBtn_Click(object sender, RoutedEventArgs e)
        {
            MonthPopup.IsOpen = false;
            _calendarDisplayMonth = new DateTime(_selectedDate.Year, _selectedDate.Month, 1);
            RenderCalendarDays();
            CalendarPopup.IsOpen = !CalendarPopup.IsOpen;
        }

        private void PrevCalMonthBtn_Click(object sender, RoutedEventArgs e)
        {
            _calendarDisplayMonth = _calendarDisplayMonth.AddMonths(-1);
            RenderCalendarDays();
        }

        private void NextCalMonthBtn_Click(object sender, RoutedEventArgs e)
        {
            var currentMonthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            if (_calendarDisplayMonth < currentMonthStart)
            {
                _calendarDisplayMonth = _calendarDisplayMonth.AddMonths(1);
                RenderCalendarDays();
            }
        }

        private void RenderCalendarDays()
        {
            CalMonthYearText.Text = _calendarDisplayMonth.ToString("MMMM yyyy");
            var currentMonthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            NextCalMonthBtn.IsEnabled = _calendarDisplayMonth < currentMonthStart;
            NextCalMonthBtn.Opacity = NextCalMonthBtn.IsEnabled ? 1.0 : 0.3;

            CalendarDaysGrid.Children.Clear();

            int firstDayOffset = (int)_calendarDisplayMonth.DayOfWeek; // Sunday = 0
            int daysInMonth = DateTime.DaysInMonth(_calendarDisplayMonth.Year, _calendarDisplayMonth.Month);
            var pillStyle = (Style)FindResource("CalendarPillBtn");

            for (int i = 0; i < 42; i++)
            {
                int dayNum = i - firstDayOffset + 1;
                if (dayNum < 1 || dayNum > daysInMonth)
                {
                    CalendarDaysGrid.Children.Add(new Border());
                    continue;
                }

                DateTime cellDate = new DateTime(_calendarDisplayMonth.Year, _calendarDisplayMonth.Month, dayNum);
                bool isFuture = cellDate > DateTime.Today;
                bool isSelected = cellDate == _selectedDate.Date;
                bool isToday = cellDate == DateTime.Today;

                var dayText = new TextBlock
                {
                    Text = dayNum.ToString(),
                    FontSize = 11.5,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                var dayBtn = new Button
                {
                    Style = pillStyle,
                    Width = 30,
                    Height = 28,
                    Padding = new Thickness(0),
                    Margin = new Thickness(1),
                    Content = dayText,
                    IsEnabled = !isFuture,
                    Tag = cellDate
                };

                if (isSelected)
                {
                    dayBtn.SetResourceReference(Control.BackgroundProperty, "ToggleOnBgBrush");
                    dayText.SetResourceReference(TextBlock.ForegroundProperty, "ToggleOnKnobBrush");
                    dayText.FontWeight = FontWeights.SemiBold;
                }
                else if (isToday)
                {
                    dayBtn.SetResourceReference(Control.BackgroundProperty, "PillBgBrush");
                    dayText.SetResourceReference(TextBlock.ForegroundProperty, "DownAccentBrush");
                    dayText.FontWeight = FontWeights.SemiBold;
                }
                else
                {
                    dayBtn.Background = Brushes.Transparent;
                    dayText.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryTextBrush");
                    if (isFuture) dayBtn.Opacity = 0.28;
                }

                dayBtn.Click += (s, args) =>
                {
                    if (s is Button b && b.Tag is DateTime picked)
                    {
                        _selectedDate = picked;
                        UpdateFilteredDateUsage(_selectedDate);
                        CalendarPopup.IsOpen = false;
                    }
                };

                CalendarDaysGrid.Children.Add(dayBtn);
            }
        }

        private void UpdateFilteredDateUsage(DateTime date)
        {
            bool isToday = date.Date == DateTime.Today;
            DateFilterText.Text = isToday ? "TODAY" : date.ToString("MMM dd").ToUpperInvariant();

            var dayUsage = _usageTracker.GetDayUsage(date);
            TodayDownText.Text = FormatBytes(dayUsage.Down);
            TodayUpText.Text = FormatBytes(dayUsage.Up);
        }

        private void MonthFilterBtn_Click(object sender, RoutedEventArgs e)
        {
            CalendarPopup.IsOpen = false;
            _pickerYear = _selectedMonth.Year;
            MonthPickerYearText.Text = _pickerYear.ToString();
            NextYearBtn.IsEnabled = _pickerYear < DateTime.Today.Year;
            MonthPopup.IsOpen = !MonthPopup.IsOpen;
        }

        private void PrevYearBtn_Click(object sender, RoutedEventArgs e)
        {
            _pickerYear--;
            MonthPickerYearText.Text = _pickerYear.ToString();
            NextYearBtn.IsEnabled = _pickerYear < DateTime.Today.Year;
        }

        private void NextYearBtn_Click(object sender, RoutedEventArgs e)
        {
            if (_pickerYear < DateTime.Today.Year)
            {
                _pickerYear++;
                MonthPickerYearText.Text = _pickerYear.ToString();
                NextYearBtn.IsEnabled = _pickerYear < DateTime.Today.Year;
            }
        }

        private void MonthItem_Click(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && int.TryParse(btn.Tag?.ToString(), out int month))
            {
                _selectedMonth = new DateTime(_pickerYear, month, 1);
                UpdateFilteredMonthUsage(_selectedMonth);
                MonthPopup.IsOpen = false;
            }
        }

        private void UpdateFilteredMonthUsage(DateTime monthDate)
        {
            bool isThisMonth = monthDate.Year == DateTime.Today.Year && monthDate.Month == DateTime.Today.Month;
            MonthFilterText.Text = isThisMonth ? "THIS MONTH" : monthDate.ToString("MMM yyyy").ToUpperInvariant();

            var monthUsage = _usageTracker.GetMonthUsage(monthDate);
            MonthDownText.Text = FormatBytes(monthUsage.Down);
            MonthUpText.Text = FormatBytes(monthUsage.Up);
        }

        private void ApplyTheme(bool isLight)
        {
            if (isLight)
            {
                // ==================== WINDOWS 11 OFFICIAL LIGHT THEME ====================
                DialogBorder.Background = Brushes.White;
                DialogBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xE5));
                TitleText.Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
                CloseIcon.Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0x5C, 0x5C));
                HeaderIcon.Foreground = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));

                var cardBg = Brushes.White;
                var cardBorder = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8));

                Card1.Background = cardBg; Card1.BorderBrush = cardBorder;
                Card2.Background = cardBg; Card2.BorderBrush = cardBorder;
                Card3.Background = cardBg; Card3.BorderBrush = cardBorder;

                LabelSession.Foreground = new SolidColorBrush(Color.FromRgb(0x76, 0x76, 0x76));
                LabelTaskbar.Foreground = new SolidColorBrush(Color.FromRgb(0x76, 0x76, 0x76));
                LabelRowSession.Foreground = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));

                LabelConn.Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0x5C, 0x5C));
                LabelMode.Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0x5C, 0x5C));
                LabelTheme.Foreground = new SolidColorBrush(Color.FromRgb(0x5C, 0x5C, 0x5C));

                var primaryText = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
                Resources["PrimaryTextBrush"] = primaryText;
                ConnectionText.Foreground = primaryText;
                AlignmentText.Foreground = primaryText;
                ThemeText.Foreground = primaryText;
                LabelStartupTitle.Foreground = primaryText;

                var popupBg = Brushes.White;
                var popupBorder = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0));
                CalendarPopupBorder.Background = popupBg;
                CalendarPopupBorder.BorderBrush = popupBorder;
                MonthPopupBorder.Background = popupBg;
                MonthPopupBorder.BorderBrush = popupBorder;

                Resources["PillBgBrush"] = new SolidColorBrush(Color.FromRgb(0xF2, 0xF7, 0xFD));
                Resources["PillHoverBgBrush"] = new SolidColorBrush(Color.FromRgb(0xE3, 0xEF, 0xFB));
                Resources["SubtitleTextBrush"] = new SolidColorBrush(Color.FromRgb(0x66, 0x66, 0x66));
                Resources["DividerBrush"] = new SolidColorBrush(Color.FromArgb(0x1A, 0x00, 0x00, 0x00));
                Resources["ToggleOffBorderBrush"] = new SolidColorBrush(Color.FromRgb(0x8A, 0x8A, 0x8A));
                Resources["ToggleOffKnobBrush"] = new SolidColorBrush(Color.FromRgb(0x5C, 0x5C, 0x5C));
                Resources["ToggleOnBgBrush"] = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));
                Resources["ToggleOnKnobBrush"] = Brushes.White;

                var downBrush = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));
                var upBrush = new SolidColorBrush(Color.FromRgb(0x10, 0x7C, 0x10));

                Resources["DownAccentBrush"] = downBrush;
                Resources["UpAccentBrush"] = upBrush;

                SaveButton.Background = new SolidColorBrush(Color.FromRgb(0x00, 0x67, 0xC0));
                SaveButton.Foreground = Brushes.White;
                Resources["DoneButtonHoverBgBrush"] = new SolidColorBrush(Color.FromRgb(0xE5, 0xF1, 0xFB));
                Resources["DoneButtonHoverFgBrush"] = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
            }
            else
            {
                // ==================== WINDOWS 11 OFFICIAL DARK THEME ====================
                DialogBorder.Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
                DialogBorder.BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x38));
                TitleText.Foreground = Brushes.White;
                CloseIcon.Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));
                HeaderIcon.Foreground = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF));

                var cardBg = new SolidColorBrush(Color.FromArgb(0x0E, 0xFF, 0xFF, 0xFF));
                var cardBorder = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));

                Card1.Background = cardBg; Card1.BorderBrush = cardBorder;
                Card2.Background = cardBg; Card2.BorderBrush = cardBorder;
                Card3.Background = cardBg; Card3.BorderBrush = cardBorder;

                LabelSession.Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x8B, 0x8B));
                LabelTaskbar.Foreground = new SolidColorBrush(Color.FromRgb(0x8B, 0x8B, 0x8B));
                LabelRowSession.Foreground = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));

                LabelConn.Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));
                LabelMode.Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));
                LabelTheme.Foreground = new SolidColorBrush(Color.FromRgb(0xC8, 0xC8, 0xC8));

                Resources["PrimaryTextBrush"] = Brushes.White;
                ConnectionText.Foreground = Brushes.White;
                AlignmentText.Foreground = Brushes.White;
                ThemeText.Foreground = Brushes.White;
                LabelStartupTitle.Foreground = Brushes.White;

                var popupBg = new SolidColorBrush(Color.FromRgb(0x28, 0x28, 0x28));
                var popupBorder = new SolidColorBrush(Color.FromRgb(0x40, 0x40, 0x40));
                CalendarPopupBorder.Background = popupBg;
                CalendarPopupBorder.BorderBrush = popupBorder;
                MonthPopupBorder.Background = popupBg;
                MonthPopupBorder.BorderBrush = popupBorder;

                Resources["PillBgBrush"] = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                Resources["PillHoverBgBrush"] = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
                Resources["SubtitleTextBrush"] = new SolidColorBrush(Color.FromRgb(0x9A, 0x9A, 0x9A));
                Resources["DividerBrush"] = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
                Resources["ToggleOffBorderBrush"] = new SolidColorBrush(Color.FromRgb(0x9E, 0x9E, 0x9E));
                Resources["ToggleOffKnobBrush"] = new SolidColorBrush(Color.FromRgb(0xD0, 0xD0, 0xD0));
                Resources["ToggleOnBgBrush"] = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF));
                Resources["ToggleOnKnobBrush"] = Brushes.Black;

                var downBrush = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF));
                var upBrush = new SolidColorBrush(Color.FromRgb(0x6C, 0xCB, 0x5F));

                Resources["DownAccentBrush"] = downBrush;
                Resources["UpAccentBrush"] = upBrush;

                SaveButton.Background = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF));
                SaveButton.Foreground = Brushes.Black;
                Resources["DoneButtonHoverBgBrush"] = new SolidColorBrush(Color.FromRgb(0x60, 0xCD, 0xFF));
                Resources["DoneButtonHoverFgBrush"] = Brushes.Black;
            }
        }

        private static string FormatBytes(long bytes)
        {
            double b = bytes;
            if (b < 1024) return $"{b:0} B";
            if (b < 1024 * 1024) return $"{b / 1024.0:0.0} KB";
            if (b < 1024 * 1024 * 1024) return $"{b / (1024.0 * 1024.0):0.0} MB";
            return $"{b / (1024.0 * 1024.0 * 1024.0):0.00} GB";
        }

        private void CheckStartupStatus()
        {
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RUN_REG_KEY, false);
                _initialStartupChecked = key?.GetValue(APP_NAME) != null;
                StartupCheckBox.IsChecked = _initialStartupChecked;
            }
            catch { }
            UpdateSaveButtonState();
        }

        private void StartupCheckBox_Click(object sender, RoutedEventArgs e)
        {
            UpdateSaveButtonState();
        }

        private void UpdateSaveButtonState()
        {
            bool isModified = (StartupCheckBox.IsChecked ?? false) != _initialStartupChecked;
            SaveButton.IsEnabled = isModified;
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            bool isModified = (StartupCheckBox.IsChecked ?? false) != _initialStartupChecked;
            if (!isModified) return;

            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(RUN_REG_KEY, true);
                if (key != null)
                {
                    if (StartupCheckBox.IsChecked == true)
                    {
                        string exePath = Process.GetCurrentProcess().MainModule?.FileName ?? "";
                        if (!string.IsNullOrEmpty(exePath))
                        {
                            key.SetValue(APP_NAME, $"\"{exePath}\"");
                        }
                    }
                    else
                    {
                        key.DeleteValue(APP_NAME, false);
                    }
                    _initialStartupChecked = StartupCheckBox.IsChecked ?? false;
                    UpdateSaveButtonState();
                }
            }
            catch { }

            CloseWithAnimation();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            CloseWithAnimation();
        }
    }
}
