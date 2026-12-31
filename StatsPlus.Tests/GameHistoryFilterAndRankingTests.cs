using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace StatsPlus.Tests
{
    [TestClass]
    public class GameHistoryFilterAndRankingTests
    {
        [TestMethod]
        public void TrackAndCarChoices_RestrictEachOtherAndCombineWithSearch()
        {
            var east = Summary("BMW", "East");
            var tab = Tab(east, Summary("Audi", "East"), Summary("BMW", "West"), Summary("Ferrari", "GP"));

            tab.TrackFilter = "East";
            CollectionAssert.AreEqual(new[] { "", "Audi", "BMW" }, tab.CarOptions.Select(o => o.Key).ToArray());
            tab.CarFilter = "BMW";
            CollectionAssert.AreEqual(new[] { "", "East", "West" }, tab.TrackOptions.Select(o => o.Key).ToArray());
            Assert.AreEqual("Suzuka · East", tab.TrackOptions[1].Label);
            Assert.AreSame(east, tab.FilteredTracks.Single());

            tab.SearchText = "Audi";
            Assert.IsTrue(tab.HasNoMatchingHistory);
            tab.ClearSearch();
            Assert.AreEqual("", tab.CarFilter);
            Assert.AreEqual("", tab.TrackFilter);
            Assert.AreEqual(4, tab.FilteredTracks.Count);
        }

        [TestMethod]
        public void LinkedChoices_KeepTheSelectedValueWhenRawCasingDiffersAcrossCars()
        {
            var tab = Tab(Summary("Audi", "East"), Summary("BMW", "EAST"));
            tab.CarFilter = "BMW";
            tab.TrackFilter = tab.TrackOptions[1].Key;

            Assert.AreEqual(tab.TrackOptions[1].Key, tab.TrackFilter);
            Assert.AreEqual("BMW", tab.FilteredTracks.Single().CarModel);
            Assert.AreEqual(1, tab.LeaderboardTracks.Count);
            Assert.AreEqual(2, tab.LeaderboardRows.Count);
        }

        [TestMethod]
        public void Leaderboard_RanksEachCarsFastestValidTimeIgnoringHistoryFilters()
        {
            var bmw = Summary("BMW", "GP", 90);
            var audi = Summary("Audi", "GP", 90);
            var slower = Summary("Ferrari", "GP", 93);
            var tab = Tab(slower, bmw, audi, Summary("BMW", "GP", 91), Summary("Mercedes", "GP", 82, false),
                Summary("Ford", "GP", 0), Summary("Porsche", "East", 50, false));
            tab.CarFilter = "Ferrari";
            tab.SearchText = "Missing";
            tab.LeaderboardTrack = "GP";

            Assert.AreEqual("Suzuka · GP", tab.LeaderboardTitle);
            Assert.IsFalse(tab.HasNoValidLaps);
            CollectionAssert.AreEqual(new[] { audi, bmw, slower }, tab.LeaderboardRows.Select(r => r.Summary).ToArray());
            CollectionAssert.AreEqual(new[] { 1, 1, 3 }, tab.LeaderboardRows.Select(r => r.Position).ToArray());

            tab.LeaderboardTrack = "East";
            Assert.IsTrue(tab.HasNoValidLaps);
            Assert.AreEqual(0, tab.LeaderboardRows.Count);
        }

        [TestMethod]
        public void ShowCarHistory_UsesRawKeysEvenWhenDisplayLabelsMatchAndNotifiesOnce()
        {
            var target = Summary("BMW", "GP");
            var otherCar = Summary("BMW Evo", "GP");
            otherCar.CarModelDisplay = target.CarModelDisplay;
            var otherLayout = Summary("BMW", "GP_2");
            otherLayout.CircuitLayoutDisplay = target.CircuitLayoutDisplay;
            var tab = Tab(target, otherCar, otherLayout, Summary("Ferrari", "West"));
            tab.CarFilter = "Ferrari";
            tab.RestoreSearchState("West", HistorySearchField.Layout);
            tab.LeaderboardTrack = "GP";
            Assert.AreEqual(3, tab.LeaderboardTracks.Count);
            Assert.AreEqual(2, tab.LeaderboardRows.Count);

            int changes = 0;
            tab.FilterChanged += (sender, args) => changes++;
            tab.ShowCarHistory(target);

            Assert.AreEqual(1, changes);
            Assert.AreSame(target, tab.FilteredTracks.Single());
            Assert.AreEqual("", tab.SearchText);
            Assert.AreEqual(HistorySearchField.AllFields, tab.SelectedSearchField);
        }

        [TestMethod]
        public void RestoreState_KeepsIndependentSelectionsAndRecomputesResultsFromFreshData()
        {
            var previous = Tab(Summary("Audi", "East"), Summary("BMW", "GP"));
            previous.ShowCarHistory(previous.Tracks[0]);
            previous.RestoreSearchState("Au", HistorySearchField.Car);
            previous.LeaderboardTrack = "GP";
            var refreshed = Tab(Summary("Audi", "East"), Summary("BMW", "GP", 85), Summary("Audi", "GP"));
            refreshed.RestoreState(previous);
            refreshed.CarFilter = null;
            refreshed.TrackFilter = null;
            refreshed.LeaderboardTrack = null;

            Assert.AreEqual("Audi", refreshed.CarFilter);
            Assert.AreEqual("East", refreshed.TrackFilter);
            Assert.AreEqual("Au", refreshed.SearchText);
            Assert.AreEqual(HistorySearchField.Car, refreshed.SelectedSearchField);
            Assert.AreSame(refreshed.Tracks[0], refreshed.FilteredTracks.Single());
            Assert.AreEqual("GP", refreshed.LeaderboardTrack);
            Assert.AreEqual(85, refreshed.LeaderboardRows.First().Summary.BestLapSeconds, 0.0001);

            var replaced = Tab(Summary("BMW", "West"));
            replaced.RestoreState(previous);
            Assert.AreEqual("", replaced.TrackFilter);
            Assert.AreEqual("", replaced.CarFilter);
            Assert.AreEqual("West", replaced.LeaderboardTrack);
        }

        private static GameHistoryTab Tab(params StoredTrackSummary[] rows) =>
            new GameHistoryTab { GameName = "iRacing", Tracks = rows.ToList() };

        private static StoredTrackSummary Summary(string car, string layout, double seconds = 100, bool valid = true) =>
            new StoredTrackSummary
            {
                GameName = "iRacing",
                CarModel = car,
                CarModelDisplay = car + " GT3",
                TrackNameWithConfig = layout,
                CircuitNameDisplay = "Suzuka",
                CircuitLayoutDisplay = layout,
                BestLapSeconds = seconds,
                IsBestLapValid = valid
            };
    }
}
