using System;
using System.IO;
using System.Linq;
using GameReaderCommon;
using LiteDB;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SimHub.Plugins;

namespace StatsPlus.Tests
{
    [TestClass]
    public class StatsPlusPluginLapCaptureTests
    {
        private string _tempDirectory;
        private StatsPlusPlugin _plugin;
        private PluginManager _pluginManager;

        [TestInitialize]
        public void SetUp()
        {
            _tempDirectory = Path.Combine(Path.GetTempPath(), "StatsPlusPluginLapCaptureTests", Guid.NewGuid().ToString("N"));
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
        public void DataUpdate_StoresLatestKnownCarClassBeforeAnyLapIsRecorded()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;
            plugin.Settings.RecordLeMansUltimate = false;
            string databasePath = Path.Combine(_tempDirectory, "PluginsData", "StatsPlus", "StatsPlus.laps.ldb");

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, trackName: "", trackNameWithConfig: "", carClass: "Hypercar");
            Assert.AreEqual("Hypercar", ReadStoredCarClass(databasePath));

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, carClass: " ");
            Assert.AreEqual("Hypercar", ReadStoredCarClass(databasePath));

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, carClass: "Unknown class");
            Assert.AreEqual("Hypercar", ReadStoredCarClass(databasePath));

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, carClass: "LMH");
            Assert.AreEqual("LMH", ReadStoredCarClass(databasePath));
        }

        [TestMethod]
        public void DataUpdate_RecordsLapWhenCarClassStorageFails()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;
            plugin.Settings.EnableDebugLogging = true;
            plugin.Settings.GameDebugLogging["lmu"] = true;
            string storagePath = Path.Combine(_tempDirectory, "PluginsData", "StatsPlus");

            using (var database = new LiteDatabase(Path.Combine(storagePath, "StatsPlus.laps.ldb")))
            {
                // Force an observation write to fail while leaving lap storage available.
                var cars = database.GetCollection<CarDocument>("cars");
                cars.EnsureIndex(car => car.CarClass, unique: true);
                cars.Insert(new CarDocument
                {
                    GameName = "LMU",
                    NormalizedGameName = "lmu",
                    CarModel = "Toyota GR010 Hybrid",
                    NormalizedModelName = "TOYOTA GR010 HYBRID",
                    CarClass = "Hypercar"
                });
            }

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0);
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 90.0, carClass: "Hypercar");
            SendUpdate(plugin, pluginManager, 1, 1, 90.0, 90.0, carClass: "Hypercar");

            Assert.AreEqual(1, plugin.GameHistoryTabs.Sum(tab => tab.Tracks.Sum(track => track.LapCount)));
            Assert.IsTrue(plugin.IsTelemetryActive);
            string[] diagnostics = File.ReadAllLines(Path.Combine(storagePath, "StatsPlus.diagnostics.lmu.log"));
            Assert.AreEqual(1, diagnostics.Count(line => line.Contains("CAR OBSERVATION FAILED")));
        }

        [TestMethod]
        public void DataUpdate_DoesNotDuplicatePreviousLapTimeWhenLmuLastLapTimeLagsOneTick()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0);
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 90.0);
            SendUpdate(plugin, pluginManager, 1, 1, 90.0, 90.0);
            SendUpdate(plugin, pluginManager, 1, 2, 90.0, 90.0);
            SendUpdate(plugin, pluginManager, 2, 2, 90.0, 90.0);
            SendUpdate(plugin, pluginManager, 2, 2, 90.0, 88.0);

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();

            Assert.AreEqual(2, laps.Count);
            Assert.AreEqual(1, laps[0].LapNumber);
            Assert.AreEqual(90.0, laps[0].LapTimeSeconds, 0.0001);
            Assert.AreEqual(2, laps[1].LapNumber);
            Assert.AreEqual(88.0, laps[1].LapTimeSeconds, 0.0001);
        }

        [TestMethod]
        public void DataUpdate_DoesNotPromoteIncompleteInitialOutLapBoundaryIntoLapOne()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0);
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 0.0);
            SendUpdate(plugin, pluginManager, 1, 1, 0.0, 0.0);
            SendUpdate(plugin, pluginManager, 1, 2, 0.0, 76.9860, 28.773, 15.469);
            SendUpdate(plugin, pluginManager, 2, 2, 76.9860, 76.9860);
            SendUpdate(plugin, pluginManager, 2, 3, 76.9860, 72.0470, 25.866, 15.520);
            SendUpdate(plugin, pluginManager, 3, 3, 72.0470, 72.0470);

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}:{lap.Sector1Seconds:F3}:{lap.Sector2Seconds:F3}"));

            Assert.AreEqual(2, laps.Count, lapSummary);
            Assert.AreEqual(2, laps[0].LapNumber, lapSummary);
            Assert.AreEqual(76.9860, laps[0].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(28.773, laps[0].Sector1Seconds, 0.0001, lapSummary);
            Assert.AreEqual(15.469, laps[0].Sector2Seconds, 0.0001, lapSummary);
            Assert.AreEqual(3, laps[1].LapNumber, lapSummary);
            Assert.AreEqual(72.0470, laps[1].LapTimeSeconds, 0.0001, lapSummary);
        }

        [TestMethod]
        public void DataUpdate_RecordsAssettoCorsaLapWhenContextDropsOnLapBoundary()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 1, 90.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 2, 90.0, 90.0, gameName: "AssettoCorsa", carModel: string.Empty, trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 2, 2, 90.0, 88.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}"));

            Assert.AreEqual(2, laps.Count, lapSummary);
            Assert.AreEqual(1, laps[0].LapNumber, lapSummary);
            Assert.AreEqual(90.0, laps[0].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(2, laps[1].LapNumber, lapSummary);
            Assert.AreEqual(88.0, laps[1].LapTimeSeconds, 0.0001, lapSummary);
        }

        [TestMethod]
        public void DataUpdate_RecordsAssettoCorsaFirstLapWhenInitialLastLapTimeLagsOneTick()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 1, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 1, 0.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");

            Assert.AreEqual(1, plugin.GameHistoryTabs.Sum(tab => tab.Tracks.Sum(track => track.LapCount)));

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}"));

            Assert.AreEqual(1, laps.Count, lapSummary);
            Assert.AreEqual(1, laps[0].LapNumber, lapSummary);
            Assert.AreEqual(90.0, laps[0].LapTimeSeconds, 0.0001, lapSummary);
        }

        [TestMethod]
        public void DataUpdate_RecordsPendingAssettoCorsaLapWhenGameStopsAfterFinish()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 1, 90.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 2, 90.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 2, 2, 90.0, 88.0, gameRunning: false, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}"));

            Assert.AreEqual(2, laps.Count, lapSummary);
            Assert.AreEqual(1, laps[0].LapNumber, lapSummary);
            Assert.AreEqual(90.0, laps[0].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(2, laps[1].LapNumber, lapSummary);
            Assert.AreEqual(88.0, laps[1].LapTimeSeconds, 0.0001, lapSummary);
        }

        [TestMethod]
        public void DataUpdate_RecordsAssettoCorsaLapsWhenBoundaryLastLapTimeIsStableButNew()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 0, 1, 48.815, 48.815, gameName: "AssettoCorsa", carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 1, 1, 48.815, 48.815, gameName: "AssettoCorsa", carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 1, 2, 48.265, 48.265, gameName: "AssettoCorsa", carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 2, 2, 48.265, 48.265, gameName: "AssettoCorsa", carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}"));

            Assert.AreEqual(2, laps.Count, lapSummary);
            Assert.AreEqual(1, laps[0].LapNumber, lapSummary);
            Assert.AreEqual(48.815, laps[0].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(2, laps[1].LapNumber, lapSummary);
            Assert.AreEqual(48.265, laps[1].LapTimeSeconds, 0.0001, lapSummary);
        }

        [DataTestMethod]
        [DataRow("AssettoCorsa")]
        [DataRow("AssettoCorsaCompetizione")]
        [DataRow("AssettoCorsaEvo")]
        public void DataUpdate_RecordsAssettoFamilyBackToBackLapsWithSameTimeWhenSectorsChange(string gameName)
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: gameName, carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 0, 1, 48.815, 48.815, 28.500, 20.315, gameName: gameName, carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 1, 1, 48.815, 48.815, gameName: gameName, carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 1, 2, 48.815, 48.815, 27.000, 21.815, gameName: gameName, carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");
            SendUpdate(plugin, pluginManager, 2, 2, 48.815, 48.815, gameName: gameName, carModel: "GT Tornado V12", trackName: "ks_brands_hatch", trackNameWithConfig: "ks_brands_hatch-indy");

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.LapNumber).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}:{lap.Sector1Seconds:F3}:{lap.Sector2Seconds:F3}"));

            Assert.AreEqual(2, laps.Count, lapSummary);
            Assert.AreEqual(1, laps[0].LapNumber, lapSummary);
            Assert.AreEqual(48.815, laps[0].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(28.500, laps[0].Sector1Seconds, 0.0001, lapSummary);
            Assert.AreEqual(2, laps[1].LapNumber, lapSummary);
            Assert.AreEqual(48.815, laps[1].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(27.000, laps[1].Sector1Seconds, 0.0001, lapSummary);
        }

        [TestMethod]
        public void DataUpdate_DoesNotRecordRaceRoomStaleLastLapTimeAfterCompletedLapReset()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: "RRRE", carModel: "Mazda MX-5 CUP 2019 ND2", trackName: "Bathurst Circuit", trackNameWithConfig: "Bathurst Circuit-Mount Panorama");
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 0.0, 43.333, 48.828, gameName: "RRRE", carModel: "Mazda MX-5 CUP 2019 ND2", trackName: "Bathurst Circuit", trackNameWithConfig: "Bathurst Circuit-Mount Panorama");
            SendUpdate(plugin, pluginManager, 1, 1, 0.0, 156.604, gameName: "RRRE", carModel: "Mazda MX-5 CUP 2019 ND2", trackName: "Bathurst Circuit", trackNameWithConfig: "Bathurst Circuit-Mount Panorama");

            SendUpdate(plugin, pluginManager, 1, 0, 156.604, 0.0, gameName: "RRRE", carModel: "Mazda MX-5 CUP 2019 ND2", trackName: "Bathurst Circuit", trackNameWithConfig: "Bathurst Circuit-Mount Panorama");
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 156.604, gameName: "RRRE", carModel: "Mazda MX-5 CUP 2019 ND2", trackName: "Bathurst Circuit", trackNameWithConfig: "Bathurst Circuit-Mount Panorama");
            SendUpdate(plugin, pluginManager, 1, 1, 156.604, 156.604, gameName: "RRRE", carModel: "Mazda MX-5 CUP 2019 ND2", trackName: "Bathurst Circuit", trackNameWithConfig: "Bathurst Circuit-Mount Panorama");

            var summary = plugin.GameHistoryTabs.Single().Tracks.Single();
            plugin.SelectedTrackSummary = summary;

            var laps = plugin.SelectedTrackLaps.OrderBy(lap => lap.TimestampUtc).ToList();
            string lapSummary = string.Join(", ", laps.Select(lap => $"{lap.LapNumber}:{lap.LapTimeSeconds:F3}:{lap.Sector1Seconds:F3}:{lap.Sector2Seconds:F3}"));

            Assert.AreEqual(1, laps.Count, lapSummary);
            Assert.AreEqual(156.604, laps[0].LapTimeSeconds, 0.0001, lapSummary);
            Assert.AreEqual(43.333, laps[0].Sector1Seconds, 0.0001, lapSummary);
            Assert.AreEqual(48.828, laps[0].Sector2Seconds, 0.0001, lapSummary);
        }

        [TestMethod]
        public void DataUpdate_WritesStatsPlusDiagnosticLogForLapCaptureEvents()
        {
            var plugin = CreateInitializedPlugin();
            var pluginManager = _pluginManager;
            plugin.Settings.EnableDebugLogging = true;
            plugin.Settings.GameDebugLogging["assettocorsa"] = true;

            SendUpdate(plugin, pluginManager, 0, 0, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 0, 1, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 1, 0.0, 0.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");
            SendUpdate(plugin, pluginManager, 1, 1, 0.0, 90.0, gameName: "AssettoCorsa", carModel: "Mazda MX-5", trackName: "Spa", trackNameWithConfig: "Spa GP");

            string logPath = Path.Combine(_tempDirectory, "PluginsData", "StatsPlus", "StatsPlus.diagnostics.assettocorsa.log");
            Assert.IsTrue(File.Exists(logPath), logPath);
            Assert.IsFalse(File.Exists(Path.Combine(_tempDirectory, "PluginsData", "StatsPlus", "StatsPlus.diagnostics.log")));

            string log = File.ReadAllText(logPath);
            StringAssert.Contains(log, "CONTEXT SWITCH");
            StringAssert.Contains(log, "LAP BOUNDARY");
            StringAssert.Contains(log, "PENDING QUEUED");
            StringAssert.Contains(log, "PENDING WAIT");
            StringAssert.Contains(log, "PENDING SAVED");
            StringAssert.Contains(log, "game=AssettoCorsa");
            StringAssert.Contains(log, "lap=1");
        }

        [TestMethod]
        public void DataUpdate_ProjectMotorRacingRecordsDelayedLapOnlyOnce()
        {
            var plugin = CreateInitializedPlugin();
            SendUpdate(plugin, _pluginManager, 0, 0, 0, 0, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            SendUpdate(plugin, _pluginManager, 0, 1, 0, 0, 28, 31, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            Assert.AreEqual(0, plugin.SessionLapCount);
            SendUpdate(plugin, _pluginManager, 1, 1, 0, 90, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            SendUpdate(plugin, _pluginManager, 1, 1, 90, 90, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            Assert.AreEqual(1, plugin.SessionLapCount);
            Assert.AreEqual(90.0, plugin.AllTimeBestLapSeconds, 0.001);
            var tab = plugin.GameHistoryTabs.Single();
            Assert.AreEqual("ProjectMotorRacing", tab.GameName);
            plugin.SelectedTrackSummary = tab.Tracks.Single();
            var lap = plugin.SelectedTrackLaps.Single();
            Assert.AreEqual(28.0, lap.Sector1Seconds, 0.001);
            Assert.AreEqual(31.0, lap.Sector2Seconds, 0.001);
            Assert.AreEqual(31.0, lap.Sector3Seconds, 0.001);
            SendUpdate(plugin, _pluginManager, 1, 0, 90, 0, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            SendUpdate(plugin, _pluginManager, 0, 1, 0, 90, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            SendUpdate(plugin, _pluginManager, 1, 1, 90, 90, gameName: "ProjectMotorRacing", carModel: "Test Car", trackName: "Test Track", trackNameWithConfig: "Test Track-GP");
            Assert.AreEqual(1, plugin.SelectedTrackLaps.Count);
        }

        [TestMethod]
        public void DataUpdate_ProjectMotorRacingDisabledDoesNotRecordLap()
        {
            var plugin = CreateInitializedPlugin();
            plugin.Settings.RecordProjectMotorRacing = false;
            SendUpdate(plugin, _pluginManager, 0, 1, 0, 90, gameName: "Project Motor Racing");
            SendUpdate(plugin, _pluginManager, 1, 1, 90, 90, gameName: "Project Motor Racing");
            Assert.AreEqual(0, plugin.SessionLapCount);
            Assert.AreEqual(0, plugin.GameHistoryTabs.Count);
        }

        [TestMethod]
        public void DataUpdate_ProjectMotorRacingUsesLastCurrentLapSampleAtRollover()
        {
            var plugin = CreateInitializedPlugin();
            var before = CreateStatusData(0, 0, 28, 14, "A110 GT4", "Lime Rock Park", "Lime Rock Park-Road Course");
            var after = CreateStatusData(1, 0, 0, 0, "A110 GT4", "Lime Rock Park", "Lime Rock Park-Road Course");
            before.RawData = new PmrRaw { PlayerRaceState = new PmrState { m_currentLapTime = 57.41111f, m_currentSector = 2 } };
            after.RawData = new PmrRaw { PlayerRaceState = new PmrState { m_currentLapTime = 0.009535655f, m_currentSector = 0 } };
            var data = new GameData { GameRunning = true, GameName = "ProjectMotorRacing", OldData = before, NewData = before };
            plugin.DataUpdate(_pluginManager, ref data);
            data.NewData = after;
            plugin.DataUpdate(_pluginManager, ref data);
            data.OldData = after;
            plugin.DataUpdate(_pluginManager, ref data);
            Assert.AreEqual(1, plugin.SessionLapCount);
            Assert.AreEqual(57.41111, plugin.AllTimeBestLapSeconds, 0.001);
            plugin.DataUpdate(_pluginManager, ref data);
            Assert.AreEqual(1, plugin.SessionLapCount);
        }

        [TestMethod]
        public void ProjectMotorRacingEstimate_RequiresLapAndTimerRollover()
        {
            var profile = StatsPlusGameProfileRegistry.CreateDefault().Resolve("ProjectMotorRacing");
            var oldData = CreateStatusData(1, 0);
            var newData = CreateStatusData(0, 0);
            oldData.RawData = new PmrRaw { PlayerRaceState = new PmrState { m_currentLapTime = 57, m_currentSector = 2 } };
            newData.RawData = new PmrRaw { PlayerRaceState = new PmrState { m_currentLapTime = 0, m_currentSector = 0 } };
            var data = new GameData { OldData = oldData, NewData = newData };
            Assert.AreEqual(0.0, profile.GetBoundaryLapTimeEstimate(data));
            newData.CompletedLaps = 2;
            ((PmrRaw)newData.RawData).PlayerRaceState.m_currentSector = 2;
            Assert.AreEqual(0.0, profile.GetBoundaryLapTimeEstimate(data));
            ((PmrRaw)newData.RawData).PlayerRaceState.m_currentSector = 0;
            newData.LastLapTime = TimeSpan.FromSeconds(58);
            Assert.AreEqual(0.0, profile.GetBoundaryLapTimeEstimate(data));
        }

        private sealed class PmrRaw
        {
            public PmrState PlayerRaceState { get; set; }
        }

        private sealed class PmrState
        {
            public float m_currentLapTime;
            public int m_currentSector;
        }

        private static string ReadStoredCarClass(string databasePath)
        {
            using (var database = new LiteDatabase(databasePath))
            {
                Assert.AreEqual(0, database.GetCollection<LapDocument>("laps").Count());
                var cars = database.GetCollection<CarDocument>("cars").FindAll().ToArray();
                Assert.AreEqual(1, cars.Length, "Expected an observed car in storage before any lap was recorded.");
                Assert.AreEqual("LMU", cars[0].GameName);
                Assert.AreEqual("Ferrari 499P", cars[0].CarModel);
                return cars[0].CarClass;
            }
        }

        private static void SendUpdate(
            StatsPlusPlugin plugin,
            PluginManager pluginManager,
            int oldCompletedLaps,
            int newCompletedLaps,
            double oldLastLapSeconds,
            double newLastLapSeconds,
            double newSector1Seconds = 0.0,
            double newSector2Seconds = 0.0,
            bool gameRunning = true,
            string gameName = "LMU",
            string carModel = "Ferrari 499P",
            string trackName = "Le Mans",
            string trackNameWithConfig = "Le Mans - 24h",
            string carClass = "")
        {
            var gameData = new GameData
            {
                GameRunning = gameRunning,
                GameName = gameName,
                OldData = CreateStatusData(oldCompletedLaps, oldLastLapSeconds, carModel: carModel, trackName: trackName, trackNameWithConfig: trackNameWithConfig),
                NewData = CreateStatusData(newCompletedLaps, newLastLapSeconds, newSector1Seconds, newSector2Seconds, carModel, trackName, trackNameWithConfig)
            };

            gameData.NewData.CarClass = carClass;
            plugin.DataUpdate(pluginManager, ref gameData);
        }

        private StatsPlusPlugin CreateInitializedPlugin()
        {
            _plugin = new StatsPlusPlugin();
            _pluginManager = new TestPluginManager(_tempDirectory);
            _plugin.Init(_pluginManager);
            return _plugin;
        }

        private static TestStatusData CreateStatusData(
            int completedLaps,
            double lastLapSeconds,
            double sector1Seconds = 0.0,
            double sector2Seconds = 0.0,
            string carModel = "Ferrari 499P",
            string trackName = "Le Mans",
            string trackNameWithConfig = "Le Mans - 24h")
        {
            return new TestStatusData
            {
                CarModel = carModel,
                TrackName = trackName,
                TrackNameWithConfig = trackNameWithConfig,
                CompletedLaps = completedLaps,
                LastLapTime = lastLapSeconds > 0 ? TimeSpan.FromSeconds(lastLapSeconds) : TimeSpan.Zero,
                Sector1Time = sector1Seconds > 0 ? TimeSpan.FromSeconds(sector1Seconds) : (TimeSpan?)null,
                Sector2Time = sector2Seconds > 0 ? TimeSpan.FromSeconds(sector2Seconds) : (TimeSpan?)null,
                IsLapValid = true
            };
        }

        private sealed class TestStatusData : StatusDataBase
        {
            public object RawData { get; set; }
            public override object GetRawDataObject()
            {
                return RawData ?? new object();
            }
        }

        private sealed class TestPluginManager : PluginManager
        {
            private readonly string _commonStorageRoot;

            public TestPluginManager(string tempDirectory)
            {
                _commonStorageRoot = Path.Combine(tempDirectory, "PluginsData", "Common");
            }

            public override string GetCommonStoragePath(params string[] pathParts)
            {
                Directory.CreateDirectory(_commonStorageRoot);
                return Path.Combine(new[] { _commonStorageRoot }.Concat(pathParts ?? Array.Empty<string>()).ToArray());
            }

            public override string GetCommonStoragePath(bool create, params string[] pathParts)
            {
                return GetCommonStoragePath(pathParts);
            }
        }
    }
}
