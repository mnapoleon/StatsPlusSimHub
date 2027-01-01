using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SimHub.Plugins;

namespace StatsPlus.Tests
{
    [TestClass]
    public class StatsPlusPluginTabLayoutTests
    {
        private string _tempDirectory;
        private StatsPlusPlugin _plugin;
        private TestPluginManager _pluginManager;

        [TestInitialize]
        public void SetUp()
        {
            _tempDirectory = Path.Combine(Path.GetTempPath(), "StatsPlusPluginTabLayoutTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDirectory);
        }

        [TestCleanup]
        public void TearDown()
        {
            _plugin?.End(_pluginManager);
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }

        [TestMethod]
        public void Init_WithNoHistory_ShowsBothViewsAndSettings()
        {
            StatsPlusPlugin plugin = CreateInitializedPlugin();

            CollectionAssert.AreEqual(
                new[] { "History", "Track leaderboard", "Settings" },
                TabHeaders(plugin));
            Assert.IsInstanceOfType(plugin.TopLevelTabs[0], typeof(StatsPlusHistoryTab));
            Assert.IsInstanceOfType(plugin.TopLevelTabs[2], typeof(StatsPlusSettingsTab));
            Assert.AreSame(plugin.TopLevelTabs[0], plugin.SelectedTopLevelTab);
            Assert.IsNull(plugin.SelectedGameHistoryTab);
            Assert.IsFalse(plugin.HasSelectedGameHistoryTab);
        }

        [TestMethod]
        public void Init_WithHistory_SelectsFirstGameAndMostRecentCombination()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25, new DateTime(2026, 7, 31, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 210.5, new DateTime(2026, 7, 31, 13, 0, 0, DateTimeKind.Utc));

            StatsPlusPlugin plugin = CreateInitializedPlugin();

            CollectionAssert.AreEqual(
                new[] { "History", "Track leaderboard", "Settings" },
                TabHeaders(plugin));
            CollectionAssert.AreEqual(
                new[] { "iRacing", "LMU" },
                plugin.GameHistoryTabs.Select(tab => tab.Header).ToArray());
            Assert.IsInstanceOfType(plugin.SelectedTopLevelTab, typeof(StatsPlusHistoryTab));
            Assert.AreEqual("iRacing", plugin.SelectedGameHistoryTab.GameName);
            Assert.AreEqual("Mazda MX-5", plugin.SelectedTrackSummary.CarModel);
            plugin.SelectedGameHistoryTab = plugin.GameHistoryTabs.Last();
            Assert.AreEqual(210.5, plugin.SelectedTrackLaps.Single().LapTimeSeconds);
        }

        [STATestMethod]
        public void SettingsControl_UsesLocalAffinityAccentsForBothBrowsers()
        {
            SeedLap("iRacing", "BMW", "Spa", "Spa - GP", 120, DateTime.UtcNow);
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            Control control = plugin.GetWPFSettingsControl(_pluginManager);

            foreach (StatsPlusTab view in plugin.TopLevelTabs.Take(2))
            {
                plugin.SelectedTopLevelTab = view;
                Render(control);
                var browser = Descendants<ListBox>(control).Single();
                var selected = (ListBoxItem)browser.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.IsTrue(selected.IsSelected);
                var highlight = Descendants<Border>(selected).Single(border => border.BorderThickness.Left == 3);
                Assert.AreEqual("#FFC2FB57", highlight.BorderBrush.ToString());
                Assert.AreEqual("#FF3B502A", highlight.Background.ToString());
                var table = Descendants<DataGrid>(control).Single();
                Assert.AreEqual("#FF292D29", table.RowBackground.ToString());
                if (view is StatsPlusLeaderboardTab)
                {
                    var car = Descendants<Button>(table).Single(button => Equals(button.Content, "BMW"));
                    Assert.AreEqual("#FFC4ADFF", car.Foreground.ToString());
                }
            }
        }

        [STATestMethod]
        public void Leaderboard_CarNameMatchesRowTextWhenHostStylesButtons()
        {
            SeedLap("iRacing", "BMW", "Spa", "Spa - GP", 120, DateTime.UtcNow);
            var plugin = CreateInitializedPlugin();
            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusLeaderboardTab>().Single();
            var control = plugin.GetWPFSettingsControl(_pluginManager);
            var buttonStyle = new Style(typeof(Button));
            buttonStyle.Setters.Add(new Setter(Control.FontFamilyProperty, new FontFamily("Courier New")));
            buttonStyle.Setters.Add(new Setter(Control.FontSizeProperty, 20.0));
            control.Resources[typeof(Button)] = buttonStyle;
            Render(control);

            var row = Descendants<DataGridRow>(control).Single();
            var position = Descendants<TextBlock>(row).Single(text => text.Text == "1");
            var carName = Descendants<TextBlock>(row).Single(text => text.Text == "BMW");
            Assert.AreEqual(position.FontFamily, carName.FontFamily);
            Assert.AreEqual(position.FontSize, carName.FontSize);
        }

        [STATestMethod]
        public void ThemePicker_UpdatesBothBrowsersAndRestoresDefaultOnReset()
        {
            SeedLap("iRacing", "BMW", "Spa", "Spa - GP", 120, DateTime.UtcNow);
            var plugin = CreateInitializedPlugin();
            var control = plugin.GetWPFSettingsControl(_pluginManager);
            var settings = plugin.TopLevelTabs.OfType<StatsPlusSettingsTab>().Single();
            plugin.SelectedTopLevelTab = settings;
            Render(control);

            var picker = Descendants<ComboBox>(control).Single(box => box.Name == "ThemePicker");
            Assert.AreEqual(false, picker.SelectedItem);
            Assert.AreEqual(2, picker.Items.Count);
            var banner = Descendants<Border>(control).Single(border => border.BorderThickness.Top == 3);
            picker.SelectedIndex = 1;
            Render(control);
            Assert.AreEqual("#FF25323C", banner.Background.ToString());

            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusHistoryTab>().Single();
            Render(control);
            Assert.AreEqual("#FF282B2E", Descendants<DataGrid>(control).Single().RowBackground.ToString());
            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusLeaderboardTab>().Single();
            Render(control);
            var car = Descendants<Button>(control).Single(button => Equals(button.Content, "BMW"));
            Assert.AreEqual("#FFFFBD73", car.Foreground.ToString());

            plugin.SelectedTopLevelTab = settings;
            Render(control);
            plugin.ResetSettings();
            Render(control);
            Assert.AreEqual(false, Descendants<ComboBox>(control).Single(box => box.Name == "ThemePicker").SelectedItem);
            Assert.AreEqual("#FFC2FB57", control.FindResource("TrackAccent").ToString());
        }

        [STATestMethod]
        public void ThemePicker_SavedChoiceAppliesWhenPluginReopens()
        {
            var plugin = CreateInitializedPlugin();
            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusSettingsTab>().Single();
            var control = plugin.GetWPFSettingsControl(_pluginManager);
            Render(control);
            var picker = Descendants<ComboBox>(control).Single(box => box.Name == "ThemePicker");
            picker.SelectedIndex = 1;
            plugin.SaveSettings();
            var saved = File.ReadAllText(Path.Combine(_tempDirectory, "PluginsData", "StatsPlus", "StatsPlus.settings.json"));
            StringAssert.Contains(saved, "\"UseClassicTheme\": true");
            plugin.End(_pluginManager);

            var reopened = CreateInitializedPlugin().GetWPFSettingsControl(_pluginManager);
            Assert.AreEqual("#FF56C9FC", reopened.FindResource("TrackAccent").ToString());
        }

        [STATestMethod]
        public void History_LapColumnsFitAtNarrowWidth()
        {
            DateTime start = new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 8; i++)
            {
                SeedLap("iRacing", "BMW", "Spa", "Spa - GP", 120, start.AddMinutes(2 * i), i + 1);
            }
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            Control control = plugin.GetWPFSettingsControl(_pluginManager);
            Render(control, 760);

            var table = Descendants<DataGrid>(control).Single();
            var scroll = Descendants<ScrollViewer>(table).First();
            Assert.IsTrue(scroll.ScrollableHeight > 0);
            Assert.AreEqual(0.0, scroll.ScrollableWidth, 1.0);
            Assert.IsTrue(Descendants<TextBlock>(table).Any(block => block.Text == "2026-08-23\n12:14:00Z"));
        }

        private static void Render(Control control, double width = 1000)
        {
            control.Measure(new Size(width, 680));
            control.Arrange(new Rect(0, 0, width, 680));
            control.Dispatcher.Invoke(() => { }, DispatcherPriority.ApplicationIdle);
            control.UpdateLayout();
        }

        [STATestMethod]
        public void HistoryControls_OpenSelectedLayoutAndDrillIntoRankedCar()
        {
            DateTime start = new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc);
            SeedLap("iRacing", "BMW", "Spa", "Spa - GP", 120, start);
            SeedLap("iRacing", "Audi", "Spa", "Spa - GP", 122, start.AddMinutes(1));
            SeedLap("iRacing", "Audi", "Spa", "Spa - East", 64, start.AddMinutes(2));
            SeedLap("iRacing", "Mercedes", "Spa", "Spa - GP", 119, start.AddMinutes(3), isValid: false);
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            Control control = plugin.GetWPFSettingsControl(_pluginManager);

            Render(control);
            var tabs = Descendants<TabControl>(control).First();
            Assert.AreEqual(3, tabs.Items.Count);
            Descendants<ComboBox>(control).Single(box => box.Name == "CarFilter").SelectedValue = "BMW";
            Render(control);
            Assert.AreEqual("BMW", plugin.SelectedTrackLaps.Single().CarModel);
            Assert.AreEqual("BMW", Descendants<ComboBox>(control).Single(box => box.Name == "CarFilter").SelectedValue);
            tabs.SelectedIndex = 1;
            Render(control);
            var ranking = Descendants<DataGrid>(control).Single();
            Assert.AreEqual(2, ranking.Items.Count);
            plugin.SelectedGameHistoryTab.LeaderboardTrack = "Spa - East";
            plugin.RefreshStoredTrackSummaries();
            Render(control);
            Assert.AreEqual(1, tabs.SelectedIndex);
            Assert.AreEqual("Spa - East", plugin.SelectedGameHistoryTab.LeaderboardTrack);
            Assert.AreEqual(1, ranking.Items.Count);
            Assert.AreEqual("BMW", plugin.SelectedGameHistoryTab.CarFilter);
            plugin.SelectedGameHistoryTab.LeaderboardTrack = "Spa - GP";
            Render(control);
            var audi = Descendants<Button>(ranking).Single(button => Equals(button.Content, "Audi"));
            audi.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Render(control);
            Assert.AreEqual(0, tabs.SelectedIndex);
            Assert.AreEqual("Spa - GP", Descendants<ComboBox>(control).Single(box => box.Name == "TrackFilter").SelectedValue);
            Assert.AreEqual("Audi", Descendants<ComboBox>(control).Single(box => box.Name == "CarFilter").SelectedValue);
            Assert.AreEqual(122.0, plugin.SelectedTrackLaps.Single().LapTimeSeconds);
            plugin.SetLapValidity(plugin.SelectedTrackLaps.Single(), false);
            tabs.SelectedIndex = 1;
            Render(control);
            Assert.AreEqual("BMW", plugin.SelectedGameHistoryTab.LeaderboardRows.Single().Summary.CarModel);
        }

        private static IEnumerable<T> Descendants<T>(DependencyObject parent) where T : DependencyObject
        {
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(parent); i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match) yield return match;
                foreach (var descendant in Descendants<T>(child)) yield return descendant;
            }
        }

        [TestMethod]
        public void Leaderboard_UsesTheExactTrackEvenWithNoSearchMatches()
        {
            DateTime start = new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc);
            SeedLap("iRacing", "BMW", "Spa", "Spa - East", 64, start);
            SeedLap("iRacing", "BMW", "Spa", "Spa - GP", 120, start.AddMinutes(1));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab game = plugin.SelectedGameHistoryTab;
            game.TrackFilter = "Spa - GP";
            game.SearchText = "No match";
            Assert.IsNull(plugin.SelectedTrackSummary);

            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusLeaderboardTab>().Single();

            Assert.AreEqual("Spa - GP", game.LeaderboardTrack);
            Assert.AreEqual(120.0, game.LeaderboardRows.Single().Summary.BestLapSeconds);
            Assert.AreEqual("No match", game.SearchText);
        }

        [TestMethod]
        public void SelectingSettings_DoesNotClearSelectedGameHistoryTab()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25, new DateTime(2026, 7, 31, 12, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();

            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusSettingsTab>().Single();

            Assert.IsInstanceOfType(plugin.SelectedTopLevelTab, typeof(StatsPlusSettingsTab));
            Assert.IsNotNull(plugin.SelectedGameHistoryTab);
            Assert.AreEqual("iRacing", plugin.SelectedGameHistoryTab.GameName);
        }

        [TestMethod]
        public void RefreshStoredTrackSummaries_PreservesSelectedGameTabByName()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25, new DateTime(2026, 7, 31, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 210.5, new DateTime(2026, 7, 31, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab lmuTab = plugin.GameHistoryTabs.Single(tab => tab.GameName == "LMU");
            plugin.SelectedGameHistoryTab = lmuTab;

            plugin.RefreshStoredTrackSummaries();

            Assert.IsInstanceOfType(plugin.SelectedTopLevelTab, typeof(StatsPlusHistoryTab));
            Assert.AreEqual("LMU", plugin.SelectedGameHistoryTab.GameName);
        }

        [TestMethod]
        public void GameTabs_KeepIndependentSearchStateAcrossTabSwitches()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25,
                new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 210.5,
                new DateTime(2026, 8, 23, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab iracing = plugin.GameHistoryTabs.Single(tab => tab.GameName == "iRacing");
            GameHistoryTab lmu = plugin.GameHistoryTabs.Single(tab => tab.GameName == "LMU");

            iracing.RestoreSearchState("maz", HistorySearchField.Car);
            plugin.SelectedGameHistoryTab = lmu;
            lmu.RestoreSearchState("mans", HistorySearchField.Circuit);
            plugin.SelectedGameHistoryTab = iracing;

            Assert.AreEqual("maz", iracing.SearchText);
            Assert.AreEqual(HistorySearchField.Car, iracing.SelectedSearchField);
            Assert.AreEqual("mans", lmu.SearchText);
            Assert.AreEqual(HistorySearchField.Circuit, lmu.SelectedSearchField);
        }

        [TestMethod]
        public void RefreshStoredTrackSummaries_PreservesSearchStateByGameName()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25,
                new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("iRacing", "BMW M4", "Nurburgring", "Nurburgring - Nordschleife", 420.0,
                new DateTime(2026, 8, 23, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab original = plugin.GameHistoryTabs.Single();
            original.RestoreSearchState("nord", HistorySearchField.Layout);

            plugin.RefreshStoredTrackSummaries();

            GameHistoryTab refreshed = plugin.GameHistoryTabs.Single();
            Assert.AreNotSame(original, refreshed);
            Assert.AreEqual("nord", refreshed.SearchText);
            Assert.AreEqual(HistorySearchField.Layout, refreshed.SelectedSearchField);
            Assert.AreEqual(1, refreshed.FilteredTracks.Count);
            Assert.AreEqual("Nurburgring - Nordschleife", refreshed.FilteredTracks[0].TrackNameWithConfig);
        }

        [TestMethod]
        public void FilteringOutSelectedSummary_ShowsFirstMatchOrClearsWhenEmpty()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25,
                new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("iRacing", "BMW M4", "Nurburgring", "Nurburgring - Nordschleife", 420.0,
                new DateTime(2026, 8, 23, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab tab = plugin.GameHistoryTabs.Single();
            plugin.SelectedTrackSummary = tab.Tracks.Single(summary => summary.CarModel == "Mazda MX-5");
            plugin.SelectedLap = plugin.SelectedTrackLaps.Single();

            tab.SearchText = "BMW";

            Assert.AreEqual("BMW M4", plugin.SelectedTrackSummary.CarModel);
            Assert.AreEqual(420.0, plugin.SelectedTrackLaps.Single().LapTimeSeconds);
            Assert.IsNull(plugin.SelectedLap);
            tab.SearchText = "No matches";
            Assert.IsNull(plugin.SelectedTrackSummary);
            Assert.IsNull(plugin.SelectedLap);
            Assert.AreEqual(0, plugin.SelectedTrackLaps.Count);
        }

        [TestMethod]
        public void RefreshStoredTrackSummaries_DoesNotRestoreASelectionHiddenByPreservedFilter()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25,
                new DateTime(2026, 8, 23, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("iRacing", "BMW M4", "Nurburgring", "Nurburgring - Nordschleife", 420.0,
                new DateTime(2026, 8, 23, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab tab = plugin.GameHistoryTabs.Single();
            tab.RestoreSearchState("Mazda", HistorySearchField.Car);
            plugin.SelectedTrackSummary = tab.Tracks.Single(summary => summary.CarModel == "BMW M4");

            plugin.RefreshStoredTrackSummaries();

            Assert.AreEqual("Mazda MX-5", plugin.SelectedTrackSummary.CarModel);
            Assert.AreEqual(91.25, plugin.SelectedTrackLaps.Single().LapTimeSeconds);
        }

        [TestMethod]
        public void SelectedTrackSummary_LoadsRecordedLapsForSelectedCombo()
        {
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 210.5, new DateTime(2026, 7, 31, 13, 0, 0, DateTimeKind.Utc));
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 208.4, new DateTime(2026, 7, 31, 13, 5, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab lmuTab = plugin.GameHistoryTabs.Single(tab => tab.GameName == "LMU");

            plugin.SelectedTrackSummary = lmuTab.Tracks.Single();

            Assert.AreEqual(2, plugin.SelectedTrackLaps.Count);
            Assert.AreEqual(208.4, plugin.SelectedTrackLaps.Single(lap => lap.IsBestLap).LapTimeSeconds);
            Assert.AreEqual(208.4, plugin.SelectedTrackLaps[0].LapTimeSeconds, 0.0001);
            Assert.AreEqual(210.5, plugin.SelectedTrackLaps[1].LapTimeSeconds, 0.0001);
        }

        [TestMethod]
        public void RefreshStoredTrackSummaries_PopulatesAffinityStyleCircuitColumns()
        {
            SeedLap("Automobilista2", "Formula Trainer", "Buenos_Aires", "Buenos_Aires-Buenos_Aires_Circuito_15", 118.5, new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();

            StoredTrackSummary summary = plugin.GameHistoryTabs.Single().Tracks.Single();

            Assert.AreEqual("Buenos_Aires-Buenos_Aires_Circuito_15", summary.TrackNameWithConfig);
            Assert.AreEqual("Buenos Aires", summary.CircuitNameDisplay);
            Assert.AreEqual("Buenos Aires Circuito 15", summary.CircuitLayoutDisplay);
        }

        [TestMethod]
        public void SelectedTrackSummary_LoadsRecordedLapsAndPopulatesCircuitDisplayWithoutChangingLookup()
        {
            SeedLap("RFactor2", "BTCC", "Lime Rock Park", "Lime Rock Park -- No Chicanes", 62.25, new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab tab = plugin.GameHistoryTabs.Single();

            plugin.SelectedTrackSummary = tab.Tracks.Single();

            Assert.AreEqual(1, plugin.SelectedTrackLaps.Count);
            Assert.AreEqual("Lime Rock Park -- No Chicanes", plugin.SelectedTrackLaps[0].TrackNameWithConfig);
            Assert.AreEqual("Lime Rock Park", plugin.SelectedTrackLaps[0].CircuitNameDisplay);
            Assert.AreEqual("No Chicanes", plugin.SelectedTrackLaps[0].CircuitLayoutDisplay);
        }

        [TestMethod]
        public void SelectedTrackSummary_LoadsLapsByRawTrackIdentityWhenCircuitDisplaysCollide()
        {
            SeedLap("IRacing", "Mazda MX-5", "spielberg gp", "spielberg gp-Grand Prix", 91.25, new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("IRacing", "Mazda MX-5", "spielberg_gp", "spielberg_gp-Grand Prix", 90.50, new DateTime(2026, 8, 21, 12, 5, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            GameHistoryTab tab = plugin.GameHistoryTabs.Single();

            StoredTrackSummary spacedRawTrack = tab.Tracks.Single(summary => summary.TrackNameWithConfig == "spielberg gp-Grand Prix");
            StoredTrackSummary underscoreRawTrack = tab.Tracks.Single(summary => summary.TrackNameWithConfig == "spielberg_gp-Grand Prix");

            Assert.AreEqual(spacedRawTrack.CircuitNameDisplay, underscoreRawTrack.CircuitNameDisplay);
            Assert.AreEqual(spacedRawTrack.CircuitLayoutDisplay, underscoreRawTrack.CircuitLayoutDisplay);
            Assert.AreEqual("Spielberg GP", spacedRawTrack.CircuitNameDisplay);
            Assert.AreEqual("Grand Prix", spacedRawTrack.CircuitLayoutDisplay);
            Assert.AreEqual("Spielberg GP", underscoreRawTrack.CircuitNameDisplay);
            Assert.AreEqual("Grand Prix", underscoreRawTrack.CircuitLayoutDisplay);

            plugin.SelectedTrackSummary = spacedRawTrack;
            Assert.AreEqual("spielberg gp-Grand Prix", plugin.SelectedTrackLaps[0].TrackNameWithConfig);
            Assert.AreEqual(91.25, plugin.SelectedTrackLaps[0].LapTimeSeconds, 0.0001);

            plugin.SelectedTrackSummary = underscoreRawTrack;
            Assert.AreEqual("spielberg_gp-Grand Prix", plugin.SelectedTrackLaps[0].TrackNameWithConfig);
            Assert.AreEqual(90.50, plugin.SelectedTrackLaps[0].LapTimeSeconds, 0.0001);
        }

        [TestMethod]
        public void PersonalBestProperties_KeepRawTrackIdentityAfterCircuitDisplayPopulation()
        {
            SeedLap("AssettoCorsa", "GT Tornado V12", "ks_brands_hatch", "ks_brands_hatch-indy", 48.265, new DateTime(2026, 8, 21, 12, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            StoredTrackSummary summary = plugin.GameHistoryTabs.Single().Tracks.Single();

            Assert.AreEqual("Brands Hatch - Indy", summary.CircuitNameDisplay);
            Assert.AreEqual("Brands Hatch - Indy", summary.CircuitLayoutDisplay);

            Assert.IsTrue(_pluginManager.Properties.ContainsKey("StatsPlus.PersonalBest.AssettoCorsa.GT_Tornado_V12.ks_brands_hatch_indy"));
            Assert.IsFalse(_pluginManager.Properties.ContainsKey("StatsPlus.PersonalBest.AssettoCorsa.GT_Tornado_V12.Brands_Hatch_Indy"));
            Assert.AreEqual(48.265, (double)_pluginManager.Properties["StatsPlus.PersonalBest.AssettoCorsa.GT_Tornado_V12.ks_brands_hatch_indy"], 0.0001);
        }

        [TestMethod]
        public void ClearSelectedGameData_RemovesGameTabAndSelectsRemainingGameOrSettings()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25, new DateTime(2026, 7, 31, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 210.5, new DateTime(2026, 7, 31, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            plugin.SelectedGameHistoryTab = plugin.GameHistoryTabs.Single(tab => tab.GameName == "LMU");

            plugin.ClearSelectedGameData();

            CollectionAssert.AreEqual(
                new[] { "History", "Track leaderboard", "Settings" },
                TabHeaders(plugin));
            Assert.IsInstanceOfType(plugin.SelectedTopLevelTab, typeof(StatsPlusHistoryTab));
            Assert.AreEqual("iRacing", plugin.SelectedGameHistoryTab.GameName);

            plugin.ClearSelectedGameData();

            CollectionAssert.AreEqual(
                new[] { "History", "Track leaderboard", "Settings" },
                TabHeaders(plugin));
            Assert.IsNull(plugin.SelectedGameHistoryTab);
        }

        [TestMethod]
        public void ClearGameData_RemovesNamedGameWithoutRequiringSelectedGameTab()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 91.25, new DateTime(2026, 7, 31, 12, 0, 0, DateTimeKind.Utc));
            SeedLap("LMU", "Ferrari 499P", "Le Mans", "Le Mans - 24h", 210.5, new DateTime(2026, 7, 31, 13, 0, 0, DateTimeKind.Utc));
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            plugin.SelectedTopLevelTab = plugin.TopLevelTabs.OfType<StatsPlusSettingsTab>().Single();
            Assert.IsNotNull(plugin.SelectedGameHistoryTab);
            MethodInfo method = typeof(StatsPlusPlugin).GetMethod(
                "ClearGameData",
                BindingFlags.Instance | BindingFlags.NonPublic);

            Assert.IsNotNull(method, "Expected StatsPlusPlugin.ClearGameData to exist.");
            method.Invoke(plugin, new object[] { "LMU" });

            CollectionAssert.AreEqual(
                new[] { "History", "Track leaderboard", "Settings" },
                TabHeaders(plugin));
            Assert.IsNotNull(plugin.GameHistoryTabs.SingleOrDefault(tab => tab.GameName == "iRacing"));
            Assert.IsNull(plugin.GameHistoryTabs.SingleOrDefault(tab => tab.GameName == "LMU"));
            Assert.IsInstanceOfType(plugin.SelectedTopLevelTab, typeof(StatsPlusSettingsTab));
        }

        [TestMethod]
        public void SetLapValidity_UpdatesStoredLapAndTrackSummary()
        {
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 122.0, new DateTime(2026, 8, 31, 12, 0, 0, DateTimeKind.Utc), lapNumber: 1);
            SeedLap("iRacing", "Mazda MX-5", "Laguna Seca", "Laguna Seca", 119.0, new DateTime(2026, 8, 31, 12, 2, 0, DateTimeKind.Utc), lapNumber: 2);
            StatsPlusPlugin plugin = CreateInitializedPlugin();
            plugin.SelectedTrackSummary = plugin.GameHistoryTabs.Single().Tracks.Single();
            RecordedLapView fastestLap = plugin.SelectedTrackLaps.Single(lap => Math.Abs(lap.LapTimeSeconds - 119.0) < 0.0001);
            MethodInfo method = typeof(StatsPlusPlugin).GetMethod(
                "SetLapValidity",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null,
                new[] { typeof(RecordedLapView), typeof(bool) },
                null);

            Assert.IsNotNull(method, "Expected StatsPlusPlugin.SetLapValidity to exist.");
            method.Invoke(plugin, new object[] { fastestLap, false });

            Assert.IsFalse(plugin.SelectedTrackLaps.Single(lap => lap.LapId == fastestLap.LapId).IsValid);
            Assert.AreEqual(122.0, plugin.SelectedTrackLaps.Single(lap => lap.IsBestLap).LapTimeSeconds);
            Assert.AreEqual(122.0, plugin.GameHistoryTabs.Single().Tracks.Single().BestLapSeconds, 0.0001);
        }

        [DataTestMethod]
        [DataRow("RRRE", "Mid Ohio-Full", "Mid-Ohio Sports Car Course", "Full")]
        [DataRow("R3E", "4246", "Circuit Paul Ricard", "Solution 1A-V2")]
        [DataRow("RaceRoom Racing Experience", "interlagos-grand prix", "Autódromo José Carlos Pace", "Grand Prix")]
        public void RaceRoom_ShippedMapPreservesCircuitAndLayout(string game, string key, string circuit, string layout)
        {
            SeedLap(game, "BMW", "original", key, 90, DateTime.UtcNow);
            InstallRaceRoomMap();
            var plugin = CreateInitializedPlugin();
            var row = plugin.SelectedTrackSummary;
            Assert.AreEqual(circuit + "-" + layout, row.TrackNameWithConfigDisplay);
            Assert.AreEqual(circuit, row.CircuitNameDisplay);
            Assert.AreEqual(layout, row.CircuitLayoutDisplay);
            var lap = plugin.SelectedTrackLaps.Single();
            Assert.AreEqual(key, lap.TrackNameWithConfig);
            Assert.AreEqual(circuit, lap.CircuitNameDisplay);
            Assert.AreEqual(layout, lap.CircuitLayoutDisplay);
        }

        [TestMethod]
        public void RaceRoom_AliasesShareHistoryLeaderboardAndBestLapsByCar()
        {
            var start = new DateTime(2026, 10, 1, 12, 0, 0, DateTimeKind.Utc);
            SeedLap("RRRE", "BMW", "Mid Ohio", "Mid Ohio-Full", 80, start);
            SeedLap("RRRE", "BMW", "Mid-Ohio", "Mid-Ohio Sports Car Course-Full", 90, start.AddMinutes(2));
            SeedLap("RRRE", "BMW", "Mid-Ohio", "1674", 70, start.AddMinutes(4), isValid: false);
            SeedLap("RRRE", "Audi", "Mid-Ohio", "1674", 85, start);
            SeedLap("RRRE", "BMW", "Mid Ohio", "Mid Ohio-Short", 50, start);
            InstallRaceRoomMap();
            var plugin = CreateInitializedPlugin();
            var tab = plugin.SelectedGameHistoryTab;
            Assert.AreEqual(3, tab.Tracks.Count);
            Assert.AreEqual(2, tab.LeaderboardTracks.Count);
            tab.TrackFilter = tab.LeaderboardTrack = "1674";
            Assert.AreEqual(2, tab.FilteredTracks.Count);
            var bmw = tab.FilteredTracks.Single(row => row.CarModel == "BMW");
            Assert.AreEqual(3, bmw.LapCount);
            Assert.AreEqual(start.AddMinutes(4), bmw.LastRecordedUtc);
            Assert.AreEqual(80d, bmw.BestLapSeconds);
            Assert.AreSame(bmw, tab.LeaderboardRows.First().Summary);
            plugin.OpenCarHistory(bmw);
            CollectionAssert.AreEqual(new[] { "1674", "Mid-Ohio Sports Car Course-Full", "Mid Ohio-Full" },
                plugin.SelectedTrackLaps.Select(lap => lap.TrackNameWithConfig).ToArray());

            var status = new TrackStatus { CarModel = "BMW", TrackName = "Mid-Ohio", TrackNameWithConfig = "1674" };
            var data = new GameReaderCommon.GameData { GameName = "RRRE", GameRunning = true, NewData = status, OldData = status };
            plugin.DataUpdate(_pluginManager, ref data);
            Assert.AreEqual("Mid-Ohio Sports Car Course-Full", _pluginManager.Properties["StatsPlus.TrackName"]);
            Assert.AreEqual(80d, _pluginManager.Properties["StatsPlus.AllTimeBestLapTime"]);
            Assert.AreEqual(80d, _pluginManager.Properties["StatsPlus.PersonalBest.RRRE.BMW.1674"]);
            plugin.SetLapValidity(plugin.SelectedTrackLaps.Single(lap => lap.IsBestLap), false);
            Assert.AreEqual(90d, plugin.AllTimeBestLapSeconds);
            Assert.AreEqual(90d, _pluginManager.Properties["StatsPlus.AllTimeBestLapTime"]);
            Assert.AreEqual(90d, _pluginManager.Properties["StatsPlus.PersonalBest.RRRE.BMW.Mid_Ohio_Full"]);
            Assert.AreEqual("Audi", plugin.SelectedGameHistoryTab.LeaderboardRows.First().Summary.CarModel);
            Assert.AreEqual(3, plugin.SelectedTrackLaps.Count);
        }

        [TestMethod]
        public void RaceRoom_EditingAnAliasAfterGameStopKeepsLivePropertiesClear()
        {
            SeedLap("RRRE", "BMW", "Mid Ohio", "Mid Ohio-Full", 80, DateTime.UtcNow);
            SeedLap("RRRE", "BMW", "Mid Ohio", "1674", 90, DateTime.UtcNow);
            InstallRaceRoomMap();
            var plugin = CreateInitializedPlugin();
            var status = new TrackStatus { CarModel = "BMW", TrackNameWithConfig = "1674" };
            var data = new GameReaderCommon.GameData { GameName = "RRRE", GameRunning = true, NewData = status, OldData = status };
            plugin.DataUpdate(_pluginManager, ref data);
            data.GameRunning = false;
            plugin.DataUpdate(_pluginManager, ref data);
            plugin.SetLapValidity(plugin.SelectedTrackLaps.Single(lap => lap.IsBestLap), false);
            Assert.AreEqual(90d, _pluginManager.Properties["StatsPlus.PersonalBest.RRRE.BMW.1674"]);
            Assert.AreEqual(0d, _pluginManager.Properties["StatsPlus.AllTimeBestLapTime"]);
        }

        private sealed class TrackStatus : GameReaderCommon.StatusDataBase
        {
            public override object GetRawDataObject() => null;
        }

        [TestMethod]
        public void RaceRoom_IdenticalLabelsDoNotMergeDistinctLayoutIds()
        {
            SeedLap("RRRE", "BMW", "A", "old", 80, DateTime.UtcNow);
            SeedLap("RRRE", "BMW", "A", "new", 90, DateTime.UtcNow);
            SeedLap("RRRE", "BMW", "A", "92", 85, DateTime.UtcNow);
            File.WriteAllText(RaceRoomMapPath, @"{
                ""91"": { ""circuit"": ""North-West"", ""layout"": ""Club-Short"", ""aliases"": ["" old "", ""OLD"", ""new""] },
                ""92"": { ""circuit"": ""North-West"", ""layout"": ""Club-Short"" }
            }");
            var plugin = CreateInitializedPlugin();
            var tab = plugin.SelectedGameHistoryTab;
            Assert.AreEqual(2, tab.Tracks.Count);
            tab.TrackFilter = "91";
            Assert.AreEqual(2, plugin.SelectedTrackLaps.Count);
            Assert.AreEqual(80d, tab.FilteredTracks.Single().BestLapSeconds);
            tab.TrackFilter = "92";
            Assert.AreEqual(85d, plugin.SelectedTrackLaps.Single().LapTimeSeconds);
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("{broken")]
        [DataRow(@"{""91"":{""circuit"":""A"",""layout"":"" "",""aliases"":[""Test_Track-Club-Short""]}}")]
        [DataRow(@"{""91"":{""circuit"":""A"",""layout"":""B""}}")]
        public void RaceRoom_MissingInvalidOrUnknownMappingUsesRawName(string json)
        {
            const string key = "Test_Track-Club-Short";
            SeedLap("RRRE", "BMW", "Test", key, 80, DateTime.UtcNow);
            if (json != null) File.WriteAllText(RaceRoomMapPath, json);
            var summary = CreateInitializedPlugin().SelectedTrackSummary;
            Assert.AreEqual(key, summary.TrackNameWithConfigDisplay);
            Assert.AreEqual("Test Track", summary.CircuitNameDisplay);
            Assert.AreEqual("Club-Short", summary.CircuitLayoutDisplay);
        }

        private string RaceRoomMapPath => Path.Combine(_tempDirectory, "PluginsData", "StatsPlus", "rrre_track_id_map.json");

        private void InstallRaceRoomMap()
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "PluginsData", "StatsPlus", "rrre_track_id_map.json");
            Assert.IsTrue(File.Exists(path), "Expected the bundled map at " + path);
            File.Copy(path, RaceRoomMapPath);
        }

        private StatsPlusPlugin CreateInitializedPlugin()
        {
            _plugin = new StatsPlusPlugin();
            _pluginManager = new TestPluginManager(_tempDirectory);
            _plugin.Init(_pluginManager);
            return _plugin;
        }

        private void SeedLap(string gameName, string carModel, string trackName, string trackNameWithConfig, double lapSeconds, DateTime timestampUtc, int lapNumber = 1, bool isValid = true)
        {
            string databasePath = Path.Combine(_tempDirectory, "PluginsData", "StatsPlus", "StatsPlus.laps.ldb");
            using (var repository = new StatsPlusLiteDbRepository(databasePath))
            {
                repository.Initialize();
                repository.AddLap(gameName, carModel, trackName, trackNameWithConfig, new RecordedLap
                {
                    LapNumber = lapNumber,
                    LapTimeSeconds = lapSeconds,
                    Sector1Seconds = 0.0,
                    Sector2Seconds = 0.0,
                    Sector3Seconds = lapSeconds,
                    IsValid = isValid,
                    TimestampUtc = timestampUtc
                });
            }
        }

        private static string[] TabHeaders(StatsPlusPlugin plugin)
        {
            return plugin.TopLevelTabs.Select(tab => tab.Header).ToArray();
        }

        private sealed class TestPluginManager : PluginManager
        {
            private readonly string _commonStorageRoot;

            public TestPluginManager(string tempDirectory)
            {
                _commonStorageRoot = Path.Combine(tempDirectory, "PluginsData", "Common");
            }

            public Dictionary<string, object> Properties { get; } = new Dictionary<string, object>();

            public override string GetCommonStoragePath(params string[] pathParts)
            {
                Directory.CreateDirectory(_commonStorageRoot);
                return Path.Combine(new[] { _commonStorageRoot }.Concat(pathParts ?? Array.Empty<string>()).ToArray());
            }

            public override string GetCommonStoragePath(bool create, params string[] pathParts)
            {
                return GetCommonStoragePath(pathParts);
            }

            public override void AddProperty<T>(string propertyName, Type ownerType, T initialValue, string unit = null)
            {
                Properties[propertyName] = initialValue;
            }

            public override void SetPropertyValue(string propertyName, Type ownerType, object value)
            {
                Properties[propertyName] = value;
            }
        }
    }
}
