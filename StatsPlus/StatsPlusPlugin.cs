using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameReaderCommon;
using Newtonsoft.Json;
using SimHub.Plugins;

namespace StatsPlus
{
    [PluginName("StatsPlus")]
    [PluginDescription("Records lap and sector times by game, car, and track.")]
    [PluginAuthor("StatsPlus")]
    public class StatsPlusPlugin : IPlugin, IDataPlugin, IWPFSettingsV2, INotifyPropertyChanged
    {
        private const string SettingsFileName = "StatsPlus.settings.json";
        private const string LiteDbDataFileName = "StatsPlus.laps.ldb";
        private const string DiagnosticLogFileName = "StatsPlus.diagnostics.log";
        private static readonly string Version = ResolvePluginVersion();

        private bool _hasLoggedDataError;
        private bool _hasLoggedCarObservationError;
        private string _settingsPath = string.Empty;
        private string _databasePath = string.Empty;
        private string _diagnosticLogPath = string.Empty;
        private string _acTrackMapPath = string.Empty;
        private StatsPlusLiteDbRepository _liteDbRepository;
        private readonly StatsPlusGameProfileRegistry _gameProfiles = StatsPlusGameProfileRegistry.CreateDefault();
        private Dictionary<string, string> _assettoCorsaTrackMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private double _sessionBestLapSeconds;
        private double _lastLapSeconds;
        private int _sessionLapCount;
        private double _lastSector1Seconds;
        private double _lastSector2Seconds;
        private double _lastSector3Seconds;
        private double _bestSector1Seconds;
        private double _bestSector2Seconds;
        private string _currentGameName = "No active game";
        private string _currentCarModel = "Unknown car";
        private string _currentTrackName = "Unknown track";
        private string _currentTrackNameWithConfig = "Unknown track variation";
        private string _dataStatus = "Waiting for telemetry";
        private bool _isTelemetryActive;
        private bool _pendingLapCapture;
        private int _pendingCompletedLapCount = -1;
        private double _pendingObservedLastLapSeconds = -1.0;
        private double _pendingLapTimeEstimate;
        private bool _pendingLastLapTimeNeedsRefresh;
        private bool _completedLapCountResetSinceLastSavedLap;
        private string _lastPendingWaitReason = string.Empty;
        private double _capturedSector1Seconds;
        private double _capturedSector2Seconds;
        private bool _capturedSector1;
        private bool _capturedSector2;
        private StoredTrackSummary _selectedTrackSummary;
        private RecordedLapView _selectedLap;
        private GameHistoryTab _selectedGameHistoryTab;
        private readonly StatsPlusHistoryTab _historyTab = new StatsPlusHistoryTab();
        private readonly StatsPlusSettingsTab _settingsTab = new StatsPlusSettingsTab();
        private object _selectedTopLevelTab;
        private ImageSource _pictureIcon;
        private readonly HashSet<string> _registeredPersonalBestProperties = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public event PropertyChangedEventHandler PropertyChanged;

        public PluginManager PluginManager { get; set; }

        public PluginSettings Settings { get; private set; } = new PluginSettings();

        public ImageSource PictureIcon => _pictureIcon ?? (_pictureIcon = CreatePictureIcon());

        public string LeftMenuTitle => "StatsPlus";

        public ObservableCollection<GameHistoryTab> GameHistoryTabs { get; } = new ObservableCollection<GameHistoryTab>();

        public ObservableCollection<object> TopLevelTabs { get; } = new ObservableCollection<object>();

        public ObservableCollection<GameDebugLoggingOption> GameDebugLoggingOptions { get; } = new ObservableCollection<GameDebugLoggingOption>();

        public ObservableCollection<GameSettingsOption> GameOptions { get; } = new ObservableCollection<GameSettingsOption>();

        public bool IsDebugLoggingEnabled
        {
            get => Settings.EnableDebugLogging;
            set
            {
                if (Settings.EnableDebugLogging == value)
                {
                    return;
                }

                Settings.EnableDebugLogging = value;
                OnPropertyChanged();
            }
        }

        public object SelectedTopLevelTab
        {
            get => _selectedTopLevelTab;
            set
            {
                if (ReferenceEquals(_selectedTopLevelTab, value))
                {
                    return;
                }

                _selectedTopLevelTab = value;
                OnPropertyChanged();
            }
        }

        public ObservableCollection<RecordedLapView> SelectedTrackLaps { get; } = new ObservableCollection<RecordedLapView>();

        public string DatabasePath => _databasePath;

        public string SelectedTrackCaption => SelectedTrackSummary == null
            ? "Select a track row above to inspect recorded laps."
            : $"{SelectedTrackSummary.GameName} / {SelectedTrackSummary.CarModelDisplay} / {SelectedTrackSummary.TrackNameWithConfigDisplay}";

        public bool HasSelectedLap => SelectedLap != null;

        public bool HasSelectedGameHistoryTab => SelectedGameHistoryTab != null;

        public bool HasNoStoredHistory => GameHistoryTabs.Count == 0;

        public string CurrentContext => $"{CurrentGameName} / {CurrentCarModel} / {GetDisplayTrackNameWithConfig(CurrentGameName, CurrentTrackNameWithConfig)}";

        public string CurrentGameName
        {
            get => _currentGameName;
            private set
            {
                if (_currentGameName == value)
                {
                    return;
                }

                _currentGameName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentContext));
            }
        }

        public string CurrentCarModel
        {
            get => _currentCarModel;
            private set
            {
                if (_currentCarModel == value)
                {
                    return;
                }

                _currentCarModel = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentContext));
            }
        }

        public string CurrentTrackName
        {
            get => _currentTrackName;
            private set
            {
                if (_currentTrackName == value)
                {
                    return;
                }

                _currentTrackName = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentContext));
            }
        }

        public string CurrentTrackNameWithConfig
        {
            get => _currentTrackNameWithConfig;
            private set
            {
                if (_currentTrackNameWithConfig == value)
                {
                    return;
                }

                _currentTrackNameWithConfig = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(CurrentContext));
            }
        }

        public string DataStatus
        {
            get => _dataStatus;
            private set
            {
                if (_dataStatus == value)
                {
                    return;
                }

                _dataStatus = value;
                OnPropertyChanged();
            }
        }

        public string LiveStatusLabel => IsTelemetryActive ? "Recording" : "Standby";

        public Brush StatusSectionForeground => IsTelemetryActive ? Brushes.LimeGreen : Brushes.Red;

        public string PluginVersionDisplay
        {
            get
            {
                string versionCore = Version.Split('+')[0].Split('-')[0];
                return System.Version.TryParse(versionCore, out System.Version parsedVersion)
                    ? $"{parsedVersion.Major}.{parsedVersion.Minor}.{parsedVersion.Build}"
                    : versionCore;
            }
        }

        public bool IsTelemetryActive
        {
            get => _isTelemetryActive;
            private set
            {
                if (_isTelemetryActive == value)
                {
                    return;
                }

                _isTelemetryActive = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(LiveStatusLabel));
                OnPropertyChanged(nameof(StatusSectionForeground));
            }
        }

        public double SessionBestLapSeconds
        {
            get => _sessionBestLapSeconds;
            private set
            {
                if (Math.Abs(_sessionBestLapSeconds - value) < 0.0001)
                {
                    return;
                }

                _sessionBestLapSeconds = value;
                OnPropertyChanged();
            }
        }

        public double LastLapSeconds
        {
            get => _lastLapSeconds;
            private set
            {
                if (Math.Abs(_lastLapSeconds - value) < 0.0001)
                {
                    return;
                }

                _lastLapSeconds = value;
                OnPropertyChanged();
            }
        }

        public int SessionLapCount
        {
            get => _sessionLapCount;
            private set
            {
                if (_sessionLapCount == value)
                {
                    return;
                }

                _sessionLapCount = value;
                OnPropertyChanged();
            }
        }

        public double LastSector1Seconds
        {
            get => _lastSector1Seconds;
            private set
            {
                if (Math.Abs(_lastSector1Seconds - value) < 0.0001)
                {
                    return;
                }

                _lastSector1Seconds = value;
                OnPropertyChanged();
            }
        }

        public double LastSector2Seconds
        {
            get => _lastSector2Seconds;
            private set
            {
                if (Math.Abs(_lastSector2Seconds - value) < 0.0001)
                {
                    return;
                }

                _lastSector2Seconds = value;
                OnPropertyChanged();
            }
        }

        public double LastSector3Seconds
        {
            get => _lastSector3Seconds;
            private set
            {
                if (Math.Abs(_lastSector3Seconds - value) < 0.0001)
                {
                    return;
                }

                _lastSector3Seconds = value;
                OnPropertyChanged();
            }
        }

        public double AllTimeBestLapSeconds { get; private set; }

        public StoredTrackSummary SelectedTrackSummary
        {
            get => _selectedTrackSummary;
            set
            {
                if (ReferenceEquals(_selectedTrackSummary, value))
                {
                    return;
                }

                _selectedTrackSummary = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(SelectedTrackCaption));
                LoadSelectedTrackLaps();
            }
        }

        public RecordedLapView SelectedLap
        {
            get => _selectedLap;
            set
            {
                if (ReferenceEquals(_selectedLap, value))
                {
                    return;
                }

                _selectedLap = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedLap));
            }
        }

        public GameHistoryTab SelectedGameHistoryTab
        {
            get => _selectedGameHistoryTab;
            set
            {
                if (ReferenceEquals(_selectedGameHistoryTab, value))
                {
                    return;
                }

                _selectedGameHistoryTab = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(HasSelectedGameHistoryTab));
            }
        }

        public void Init(PluginManager pluginManager)
        {
            PluginManager = pluginManager;
            InitializeStoragePaths(pluginManager);
            _acTrackMapPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ac_track_id_map.json");
            Settings = LoadSettings();
            EnsureDefaultGameDebugLoggingSettings();
            RefreshGameDebugLoggingOptions();
            RefreshGameOptions();
            _assettoCorsaTrackMap = LoadAssettoCorsaTrackMap();
            InitializeDatabase();

            pluginManager.AddProperty("StatsPlus.Version", GetType(), Version);
            pluginManager.AddProperty("StatsPlus.Enabled", GetType(), Settings.EnablePlugin);
            pluginManager.AddProperty("StatsPlus.Label", GetType(), Settings.CustomLabel);
            pluginManager.AddProperty("StatsPlus.GameName", GetType(), string.Empty);
            pluginManager.AddProperty("StatsPlus.TrackName", GetType(), string.Empty);
            pluginManager.AddProperty("StatsPlus.CarModel", GetType(), string.Empty);
            pluginManager.AddProperty("StatsPlus.SpeedKmh", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.IsGameRunning", GetType(), false);
            pluginManager.AddProperty("StatsPlus.LastLapTime", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.SessionBestLapTime", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.AllTimeBestLapTime", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.SessionLapCount", GetType(), 0);
            pluginManager.AddProperty("StatsPlus.LastSector1Time", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.LastSector2Time", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.LastSector3Time", GetType(), 0.0);
            pluginManager.AddProperty("StatsPlus.DataFilePath", GetType(), _databasePath);

            RefreshPersonalBestProperties(pluginManager);
            RefreshStoredTrackSummaries();
            SimHub.Logging.Current.Info($"StatsPlus v{Version} - Initialised");
        }

        public void DataUpdate(PluginManager pluginManager, ref GameData data)
        {
            try
            {
                pluginManager.SetPropertyValue("StatsPlus.Enabled", GetType(), Settings.EnablePlugin);
                pluginManager.SetPropertyValue("StatsPlus.Label", GetType(), Settings.CustomLabel);
                pluginManager.SetPropertyValue("StatsPlus.IsGameRunning", GetType(), data.GameRunning);
                pluginManager.SetPropertyValue("StatsPlus.DataFilePath", GetType(), _databasePath);

                if (!Settings.EnablePlugin || !data.GameRunning || data.NewData == null)
                {
                    if (Settings.EnablePlugin && !data.GameRunning && data.NewData != null)
                    {
                        WriteDiagnosticLog(
                            data.GameName,
                            "STOP FLUSH",
                            $"pending={_pendingLapCapture} pendingLap={_pendingCompletedLapCount} completed={data.NewData.CompletedLaps} lastLap={FormatTimeSpanSeconds(data.NewData.LastLapTime)} contextReady={HasCurrentRecordingContext()} context=\"{CurrentContext}\"");
                        FinalizePendingLapWithCurrentContext(pluginManager, data);
                    }

                    DataStatus = !Settings.EnablePlugin ? "Plugin disabled" : "Waiting for telemetry";
                    IsTelemetryActive = false;
                    ClearLiveTelemetryProperties(pluginManager);
                    _hasLoggedDataError = false;
                    _hasLoggedCarObservationError = false;
                    return;
                }

                ObserveCar(data);

                if (string.IsNullOrWhiteSpace(data.GameName)
                    || string.IsNullOrWhiteSpace(data.NewData.CarModel)
                    || (string.IsNullOrWhiteSpace(data.NewData.TrackName) &&
                        string.IsNullOrWhiteSpace(data.NewData.TrackNameWithConfig)))
                {
                    if (data.OldData != null &&
                        data.NewData.CompletedLaps != data.OldData.CompletedLaps)
                    {
                        WriteDiagnosticLog(
                            data.GameName,
                            "CONTEXT MISSING",
                            $"game=\"{data.GameName}\" car=\"{data.NewData.CarModel}\" track=\"{data.NewData.TrackName}\" oldCompleted={data.OldData.CompletedLaps} newCompleted={data.NewData.CompletedLaps} newLastLap={FormatTimeSpanSeconds(data.NewData.LastLapTime)} currentContextReady={HasCurrentRecordingContext()} currentContext=\"{CurrentContext}\"");
                    }

                    if (HasCurrentRecordingContext())
                    {
                        QueueLapCaptureIfNeeded(data);
                    }

                    DataStatus = "Waiting for game, car, and track context";
                    IsTelemetryActive = false;
                    ClearLiveTelemetryProperties(pluginManager);
                    _hasLoggedDataError = false;
                    return;
                }

                string gameName = NormalizeContextValue(data.GameName, "Unknown Game");
                if (!IsGameRecordingEnabled(gameName))
                {
                    DataStatus = $"Recording disabled for {gameName}";
                    IsTelemetryActive = false;
                    ClearLiveTelemetryProperties(pluginManager);
                    _hasLoggedDataError = false;
                    return;
                }

                if (!HasLapRepository)
                {
                    DataStatus = "Lap storage unavailable";
                    IsTelemetryActive = false;
                    ClearLiveTelemetryProperties(pluginManager);
                    _hasLoggedDataError = false;
                    return;
                }

                string carModel = NormalizeContextValue(data.NewData.CarModel, "Unknown Car");
                string trackNameFallback = NormalizeContextValue(data.NewData.TrackNameWithConfig, "Unknown Track");
                string trackName = NormalizeContextValue(data.NewData.TrackName, trackNameFallback);
                string trackNameWithConfig = NormalizeContextValue(data.NewData.TrackNameWithConfig, trackName);

                if (!IsSameContext(gameName, carModel, trackName, trackNameWithConfig))
                {
                    SwitchContext(gameName, carModel, trackName, trackNameWithConfig, pluginManager);
                }

                pluginManager.SetPropertyValue("StatsPlus.SpeedKmh", GetType(), data.NewData.SpeedKmh);

                if (Settings.PublishTrackInfo)
                {
                    pluginManager.SetPropertyValue("StatsPlus.GameName", GetType(), gameName);
                    pluginManager.SetPropertyValue("StatsPlus.TrackName", GetType(), GetDisplayTrackNameWithConfig(gameName, trackNameWithConfig));
                    pluginManager.SetPropertyValue("StatsPlus.CarModel", GetType(), carModel);
                }

                CaptureSectorData(data);
                FinalizePendingLapIfReady(pluginManager, data, gameName, carModel, trackName, trackNameWithConfig);
                QueueLapCaptureIfNeeded(data);
                PublishLapProperties(pluginManager);

                IsTelemetryActive = true;
                DataStatus = "Recording telemetry";
                _hasLoggedDataError = false;
            }
            catch (Exception ex)
            {
                IsTelemetryActive = false;
                DataStatus = "Waiting for telemetry";
                if (_hasLoggedDataError)
                {
                    return;
                }

                SimHub.Logging.Current.Error($"StatsPlus - DataUpdate error: {ex}");
                _hasLoggedDataError = true;
            }
        }

        public void End(PluginManager pluginManager)
        {
            _liteDbRepository?.Dispose();
            _liteDbRepository = null;
            BackupDatabaseFile();
            SaveSettings();
            SimHub.Logging.Current.Info("StatsPlus - Shutting down");
        }

        public Control GetWPFSettingsControl(PluginManager pluginManager)
        {
            return new SettingsControl(this)
            {
                DataContext = this
            };
        }

        public System.Windows.Forms.Control GetSettingsControl(PluginManager pluginManager)
        {
            return null;
        }

        private bool HasLapRepository => _liteDbRepository != null;

        private void ObserveCar(GameData data)
        {
            try
            {
                _liteDbRepository?.ObserveCar(data.GameName, data.NewData.CarModel, data.NewData.CarClass);
            }
            catch (Exception ex)
            {
                if (_hasLoggedCarObservationError)
                {
                    return;
                }

                _hasLoggedCarObservationError = true;
                SimHub.Logging.Current.Warn($"StatsPlus - Failed to store car class: {ex.Message}");
                WriteDiagnosticLog(data.GameName, "CAR OBSERVATION FAILED", ex.Message);
            }
        }

        internal static string GetStatsPlusStorageRoot(string commonStorageRoot)
        {
            if (string.IsNullOrWhiteSpace(commonStorageRoot))
            {
                return Path.Combine("PluginsData", "StatsPlus");
            }

            string trimmedPath = commonStorageRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string pluginsDataRoot = Directory.GetParent(trimmedPath)?.FullName ?? trimmedPath;
            return Path.Combine(pluginsDataRoot, "StatsPlus");
        }

        internal static void MigrateFileIfNeeded(string targetPath, params string[] candidatePaths)
        {
            if (string.IsNullOrWhiteSpace(targetPath) || File.Exists(targetPath) || candidatePaths == null)
            {
                return;
            }

            string directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            foreach (string candidatePath in candidatePaths)
            {
                if (string.IsNullOrWhiteSpace(candidatePath) || !File.Exists(candidatePath))
                {
                    continue;
                }

                File.Move(candidatePath, targetPath);
                return;
            }
        }

        internal static void BackupFileIfPresent(string sourcePath, string backupPath)
        {
            if (string.IsNullOrWhiteSpace(sourcePath) ||
                string.IsNullOrWhiteSpace(backupPath) ||
                !File.Exists(sourcePath))
            {
                return;
            }

            string directory = Path.GetDirectoryName(backupPath);
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }

            File.Copy(sourcePath, backupPath, overwrite: true);
        }

        private void InitializeDatabase()
        {
            try
            {
                _liteDbRepository = new StatsPlusLiteDbRepository(_databasePath);
                _liteDbRepository.Initialize();
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Error($"StatsPlus - Failed to initialize LiteDB database: {ex}");
                _liteDbRepository?.Dispose();
                _liteDbRepository = null;
                DataStatus = "Lap storage unavailable";
                IsTelemetryActive = false;
            }
        }

        private void InitializeStoragePaths(PluginManager pluginManager)
        {
            string commonSettingsPath = pluginManager.GetCommonStoragePath(SettingsFileName);
            string commonStorageRoot = Path.GetDirectoryName(commonSettingsPath) ?? string.Empty;
            string statsPlusStorageRoot = GetStatsPlusStorageRoot(commonStorageRoot);
            string commonStatsPlusStorageRoot = Path.Combine(commonStorageRoot, "StatsPlus");

            _settingsPath = Path.Combine(statsPlusStorageRoot, SettingsFileName);
            _databasePath = Path.Combine(statsPlusStorageRoot, LiteDbDataFileName);
            _diagnosticLogPath = Path.Combine(statsPlusStorageRoot, DiagnosticLogFileName);

            TryMigrateStorageFile(
                _settingsPath,
                Path.Combine(commonStatsPlusStorageRoot, SettingsFileName),
                commonSettingsPath);
            TryMigrateStorageFile(
                _databasePath,
                Path.Combine(commonStatsPlusStorageRoot, LiteDbDataFileName),
                pluginManager.GetCommonStoragePath(LiteDbDataFileName));
        }

        private void TryMigrateStorageFile(string targetPath, params string[] candidatePaths)
        {
            try
            {
                MigrateFileIfNeeded(targetPath, candidatePaths);
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"StatsPlus - Failed to migrate storage file to {targetPath}: {ex.Message}");
            }
        }

        private void BackupDatabaseFile()
        {
            try
            {
                BackupFileIfPresent(_databasePath, _databasePath + ".bak");
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"StatsPlus - Failed to back up database: {ex.Message}");
            }
        }

        private bool ShouldWriteDiagnosticLog(string gameName)
        {
            if (!Settings.EnableDebugLogging)
            {
                return false;
            }

            string settingsKey = GetDebugLoggingSettingsKey(gameName);
            if (string.IsNullOrWhiteSpace(settingsKey))
            {
                return false;
            }

            if (Settings.GameDebugLogging == null)
            {
                Settings.GameDebugLogging = new Dictionary<string, bool>();
            }

            if (!Settings.GameDebugLogging.TryGetValue(settingsKey, out bool isEnabled))
            {
                Settings.GameDebugLogging[settingsKey] = false;
                return false;
            }

            return isEnabled;
        }

        private string GetDiagnosticLogPath(string gameName)
        {
            if (string.IsNullOrWhiteSpace(_diagnosticLogPath))
            {
                return string.Empty;
            }

            string settingsKey = GetDebugLoggingSettingsKey(gameName);
            if (string.IsNullOrWhiteSpace(settingsKey))
            {
                return string.Empty;
            }

            string directory = Path.GetDirectoryName(_diagnosticLogPath);
            string fileNameWithoutExtension = Path.GetFileNameWithoutExtension(_diagnosticLogPath);
            string extension = Path.GetExtension(_diagnosticLogPath);
            return Path.Combine(directory ?? string.Empty, $"{fileNameWithoutExtension}.{settingsKey}{extension}");
        }

        private void WriteDiagnosticLog(string gameName, string eventName, string detail)
        {
            if (!ShouldWriteDiagnosticLog(gameName))
            {
                return;
            }

            string diagnosticLogPath = GetDiagnosticLogPath(gameName);
            if (string.IsNullOrWhiteSpace(diagnosticLogPath))
            {
                return;
            }

            try
            {
                string directory = Path.GetDirectoryName(diagnosticLogPath);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                string line = string.Format(
                    CultureInfo.InvariantCulture,
                    "[{0:O}] {1} {2}{3}",
                    DateTime.UtcNow,
                    eventName,
                    detail ?? string.Empty,
                    Environment.NewLine);
                File.AppendAllText(diagnosticLogPath, line, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"StatsPlus - Failed to write diagnostic log: {ex.Message}");
            }
        }

        private static string FormatSeconds(double seconds)
        {
            return seconds > 0
                ? seconds.ToString("0.000", CultureInfo.InvariantCulture)
                : "none";
        }

        private static string FormatTimeSpanSeconds(TimeSpan? value)
        {
            return value.HasValue
                ? FormatSeconds(value.Value.TotalSeconds)
                : "none";
        }

        private PluginSettings LoadSettings()
        {
            try
            {
                if (!File.Exists(_settingsPath))
                {
                    return new PluginSettings();
                }

                var json = File.ReadAllText(_settingsPath, Encoding.UTF8);
                var settings = JsonConvert.DeserializeObject<PluginSettings>(json);
                return settings ?? new PluginSettings();
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"StatsPlus - Failed to load settings, using defaults: {ex.Message}");
                return new PluginSettings();
            }
        }

        internal void ResetSettings()
        {
            Settings.Reset();
            EnsureDefaultGameDebugLoggingSettings();
            RefreshGameDebugLoggingOptions();
            RefreshGameOptions();
            OnPropertyChanged(nameof(IsDebugLoggingEnabled));
            SaveSettings();
        }

        internal void RefreshStoredTrackSummaries()
        {
            List<StoredTrackSummary> summaries = BuildTrackSummaries()
                .OrderBy(summary => summary.GameName)
                .ThenBy(summary => summary.CarModel)
                .ThenBy(summary => summary.TrackName)
                .ToList();

            List<GameHistoryTab> tabs = summaries
                .GroupBy(summary => summary.GameName)
                .Select(group => new GameHistoryTab
                {
                    GameName = group.Key,
                    Tracks = group
                        .OrderBy(summary => summary.CarModel)
                        .ThenBy(summary => summary.TrackName)
                        .ThenBy(summary => summary.TrackNameWithConfig)
                        .ToList()
                })
                .OrderBy(tab => tab.GameName)
                .ToList();

            void Apply()
            {
                object previousSelectedTopLevelTab = SelectedTopLevelTab;
                string previousSelectedGameName = SelectedGameHistoryTab?.GameName;
                string selectedGame = SelectedTrackSummary?.GameName;
                string selectedCar = SelectedTrackSummary?.CarModel;
                string selectedTrackConfig = SelectedTrackSummary?.TrackNameWithConfig;
                Dictionary<string, GameHistoryTab> previousTabs = GameHistoryTabs
                    .ToDictionary(tab => tab.GameName, StringComparer.OrdinalIgnoreCase);

                GameHistoryTabs.Clear();
                TopLevelTabs.Clear();
                TopLevelTabs.Add(_historyTab);
                TopLevelTabs.Add(_settingsTab);

                foreach (GameHistoryTab tab in tabs)
                {
                    if (previousTabs.TryGetValue(tab.GameName, out GameHistoryTab previousTab))
                    {
                        tab.RestoreSearchState(previousTab.SearchText, previousTab.SelectedSearchField);
                    }

                    tab.FilterChanged += GameHistoryTab_FilterChanged;
                    GameHistoryTabs.Add(tab);
                }

                OnPropertyChanged(nameof(HasNoStoredHistory));

                SelectedTopLevelTab = ResolveSelectedTopLevelTab(previousSelectedTopLevelTab, _historyTab, _settingsTab);
                SelectedGameHistoryTab = tabs.FirstOrDefault(tab =>
                    string.Equals(tab.GameName, previousSelectedGameName, StringComparison.OrdinalIgnoreCase)) ??
                    tabs.FirstOrDefault();

                GameHistoryTab selectedSummaryTab = tabs.FirstOrDefault(tab =>
                    string.Equals(tab.GameName, selectedGame, StringComparison.OrdinalIgnoreCase));
                SelectedTrackSummary = selectedSummaryTab?.FilteredTracks.FirstOrDefault(summary =>
                    string.Equals(summary.CarModel, selectedCar, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(summary.TrackNameWithConfig, selectedTrackConfig, StringComparison.OrdinalIgnoreCase));
            }

            if (Application.Current?.Dispatcher != null && !Application.Current.Dispatcher.CheckAccess())
            {
                Application.Current.Dispatcher.BeginInvoke((Action)Apply);
            }
            else
            {
                Apply();
            }
        }

        internal void SaveSettings()
        {
            try
            {
                var directory = Path.GetDirectoryName(_settingsPath);
                if (!string.IsNullOrEmpty(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                var json = JsonConvert.SerializeObject(Settings, Formatting.Indented);
                File.WriteAllText(_settingsPath, json, Encoding.UTF8);
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Error($"StatsPlus - Failed to save settings: {ex.Message}");
            }
        }

        internal void ToggleSelectedLapValidity()
        {
            if (SelectedLap == null)
            {
                return;
            }

            SetLapValidity(SelectedLap, !SelectedLap.IsValid);
        }

        internal void SetLapValidity(RecordedLapView lap, bool isValid)
        {
            if (lap == null)
            {
                return;
            }

            if (HasLapRepository)
            {
                _liteDbRepository.SetLapValidity(lap.LapId, isValid);
            }

            RefreshPersonalBestProperties(PluginManager);
            RefreshStoredTrackSummaries();
            LoadSelectedTrackLaps(lap.TimestampUtc);

            if (IsSameContext(lap.GameName, lap.CarModel, lap.TrackName, lap.TrackNameWithConfig))
            {
                AllTimeBestLapSeconds = GetBestLapSeconds(lap.GameName, lap.CarModel, lap.TrackNameWithConfig);
                OnPropertyChanged(nameof(AllTimeBestLapSeconds));
            }
        }

        internal void ClearSelectedGameData()
        {
            if (SelectedGameHistoryTab == null)
            {
                return;
            }

            ClearGameData(SelectedGameHistoryTab.GameName);
        }

        internal void ClearGameData(string gameName)
        {
            if (string.IsNullOrWhiteSpace(gameName))
            {
                return;
            }

            if (HasLapRepository)
            {
                _liteDbRepository.DeleteGameData(gameName);
            }

            if (string.Equals(
                StatsPlusGameName.Normalize(CurrentGameName),
                StatsPlusGameName.Normalize(gameName),
                StringComparison.OrdinalIgnoreCase))
            {
                SessionLapCount = 0;
                SessionBestLapSeconds = 0.0;
                LastLapSeconds = 0.0;
                LastSector1Seconds = 0.0;
                LastSector2Seconds = 0.0;
                LastSector3Seconds = 0.0;
                AllTimeBestLapSeconds = 0.0;
                OnPropertyChanged(nameof(AllTimeBestLapSeconds));
                DataStatus = $"Cleared stored data for {gameName}";
            }

            SelectedLap = null;
            SelectedTrackSummary = null;
            RefreshPersonalBestProperties(PluginManager);
            RefreshStoredTrackSummaries();
        }

        internal void ClearAllData()
        {
            if (HasLapRepository)
            {
                _liteDbRepository.ClearAllData();
            }

            SessionLapCount = 0;
            SessionBestLapSeconds = 0.0;
            LastLapSeconds = 0.0;
            LastSector1Seconds = 0.0;
            LastSector2Seconds = 0.0;
            LastSector3Seconds = 0.0;
            AllTimeBestLapSeconds = 0.0;
            OnPropertyChanged(nameof(AllTimeBestLapSeconds));
            DataStatus = "Cleared all stored data";

            SelectedLap = null;
            SelectedTrackSummary = null;
            SelectedGameHistoryTab = null;
            RefreshPersonalBestProperties(PluginManager);
            RefreshStoredTrackSummaries();
        }

        private Dictionary<string, string> LoadAssettoCorsaTrackMap()
        {
            try
            {
                if (!File.Exists(_acTrackMapPath))
                {
                    return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                }

                string json = File.ReadAllText(_acTrackMapPath, Encoding.UTF8);
                Dictionary<string, string> map = JsonConvert.DeserializeObject<Dictionary<string, string>>(json);
                return map ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex)
            {
                SimHub.Logging.Current.Warn($"StatsPlus - Failed to load AC track map: {ex.Message}");
                return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            }
        }

        private void SwitchContext(string gameName, string carModel, string trackName, string trackNameWithConfig, PluginManager pluginManager)
        {
            WriteDiagnosticLog(
                gameName,
                "CONTEXT SWITCH",
                $"from=\"{CurrentContext}\" toGame={gameName} toCar=\"{carModel}\" toTrack=\"{trackName}\" toTrackConfig=\"{trackNameWithConfig}\" pending={_pendingLapCapture} pendingLap={_pendingCompletedLapCount}");

            CurrentGameName = gameName;
            CurrentCarModel = carModel;
            CurrentTrackName = trackName;
            CurrentTrackNameWithConfig = trackNameWithConfig;
            SessionLapCount = 0;
            SessionBestLapSeconds = 0.0;
            LastLapSeconds = 0.0;
            LastSector1Seconds = 0.0;
            LastSector2Seconds = 0.0;
            LastSector3Seconds = 0.0;
            _capturedSector1Seconds = 0.0;
            _capturedSector2Seconds = 0.0;
            _capturedSector1 = false;
            _capturedSector2 = false;
            _pendingLapCapture = false;
            _pendingCompletedLapCount = -1;
            _completedLapCountResetSinceLastSavedLap = false;
            _lastPendingWaitReason = string.Empty;
            _bestSector1Seconds = 0.0;
            _bestSector2Seconds = 0.0;
            AllTimeBestLapSeconds = GetBestLapSeconds(gameName, carModel, trackNameWithConfig);
            DataStatus = $"Recording {CurrentContext}";
            OnPropertyChanged(nameof(AllTimeBestLapSeconds));
            PublishLapProperties(pluginManager);
        }

        private bool IsSameContext(string gameName, string carModel, string trackName, string trackNameWithConfig)
        {
            return string.Equals(CurrentGameName, gameName, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(CurrentCarModel, carModel, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(CurrentTrackName, trackName, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(CurrentTrackNameWithConfig, trackNameWithConfig, StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeContextValue(string value, string fallback)
        {
            return string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
        }

        private bool HasCurrentRecordingContext()
        {
            return !string.Equals(CurrentGameName, "No active game", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(CurrentCarModel, "Unknown car", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(CurrentTrackName, "Unknown track", StringComparison.OrdinalIgnoreCase)
                && !string.Equals(CurrentTrackNameWithConfig, "Unknown track variation", StringComparison.OrdinalIgnoreCase);
        }

        private void FinalizePendingLapWithCurrentContext(PluginManager pluginManager, GameData data)
        {
            if (!HasLapRepository || !HasCurrentRecordingContext())
            {
                return;
            }

            CaptureSectorData(data);
            FinalizePendingLapIfReady(
                pluginManager,
                data,
                CurrentGameName,
                CurrentCarModel,
                CurrentTrackName,
                CurrentTrackNameWithConfig);
        }

        private void CaptureSectorData(GameData data)
        {
            if (data.NewData == null)
            {
                return;
            }

            double sector1 = ToSeconds(data.NewData.Sector1Time);
            double sector2 = ToSeconds(data.NewData.Sector2Time);

            if (sector1 > 0)
            {
                _capturedSector1Seconds = sector1;
                _capturedSector1 = true;
            }

            if (sector2 > 0)
            {
                _capturedSector2Seconds = sector2;
                _capturedSector2 = true;
            }
        }

        private void QueueLapCaptureIfNeeded(GameData data)
        {
            if (data.NewData == null || data.OldData == null)
            {
                return;
            }

            if (data.NewData.CompletedLaps < data.OldData.CompletedLaps)
            {
                _completedLapCountResetSinceLastSavedLap = true;
                ClearPendingLapCapture(
                    $"completed-lap-count-reset oldCompleted={data.OldData.CompletedLaps} newCompleted={data.NewData.CompletedLaps}");
                _capturedSector1Seconds = 0.0;
                _capturedSector2Seconds = 0.0;
                _capturedSector1 = false;
                _capturedSector2 = false;
                return;
            }

            if (data.NewData.CompletedLaps != data.OldData.CompletedLaps && data.NewData.CompletedLaps >= 1)
            {
                WriteDiagnosticLog(
                    data.GameName,
                    "LAP BOUNDARY",
                    $"game={data.GameName} oldCompleted={data.OldData.CompletedLaps} newCompleted={data.NewData.CompletedLaps} oldLastLap={FormatTimeSpanSeconds(data.OldData.LastLapTime)} newLastLap={FormatTimeSpanSeconds(data.NewData.LastLapTime)} gameRunning={data.GameRunning} isValid={data.NewData.IsLapValid} car=\"{data.NewData.CarModel}\" track=\"{data.NewData.TrackName}\" trackConfig=\"{data.NewData.TrackNameWithConfig}\" pendingBefore={_pendingLapCapture} pendingLapBefore={_pendingCompletedLapCount}");

                if (ShouldWriteDiagnosticLog(data.GameName))
                {
                    IStatsPlusGameProfile diagnosticProfile = _gameProfiles.Resolve(data.GameName);
                    string oldDiagnostics = diagnosticProfile.GetLapDiagnostics(data.OldData);
                    string newDiagnostics = diagnosticProfile.GetLapDiagnostics(data.NewData);
                    if (!string.IsNullOrEmpty(oldDiagnostics) || !string.IsNullOrEmpty(newDiagnostics))
                    {
                        WriteDiagnosticLog(data.GameName, "LAP TELEMETRY", $"old=[{oldDiagnostics}] new=[{newDiagnostics}]");
                    }
                }

                _pendingLapCapture = true;
                _pendingCompletedLapCount = data.NewData.CompletedLaps;
                _pendingObservedLastLapSeconds = ToSeconds(data.NewData.LastLapTime);
                double previousLastLapSeconds = ToSeconds(data.OldData.LastLapTime);
                IStatsPlusGameProfile profile = _gameProfiles.Resolve(data.GameName);
                _pendingLapTimeEstimate = profile.GetBoundaryLapTimeEstimate(data);
                bool hasProfileSectorEvidence =
                    profile.UsesCapturedSectorsAsLapBoundaryEvidence &&
                    (_capturedSector1 || _capturedSector2);
                bool hasAnySectorEvidence = _capturedSector1 || _capturedSector2;
                bool hasStaleLastLapTimeAfterReset =
                    _completedLapCountResetSinceLastSavedLap &&
                    LastLapSeconds > 0 &&
                    AreClose(_pendingObservedLastLapSeconds, LastLapSeconds) &&
                    !hasAnySectorEvidence;
                _pendingLastLapTimeNeedsRefresh = _pendingObservedLastLapSeconds <= 0 ||
                    hasStaleLastLapTimeAfterReset ||
                    (AreClose(_pendingObservedLastLapSeconds, previousLastLapSeconds) &&
                     LastLapSeconds > 0 &&
                     AreClose(_pendingObservedLastLapSeconds, LastLapSeconds) &&
                     !hasProfileSectorEvidence);
                _lastPendingWaitReason = string.Empty;

                WriteDiagnosticLog(
                    CurrentGameName,
                    "PENDING QUEUED",
                    $"lap={_pendingCompletedLapCount} observedLastLap={FormatSeconds(_pendingObservedLastLapSeconds)} previousLastLap={FormatSeconds(previousLastLapSeconds)} needsRefresh={_pendingLastLapTimeNeedsRefresh} context=\"{CurrentContext}\"");
            }
        }

        private void FinalizePendingLapIfReady(PluginManager pluginManager, GameData data, string gameName, string carModel, string trackName, string trackNameWithConfig)
        {
            if (!_pendingLapCapture || data.NewData == null)
            {
                return;
            }

            if (data.OldData != null &&
                data.NewData.CompletedLaps != data.OldData.CompletedLaps &&
                data.NewData.CompletedLaps > _pendingCompletedLapCount &&
                _pendingLastLapTimeNeedsRefresh &&
                _pendingObservedLastLapSeconds <= 0)
            {
                ClearPendingLapCapture(
                    $"new-boundary-before-time newCompleted={data.NewData.CompletedLaps} oldCompleted={data.OldData.CompletedLaps}");
                return;
            }

            double lapTime = ToSeconds(data.NewData.LastLapTime);
            if (lapTime <= 0 && _pendingLapTimeEstimate > 0)
            {
                lapTime = _pendingLapTimeEstimate;
                _pendingLastLapTimeNeedsRefresh = false;
            }
            if (lapTime <= 0)
            {
                LogPendingWait("no-last-lap-time", data);
                return;
            }

            if (_pendingLastLapTimeNeedsRefresh && AreClose(lapTime, _pendingObservedLastLapSeconds))
            {
                LogPendingWait("last-lap-time-same-as-baseline", data);
                return;
            }

            if (_pendingLastLapTimeNeedsRefresh &&
                _pendingObservedLastLapSeconds <= 0 &&
                !_capturedSector1 &&
                !_capturedSector2 &&
                LastLapSeconds > 0 &&
                AreClose(lapTime, LastLapSeconds))
            {
                LogPendingWait("suspected-stale-previous-lap-time", data);
                return;
            }

            double sector1 = _capturedSector1 ? _capturedSector1Seconds : 0.0;
            double sector2 = _capturedSector2 ? _capturedSector2Seconds : 0.0;
            double sector3 = 0.0;

            InferSectorLayout(gameName, lapTime, ref sector1, ref sector2, ref sector3);

            bool isValid = data.NewData.IsLapValid;
            RecordedLap lap = new RecordedLap
            {
                LapNumber = _pendingCompletedLapCount,
                LapTimeSeconds = lapTime,
                Sector1Seconds = sector1,
                Sector2Seconds = sector2,
                Sector3Seconds = sector3,
                IsValid = isValid,
                TimestampUtc = DateTime.UtcNow
            };

            AddLapToDatabase(gameName, carModel, trackName, trackNameWithConfig, lap);

            SessionLapCount += 1;
            LastLapSeconds = lap.LapTimeSeconds;
            LastSector1Seconds = lap.Sector1Seconds;
            LastSector2Seconds = lap.Sector2Seconds;
            LastSector3Seconds = lap.Sector3Seconds;
            SessionBestLapSeconds = lap.IsValid ? UpdateBest(SessionBestLapSeconds, lap.LapTimeSeconds) : SessionBestLapSeconds;
            AllTimeBestLapSeconds = lap.IsValid ? UpdateBest(AllTimeBestLapSeconds, lap.LapTimeSeconds) : AllTimeBestLapSeconds;
            _bestSector1Seconds = UpdateBest(_bestSector1Seconds, lap.Sector1Seconds);
            _bestSector2Seconds = UpdateBest(_bestSector2Seconds, lap.Sector2Seconds);

            OnPropertyChanged(nameof(AllTimeBestLapSeconds));
            DataStatus = $"Saved lap {lap.LapNumber} to {CurrentContext}";

            WriteDiagnosticLog(
                gameName,
                "PENDING SAVED",
                $"lap={lap.LapNumber} lapTime={FormatSeconds(lap.LapTimeSeconds)} isValid={lap.IsValid} sector1={FormatSeconds(lap.Sector1Seconds)} sector2={FormatSeconds(lap.Sector2Seconds)} sector3={FormatSeconds(lap.Sector3Seconds)} sessionLapCount={SessionLapCount} contextGame={gameName} contextCar=\"{carModel}\" contextTrack=\"{trackName}\" contextTrackConfig=\"{trackNameWithConfig}\"");

            _completedLapCountResetSinceLastSavedLap = false;
            ClearPendingLapCapture();
            _capturedSector1Seconds = 0.0;
            _capturedSector2Seconds = 0.0;
            _capturedSector1 = false;
            _capturedSector2 = false;

            PublishLapProperties(pluginManager);
            RefreshStoredTrackSummaries();
        }

        private void LogPendingWait(string reason, GameData data)
        {
            string waitKey = $"{_pendingCompletedLapCount}:{reason}";
            if (string.Equals(_lastPendingWaitReason, waitKey, StringComparison.Ordinal))
            {
                return;
            }

            _lastPendingWaitReason = waitKey;
            WriteDiagnosticLog(
                data.GameName,
                "PENDING WAIT",
                $"lap={_pendingCompletedLapCount} reason={reason} completed={data.NewData.CompletedLaps} lastLap={FormatTimeSpanSeconds(data.NewData.LastLapTime)} observedLastLap={FormatSeconds(_pendingObservedLastLapSeconds)} needsRefresh={_pendingLastLapTimeNeedsRefresh} previousSavedLastLap={FormatSeconds(LastLapSeconds)} capturedS1={_capturedSector1} capturedS2={_capturedSector2} context=\"{CurrentContext}\"");
        }

        private void ClearPendingLapCapture(string reason = null)
        {
            if (!string.IsNullOrWhiteSpace(reason) && _pendingLapCapture)
            {
                WriteDiagnosticLog(
                    CurrentGameName,
                    "PENDING CLEARED",
                    $"lap={_pendingCompletedLapCount} reason={reason} observedLastLap={FormatSeconds(_pendingObservedLastLapSeconds)} needsRefresh={_pendingLastLapTimeNeedsRefresh} context=\"{CurrentContext}\"");
            }

            _pendingLapCapture = false;
            _pendingCompletedLapCount = -1;
            _pendingObservedLastLapSeconds = -1.0;
            _pendingLapTimeEstimate = 0.0;
            _pendingLastLapTimeNeedsRefresh = false;
            _lastPendingWaitReason = string.Empty;
        }

        private void AddLapToDatabase(string gameName, string carModel, string trackName, string trackNameWithConfig, RecordedLap lap)
        {
            if (HasLapRepository)
            {
                _liteDbRepository.AddLap(gameName, carModel, trackName, trackNameWithConfig, lap);
            }

            RefreshPersonalBestProperties(PluginManager);
        }

        private double GetBestLapSeconds(string gameName, string carModel, string trackNameWithConfig)
        {
            return HasLapRepository
                ? _liteDbRepository.GetBestLapSeconds(gameName, carModel, trackNameWithConfig)
                : 0.0;
        }

        private IEnumerable<StoredTrackSummary> BuildTrackSummaries()
        {
            if (HasLapRepository)
            {
                foreach (StoredTrackSummary summary in _liteDbRepository.GetTrackSummaries())
                {
                    summary.CarModelDisplay = ResolveCarDisplayName(summary.GameName, summary.CarModel, summary.CarModelDisplay);
                    summary.TrackNameWithConfigDisplay = ResolveTrackDisplayName(summary.GameName, summary.TrackNameWithConfig, summary.TrackNameWithConfigDisplay);
                    ApplyCircuitDisplayFields(summary);
                    yield return summary;
                }

                yield break;
            }
        }

        private void RefreshPersonalBestProperties(PluginManager pluginManager)
        {
            if (pluginManager == null)
            {
                return;
            }

            Dictionary<string, double> personalBestValues = BuildPersonalBestPropertyValues();

            foreach (string propertyName in _registeredPersonalBestProperties.Except(personalBestValues.Keys).ToList())
            {
                pluginManager.SetPropertyValue(propertyName, GetType(), 0.0);
            }

            foreach (KeyValuePair<string, double> property in personalBestValues)
            {
                EnsurePersonalBestPropertyRegistered(pluginManager, property.Key);
                pluginManager.SetPropertyValue(property.Key, GetType(), property.Value);
            }
        }

        private Dictionary<string, double> BuildPersonalBestPropertyValues()
        {
            return HasLapRepository
                ? _liteDbRepository.GetPersonalBestPropertyValues()
                : new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        }

        private void EnsurePersonalBestPropertyRegistered(PluginManager pluginManager, string propertyName)
        {
            if (_registeredPersonalBestProperties.Contains(propertyName))
            {
                return;
            }

            pluginManager.AddProperty(propertyName, GetType(), 0.0);
            _registeredPersonalBestProperties.Add(propertyName);
        }

        internal static string BuildPersonalBestPropertyName(string gameName, string carModel, string trackVariation)
        {
            return StatsPlusPropertyNames.BuildPersonalBestPropertyName(gameName, carModel, trackVariation);
        }

        internal static object ResolveSelectedTopLevelTab(
            object previousSelectedTopLevelTab,
            StatsPlusHistoryTab historyTab,
            StatsPlusSettingsTab settingsTab)
        {
            if (historyTab == null)
            {
                throw new ArgumentNullException(nameof(historyTab));
            }

            if (settingsTab == null)
            {
                throw new ArgumentNullException(nameof(settingsTab));
            }

            if (previousSelectedTopLevelTab is StatsPlusSettingsTab)
            {
                return settingsTab;
            }

            return historyTab;
        }

        private void PublishLapProperties(PluginManager pluginManager)
        {
            pluginManager.SetPropertyValue("StatsPlus.LastLapTime", GetType(), LastLapSeconds);
            pluginManager.SetPropertyValue("StatsPlus.SessionBestLapTime", GetType(), SessionBestLapSeconds);
            pluginManager.SetPropertyValue("StatsPlus.AllTimeBestLapTime", GetType(), AllTimeBestLapSeconds);
            pluginManager.SetPropertyValue("StatsPlus.SessionLapCount", GetType(), SessionLapCount);
            pluginManager.SetPropertyValue("StatsPlus.LastSector1Time", GetType(), LastSector1Seconds);
            pluginManager.SetPropertyValue("StatsPlus.LastSector2Time", GetType(), LastSector2Seconds);
            pluginManager.SetPropertyValue("StatsPlus.LastSector3Time", GetType(), LastSector3Seconds);
        }

        private static double UpdateBest(double currentBest, double candidate)
        {
            if (candidate <= 0)
            {
                return currentBest;
            }

            return currentBest <= 0 || candidate < currentBest ? candidate : currentBest;
        }

        private static bool AreClose(double left, double right)
        {
            return Math.Abs(left - right) < 0.0001;
        }

        private static double ToSeconds(TimeSpan? value)
        {
            return value.HasValue ? value.Value.TotalSeconds : 0.0;
        }

        private static string ResolvePluginVersion()
        {
            Assembly assembly = typeof(StatsPlusPlugin).Assembly;
            AssemblyInformationalVersionAttribute informationalVersion = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (!string.IsNullOrWhiteSpace(informationalVersion?.InformationalVersion))
            {
                string version = informationalVersion.InformationalVersion.Trim();
                int plusIndex = version.IndexOf('+');
                return plusIndex >= 0
                    ? version.Substring(0, plusIndex)
                    : version;
            }

            return assembly.GetName().Version?.ToString() ?? "0.0.0";
        }

        private void InferSectorLayout(string gameName, double lapTime, ref double sector1, ref double sector2, ref double sector3)
        {
            _gameProfiles.Resolve(gameName).InferSectorLayout(lapTime, ref sector1, ref sector2, ref sector3);
        }

        private void ClearLiveTelemetryProperties(PluginManager pluginManager)
        {
            pluginManager.SetPropertyValue("StatsPlus.SpeedKmh", GetType(), 0.0);
            pluginManager.SetPropertyValue("StatsPlus.LastLapTime", GetType(), 0.0);
            pluginManager.SetPropertyValue("StatsPlus.SessionBestLapTime", GetType(), 0.0);
            pluginManager.SetPropertyValue("StatsPlus.AllTimeBestLapTime", GetType(), 0.0);
            pluginManager.SetPropertyValue("StatsPlus.SessionLapCount", GetType(), 0);
            pluginManager.SetPropertyValue("StatsPlus.LastSector1Time", GetType(), 0.0);
            pluginManager.SetPropertyValue("StatsPlus.LastSector2Time", GetType(), 0.0);
            pluginManager.SetPropertyValue("StatsPlus.LastSector3Time", GetType(), 0.0);

            if (Settings.PublishTrackInfo)
            {
                pluginManager.SetPropertyValue("StatsPlus.GameName", GetType(), string.Empty);
                pluginManager.SetPropertyValue("StatsPlus.TrackName", GetType(), string.Empty);
                pluginManager.SetPropertyValue("StatsPlus.CarModel", GetType(), string.Empty);
            }
        }

        private bool IsGameRecordingEnabled(string gameName)
        {
            return _gameProfiles.Resolve(gameName).IsRecordingEnabled(Settings);
        }

        private void EnsureDefaultGameDebugLoggingSettings()
        {
            if (Settings.GameDebugLogging == null)
            {
                Settings.GameDebugLogging = new Dictionary<string, bool>();
            }

            RemoveUnsupportedGameDebugLoggingSettings();

            foreach (IStatsPlusGameProfile profile in _gameProfiles.SupportedProfiles)
            {
                if (!Settings.GameDebugLogging.ContainsKey(profile.SettingsKey))
                {
                    Settings.GameDebugLogging[profile.SettingsKey] = false;
                }
            }
        }

        private bool EnsureGameDebugLoggingConfigured(string gameName)
        {
            string settingsKey = GetDebugLoggingSettingsKey(gameName);
            if (string.IsNullOrWhiteSpace(settingsKey))
            {
                return false;
            }

            if (Settings.GameDebugLogging == null)
            {
                Settings.GameDebugLogging = new Dictionary<string, bool>();
            }

            if (!Settings.GameDebugLogging.ContainsKey(settingsKey))
            {
                Settings.GameDebugLogging[settingsKey] = false;
                return true;
            }

            return false;
        }

        private void RefreshGameDebugLoggingOptions()
        {
            GameDebugLoggingOptions.Clear();
            foreach (IStatsPlusGameProfile profile in _gameProfiles.SupportedProfiles.OrderBy(item => item.DisplayName))
            {
                bool isEnabled = Settings.GameDebugLogging != null &&
                    Settings.GameDebugLogging.TryGetValue(profile.SettingsKey, out bool configuredEnabled) &&
                    configuredEnabled;
                GameDebugLoggingOptions.Add(new GameDebugLoggingOption(
                    profile.SettingsKey,
                    profile.DisplayName,
                    isEnabled,
                    UpdateGameDebugLoggingSetting));
            }
        }

        private void RefreshGameOptions()
        {
            GameOptions.Clear();
            foreach (IStatsPlusGameProfile profile in _gameProfiles.SupportedProfiles.OrderBy(item => item.DisplayName))
            {
                string settingsKey = profile.SettingsKey;
                GameOptions.Add(new GameSettingsOption(
                    settingsKey,
                    profile.DisplayName,
                    () => GetRecordingEnabled(settingsKey),
                    isEnabled => SetRecordingEnabled(settingsKey, isEnabled),
                    () => GetGameDebugLoggingEnabled(settingsKey),
                    isEnabled => UpdateGameDebugLoggingSetting(settingsKey, isEnabled)));
            }
        }

        private void UpdateGameDebugLoggingSetting(string settingsKey, bool isEnabled)
        {
            if (string.IsNullOrWhiteSpace(settingsKey))
            {
                return;
            }

            if (Settings.GameDebugLogging == null)
            {
                Settings.GameDebugLogging = new Dictionary<string, bool>();
            }

            Settings.GameDebugLogging[settingsKey] = isEnabled;
        }

        private bool GetGameDebugLoggingEnabled(string settingsKey)
        {
            return Settings.GameDebugLogging != null &&
                Settings.GameDebugLogging.TryGetValue(settingsKey, out bool configuredEnabled) &&
                configuredEnabled;
        }

        private bool GetRecordingEnabled(string settingsKey)
        {
            switch (settingsKey)
            {
                case "assettocorsa":
                    return Settings.RecordAssettoCorsa;
                case "assettocorsacompetizione":
                    return Settings.RecordAssettoCorsaCompetizione;
                case "assettocorsaevo":
                    return Settings.RecordAssettoCorsaEvo;
                case "automobilista2":
                    return Settings.RecordAutomobilista2;
                case "iracing":
                    return Settings.RecordIRacing;
                case "lmu":
                    return Settings.RecordLeMansUltimate;
                case "projectmotorracing":
                    return Settings.RecordProjectMotorRacing;
                case "rfactor2":
                    return Settings.RecordRFactor2;
                case "raceroomracingexperience":
                    return Settings.RecordR3E;
                default:
                    return false;
            }
        }

        private void SetRecordingEnabled(string settingsKey, bool isEnabled)
        {
            switch (settingsKey)
            {
                case "assettocorsa":
                    Settings.RecordAssettoCorsa = isEnabled;
                    break;
                case "assettocorsacompetizione":
                    Settings.RecordAssettoCorsaCompetizione = isEnabled;
                    break;
                case "assettocorsaevo":
                    Settings.RecordAssettoCorsaEvo = isEnabled;
                    break;
                case "automobilista2":
                    Settings.RecordAutomobilista2 = isEnabled;
                    break;
                case "iracing":
                    Settings.RecordIRacing = isEnabled;
                    break;
                case "lmu":
                    Settings.RecordLeMansUltimate = isEnabled;
                    break;
                case "projectmotorracing":
                    Settings.RecordProjectMotorRacing = isEnabled;
                    break;
                case "rfactor2":
                    Settings.RecordRFactor2 = isEnabled;
                    break;
                case "raceroomracingexperience":
                    Settings.RecordR3E = isEnabled;
                    break;
            }
        }

        private void RemoveUnsupportedGameDebugLoggingSettings()
        {
            if (Settings.GameDebugLogging == null || Settings.GameDebugLogging.Count == 0)
            {
                return;
            }

            List<string> unsupportedKeys = Settings.GameDebugLogging.Keys
                .Where(settingsKey => !IsSupportedDebugLoggingSettingsKey(settingsKey))
                .ToList();

            foreach (string unsupportedKey in unsupportedKeys)
            {
                Settings.GameDebugLogging.Remove(unsupportedKey);
            }
        }

        private string GetDebugLoggingSettingsKey(string gameName)
        {
            return _gameProfiles.Resolve(gameName).SettingsKey;
        }

        private bool IsSupportedDebugLoggingSettingsKey(string settingsKey)
        {
            IStatsPlusGameProfile profile = _gameProfiles.Resolve(settingsKey);
            return !string.IsNullOrWhiteSpace(settingsKey) &&
                string.Equals(profile.SettingsKey, settingsKey, StringComparison.Ordinal);
        }

        private void GameHistoryTab_FilterChanged(object sender, EventArgs e)
        {
            GameHistoryTab tab = sender as GameHistoryTab;
            if (tab == null || SelectedTrackSummary == null)
            {
                return;
            }

            if (!string.Equals(tab.GameName, SelectedTrackSummary.GameName, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (!tab.ContainsVisible(SelectedTrackSummary))
            {
                SelectedTrackSummary = null;
            }
        }

        private void LoadSelectedTrackLaps(DateTime? selectedTimestamp = null)
        {
            List<RecordedLapView> lapViews = new List<RecordedLapView>();

            if (HasLapRepository && SelectedTrackSummary != null)
            {
                lapViews = _liteDbRepository.GetTrackLaps(
                    SelectedTrackSummary.GameName,
                    SelectedTrackSummary.CarModel,
                    SelectedTrackSummary.TrackNameWithConfig);

                foreach (RecordedLapView lapView in lapViews)
                {
                    lapView.CarModelDisplay = ResolveCarDisplayName(lapView.GameName, lapView.CarModel, lapView.CarModelDisplay);
                    lapView.TrackNameWithConfigDisplay = ResolveTrackDisplayName(lapView.GameName, lapView.TrackNameWithConfig, lapView.TrackNameWithConfigDisplay);
                    ApplyCircuitDisplayFields(lapView);
                }
            }

            SelectedTrackLaps.Clear();
            foreach (RecordedLapView lapView in lapViews)
            {
                SelectedTrackLaps.Add(lapView);
            }

            SelectedLap = selectedTimestamp.HasValue
                ? SelectedTrackLaps.FirstOrDefault(lap => lap.TimestampUtc == selectedTimestamp.Value)
                : null;
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }

        private static ImageSource CreatePictureIcon()
        {
            BitmapImage image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri("pack://application:,,,/StatsPlus;component/assets/statsplus-icon-24.png", UriKind.Absolute);
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.EndInit();
            image.Freeze();
            return image;
        }

        private static string ResolveCarDisplayName(string gameName, string rawCarModel, string displayCarModel)
        {
            return string.IsNullOrWhiteSpace(displayCarModel) ? rawCarModel : displayCarModel;
        }

        private string ResolveTrackDisplayName(string gameName, string rawTrackNameWithConfig, string displayTrackNameWithConfig)
        {
            return string.IsNullOrWhiteSpace(displayTrackNameWithConfig)
                ? GetDisplayTrackNameWithConfig(gameName, rawTrackNameWithConfig)
                : displayTrackNameWithConfig;
        }

        private void ApplyCircuitDisplayFields(StoredTrackSummary summary)
        {
            CircuitDisplayParts parts = _gameProfiles.Resolve(summary.GameName).GetCircuitDisplayParts(summary.TrackNameWithConfigDisplay);
            summary.CircuitNameDisplay = parts.CircuitNameDisplay;
            summary.CircuitLayoutDisplay = parts.CircuitLayoutDisplay;
        }

        private void ApplyCircuitDisplayFields(RecordedLapView lapView)
        {
            CircuitDisplayParts parts = _gameProfiles.Resolve(lapView.GameName).GetCircuitDisplayParts(lapView.TrackNameWithConfigDisplay);
            lapView.CircuitNameDisplay = parts.CircuitNameDisplay;
            lapView.CircuitLayoutDisplay = parts.CircuitLayoutDisplay;
        }

        private string GetDisplayTrackNameWithConfig(string gameName, string rawTrackNameWithConfig)
        {
            return _gameProfiles.Resolve(gameName).GetTrackDisplayName(
                rawTrackNameWithConfig,
                new StatsPlusTrackDisplayContext(_assettoCorsaTrackMap));
        }
    }
}
