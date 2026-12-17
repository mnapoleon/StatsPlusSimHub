using System;
using System.IO;
using System.Linq;
using LiteDB;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace StatsPlus.Tests
{
    [TestClass]
    public class StatsPlusLiteDbRepositoryTests
    {
        private string _tempDirectory;
        private string _databasePath;

        [TestInitialize]
        public void SetUp()
        {
            _tempDirectory = Path.Combine(Path.GetTempPath(), "StatsPlusLiteDbTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDirectory);
            _databasePath = Path.Combine(_tempDirectory, "StatsPlus.laps.ldb");
        }

        [TestCleanup]
        public void TearDown()
        {
            if (Directory.Exists(_tempDirectory))
            {
                Directory.Delete(_tempDirectory, recursive: true);
            }
        }

        [TestMethod]
        public void Initialize_UpgradesLiteDb4HistoryAndPreservesOriginalBackup()
        {
            string fixture = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Fixtures", "litedb4-history.ldb");
            File.Copy(fixture, _databasePath);
            byte[] original = File.ReadAllBytes(_databasePath);

            using (var repository = CreateRepository())
            {
                Assert.IsTrue(repository.HasLapData());
            }

            CollectionAssert.AreEqual(original, File.ReadAllBytes(_databasePath + ".v4.bak"));
        }

        [TestMethod]
        public void Initialize_CreatesEmptyStore()
        {
            using (var repository = CreateRepository())
            {
                Assert.IsFalse(repository.HasLapData());
                Assert.AreEqual(0, repository.GetTrackSummaries().Count);
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                Assert.AreEqual(0, database.GetCollection<CarDocument>("cars").Count());
            }
        }

        [TestMethod]
        public void ObserveCar_UpdatesOneNormalizedIdentityAcrossReopens()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("Assetto Corsa", "BMW M3 GT2", "GT2");
            }

            using (var repository = CreateRepository())
            {
                repository.ObserveCar(" assetto-corsa ", " bmw m3 gt2 ", " GT3 ");
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                CarDocument car = database.GetCollection<CarDocument>("cars").FindAll().Single();
                Assert.AreEqual("assettocorsa", car.NormalizedGameName);
                Assert.AreEqual("BMW M3 GT2", car.NormalizedModelName);
                Assert.AreEqual("GT3", car.CarClass);
            }
        }

        [TestMethod]
        public void ObserveCar_StoresClassForLongUnicodeModel()
        {
            string carModel = new string('車', 168);
            using (var repository = CreateRepository())
            {
                repository.AddLap("rFactor2", carModel, "Spa", "Spa-GP", new RecordedLap
                {
                    LapNumber = 1,
                    LapTimeSeconds = 122.0,
                    IsValid = true
                });
                repository.ObserveCar("rFactor 2", carModel, "GT3");
            }

            using (var repository = CreateRepository())
            {
                Assert.AreEqual("GT3", repository.GetTrackSummaries().Single().CarClass);
                Assert.AreEqual("GT3", repository.GetTrackLaps("rFactor2", carModel, "Spa-GP").Single().CarClass);
            }
        }

        [DataTestMethod]
        [DataRow("BMW M3", "BMW M\u00ad3")]
        [DataRow("Citro\u00ebn", "Citroe\u0308n")]
        public void ObserveCar_MatchesTheSameModelVariantsAsLapHistory(string recordedModel, string observedModel)
        {
            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", recordedModel, "Spa", "Spa-GP", new RecordedLap
                {
                    LapNumber = 1,
                    LapTimeSeconds = 122.0,
                    IsValid = true
                });

                Assert.AreEqual(122.0, repository.GetBestLapSeconds("AssettoCorsa", observedModel, "Spa-GP"));
                repository.ObserveCar("AssettoCorsa", recordedModel, "GT2");
                repository.ObserveCar("AssettoCorsa", observedModel, "GT3");
                Assert.AreEqual("GT3", repository.GetTrackSummaries().Single().CarClass);
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                Assert.AreEqual(1, database.GetCollection<CarDocument>("cars").Count());
            }
        }

        [TestMethod]
        public void ObserveCar_UnchangedClassDoesNotWriteDatabase()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                File.SetLastWriteTimeUtc(_databasePath, new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc));
                DateTime previousWrite = File.GetLastWriteTimeUtc(_databasePath);

                repository.ObserveCar("Assetto Corsa", " bmw m3 gt2 ", " GT2 ");

                Assert.AreEqual(previousWrite, File.GetLastWriteTimeUtc(_databasePath));
            }
        }

        [TestMethod]
        public void ObserveCar_RepeatedSampleDoesNotAccessDatabase()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");

                using (var file = File.Open(_databasePath, System.IO.FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
                {
                    file.Lock(0, 128);
                    repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                }
            }
        }

        [TestMethod]
        public void ObserveCar_RetriesSameSampleAfterStorageFailure()
        {
            using (var repository = CreateRepository())
            {
                using (var database = new LiteDatabase(_databasePath))
                {
                    var cars = database.GetCollection<CarDocument>("cars");
                    cars.EnsureIndex(car => car.CarClass, unique: true);
                    cars.Insert(new CarDocument { CarClass = "GT3" });
                }
                Assert.ThrowsException<LiteException>(() => repository.ObserveCar("AssettoCorsa", "BMW", "GT3"));
                Assert.ThrowsException<LiteException>(() => repository.ObserveCar("AssettoCorsa", "BMW", "GT3"));
            }
        }

        [TestMethod]
        public void ObserveCar_RechecksStorageAfterRepositoryReopens()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                repository.Dispose();
                using (var database = new LiteDatabase(_databasePath))
                {
                    database.GetCollection<CarDocument>("cars").DeleteAll();
                }

                repository.Initialize();
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                Assert.AreEqual("GT2", database.GetCollection<CarDocument>("cars").FindAll().Single().CarClass);
            }
        }

        [TestMethod]
        public void ObserveCar_KeepsTheSameModelIndependentAcrossGames()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                repository.ObserveCar("Automobilista2", "BMW M3 GT2", "GTE");
                repository.ObserveCar("Automobilista2", "BMW M3 GT2", "GT3");
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                var classes = database.GetCollection<CarDocument>("cars").FindAll()
                    .ToDictionary(car => car.NormalizedGameName, car => car.CarClass);
                Assert.AreEqual(2, classes.Count);
                Assert.AreEqual("GT2", classes["assettocorsa"]);
                Assert.AreEqual("GT3", classes["automobilista2"]);
            }
        }

        [DataTestMethod]
        [DataRow(null, "BMW M3 GT2", "GT2")]
        [DataRow(" ", "BMW M3 GT2", "GT2")]
        [DataRow(" - ", "BMW M3 GT2", "GT2")]
        [DataRow("AssettoCorsa", null, "GT2")]
        [DataRow("AssettoCorsa", " ", "GT2")]
        [DataRow("AssettoCorsa", "BMW M3 GT2", null)]
        [DataRow("AssettoCorsa", "BMW M3 GT2", "  ")]
        [DataRow("AssettoCorsa", "BMW M3 GT2", "uNkNoWn")]
        [DataRow("AssettoCorsa", "BMW M3 GT2", " UNKNOWN CLASS ")]
        [DataRow("AssettoCorsa", "BMW M3 GT2", "n/a")]
        public void ObserveCar_InvalidIdentityOrClassDoesNotCreateACar(string gameName, string carModel, string carClass)
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar(gameName, carModel, carClass);
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                Assert.AreEqual(0, database.GetCollection<CarDocument>("cars").Count());
            }
        }

        [DataTestMethod]
        [DataRow(null)]
        [DataRow("  ")]
        [DataRow("uNkNoWn")]
        [DataRow(" UNKNOWN CLASS ")]
        [DataRow("n/a")]
        public void ObserveCar_InvalidClassKeepsKnownClass(string carClass)
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                repository.ObserveCar("Assetto Corsa", " bmw m3 gt2 ", carClass);
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                CarDocument car = database.GetCollection<CarDocument>("cars").FindAll().Single();
                Assert.AreEqual("GT2", car.CarClass);
            }
        }

        [TestMethod]
        public void HistoryQueries_UseLatestKnownClassForPreviouslyRecordedLap()
        {
            var timestamp = new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc);
            long lapId;

            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap
                {
                    LapNumber = 1,
                    LapTimeSeconds = 122.0,
                    Sector1Seconds = 40.0,
                    Sector2Seconds = 41.0,
                    Sector3Seconds = 41.0,
                    IsValid = true,
                    TimestampUtc = timestamp
                });

                RecordedLapView lap = repository.GetTrackLaps("Assetto Corsa", " bmw m3 gt2 ", "SPA-GP").Single();
                lapId = lap.LapId;
                Assert.AreEqual(string.Empty, lap.CarClass);
                Assert.AreEqual(string.Empty, repository.GetTrackSummaries().Single().CarClass);

                repository.ObserveCar("Assetto Corsa", "BMW M3 GT2", "GT2");
                Assert.AreEqual("GT2", repository.GetTrackSummaries().Single().CarClass);
                Assert.AreEqual("GT2", repository.GetTrackLaps("AssettoCorsa", "BMW M3 GT2", "spa-gp").Single().CarClass);

                repository.ObserveCar("Assetto-Corsa", " bmw m3 gt2 ", "GTE");
            }

            using (var repository = CreateRepository())
            {
                StoredTrackSummary summary = repository.GetTrackSummaries().Single();
                Assert.AreEqual("GTE", summary.CarClass);
                Assert.AreEqual(1, summary.LapCount);
                Assert.AreEqual(timestamp, summary.LastRecordedUtc);

                RecordedLapView lap = repository.GetTrackLaps("Assetto Corsa", " bmw m3 gt2 ", "SPA-GP").Single();
                Assert.AreEqual("GTE", lap.CarClass);
                Assert.AreEqual(lapId, lap.LapId);
                Assert.AreEqual(timestamp, lap.TimestampUtc);
                Assert.AreEqual(1, lap.LapNumber);
                Assert.AreEqual(122.0, lap.LapTimeSeconds);
                Assert.AreEqual(40.0, lap.Sector1Seconds);
                Assert.AreEqual(41.0, lap.Sector2Seconds);
                Assert.AreEqual(41.0, lap.Sector3Seconds);
                Assert.IsTrue(lap.IsValid);

                var personalBests = repository.GetPersonalBestPropertyValues();
                Assert.AreEqual(1, personalBests.Count);
                Assert.AreEqual(122.0, personalBests["StatsPlus.PersonalBest.AssettoCorsa.BMW_M3_GT2.spa_gp"]);
            }
        }

        [TestMethod]
        public void AddLap_UsesCaseInsensitiveIdentity_AndPreservesCreatedUtc()
        {
            var firstTimestamp = new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc);
            var newerTimestamp = new DateTime(2026, 5, 25, 2, 0, 0, DateTimeKind.Utc);

            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap
                {
                    LapNumber = 1,
                    LapTimeSeconds = 122.0,
                    Sector1Seconds = 40.0,
                    Sector2Seconds = 41.0,
                    Sector3Seconds = 41.0,
                    IsValid = true,
                    TimestampUtc = firstTimestamp
                });

                repository.AddLap("assettocorsa", "bmw m3 gt2", "spa", "SPA-GP", new RecordedLap
                {
                    LapNumber = 2,
                    LapTimeSeconds = 119.0,
                    Sector1Seconds = 39.0,
                    Sector2Seconds = 40.0,
                    Sector3Seconds = 40.0,
                    IsValid = true,
                    TimestampUtc = newerTimestamp
                });
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                var histories = database.GetCollection<TrackHistoryDocument>("trackHistories").FindAll().ToList();
                Assert.AreEqual(1, histories.Count);
                Assert.AreEqual(firstTimestamp, histories[0].CreatedUtc.ToUniversalTime());
                Assert.AreEqual(newerTimestamp, histories[0].LastUpdatedUtc.ToUniversalTime());
            }
        }

        [TestMethod]
        public void AddLap_IgnoresOlderLapWhenUpdatingLastUpdatedUtc()
        {
            var newerTimestamp = new DateTime(2026, 5, 25, 2, 0, 0, DateTimeKind.Utc);
            var olderTimestamp = new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc);

            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 2, LapTimeSeconds = 119.0, IsValid = true, TimestampUtc = newerTimestamp });
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 1, LapTimeSeconds = 122.0, IsValid = true, TimestampUtc = olderTimestamp });
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                var history = database.GetCollection<TrackHistoryDocument>("trackHistories").FindAll().Single();
                Assert.AreEqual(newerTimestamp, history.LastUpdatedUtc.ToUniversalTime());
            }
        }

        [TestMethod]
        public void ToggleLapValidity_RecalculatesBestLap()
        {
            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 1, LapTimeSeconds = 122.0, IsValid = true, TimestampUtc = new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc) });
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 2, LapTimeSeconds = 119.0, IsValid = true, TimestampUtc = new DateTime(2026, 5, 25, 1, 2, 0, DateTimeKind.Utc) });

                var laps = repository.GetTrackLaps("AssettoCorsa", "BMW M3 GT2", "spa-gp");
                repository.ToggleLapValidity(laps[0].LapId);

                Assert.AreEqual(122.0, repository.GetBestLapSeconds("AssettoCorsa", "BMW M3 GT2", "SPA-GP"), 0.0001);
                Assert.AreEqual(122.0, repository.GetTrackSummaries().Single().BestLapSeconds, 0.0001);
                Assert.IsFalse(repository.GetTrackLaps("AssettoCorsa", "BMW M3 GT2", "spa-gp").First().IsValid);
            }
        }

        [TestMethod]
        public void DeleteGameData_AndClearAllData_RemoveExpectedDocuments()
        {
            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 1, LapTimeSeconds = 122.0, IsValid = true, TimestampUtc = new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc) });
                repository.AddLap("Automobilista2", "BMW M4 GT4", "Watkins Glen", "Watkins_Glen-Watkins_Glen_GPIL", new RecordedLap { LapNumber = 1, LapTimeSeconds = 118.5, IsValid = true, TimestampUtc = new DateTime(2026, 5, 25, 2, 0, 0, DateTimeKind.Utc) });

                repository.DeleteGameData("assetto corsa");

                var remainingSummaries = repository.GetTrackSummaries();
                Assert.AreEqual(1, remainingSummaries.Count);
                Assert.AreEqual("Automobilista2", remainingSummaries[0].GameName);
                Assert.AreEqual(0.0, repository.GetBestLapSeconds("AssettoCorsa", "BMW M3 GT2", "spa-gp"), 0.0001);

                repository.ClearAllData();

                Assert.IsFalse(repository.HasLapData());
                Assert.AreEqual(0, repository.GetTrackSummaries().Count);
            }
        }

        [TestMethod]
        public void DeleteGameData_PreservesKnownCarClass()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                repository.DeleteGameData("Assetto Corsa");
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp",
                    new RecordedLap { LapNumber = 1, LapTimeSeconds = 122.0, IsValid = true });

                Assert.AreEqual("GT2", repository.GetTrackSummaries().Single().CarClass);
            }
        }

        [TestMethod]
        public void ClearAllData_RemovesStoredCarsAndAllowsSameObservationAgain()
        {
            using (var repository = CreateRepository())
            {
                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
                repository.ClearAllData();

                using (var database = new LiteDatabase(_databasePath))
                {
                    Assert.AreEqual(0, database.GetCollection<CarDocument>("cars").Count());
                }

                repository.ObserveCar("AssettoCorsa", "BMW M3 GT2", "GT2");
            }

            using (var database = new LiteDatabase(_databasePath))
            {
                Assert.AreEqual("GT2", database.GetCollection<CarDocument>("cars").FindAll().Single().CarClass);
            }
        }

        [TestMethod]
        public void Queries_ReturnSummariesLapsAndPersonalBests()
        {
            var newestLapTime = new DateTime(2026, 5, 25, 1, 4, 0, DateTimeKind.Utc);
            var olderLapTime = new DateTime(2026, 5, 25, 1, 2, 0, DateTimeKind.Utc);

            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 1, LapTimeSeconds = 121.5, Sector1Seconds = 40.1, Sector2Seconds = 40.5, Sector3Seconds = 40.9, IsValid = true, TimestampUtc = olderLapTime });
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap { LapNumber = 2, LapTimeSeconds = 119.25, Sector1Seconds = 39.7, Sector2Seconds = 39.8, Sector3Seconds = 39.75, IsValid = false, TimestampUtc = newestLapTime });

                var summaries = repository.GetTrackSummaries();
                Assert.AreEqual(1, summaries.Count);
                Assert.AreEqual("AssettoCorsa", summaries[0].GameName);
                Assert.AreEqual("BMW M3 GT2", summaries[0].CarModel);
                Assert.AreEqual("spa-gp", summaries[0].TrackNameWithConfig);
                Assert.AreEqual(2, summaries[0].LapCount);
                Assert.AreEqual(121.5, summaries[0].BestLapSeconds, 0.0001);
                Assert.IsTrue(summaries[0].IsBestLapValid);
                Assert.AreEqual(newestLapTime, summaries[0].LastRecordedUtc);

                var laps = repository.GetTrackLaps("assettocorsa", "bmw m3 gt2", "SPA-GP");
                Assert.AreEqual(2, laps.Count);
                Assert.AreEqual(2, laps[0].LapNumber);
                Assert.AreEqual(newestLapTime, laps[0].TimestampUtc);
                Assert.AreEqual(1, laps[1].LapNumber);

                var personalBests = repository.GetPersonalBestPropertyValues();
                Assert.AreEqual(1, personalBests.Count);
                Assert.AreEqual(121.5, personalBests["StatsPlus.PersonalBest.AssettoCorsa.BMW_M3_GT2.spa_gp"], 0.0001);
            }
        }

        [TestMethod]
        public void GetTrackSummaries_UsesFastestInvalidLapWhenNoValidLapExists()
        {
            using (var repository = CreateRepository())
            {
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap
                {
                    LapNumber = 1,
                    LapTimeSeconds = 122.0,
                    IsValid = false,
                    TimestampUtc = new DateTime(2026, 5, 25, 1, 0, 0, DateTimeKind.Utc)
                });
                repository.AddLap("AssettoCorsa", "BMW M3 GT2", "spa", "spa-gp", new RecordedLap
                {
                    LapNumber = 2,
                    LapTimeSeconds = 119.0,
                    IsValid = false,
                    TimestampUtc = new DateTime(2026, 5, 25, 1, 2, 0, DateTimeKind.Utc)
                });

                StoredTrackSummary summary = repository.GetTrackSummaries().Single();

                Assert.AreEqual(119.0, summary.BestLapSeconds, 0.0001);
                Assert.IsFalse(summary.IsBestLapValid);
                Assert.AreEqual(0.0, repository.GetBestLapSeconds("AssettoCorsa", "BMW M3 GT2", "SPA-GP"), 0.0001);
                Assert.AreEqual(0, repository.GetPersonalBestPropertyValues().Count);
            }
        }

        private StatsPlusLiteDbRepository CreateRepository()
        {
            var repository = new StatsPlusLiteDbRepository(_databasePath);
            repository.Initialize();
            return repository;
        }
    }
}
