using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Forms = System.Windows.Forms;

namespace ToshiaScroll
{
    /// <summary>
    /// Settings dialog for monitor selection, random monitor switching, size, speed, and overlay options.
    /// </summary>
    public partial class SettingsWindow : Window
    {
        private sealed record MonitorOption(string DeviceName, string DisplayLabel);

        private readonly Action<bool, string> _onMonitorModeChanged;
        private readonly Action<double> _onSizeChanged;
        private readonly Action<double> _onSpeedChanged;
        private readonly Action<bool> _onPauseChanged;
        private readonly Action<bool> _onTopmostChanged;
        private readonly Action<bool> _onClickThroughChanged;
        private readonly Action _onExitRequested;

        private bool _isUpdatingUi;

        internal SettingsWindow(
            Action<bool, string> onMonitorModeChanged,
            Action<double> onSizeChanged,
            Action<double> onSpeedChanged,
            Action<bool> onPauseChanged,
            Action<bool> onTopmostChanged,
            Action<bool> onClickThroughChanged,
            Action onExitRequested)
        {
            _onMonitorModeChanged = onMonitorModeChanged;
            _onSizeChanged = onSizeChanged;
            _onSpeedChanged = onSpeedChanged;
            _onPauseChanged = onPauseChanged;
            _onTopmostChanged = onTopmostChanged;
            _onClickThroughChanged = onClickThroughChanged;
            _onExitRequested = onExitRequested;

            _isUpdatingUi = true;
            try
            {
                InitializeComponent();
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        internal void SyncFromMainWindow(
            bool randomMonitor,
            string selectedDeviceName,
            double spriteSize,
            double speedPxPerSec,
            bool isPaused,
            bool isTopmost,
            bool isClickThrough)
        {
            _isUpdatingUi = true;
            try
            {
                PopulateMonitors(selectedDeviceName);

                RandomMonitorRadio.IsChecked = randomMonitor;
                FixedMonitorRadio.IsChecked = !randomMonitor;
                MonitorComboBox.IsEnabled = !randomMonitor;

                double clampedSize = Math.Clamp(Math.Round(spriteSize), AppSettings.MinSpriteSize, AppSettings.MaxSpriteSize);
                SizeSlider.Value = clampedSize;
                SizeValueText.Text = $"{clampedSize:0} px";

                double clampedSpeed = Math.Clamp(Math.Round(speedPxPerSec), AppSettings.MinSpeed, AppSettings.MaxSpeed);
                SpeedSlider.Value = clampedSpeed;
                SpeedValueText.Text = $"{clampedSpeed:0} px/s";

                PauseCheckBox.IsChecked = isPaused;
                TopmostCheckBox.IsChecked = isTopmost;
                ClickThroughCheckBox.IsChecked = isClickThrough;
            }
            finally
            {
                _isUpdatingUi = false;
            }
        }

        private void PopulateMonitors(string preferredDeviceName)
        {
            Forms.Screen[] screens = Forms.Screen.AllScreens;
            List<MonitorOption> options = new List<MonitorOption>(screens.Length);

            for (int i = 0; i < screens.Length; i++)
            {
                Forms.Screen screen = screens[i];
                string primaryLabel = screen.Primary ? " (プライマリ)" : string.Empty;
                string label = $"ディスプレイ {i + 1}{primaryLabel} - {screen.Bounds.Width}×{screen.Bounds.Height}";
                options.Add(new MonitorOption(screen.DeviceName, label));
            }

            MonitorComboBox.ItemsSource = options;

            int selectedIndex = options.FindIndex(o => string.Equals(o.DeviceName, preferredDeviceName, StringComparison.OrdinalIgnoreCase));
            if (selectedIndex < 0)
            {
                selectedIndex = Array.FindIndex(screens, s => s.Primary);
            }
            if (selectedIndex < 0 && options.Count > 0)
            {
                selectedIndex = 0;
            }

            MonitorComboBox.SelectedIndex = selectedIndex;
            SingleMonitorNoteText.Visibility = screens.Length <= 1 ? Visibility.Visible : Visibility.Collapsed;
        }

        private string GetSelectedMonitorDeviceName()
        {
            return MonitorComboBox.SelectedValue as string ?? string.Empty;
        }

        private void OnMonitorModeRadioChanged(object sender, RoutedEventArgs e)
        {
            if (_isUpdatingUi)
            {
                return;
            }

            bool random = RandomMonitorRadio.IsChecked == true;
            MonitorComboBox.IsEnabled = !random;
            _onMonitorModeChanged(random, GetSelectedMonitorDeviceName());
        }

        private void OnMonitorSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_isUpdatingUi)
            {
                return;
            }

            bool random = RandomMonitorRadio.IsChecked == true;
            _onMonitorModeChanged(random, GetSelectedMonitorDeviceName());
        }

        private void OnRefreshMonitorsClick(object sender, RoutedEventArgs e)
        {
            _isUpdatingUi = true;
            try
            {
                PopulateMonitors(GetSelectedMonitorDeviceName());
            }
            finally
            {
                _isUpdatingUi = false;
            }

            if (RandomMonitorRadio.IsChecked != true)
            {
                _onMonitorModeChanged(false, GetSelectedMonitorDeviceName());
            }
        }

        private void OnSizeSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            double size = Math.Round(e.NewValue);
            if (SizeValueText != null)
            {
                SizeValueText.Text = $"{size:0} px";
            }

            if (_isUpdatingUi)
            {
                return;
            }

            _onSizeChanged(size);
        }

        private void OnSizePresetClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag && double.TryParse(tag, CultureInfo.InvariantCulture, out double size))
            {
                SizeSlider.Value = size;
            }
        }

        private void OnSpeedSliderValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            double speed = Math.Round(e.NewValue);
            if (SpeedValueText != null)
            {
                SpeedValueText.Text = $"{speed:0} px/s";
            }

            if (_isUpdatingUi)
            {
                return;
            }

            _onSpeedChanged(speed);
        }

        private void OnSpeedPresetClick(object sender, RoutedEventArgs e)
        {
            if (sender is Button btn && btn.Tag is string tag && double.TryParse(tag, CultureInfo.InvariantCulture, out double speed))
            {
                SpeedSlider.Value = speed;
            }
        }

        private void OnPauseCheckChanged(object sender, RoutedEventArgs e)
        {
            if (!_isUpdatingUi)
            {
                _onPauseChanged(PauseCheckBox.IsChecked == true);
            }
        }

        private void OnTopmostCheckChanged(object sender, RoutedEventArgs e)
        {
            if (!_isUpdatingUi)
            {
                _onTopmostChanged(TopmostCheckBox.IsChecked == true);
            }
        }

        private void OnClickThroughCheckChanged(object sender, RoutedEventArgs e)
        {
            if (!_isUpdatingUi)
            {
                _onClickThroughChanged(ClickThroughCheckBox.IsChecked == true);
            }
        }

        private void OnExitAppClick(object sender, RoutedEventArgs e)
        {
            _onExitRequested();
        }

        private void OnCloseClick(object sender, RoutedEventArgs e)
        {
            Close();
        }
    }
}
