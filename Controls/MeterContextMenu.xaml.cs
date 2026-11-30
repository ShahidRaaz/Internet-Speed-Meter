using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace InternetSpeedMeter.Controls
{
    public partial class MeterContextMenu : ContextMenu
    {
        public event EventHandler? SettingsRequested;
        public event EventHandler? ExitRequested;

        public MeterContextMenu()
        {
            InitializeComponent();
        }

        public void ApplyTheme(bool isLight)
        {
            if (isLight)
            {
                Background = Brushes.White;
                Foreground = new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1A));
                BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xE5));
                Resources["MenuItemHoverBrush"] = new SolidColorBrush(Color.FromRgb(0xEE, 0xF5, 0xFC));
                Resources["MenuSeparatorBrush"] = new SolidColorBrush(Color.FromRgb(0xE5, 0xE5, 0xE5));
            }
            else
            {
                Background = new SolidColorBrush(Color.FromRgb(0x2C, 0x2C, 0x2C));
                Foreground = Brushes.White;
                BorderBrush = new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x38));
                Resources["MenuItemHoverBrush"] = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
                Resources["MenuSeparatorBrush"] = new SolidColorBrush(Color.FromRgb(0x38, 0x38, 0x38));
            }
        }

        private void SettingsMenuItem_Click(object sender, RoutedEventArgs e)
        {
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        }

        private void ExitMenuItem_Click(object sender, RoutedEventArgs e)
        {
            ExitRequested?.Invoke(this, EventArgs.Empty);
        }
    }
}
