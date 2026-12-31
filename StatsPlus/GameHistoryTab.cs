using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace StatsPlus
{
    public enum HistorySearchField
    {
        AllFields,
        Car,
        Circuit,
        Layout
    }

    public sealed class HistorySearchFieldOption
    {
        public HistorySearchFieldOption(HistorySearchField field, string label)
        {
            Field = field;
            Label = label;
        }

        public HistorySearchField Field { get; }
        public string Label { get; }
    }

    internal static class HistorySummaryMatcher
    {
        internal static bool Matches(StoredTrackSummary summary, string searchText, HistorySearchField field)
        {
            if (summary == null)
            {
                return false;
            }

            string[] terms = (searchText ?? string.Empty)
                .Split(new[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (terms.Length == 0)
            {
                return true;
            }

            string[] values = SearchableValues(summary, field);
            return terms.All(term => values.Any(value =>
                (value ?? string.Empty).IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static string[] SearchableValues(StoredTrackSummary summary, HistorySearchField field)
        {
            switch (field)
            {
                case HistorySearchField.Car:
                    return new[] { summary.CarModelDisplay };
                case HistorySearchField.Circuit:
                    return new[] { summary.CircuitNameDisplay };
                case HistorySearchField.Layout:
                    return new[] { summary.CircuitLayoutDisplay };
                default:
                    return new[]
                    {
                        summary.CarModelDisplay,
                        summary.CircuitNameDisplay,
                        summary.CircuitLayoutDisplay
                    };
            }
        }
    }

    public sealed class HistoryFilterOption
    {
        public HistoryFilterOption(string key, string label)
        {
            Key = key;
            Label = label;
        }

        public string Key { get; }
        public string Label { get; }
    }

    public sealed class LeaderboardRow
    {
        public LeaderboardRow(int position, StoredTrackSummary summary)
        {
            Position = position;
            Summary = summary;
        }

        public int Position { get; }
        public StoredTrackSummary Summary { get; }
    }

    public class GameHistoryTab : INotifyPropertyChanged
    {
        private static readonly IReadOnlyList<HistorySearchFieldOption> Fields =
            Array.AsReadOnly(new[]
            {
                new HistorySearchFieldOption(HistorySearchField.AllFields, "All fields"),
                new HistorySearchFieldOption(HistorySearchField.Car, "Car"),
                new HistorySearchFieldOption(HistorySearchField.Circuit, "Circuit"),
                new HistorySearchFieldOption(HistorySearchField.Layout, "Layout")
            });

        private static readonly StringComparer Identity = StringComparer.OrdinalIgnoreCase;
        private List<StoredTrackSummary> _tracks = new List<StoredTrackSummary>();
        private IReadOnlyList<HistoryFilterOption> _allCars = Array.Empty<HistoryFilterOption>();
        private string _searchText = string.Empty;
        private HistorySearchField _selectedSearchField = HistorySearchField.AllFields;
        private string _trackFilter = string.Empty;
        private string _carFilter = string.Empty;
        private string _leaderboardTrack = string.Empty;

        public event PropertyChangedEventHandler PropertyChanged;
        public event EventHandler FilterChanged;

        public string Header => GameName;
        public string GameName { get; set; } = string.Empty;

        public List<StoredTrackSummary> Tracks
        {
            get => _tracks;
            set
            {
                _tracks = value ?? new List<StoredTrackSummary>();
                OnPropertyChanged();
                LeaderboardTracks = Options(_tracks, row => row.TrackNameWithConfig, row => row.TrackLabel);
                _allCars = Options(_tracks, row => row.CarModel, row => row.CarModelDisplay);
                OnPropertyChanged(nameof(LeaderboardTracks));
                UpdateLeaderboard(_leaderboardTrack);
                UpdateChoices(_trackFilter, _carFilter, refresh: true);
                ApplyFilter();
            }
        }

        public ObservableCollection<StoredTrackSummary> FilteredTracks { get; } =
            new ObservableCollection<StoredTrackSummary>();

        public IReadOnlyList<HistorySearchFieldOption> SearchFieldOptions => Fields;

        public IReadOnlyList<HistoryFilterOption> TrackOptions { get; private set; } = Array.Empty<HistoryFilterOption>();
        public IReadOnlyList<HistoryFilterOption> CarOptions { get; private set; } = Array.Empty<HistoryFilterOption>();
        public IReadOnlyList<HistoryFilterOption> LeaderboardTracks { get; private set; } = Array.Empty<HistoryFilterOption>();
        public IReadOnlyList<LeaderboardRow> LeaderboardRows { get; private set; } = Array.Empty<LeaderboardRow>();
        public bool HasNoValidLaps => LeaderboardRows.Count == 0;
        public string LeaderboardTitle { get; private set; } = string.Empty;

        public string TrackFilter
        {
            get => _trackFilter;
            set
            {
                if (value == null || value == _trackFilter) return;
                UpdateChoices(value, _carFilter);
                ApplyFilter();
            }
        }

        public string CarFilter
        {
            get => _carFilter;
            set
            {
                if (value == null || value == _carFilter) return;
                UpdateChoices(_trackFilter, value);
                ApplyFilter();
            }
        }

        public string LeaderboardTrack
        {
            get => _leaderboardTrack;
            set
            {
                if (value == null || value == _leaderboardTrack) return;
                UpdateLeaderboard(value);
            }
        }

        public void RestoreState(GameHistoryTab previous)
        {
            LeaderboardTrack = previous.LeaderboardTrack;
            UpdateChoices(previous.TrackFilter, previous.CarFilter);
            RestoreSearchState(previous.SearchText, previous.SelectedSearchField);
        }

        public void ShowCarHistory(StoredTrackSummary summary)
        {
            UpdateChoices(summary.TrackNameWithConfig, summary.CarModel);
            RestoreSearchState(string.Empty, HistorySearchField.AllFields);
        }

        public string SearchText
        {
            get => _searchText;
            set
            {
                string next = value ?? string.Empty;
                if (string.Equals(_searchText, next, StringComparison.Ordinal))
                {
                    return;
                }

                _searchText = next;
                OnPropertyChanged();
                ApplyFilter();
            }
        }

        public HistorySearchField SelectedSearchField
        {
            get => _selectedSearchField;
            set
            {
                if (_selectedSearchField == value)
                {
                    return;
                }

                _selectedSearchField = value;
                OnPropertyChanged();
                ApplyFilter();
            }
        }

        public bool HasNoMatchingHistory =>
            _tracks.Count > 0 &&
            !string.IsNullOrWhiteSpace(_searchText) &&
            FilteredTracks.Count == 0;

        public bool ContainsVisible(StoredTrackSummary summary)
        {
            return summary != null && FilteredTracks.Contains(summary);
        }

        public void RestoreSearchState(string searchText, HistorySearchField field)
        {
            _searchText = searchText ?? string.Empty;
            _selectedSearchField = field;
            OnPropertyChanged(nameof(SearchText));
            OnPropertyChanged(nameof(SelectedSearchField));
            ApplyFilter();
        }

        public void ClearSearch()
        {
            UpdateChoices(string.Empty, string.Empty);
            RestoreSearchState(string.Empty, HistorySearchField.AllFields);
        }

        public override string ToString()
        {
            return GameName;
        }

        private static List<HistoryFilterOption> Options(
            IEnumerable<StoredTrackSummary> rows,
            Func<StoredTrackSummary, string> key,
            Func<StoredTrackSummary, string> label)
        {
            return rows.GroupBy(key, Identity)
                .Where(group => !string.IsNullOrWhiteSpace(group.Key))
                .Select(group => new HistoryFilterOption(group.Key, label(group.First())))
                .OrderBy(option => option.Label, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(option => option.Key, Identity)
                .ToList();
        }

        private static List<HistoryFilterOption> Choices(
            IReadOnlyList<HistoryFilterOption> options, IEnumerable<string> keys, string all)
        {
            var available = new HashSet<string>(keys, Identity);
            var choices = new List<HistoryFilterOption> { new HistoryFilterOption(string.Empty, all) };
            choices.AddRange(options.Where(option => available.Contains(option.Key)));
            return choices;
        }

        private bool MatchesCar(StoredTrackSummary row) =>
            _carFilter.Length == 0 || Identity.Equals(row.CarModel, _carFilter);

        private bool MatchesTrack(StoredTrackSummary row) =>
            _trackFilter.Length == 0 || Identity.Equals(row.TrackNameWithConfig, _trackFilter);

        private void UpdateChoices(string track, string car, bool refresh = false)
        {
            // Keep the selected ComboBox's source stable when narrowing the opposite list.
            string previousTrack = _trackFilter;
            string previousCar = _carFilter;
            _trackFilter = LeaderboardTracks.FirstOrDefault(o => Identity.Equals(o.Key, track))?.Key ?? string.Empty;
            if (refresh || previousTrack != _trackFilter)
            {
                CarOptions = Choices(_allCars, _tracks.Where(MatchesTrack).Select(row => row.CarModel), "All cars");
                OnPropertyChanged(nameof(CarOptions));
            }
            _carFilter = CarOptions.FirstOrDefault(o => Identity.Equals(o.Key, car))?.Key ?? string.Empty;
            if (refresh || previousCar != _carFilter)
            {
                TrackOptions = Choices(LeaderboardTracks, _tracks.Where(MatchesCar).Select(row => row.TrackNameWithConfig), "All tracks");
                OnPropertyChanged(nameof(TrackOptions));
            }
            OnPropertyChanged(nameof(TrackFilter));
            OnPropertyChanged(nameof(CarFilter));
        }

        private void UpdateLeaderboard(string key)
        {
            var selected = LeaderboardTracks.FirstOrDefault(o => Identity.Equals(o.Key, key))
                ?? LeaderboardTracks.FirstOrDefault();
            _leaderboardTrack = selected?.Key ?? string.Empty;
            LeaderboardTitle = selected?.Label ?? string.Empty;
            var best = _tracks.Where(row => Identity.Equals(row.TrackNameWithConfig, _leaderboardTrack) &&
                    row.IsBestLapValid && row.BestLapSeconds > 0)
                .GroupBy(row => row.CarModel, Identity)
                .Select(group => group.OrderBy(row => row.BestLapSeconds).First())
                .OrderBy(row => row.BestLapSeconds)
                .ThenBy(row => row.CarModelDisplay, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(row => row.CarModel, Identity);

            var rows = new List<LeaderboardRow>();
            int position = 0;
            double lastTime = 0;
            foreach (var summary in best)
            {
                if (summary.BestLapSeconds != lastTime)
                {
                    position = rows.Count + 1;
                    lastTime = summary.BestLapSeconds;
                }
                rows.Add(new LeaderboardRow(position, summary));
            }
            LeaderboardRows = rows;
            OnPropertyChanged(nameof(LeaderboardTrack));
            OnPropertyChanged(nameof(LeaderboardTitle));
            OnPropertyChanged(nameof(LeaderboardRows));
            OnPropertyChanged(nameof(HasNoValidLaps));
        }

        private void ApplyFilter()
        {
            List<StoredTrackSummary> matches = _tracks
                .Where(MatchesTrack)
                .Where(MatchesCar)
                .Where(summary => HistorySummaryMatcher.Matches(summary, _searchText, _selectedSearchField))
                .ToList();

            for (int index = 0; index < matches.Count; index++)
            {
                StoredTrackSummary match = matches[index];
                if (index < FilteredTracks.Count && ReferenceEquals(FilteredTracks[index], match))
                {
                    continue;
                }

                int existingIndex = IndexOfReference(match);
                if (existingIndex >= 0)
                {
                    FilteredTracks.Move(existingIndex, index);
                }
                else
                {
                    FilteredTracks.Insert(index, match);
                }
            }

            while (FilteredTracks.Count > matches.Count)
            {
                FilteredTracks.RemoveAt(FilteredTracks.Count - 1);
            }

            OnPropertyChanged(nameof(HasNoMatchingHistory));
            FilterChanged?.Invoke(this, EventArgs.Empty);
        }

        private int IndexOfReference(StoredTrackSummary summary)
        {
            for (int index = 0; index < FilteredTracks.Count; index++)
            {
                if (ReferenceEquals(FilteredTracks[index], summary))
                {
                    return index;
                }
            }

            return -1;
        }

        private void OnPropertyChanged([CallerMemberName] string propertyName = null)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}
