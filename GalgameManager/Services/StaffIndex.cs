using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using GalgameManager.Models;

namespace GalgameManager.Services;

internal sealed class StaffIndex
{
    private readonly ConcurrentDictionary<Guid, Staff> _staffs;
    private readonly object _lock = new();
    private readonly Dictionary<Guid, TrackedStaff> _knownStaffs = new();
    // 绝大多数姓名/ID 唯一：单值直接存 Staff，仅碰撞时升级为 HashSet，减少冷启动集合分配。
    private readonly Dictionary<string, object> _japaneseNameIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _englishNameIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object> _chineseNameIndex = new(StringComparer.Ordinal);
    private readonly Dictionary<string, object>[] _idIndexes;
    private readonly Dictionary<Guid, HashSet<Staff>> _staffsByGame = new();
    private List<Staff> _staffOrder = [];
    private Dictionary<Staff, int> _staffOrderIndex = new(ReferenceEqualityComparer.Instance);
    private bool _staffOrderDirty;
    private bool _requiresFullMatchScan;

    public StaffIndex(ConcurrentDictionary<Guid, Staff> staffs)
    {
        _staffs = staffs;
        _idIndexes = new Dictionary<string, object>[Galgame.PhraserNumber];
        for (var i = 0; i < _idIndexes.Length; i++)
            _idIndexes[i] = new Dictionary<string, object>(StringComparer.Ordinal);
    }

    public void AddOrUpdate(Staff staff)
    {
        lock (_lock)
        {
            _staffs[staff.Id] = staff;
            if (_knownStaffs.TryGetValue(staff.Id, out TrackedStaff? tracked))
            {
                if (ReferenceEquals(tracked.Staff, staff))
                {
                    UpdateIdentifiers(tracked, isInitial: false);
                    UpdateGames(tracked, isInitial: false);
                    return;
                }
                RemoveTracked(tracked);
            }

            tracked = new TrackedStaff(staff);
            _knownStaffs[staff.Id] = tracked;
            tracked.Staff.PropertyChanged += OnStaffPropertyChanged;
            UpdateIdentifiers(tracked, isInitial: true);
            UpdateGames(tracked, isInitial: true);
            _staffOrderDirty = true;
        }
    }

    public void Remove(Guid id)
    {
        lock (_lock)
        {
            _staffs.TryRemove(id, out _);
            if (_knownStaffs.Remove(id, out TrackedStaff? tracked))
                RemoveTracked(tracked);
            _staffOrderDirty = true;
        }
    }

    public List<Staff> GetAll()
    {
        lock (_lock)
        {
            EnsureStaffOrder();
            return _staffOrder.ToList();
        }
    }

    public Staff? GetBestMatch(StaffIdentifier identifier)
    {
        lock (_lock)
        {
            if (identifier.Ids.Length < Galgame.PhraserNumber || _requiresFullMatchScan)
                return FullScan(identifier);

            EnsureStaffOrder();
            Staff? singleCandidate = null;
            HashSet<Staff>? candidates = null;
            bool merged = false;
            AddCandidates(_japaneseNameIndex, identifier.JapaneseName);
            AddCandidates(_englishNameIndex, identifier.EnglishName);
            AddCandidates(_chineseNameIndex, identifier.ChineseName);
            for (var i = 0; i < Galgame.PhraserNumber; i++)
                AddCandidates(_idIndexes[i], identifier.Ids[i]);

            if (candidates is null)
            {
                if (singleCandidate is null) return null;
                return identifier.Match(singleCandidate) > 0 ? singleCandidate : null;
            }
            Staff? result = null;
            var maxScore = 0;
            var bestOrder = int.MaxValue;
            foreach (Staff staff in candidates)
            {
                int score = identifier.Match(staff);
                if (score == 0) continue;
                int order = _staffOrderIndex.GetValueOrDefault(staff, int.MaxValue);
                if (score > maxScore || (score == maxScore && order < bestOrder))
                {
                    result = staff;
                    maxScore = score;
                    bestOrder = order;
                }
            }
            return result;

            void AddCandidates(Dictionary<string, object> index, string? value)
            {
                if (value is null || !index.TryGetValue(value, out object? entry)) return;
                if (entry is Staff staff)
                {
                    if (candidates is null)
                    {
                        if (singleCandidate is null || ReferenceEquals(singleCandidate, staff))
                        {
                            singleCandidate = staff;
                            return;
                        }
                        candidates = new HashSet<Staff>(ReferenceEqualityComparer.Instance) { singleCandidate, staff };
                        singleCandidate = null;
                        merged = true;
                        return;
                    }
                    if (!merged)
                    {
                        candidates = new HashSet<Staff>(candidates, ReferenceEqualityComparer.Instance);
                        merged = true;
                    }
                    candidates.Add(staff);
                    return;
                }
                if (entry is not HashSet<Staff> bucket) return;
                if (candidates is null)
                {
                    if (singleCandidate is null)
                    {
                        candidates = bucket;
                        return;
                    }
                    candidates = new HashSet<Staff>(bucket, ReferenceEqualityComparer.Instance) { singleCandidate };
                    singleCandidate = null;
                    merged = true;
                    return;
                }
                if (!merged)
                {
                    candidates = new HashSet<Staff>(candidates, ReferenceEqualityComparer.Instance);
                    merged = true;
                }
                candidates.UnionWith(bucket);
            }
        }
    }

    public List<Staff> GetByGame(Guid gameUuid)
    {
        lock (_lock)
        {
            EnsureStaffOrder();
            if (!_staffsByGame.TryGetValue(gameUuid, out HashSet<Staff>? staffs) || staffs.Count == 0)
                return [];
            List<Staff> result = new(staffs);
            result.Sort(CompareStaffOrder);
            return result;
        }
    }

    private Staff? FullScan(StaffIdentifier identifier)
    {
        Staff? result = null;
        var maxScore = 0;
        foreach (Staff staff in _staffs.Values)
        {
            int score = identifier.Match(staff);
            if (score <= maxScore) continue;
            result = staff;
            maxScore = score;
        }
        return result;
    }

    private void EnsureStaffOrder()
    {
        if (!_staffOrderDirty) return;
        _staffOrder = _staffs.Values.ToList();
        _staffOrderIndex = new Dictionary<Staff, int>(_staffOrder.Count, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < _staffOrder.Count; i++)
            _staffOrderIndex.Add(_staffOrder[i], i);
        _staffOrderDirty = false;
    }

    private int CompareStaffOrder(Staff left, Staff right) =>
        _staffOrderIndex.GetValueOrDefault(left, int.MaxValue)
            .CompareTo(_staffOrderIndex.GetValueOrDefault(right, int.MaxValue));

    private void OnStaffPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is not Staff staff ||
            e.PropertyName is not (nameof(Staff.JapaneseName) or nameof(Staff.EnglishName)
                or nameof(Staff.ChineseName))) return;
        lock (_lock)
        {
            if (_knownStaffs.TryGetValue(staff.Id, out TrackedStaff? tracked) &&
                ReferenceEquals(tracked.Staff, staff))
                UpdateIdentifiers(tracked, isInitial: false);
        }
    }

    private void OnStaffGamesChanged(TrackedStaff tracked)
    {
        lock (_lock)
        {
            if (_knownStaffs.TryGetValue(tracked.Staff.Id, out TrackedStaff? current) &&
                ReferenceEquals(current, tracked))
                UpdateGames(tracked, isInitial: false);
        }
    }

    private void UpdateIdentifiers(TrackedStaff tracked, bool isInitial)
    {
        Staff staff = tracked.Staff;
        if (!isInitial)
        {
            // Ids 是裸数组，元素原地修改只能在 Save 边界重新索引；名字由 PropertyChanged 即时维护。
            RemoveFromIndex(_japaneseNameIndex, tracked.JapaneseName, staff);
            RemoveFromIndex(_englishNameIndex, tracked.EnglishName, staff);
            RemoveFromIndex(_chineseNameIndex, tracked.ChineseName, staff);
            for (var i = 0; i < Math.Min(tracked.Ids.Length, _idIndexes.Length); i++)
                RemoveFromIndex(_idIndexes[i], tracked.Ids[i], staff);
        }

        tracked.JapaneseName = staff.JapaneseName;
        tracked.EnglishName = staff.EnglishName;
        tracked.ChineseName = staff.ChineseName;
        tracked.Ids = (string?[])staff.Ids.Clone();
        if (tracked.Ids.Length < Galgame.PhraserNumber)
            _requiresFullMatchScan = true;

        AddToIndex(_japaneseNameIndex, tracked.JapaneseName, staff);
        AddToIndex(_englishNameIndex, tracked.EnglishName, staff);
        AddToIndex(_chineseNameIndex, tracked.ChineseName, staff);
        for (var i = 0; i < Math.Min(tracked.Ids.Length, _idIndexes.Length); i++)
            AddToIndex(_idIndexes[i], tracked.Ids[i], staff);
    }

    private void UpdateGames(TrackedStaff tracked, bool isInitial)
    {
        Staff staff = tracked.Staff;
        if (!isInitial)
        {
            foreach (Guid gameUuid in tracked.GameIds)
                RemoveFromGameIndex(gameUuid, staff);
            tracked.GameIds.Clear();
        }

        if (!ReferenceEquals(tracked.Games, staff.Games))
        {
            if (tracked.Games is not null)
                tracked.Games.CollectionChanged -= tracked.GamesChangedHandler;
            tracked.Games = staff.Games;
            tracked.GamesChangedHandler = (_, _) => OnStaffGamesChanged(tracked);
            tracked.Games.CollectionChanged += tracked.GamesChangedHandler;
        }

        if (staff.Games.Count == 0) return;
        if (tracked.GameIds.Capacity < staff.Games.Count)
            tracked.GameIds.Capacity = staff.Games.Count;
        foreach (StaffGame staffGame in staff.Games)
        {
            if (staffGame?.Game is null) continue;
            Guid gameUuid = staffGame.Game.Uuid;
            tracked.GameIds.Add(gameUuid);
            AddToGameIndex(gameUuid, staff);
        }
    }

    private void RemoveTracked(TrackedStaff tracked)
    {
        tracked.Staff.PropertyChanged -= OnStaffPropertyChanged;
        if (tracked.Games is not null)
            tracked.Games.CollectionChanged -= tracked.GamesChangedHandler;
        RemoveIdentifiers(tracked);
        foreach (Guid gameUuid in tracked.GameIds)
            RemoveFromGameIndex(gameUuid, tracked.Staff);
        tracked.GameIds.Clear();
    }

    private void RemoveIdentifiers(TrackedStaff tracked)
    {
        Staff staff = tracked.Staff;
        RemoveFromIndex(_japaneseNameIndex, tracked.JapaneseName, staff);
        RemoveFromIndex(_englishNameIndex, tracked.EnglishName, staff);
        RemoveFromIndex(_chineseNameIndex, tracked.ChineseName, staff);
        for (var i = 0; i < Math.Min(tracked.Ids.Length, _idIndexes.Length); i++)
            RemoveFromIndex(_idIndexes[i], tracked.Ids[i], staff);
    }

    private void AddToGameIndex(Guid gameUuid, Staff staff)
    {
        if (!_staffsByGame.TryGetValue(gameUuid, out HashSet<Staff>? staffs))
            _staffsByGame[gameUuid] = staffs = new HashSet<Staff>(ReferenceEqualityComparer.Instance);
        staffs.Add(staff);
    }

    private void RemoveFromGameIndex(Guid gameUuid, Staff staff)
    {
        if (!_staffsByGame.TryGetValue(gameUuid, out HashSet<Staff>? staffs)) return;
        staffs.Remove(staff);
        if (staffs.Count == 0)
            _staffsByGame.Remove(gameUuid);
    }

    private static void AddToIndex(Dictionary<string, object> index, string? key, Staff staff)
    {
        if (key is null) return;
        if (!index.TryGetValue(key, out object? existing))
        {
            index[key] = staff;
            return;
        }
        if (existing is HashSet<Staff> bucket)
        {
            bucket.Add(staff);
            return;
        }
        if (ReferenceEquals(existing, staff)) return;
        index[key] = new HashSet<Staff>(ReferenceEqualityComparer.Instance) { (Staff)existing, staff };
    }

    private static void RemoveFromIndex(Dictionary<string, object> index, string? key, Staff staff)
    {
        if (key is null || !index.TryGetValue(key, out object? existing)) return;
        if (existing is Staff single)
        {
            if (ReferenceEquals(single, staff))
                index.Remove(key);
            return;
        }
        if (existing is not HashSet<Staff> bucket) return;
        bucket.Remove(staff);
        if (bucket.Count == 0)
            index.Remove(key);
    }

    private sealed class TrackedStaff
    {
        public TrackedStaff(Staff staff)
        {
            Staff = staff;
        }

        public Staff Staff { get; }
        public string? JapaneseName { get; set; }
        public string? EnglishName { get; set; }
        public string? ChineseName { get; set; }
        public string?[] Ids { get; set; } = [];
        public List<Guid> GameIds { get; } = [];
        public ObservableCollection<StaffGame>? Games { get; set; }
        public NotifyCollectionChangedEventHandler? GamesChangedHandler { get; set; }
    }
}
