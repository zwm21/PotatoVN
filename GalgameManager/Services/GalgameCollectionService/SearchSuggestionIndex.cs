using System.Globalization;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.Services;

public partial class GalgameCollectionService
{
    private readonly object _searchSuggestionIndexLock = new();
    private SearchSuggestionSnapshot? _searchSuggestionSnapshot;
    private readonly Dictionary<int, SearchSuggestionIndex> _searchSuggestionIndexes = new();

    internal void ResetSearchSuggestionIndex()
    {
        lock (_searchSuggestionIndexLock)
        {
            _searchSuggestionSnapshot = null;
            _searchSuggestionIndexes.Clear();
        }
    }

    private List<string> BuildSearchSuggestions(string current, bool searchName, bool searchDeveloper,
        bool searchTag, bool searchChineseName, bool searchOriginalName)
    {
        var flags = (searchName ? 1 : 0) | (searchDeveloper ? 2 : 0) | (searchTag ? 4 : 0) |
                    (searchChineseName ? 8 : 0) | (searchOriginalName ? 16 : 0);
        List<SearchTextCache.KeyedText> keyed;
        lock (_searchSuggestionIndexLock)
        {
            SearchSuggestionSnapshot snapshot = GetSearchSuggestionSnapshot();
            if (!_searchSuggestionIndexes.TryGetValue(flags, out SearchSuggestionIndex? index))
            {
                index = new SearchSuggestionIndex(snapshot, flags);
                _searchSuggestionIndexes.Add(flags, index);
            }
            SearchTextCache cache = SearchTextCache.Instance;
            index.EnsureEntries(cache);
            keyed = index.Entries.Length > 0
                ? cache.FilterKeyed(index.Entries, index.OccurrenceIds, current)
                : cache.FilterKeyed(index.UniqueValues, index.OccurrenceIds, current);
        }

        keyed.Sort((left, right) => string.CompareOrdinal(left.Key, right.Key));
        List<string> result = [];
        string? previousKey = null;
        foreach (SearchTextCache.KeyedText match in keyed)
        {
            if (match.Key == previousKey) continue;
            previousKey = match.Key;
            result.Add(match.Value);
        }
        return result;
    }

    private SearchSuggestionSnapshot GetSearchSuggestionSnapshot()
    {
        if (_searchSuggestionSnapshot is { } current && IsSearchSuggestionSnapshotCurrent(current)) return current;
        SearchSuggestionSnapshot snapshot = CreateSearchSuggestionSnapshot();
        _searchSuggestionSnapshot = snapshot;
        _searchSuggestionIndexes.Clear();
        return snapshot;
    }

    private bool IsSearchSuggestionSnapshotCurrent(SearchSuggestionSnapshot snapshot)
    {
        if (snapshot.Games.Length != _galgames.Count) return false;
        for (var i = 0; i < snapshot.Games.Length; i++)
        {
            Galgame game = _galgames[i];
            if (!ReferenceEquals(game, snapshot.Games[i])) return false;
            if (!string.Equals(game.Name.Value, snapshot.Names[i], StringComparison.Ordinal)) return false;
            if (!string.Equals(game.Developer.Value, snapshot.Developers[i], StringComparison.Ordinal)) return false;
            if (!string.Equals(game.ChineseName.Value, snapshot.ChineseNames[i], StringComparison.Ordinal)) return false;
            if (!string.Equals(game.OriginalName.Value, snapshot.OriginalNames[i], StringComparison.Ordinal)) return false;

            string[]? tags = snapshot.Tags[i];
            var currentTags = game.Tags.Value;
            if (tags is null)
            {
                if (currentTags is { Count: > 0 }) return false;
            }
            else
            {
                if (currentTags is null || currentTags.Count != tags.Length) return false;
                for (var j = 0; j < tags.Length; j++)
                {
                    if (!string.Equals(currentTags[j], tags[j], StringComparison.Ordinal)) return false;
                }
            }
        }
        return true;
    }

    private SearchSuggestionSnapshot CreateSearchSuggestionSnapshot()
    {
        Galgame[] games = [.. _galgames];
        string?[] names = new string?[games.Length];
        string?[] developers = new string?[games.Length];
        string?[] chineseNames = new string?[games.Length];
        string?[] originalNames = new string?[games.Length];
        string[]?[] tags = new string[]?[games.Length];
        for (var i = 0; i < games.Length; i++)
        {
            Galgame game = games[i];
            names[i] = game.Name.Value;
            developers[i] = game.Developer.Value;
            chineseNames[i] = game.ChineseName.Value;
            originalNames[i] = game.OriginalName.Value;
            tags[i] = game.Tags.Value is null ? null : [.. game.Tags.Value];
        }
        return new SearchSuggestionSnapshot(games, names, developers, chineseNames, originalNames, tags);
    }

    private sealed class SearchSuggestionSnapshot(Galgame[] games, string?[] names, string?[] developers,
        string?[] chineseNames, string?[] originalNames, string[]?[] tags)
    {
        public Galgame[] Games { get; } = games;
        public string?[] Names { get; } = names;
        public string?[] Developers { get; } = developers;
        public string?[] ChineseNames { get; } = chineseNames;
        public string?[] OriginalNames { get; } = originalNames;
        public string[]?[] Tags { get; } = tags;
    }

    private sealed class SearchSuggestionIndex
    {
        public SearchSuggestionIndex(SearchSuggestionSnapshot snapshot, int flags)
        {
            Dictionary<string, int> ids = new(StringComparer.Ordinal);
            List<string> uniqueValues = [];
            List<int> occurrenceIds = [];
            void Add(string? value)
            {
                if (value is null) return;
                if (!ids.TryGetValue(value, out int id))
                {
                    id = uniqueValues.Count;
                    ids.Add(value, id);
                    uniqueValues.Add(value);
                }
                occurrenceIds.Add(id);
            }

            if ((flags & 1) != 0)
                for (var i = 0; i < snapshot.Games.Length; i++) Add(snapshot.Names[i]);
            if ((flags & 2) != 0)
                for (var i = 0; i < snapshot.Games.Length; i++) Add(snapshot.Developers[i]);
            if ((flags & 4) != 0)
            {
                for (var i = 0; i < snapshot.Games.Length; i++)
                {
                    if (snapshot.Tags[i] is not { } tags) continue;
                    foreach (string tag in tags) Add(tag);
                }
            }
            if ((flags & 8) != 0)
                for (var i = 0; i < snapshot.Games.Length; i++) Add(snapshot.ChineseNames[i]);
            if ((flags & 16) != 0)
                for (var i = 0; i < snapshot.Games.Length; i++) Add(snapshot.OriginalNames[i]);

            UniqueValues = uniqueValues.ToArray();
            OccurrenceIds = occurrenceIds.ToArray();
        }

        public string[] UniqueValues { get; }
        public int[] OccurrenceIds { get; }
        public SearchTextCache.TextVariants[] Entries { get; private set; } = [];
        private long _cacheGeneration = -1;
        private string? _cultureName;

        public void EnsureEntries(SearchTextCache cache)
        {
            if (UniqueValues.Length > SearchTextCache.Capacity)
            {
                Entries = [];
                _cacheGeneration = -1;
                _cultureName = null;
                return;
            }
            long generation = cache.Generation;
            string cultureName = CultureInfo.CurrentCulture.Name;
            if (_cacheGeneration == generation && _cultureName == cultureName) return;
            Entries = cache.GetEntries(UniqueValues);
            _cacheGeneration = generation;
            _cultureName = cultureName;
        }
    }
}
