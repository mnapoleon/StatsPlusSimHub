using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using LiteDB;

namespace StatsPlus
{
    public sealed class StatsPlusLiteDbRepository : IDisposable
    {
        private const string TrackHistoriesCollectionName = "trackHistories";
        private const string LapsCollectionName = "laps";
        private const string CarsCollectionName = "cars";

        private static readonly object CarObservationLock = new object();
        private static (string DatabasePath, string GameName, string CarModel, string CarClass)? _lastCarObservation;
        private readonly string _databasePath;
        private readonly BsonMapper _mapper;
        private LiteDatabase _database;

        private ILiteCollection<TrackHistoryDocument> TrackHistories => _database.GetCollection<TrackHistoryDocument>(TrackHistoriesCollectionName);
        private ILiteCollection<LapDocument> Laps => _database.GetCollection<LapDocument>(LapsCollectionName);
        private ILiteCollection<CarDocument> Cars => _database.GetCollection<CarDocument>(CarsCollectionName);

        public StatsPlusLiteDbRepository(string databasePath)
        {
            _databasePath = databasePath ?? throw new ArgumentNullException(nameof(databasePath));
            _mapper = CreateMapper();
        }

        public void Initialize()
        {
            string directory = Path.GetDirectoryName(_databasePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            lock (CarObservationLock)
            {
                _lastCarObservation = null;
                _database?.Dispose();
                _database = null;
                UpgradeLegacyDatabase();
                _database = new LiteDatabase(new ConnectionString { Filename = _databasePath, Connection = ConnectionType.Shared }, _mapper);
                EnsureIndexes();
            }
        }

        public bool HasLapData()
        {
            return Laps.Count() > 0;
        }

        private void UpgradeLegacyDatabase()
        {
            if (!File.Exists(_databasePath)) return;
            byte[] header = new byte[53];
            using (var stream = File.OpenRead(_databasePath))
            {
                if (stream.Read(header, 0, header.Length) != header.Length ||
                    System.Text.Encoding.ASCII.GetString(header, 25, 27) != "** This is a LiteDB file **" || header[52] != 7)
                    return;
            }

            string temporaryPath = Path.Combine(Path.GetDirectoryName(_databasePath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(_databasePath) + ".upgrade-" + Guid.NewGuid().ToString("N") + ".ldb");
            string temporaryBackup = Path.Combine(Path.GetDirectoryName(temporaryPath) ?? string.Empty,
                Path.GetFileNameWithoutExtension(temporaryPath) + "-backup.ldb");
            string backupPath = _databasePath + ".v4.bak";
            if (File.Exists(backupPath)) backupPath = _databasePath + ".v4-" + Guid.NewGuid().ToString("N") + ".bak";
            try
            {
                File.Copy(_databasePath, temporaryPath);
                var connection = new ConnectionString { Filename = temporaryPath, Upgrade = true };
                using (var upgraded = new LiteDatabase(connection, _mapper))
                {
                    upgraded.GetCollectionNames().ToList();
                }
                File.Replace(temporaryPath, _databasePath, backupPath);
            }
            finally
            {
                if (File.Exists(temporaryPath)) File.Delete(temporaryPath);
                if (File.Exists(temporaryBackup)) File.Delete(temporaryBackup);
            }
        }

        public void ObserveCar(string gameName, string carModel, string carClass)
        {
            lock (CarObservationLock)
            {
                var observation = (_databasePath, gameName, carModel, carClass);
                if (_database != null && _lastCarObservation == observation)
                {
                    return;
                }

                string trimmedClass = carClass?.Trim();
                if (string.IsNullOrEmpty(trimmedClass) ||
                    string.Equals(trimmedClass, "Unknown", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmedClass, "Unknown class", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(trimmedClass, "N/A", StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                string normalizedGameName = NormalizeGameName(gameName);
                string normalizedModelName = NormalizeIdentityValue(carModel);
                if (normalizedGameName.Length == 0 || normalizedModelName.Length == 0)
                {
                    return;
                }

                CarDocument car = FindCar(normalizedGameName, normalizedModelName);
                if (car?.CarClass != trimmedClass)
                {
                    car = car ?? new CarDocument
                    {
                        GameName = gameName.Trim(),
                        NormalizedGameName = normalizedGameName,
                        CarModel = carModel.Trim(),
                        NormalizedModelName = normalizedModelName
                    };
                    car.CarClass = trimmedClass;
                    Cars.Upsert(car);
                }

                _lastCarObservation = observation;
            }
        }

        public void AddLap(string gameName, string carModel, string trackName, string trackNameWithConfig, RecordedLap lap)
        {
            if (lap == null)
            {
                throw new ArgumentNullException(nameof(lap));
            }

            ExecuteStoreMutation(() =>
            {
                TrackHistoryDocument history = GetOrCreateTrackHistory(gameName, carModel, trackName, trackNameWithConfig, lap.TimestampUtc);
                Laps.Insert(new LapDocument
                {
                    TrackHistoryId = history.Id,
                    LapNumber = lap.LapNumber,
                    LapTimeSeconds = lap.LapTimeSeconds,
                    Sector1Seconds = lap.Sector1Seconds,
                    Sector2Seconds = lap.Sector2Seconds,
                    Sector3Seconds = lap.Sector3Seconds,
                    IsValid = lap.IsValid,
                    TimestampUtc = lap.TimestampUtc
                });
            });
        }

        public void ToggleLapValidity(long lapId)
        {
            LapDocument lap = Laps.FindById(lapId);
            if (lap == null)
            {
                return;
            }

            lap.IsValid = !lap.IsValid;
            Laps.Update(lap);
        }

        public void SetLapValidity(long lapId, bool isValid)
        {
            LapDocument lap = Laps.FindById(lapId);
            if (lap == null)
            {
                return;
            }

            lap.IsValid = isValid;
            Laps.Update(lap);
        }

        public void DeleteGameData(string gameName)
        {
            ExecuteStoreMutation(() =>
            {
                List<TrackHistoryDocument> histories = TrackHistories.Find(history =>
                    history.NormalizedGameName == NormalizeGameName(gameName)).ToList();

                foreach (TrackHistoryDocument history in histories)
                {
                    Laps.DeleteMany(lap => lap.TrackHistoryId == history.Id);
                    TrackHistories.Delete(history.Id);
                }
            });
        }

        public void ClearAllData()
        {
            lock (CarObservationLock)
            {
                _lastCarObservation = null;

                foreach (LapDocument lap in Laps.FindAll().ToList())
                {
                    Laps.Delete(lap.Id);
                }

                foreach (TrackHistoryDocument history in TrackHistories.FindAll().ToList())
                {
                    TrackHistories.Delete(history.Id);
                }

                Cars.DeleteAll();
            }
        }

        public double GetBestLapSeconds(string gameName, string carModel, string trackNameWithConfig)
        {
            TrackHistoryDocument history = FindTrackHistory(gameName, carModel, trackNameWithConfig);
            if (history == null)
            {
                return 0.0;
            }

            return Laps.Find(lap => lap.TrackHistoryId == history.Id && lap.IsValid && lap.LapTimeSeconds > 0)
                .Select(lap => lap.LapTimeSeconds)
                .DefaultIfEmpty(0.0)
                .Min();
        }

        public List<StoredTrackSummary> GetTrackSummaries() => GetTrackSummaries(null);

        internal List<StoredTrackSummary> GetTrackSummaries(Func<string, string, string> resolveLayoutId)
        {
            var summaries = new List<StoredTrackSummary>();
            // Only combine mapped layouts. Keep every original history and lap ID intact.
            var groups = TrackHistories.FindAll().GroupBy(history =>
            {
                string layoutId = resolveLayoutId?.Invoke(history.GameName, history.TrackNameWithConfig);
                return (history.NormalizedGameName, history.NormalizedModelName, layoutId,
                    historyId: layoutId == null ? history.Id : 0L);
            });

            foreach (var group in groups)
            {
                var history = group.OrderByDescending(row => row.LastUpdatedUtc).First();
                var laps = group.SelectMany(row => Laps.Find(lap => lap.TrackHistoryId == row.Id)).ToList();
                LapDocument bestValidLap = laps
                    .Where(lap => lap.IsValid && lap.LapTimeSeconds > 0)
                    .OrderBy(lap => lap.LapTimeSeconds)
                    .FirstOrDefault();
                LapDocument bestDisplayLap = bestValidLap ?? laps
                    .Where(lap => lap.LapTimeSeconds > 0)
                    .OrderBy(lap => lap.LapTimeSeconds)
                    .FirstOrDefault();

                summaries.Add(new StoredTrackSummary
                {
                    GameName = history.GameName,
                    CarModel = history.CarModel,
                    CarModelDisplay = history.DisplayModelName,
                    CarClass = GetCarClass(history),
                    TrackName = history.RawTrackName,
                    TrackNameWithConfig = history.TrackNameWithConfig,
                    LayoutId = group.Key.layoutId,
                    RecordedTrackKeys = group.Select(row => row.TrackNameWithConfig).ToArray(),
                    TrackNameWithConfigDisplay = history.DisplayTrackNameWithConfig,
                    LapCount = laps.Count,
                    BestLapSeconds = bestDisplayLap?.LapTimeSeconds ?? 0.0,
                    IsBestLapValid = bestValidLap != null,
                    LastRecordedUtc = history.LastUpdatedUtc
                });
            }

            return summaries;
        }

        public List<RecordedLapView> GetTrackLaps(string gameName, string carModel, string trackNameWithConfig)
        {
            TrackHistoryDocument history = FindTrackHistory(gameName, carModel, trackNameWithConfig);
            if (history == null)
            {
                return new List<RecordedLapView>();
            }

            string carClass = GetCarClass(history);
            return Laps.Find(lap => lap.TrackHistoryId == history.Id)
                .OrderByDescending(lap => lap.TimestampUtc)
                .Select(lap => new RecordedLapView
                {
                    LapId = lap.Id,
                    GameName = history.GameName,
                    CarModel = history.CarModel,
                    CarModelDisplay = history.DisplayModelName,
                    CarClass = carClass,
                    TrackName = history.RawTrackName,
                    TrackNameWithConfig = history.TrackNameWithConfig,
                    TrackNameWithConfigDisplay = history.DisplayTrackNameWithConfig,
                    LapNumber = lap.LapNumber,
                    LapTimeSeconds = lap.LapTimeSeconds,
                    Sector1Seconds = lap.Sector1Seconds,
                    Sector2Seconds = lap.Sector2Seconds,
                    Sector3Seconds = lap.Sector3Seconds,
                    IsValid = lap.IsValid,
                    TimestampUtc = lap.TimestampUtc
                })
                .ToList();
        }

        public Dictionary<string, double> GetPersonalBestPropertyValues() => GetPersonalBestPropertyValues(GetTrackSummaries());

        internal static Dictionary<string, double> GetPersonalBestPropertyValues(IEnumerable<StoredTrackSummary> summaries)
        {
            var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (StoredTrackSummary summary in summaries.Where(summary => summary.IsBestLapValid && summary.BestLapSeconds > 0))
            {
                foreach (string key in summary.RecordedTrackKeys)
                {
                    values[StatsPlusPropertyNames.BuildPersonalBestPropertyName(
                        summary.GameName, summary.CarModel, key)] = summary.BestLapSeconds;
                }
            }

            return values;
        }

        public string TryGetCarDisplayName(string gameName, string carModel)
        {
            TrackHistoryDocument history = TrackHistories.Find(history =>
                history.NormalizedGameName == NormalizeGameName(gameName) &&
                history.NormalizedModelName == NormalizeIdentityValue(carModel) &&
                !string.IsNullOrWhiteSpace(history.DisplayModelName)).FirstOrDefault();
            return history == null ? string.Empty : history.DisplayModelName;
        }

        public void Dispose()
        {
            lock (CarObservationLock)
            {
                _lastCarObservation = null;
                _database?.Dispose();
                _database = null;
            }
        }

        private TrackHistoryDocument GetOrCreateTrackHistory(string gameName, string carModel, string trackName, string trackNameWithConfig, DateTime timestampUtc)
        {
            TrackHistoryDocument history = FindTrackHistory(gameName, carModel, trackNameWithConfig);
            if (history != null)
            {
                if (timestampUtc > history.LastUpdatedUtc)
                {
                    history.LastUpdatedUtc = timestampUtc;
                    TrackHistories.Update(history);
                }

                return history;
            }

            history = new TrackHistoryDocument
            {
                GameName = gameName ?? string.Empty,
                NormalizedGameName = NormalizeGameName(gameName),
                CarModel = carModel ?? string.Empty,
                NormalizedModelName = NormalizeIdentityValue(carModel),
                RawTrackName = trackName ?? string.Empty,
                TrackNameWithConfig = trackNameWithConfig ?? string.Empty,
                NormalizedTrackNameWithConfig = NormalizeIdentityValue(trackNameWithConfig),
                CreatedUtc = timestampUtc,
                LastUpdatedUtc = timestampUtc
            };
            TrackHistories.Insert(history);
            return history;
        }

        private TrackHistoryDocument FindTrackHistory(string gameName, string carModel, string trackNameWithConfig)
        {
            string normalizedGameName = NormalizeGameName(gameName);
            string normalizedModelName = NormalizeIdentityValue(carModel);
            string normalizedTrackNameWithConfig = NormalizeIdentityValue(trackNameWithConfig);
            return TrackHistories.Find(history =>
                history.NormalizedGameName == normalizedGameName &&
                history.NormalizedModelName == normalizedModelName &&
                history.NormalizedTrackNameWithConfig == normalizedTrackNameWithConfig).FirstOrDefault();
        }

        private string GetCarClass(TrackHistoryDocument history)
        {
            return FindCar(history.NormalizedGameName, history.NormalizedModelName)?.CarClass ?? string.Empty;
        }

        private CarDocument FindCar(string normalizedGameName, string normalizedModelName)
        {
            return Cars.FindOne(car =>
                car.NormalizedGameName == normalizedGameName &&
                car.NormalizedModelName == normalizedModelName);
        }

        private static string NormalizeGameName(string gameName)
        {
            if (string.IsNullOrWhiteSpace(gameName))
            {
                return string.Empty;
            }

            var characters = new List<char>(gameName.Length);
            foreach (char character in gameName)
            {
                if (char.IsLetterOrDigit(character))
                {
                    characters.Add(char.ToLowerInvariant(character));
                }
            }

            return new string(characters.ToArray());
        }

        private static string NormalizeIdentityValue(string value)
        {
            return string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim().ToUpperInvariant();
        }

        private static BsonMapper CreateMapper()
        {
            var mapper = new BsonMapper();
            mapper.RegisterType<DateTime>(
                value => new BsonValue(value.ToUniversalTime().Ticks),
                value => value.IsDateTime
                    ? value.AsDateTime.ToUniversalTime()
                    : new DateTime(value.AsInt64, DateTimeKind.Utc));
            return mapper;
        }

        private void EnsureIndexes()
        {
            Cars.EnsureIndex(car => car.NormalizedGameName);
            Cars.EnsureIndex(car => car.NormalizedModelName);
            TrackHistories.EnsureIndex(history => history.NormalizedGameName);
            TrackHistories.EnsureIndex(history => history.NormalizedModelName);
            TrackHistories.EnsureIndex(history => history.NormalizedTrackNameWithConfig);
            Laps.EnsureIndex(lap => lap.TrackHistoryId);
            Laps.EnsureIndex(lap => lap.TimestampUtcTicks);
            Laps.EnsureIndex(lap => lap.IsValid);
            Laps.EnsureIndex(lap => lap.LapTimeSeconds);
        }

        private void ExecuteStoreMutation(Action operation)
        {
            operation();
        }
    }
}
