using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using GalgameManager.Enums;
using GalgameManager.Models;

namespace GalgameManager.Services;

internal sealed class GalgameLookupIndex
{
    private static readonly int IdSlotCount = Galgame.PhraserNumber;

    private static readonly int[] UidExternalSlots =
    [
        (int)RssType.Bangumi,
        (int)RssType.Vndb,
        (int)RssType.Ymgal,
        (int)RssType.PotatoVn,
        (int)RssType.Steam,
    ];

    private readonly ObservableCollection<Galgame> _games;
    private readonly object _lock = new();
    private readonly Dictionary<Galgame, TrackedGame> _tracked = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<string, HashSet<Galgame>>[] _idIndexes;
    private readonly Dictionary<string, HashSet<Galgame>> _nameIndex = new(StringComparer.Ordinal);
    private readonly HashSet<Galgame> _nullNameGames = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Galgame, long> _order = new(ReferenceEqualityComparer.Instance);
    private long _nextOrder;
    private int _shortIdsArrayCount;

    public GalgameLookupIndex(ObservableCollection<Galgame> games)
    {
        _games = games;
        _idIndexes = new Dictionary<string, HashSet<Galgame>>[IdSlotCount];
        for (var i = 0; i < IdSlotCount; i++)
            _idIndexes[i] = new Dictionary<string, HashSet<Galgame>>(StringComparer.Ordinal);
    }

    public void OnCollectionChanged(NotifyCollectionChangedEventArgs args)
    {
        lock (_lock)
        {
            switch (args.Action)
            {
                case NotifyCollectionChangedAction.Add:
                {
                    List<Galgame> added = GetItems(args.NewItems);
                    int existingCount = _order.Count;
                    foreach (Galgame game in added)
                        AddTrackedLocked(game);
                    if (args.NewStartingIndex == existingCount)
                    {
                        foreach (Galgame game in added)
                            _order[game] = _nextOrder++;
                    }
                    else
                    {
                        RebuildOrderLocked();
                    }
                    break;
                }
                case NotifyCollectionChangedAction.Remove:
                    foreach (Galgame game in GetItems(args.OldItems))
                        RemoveTrackedLocked(game);
                    break;
                case NotifyCollectionChangedAction.Replace:
                    foreach (Galgame game in GetItems(args.OldItems))
                        RemoveTrackedLocked(game);
                    foreach (Galgame game in GetItems(args.NewItems))
                        AddTrackedLocked(game);
                    RebuildOrderLocked();
                    break;
                case NotifyCollectionChangedAction.Move:
                    RebuildOrderLocked();
                    break;
                case NotifyCollectionChangedAction.Reset:
                    RebuildAllLocked();
                    break;
            }
        }
    }

    public void RefreshGame(Galgame game)
    {
        lock (_lock)
        {
            if (!_tracked.TryGetValue(game, out TrackedGame? tracked)) return;
            if (!ReferenceEquals(tracked.NameProperty, game.Name))
            {
                UnbindNameLocked(tracked);
                BindNameLocked(tracked);
            }
            UpdateIdsLocked(tracked);
            UpdateNameLocked(tracked);
        }
    }

    public void RefreshAll()
    {
        lock (_lock)
        {
            foreach (Galgame game in _games)
            {
                if (_tracked.TryGetValue(game, out TrackedGame? tracked))
                {
                    UpdateIdsLocked(tracked);
                    UpdateNameLocked(tracked);
                }
                else
                {
                    AddTrackedLocked(game);
                    RebuildOrderLocked();
                }
            }
        }
    }

    public Galgame? GetGalgameFromId(string? id, RssType rssType)
    {
        if (id is null) return null;
        int slot = (int)rssType;
        lock (_lock)
        {
            if (slot < 0 || slot >= IdSlotCount || _shortIdsArrayCount > 0)
                return LinearGetFromId(id, slot);
            if (!_idIndexes[slot].TryGetValue(id, out HashSet<Galgame>? bucket) || bucket.Count == 0)
                return null;

            Galgame? result = null;
            long bestOrder = long.MaxValue;
            List<Galgame>? stale = null;
            foreach (Galgame game in bucket)
            {
                string?[]? ids = game.Ids;
                if (ids is null || ids.Length <= slot) return LinearGetFromId(id, slot);
                if (ids[slot] != id)
                {
                    (stale ??= []).Add(game);
                    continue;
                }
                long order = GetOrderLocked(game);
                if (order < bestOrder)
                {
                    bestOrder = order;
                    result = game;
                }
            }
            if (stale is not null)
            {
                foreach (Galgame game in stale)
                    if (_tracked.TryGetValue(game, out TrackedGame? tracked)) UpdateIdsLocked(tracked);
            }
            return result;
        }
    }

    public Galgame? GetGalgameFromName(string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        lock (_lock)
        {
            if (!_nameIndex.TryGetValue(name, out HashSet<Galgame>? bucket) || bucket.Count == 0)
                return null;
            Galgame? result = null;
            long bestOrder = long.MaxValue;
            List<Galgame>? stale = null;
            foreach (Galgame game in bucket)
            {
                if (!string.Equals(game.Name.Value, name, StringComparison.Ordinal))
                {
                    (stale ??= []).Add(game);
                    continue;
                }
                long order = GetOrderLocked(game);
                if (order < bestOrder)
                {
                    bestOrder = order;
                    result = game;
                }
            }
            if (stale is not null)
            {
                foreach (Galgame game in stale)
                    if (_tracked.TryGetValue(game, out TrackedGame? tracked)) UpdateNameLocked(tracked);
            }
            return result;
        }
    }

    public Galgame? GetGalgameFromUidSame(GalgameUid uid)
    {
        lock (_lock)
        {
            if (_shortIdsArrayCount > 0) return LinearGetFromUidSame(uid);

            Galgame? result = null;
            long bestOrder = long.MaxValue;
            List<Galgame>? stale = null;
            string? bangumiId = uid.BangumiId;
            if (!string.IsNullOrEmpty(bangumiId) &&
                _idIndexes[(int)RssType.Bangumi].TryGetValue(bangumiId, out HashSet<Galgame>? bangumiBucket) &&
                ConsiderUidBucket(bangumiBucket, uid, ref result, ref bestOrder, ref stale))
                return LinearGetFromUidSame(uid);
            string? vndbId = uid.VndbId;
            if (!string.IsNullOrEmpty(vndbId) &&
                _idIndexes[(int)RssType.Vndb].TryGetValue(vndbId, out HashSet<Galgame>? vndbBucket) &&
                ConsiderUidBucket(vndbBucket, uid, ref result, ref bestOrder, ref stale))
                return LinearGetFromUidSame(uid);
            string? ymgalId = uid.YmgalId;
            if (!string.IsNullOrEmpty(ymgalId) &&
                _idIndexes[(int)RssType.Ymgal].TryGetValue(ymgalId, out HashSet<Galgame>? ymgalBucket) &&
                ConsiderUidBucket(ymgalBucket, uid, ref result, ref bestOrder, ref stale))
                return LinearGetFromUidSame(uid);
            string? pvnId = uid.PvnId;
            if (!string.IsNullOrEmpty(pvnId) &&
                _idIndexes[(int)RssType.PotatoVn].TryGetValue(pvnId, out HashSet<Galgame>? pvnBucket) &&
                ConsiderUidBucket(pvnBucket, uid, ref result, ref bestOrder, ref stale))
                return LinearGetFromUidSame(uid);
            string? steamAppId = uid.SteamAppId;
            if (!string.IsNullOrEmpty(steamAppId) &&
                _idIndexes[(int)RssType.Steam].TryGetValue(steamAppId, out HashSet<Galgame>? steamBucket) &&
                ConsiderUidBucket(steamBucket, uid, ref result, ref bestOrder, ref stale))
                return LinearGetFromUidSame(uid);
            if (uid.Name is null)
            {
                if (_nullNameGames.Count > 0 &&
                    ConsiderUidBucket(_nullNameGames, uid, ref result, ref bestOrder, ref stale))
                    return LinearGetFromUidSame(uid);
            }
            else if (_nameIndex.TryGetValue(uid.Name, out HashSet<Galgame>? nameBucket) &&
                     ConsiderUidBucket(nameBucket, uid, ref result, ref bestOrder, ref stale))
            {
                return LinearGetFromUidSame(uid);
            }

            if (stale is not null)
            {
                foreach (Galgame game in stale)
                    if (_tracked.TryGetValue(game, out TrackedGame? tracked))
                    {
                        UpdateIdsLocked(tracked);
                        UpdateNameLocked(tracked);
                    }
            }
            return result;
        }
    }

    private bool ConsiderUidBucket(HashSet<Galgame> bucket, GalgameUid uid, ref Galgame? result,
        ref long bestOrder, ref List<Galgame>? stale)
    {
        foreach (Galgame game in bucket)
        {
            if (ReferenceEquals(game, result)) continue;
            if (!_tracked.TryGetValue(game, out TrackedGame? tracked)) continue;
            if (!IsUidSnapshotCurrent(tracked)) (stale ??= []).Add(game);
            string?[]? ids = game.Ids;
            if (ids is null || ids.Length < Galgame.PhraserNumber) return true;
            if (!IsSameUid(game, uid)) continue;
            long order = GetOrderLocked(game);
            if (order < bestOrder)
            {
                bestOrder = order;
                result = game;
            }
        }
        return false;
    }

    private static bool IsUidSnapshotCurrent(TrackedGame tracked)
    {
        string?[]? ids = tracked.Game.Ids;
        string?[] snapshot = tracked.IdsSnapshot;
        if (ids is null || ids.Length != snapshot.Length) return false;
        foreach (int slot in UidExternalSlots)
            if (ids[slot] != snapshot[slot]) return false;
        return string.Equals(tracked.Game.Name?.Value, tracked.NameSnapshot, StringComparison.Ordinal);
    }

    private static bool IsSameUid(Galgame game, GalgameUid uid)
    {
        string?[] ids = game.Ids;
        string? bangumiId = ids[(int)RssType.Bangumi];
        string? vndbId = ids[(int)RssType.Vndb];
        string? ymgalId = ids[(int)RssType.Ymgal];
        string? pvnId = ids[(int)RssType.PotatoVn];
        string? steamAppId = ids[(int)RssType.Steam];
        var containValue = false;
        if (!string.IsNullOrEmpty(bangumiId) && !string.IsNullOrEmpty(uid.BangumiId))
        {
            containValue = true;
            if (bangumiId != uid.BangumiId) return false;
        }
        if (!string.IsNullOrEmpty(vndbId) && !string.IsNullOrEmpty(uid.VndbId))
        {
            containValue = true;
            if (vndbId != uid.VndbId) return false;
        }
        if (!string.IsNullOrEmpty(ymgalId) && !string.IsNullOrEmpty(uid.YmgalId))
        {
            containValue = true;
            if (ymgalId != uid.YmgalId) return false;
        }
        if (!string.IsNullOrEmpty(pvnId) && !string.IsNullOrEmpty(uid.PvnId))
        {
            containValue = true;
            if (pvnId != uid.PvnId) return false;
        }
        if (!string.IsNullOrEmpty(steamAppId) && !string.IsNullOrEmpty(uid.SteamAppId))
        {
            containValue = true;
            if (steamAppId != uid.SteamAppId) return false;
        }
        if (containValue) return true;
        return game.Name.Value == uid.Name;
    }

    private static string? GetUidExternalId(GalgameUid uid, int slot) => slot switch
    {
        (int)RssType.Bangumi => uid.BangumiId,
        (int)RssType.Vndb => uid.VndbId,
        (int)RssType.Ymgal => uid.YmgalId,
        (int)RssType.PotatoVn => uid.PvnId,
        (int)RssType.Steam => uid.SteamAppId,
        _ => null,
    };

    private Galgame? LinearGetFromId(string id, int slot)
    {
        foreach (Galgame game in _games)
            if (game.Ids[slot] == id) return game;
        return null;
    }

    private Galgame? LinearGetFromUidSame(GalgameUid uid)
    {
        foreach (Galgame game in _games)
            if (game.Uid.IsSame(uid)) return game;
        return null;
    }

    private void AddTrackedLocked(Galgame game)
    {
        if (_tracked.ContainsKey(game)) return;
        TrackedGame tracked = new(game);
        _tracked.Add(game, tracked);
        tracked.PropertyChangedHandler = (_, args) => OnGamePropertyChanged(tracked, args);
        game.PropertyChanged += tracked.PropertyChangedHandler;
        BindNameLocked(tracked);
        UpdateIdsLocked(tracked);
        UpdateNameLocked(tracked);
    }

    private void RemoveTrackedLocked(Galgame game)
    {
        if (!_tracked.Remove(game, out TrackedGame? tracked)) return;
        UnbindNameLocked(tracked);
        if (tracked.PropertyChangedHandler is not null)
            game.PropertyChanged -= tracked.PropertyChangedHandler;
        RemoveIdsLocked(tracked);
        RemoveNameLocked(tracked);
        _order.Remove(game);
    }

    private void RebuildAllLocked()
    {
        foreach (TrackedGame tracked in _tracked.Values)
        {
            UnbindNameLocked(tracked);
            if (tracked.PropertyChangedHandler is not null)
                tracked.Game.PropertyChanged -= tracked.PropertyChangedHandler;
        }
        _tracked.Clear();
        for (var i = 0; i < _idIndexes.Length; i++)
            _idIndexes[i].Clear();
        _nameIndex.Clear();
        _nullNameGames.Clear();
        _order.Clear();
        _shortIdsArrayCount = 0;
        _nextOrder = 0;
        foreach (Galgame game in _games)
        {
            AddTrackedLocked(game);
            _order[game] = _nextOrder++;
        }
    }

    private void RebuildOrderLocked()
    {
        _order.Clear();
        long order = 0;
        foreach (Galgame game in _games)
            _order[game] = order++;
        _nextOrder = order;
    }

    private long GetOrderLocked(Galgame game) =>
        _order.TryGetValue(game, out long order) ? order : long.MaxValue;

    private void OnGamePropertyChanged(TrackedGame tracked, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Galgame.Name))
        {
            lock (_lock)
            {
                if (!IsTrackedLocked(tracked)) return;
                UnbindNameLocked(tracked);
                BindNameLocked(tracked);
                UpdateNameLocked(tracked);
            }
        }
        else if (args.PropertyName == nameof(Galgame.Ids))
        {
            lock (_lock)
            {
                if (!IsTrackedLocked(tracked)) return;
                UpdateIdsLocked(tracked);
            }
        }
    }

    private void OnNameValueChanged(TrackedGame tracked)
    {
        lock (_lock)
        {
            if (!IsTrackedLocked(tracked)) return;
            UpdateNameLocked(tracked);
        }
    }

    private bool IsTrackedLocked(TrackedGame tracked) =>
        _tracked.TryGetValue(tracked.Game, out TrackedGame? current) && ReferenceEquals(current, tracked);

    private void BindNameLocked(TrackedGame tracked)
    {
        LockableProperty<string> nameProperty = tracked.Game.Name;
        tracked.NameProperty = nameProperty;
        tracked.NameChangedHandler = _ => OnNameValueChanged(tracked);
        nameProperty.OnValueChanged += tracked.NameChangedHandler;
    }

    private static void UnbindNameLocked(TrackedGame tracked)
    {
        if (tracked.NameProperty is not null && tracked.NameChangedHandler is not null)
            tracked.NameProperty.OnValueChanged -= tracked.NameChangedHandler;
        tracked.NameProperty = null;
        tracked.NameChangedHandler = null;
    }

    private void UpdateIdsLocked(TrackedGame tracked)
    {
        RemoveIdsLocked(tracked);
        string?[] ids = tracked.Game.Ids ?? [];
        if (ids.Length < Galgame.PhraserNumber) _shortIdsArrayCount++;
        tracked.IdsSnapshot = (string?[])ids.Clone();
        tracked.IsShortIds = ids.Length < Galgame.PhraserNumber;
        int count = Math.Min(ids.Length, IdSlotCount);
        for (var i = 0; i < count; i++)
        {
            string? value = ids[i];
            if (value is not null) AddToIndex(_idIndexes[i], value, tracked.Game);
        }
    }

    private void RemoveIdsLocked(TrackedGame tracked)
    {
        if (tracked.IsShortIds) _shortIdsArrayCount--;
        string?[] snapshot = tracked.IdsSnapshot;
        int count = Math.Min(snapshot.Length, IdSlotCount);
        for (var i = 0; i < count; i++)
        {
            string? value = snapshot[i];
            if (value is not null) RemoveFromIndex(_idIndexes[i], value, tracked.Game);
        }
        tracked.IdsSnapshot = [];
        tracked.IsShortIds = false;
    }

    private void UpdateNameLocked(TrackedGame tracked)
    {
        RemoveNameLocked(tracked);
        string? name = tracked.Game.Name?.Value;
        tracked.NameSnapshot = name;
        if (name is null)
            _nullNameGames.Add(tracked.Game);
        else
            AddToIndex(_nameIndex, name, tracked.Game);
    }

    private void RemoveNameLocked(TrackedGame tracked)
    {
        string? snapshot = tracked.NameSnapshot;
        if (snapshot is null)
            _nullNameGames.Remove(tracked.Game);
        else
            RemoveFromIndex(_nameIndex, snapshot, tracked.Game);
        tracked.NameSnapshot = null;
    }

    private static List<Galgame> GetItems(System.Collections.IList? items)
    {
        List<Galgame> result = [];
        if (items is null) return result;
        foreach (object? item in items)
            if (item is Galgame game) result.Add(game);
        return result;
    }

    private static void AddToIndex(Dictionary<string, HashSet<Galgame>> index, string key, Galgame game)
    {
        if (!index.TryGetValue(key, out HashSet<Galgame>? bucket))
            index[key] = bucket = new HashSet<Galgame>(ReferenceEqualityComparer.Instance);
        bucket.Add(game);
    }

    private static void RemoveFromIndex(Dictionary<string, HashSet<Galgame>> index, string key, Galgame game)
    {
        if (!index.TryGetValue(key, out HashSet<Galgame>? bucket)) return;
        bucket.Remove(game);
        if (bucket.Count == 0) index.Remove(key);
    }

    private sealed class TrackedGame
    {
        public TrackedGame(Galgame game)
        {
            Game = game;
        }

        public Galgame Game { get; }
        public string?[] IdsSnapshot { get; set; } = [];
        public string? NameSnapshot { get; set; }
        public bool IsShortIds { get; set; }
        public LockableProperty<string>? NameProperty { get; set; }
        public Action<string?>? NameChangedHandler { get; set; }
        public PropertyChangedEventHandler? PropertyChangedHandler { get; set; }
    }
}
