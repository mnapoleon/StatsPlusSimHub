using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace StatsPlus
{
    public partial class SettingsControl : UserControl
    {
        private readonly StatsPlusPlugin _plugin;

        public SettingsControl(StatsPlusPlugin plugin)
        {
            _plugin = plugin;
            InitializeComponent();
            ApplyTheme();
            PropertyChangedEventManager.AddHandler(plugin.Settings, ThemeChanged, nameof(PluginSettings.UseClassicTheme));
        }

        private void ThemeChanged(object sender, PropertyChangedEventArgs e)
        {
            ApplyTheme();
        }

        private void ApplyTheme()
        {
            var classicTheme = (ResourceDictionary)Resources["ClassicTheme"];
            if (_plugin.Settings.UseClassicTheme)
            {
                Resources.MergedDictionaries.Add(classicTheme);
            }
            else
            {
                Resources.MergedDictionaries.Remove(classicTheme);
            }
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            _plugin.SaveSettings();
        }

        private void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            _plugin.ResetSettings();
        }

        private void RefreshHistoryButton_Click(object sender, RoutedEventArgs e)
        {
            _plugin.RefreshStoredTrackSummaries();
        }

        private void ClearHistorySearchButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as FrameworkElement)?.DataContext is GameHistoryTab gameTab)
            {
                gameTab.ClearSearch();
            }
        }

        private void LeaderboardCar_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.CommandParameter is StoredTrackSummary summary)
            {
                _plugin.OpenCarHistory(summary);
            }
        }

        private void LapValidityCheckBox_Click(object sender, RoutedEventArgs e)
        {
            CheckBox checkBox = sender as CheckBox;
            if (checkBox?.DataContext is RecordedLapView lap && checkBox.IsChecked.HasValue)
            {
                _plugin.SetLapValidity(lap, checkBox.IsChecked.Value);
            }
        }

        private void ClearGameDataButton_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.CommandParameter is string gameName)
            {
                _plugin.ClearGameData(gameName);
            }
        }

        private void ClearAllDataButton_Click(object sender, RoutedEventArgs e)
        {
            _plugin.ClearAllData();
        }
    }
}
