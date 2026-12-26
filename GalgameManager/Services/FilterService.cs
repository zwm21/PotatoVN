using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Models.Sources;
using GalgameManager.WinApp.Base.Models.Filters;

namespace GalgameManager.Services;

public class FilterService : IFilterService
{
    private const string TagFilterType = "Tag";
    private const string CategoryFilterType = "Category";
    private const string SourceFilterType = "Source";
    private const string StaffFilterType = "Staff";
    private const string ReleaseYearFilterType = "ReleaseYear";
    private const string PlayTimeFilterType = "PlayTime";

    public ObservableCollection<FilterBase> Filters;
    public event Action? OnFilterChanged;
    private readonly ILocalSettingsService _localSettingsService;
    private readonly Func<IStaffService> _staffServiceProvider;
    private readonly Func<ICategoryService> _categoryServiceProvider;
    private readonly Func<IGalgameSourceCollectionService> _sourceServiceProvider;
    private readonly Func<IGalgameCollectionService> _galgameServiceProvider;
    private readonly SemaphoreSlim _persistLock = new(1, 1);
    private bool _isInitializing;
    private int _batchDepth;
    private bool _batchDirty;
    private TagSnapshot? _tagSnapshot;

    public FilterService(ILocalSettingsService localSettingsService)
        : this(
            localSettingsService,
            App.GetService<IStaffService>,
            App.GetService<ICategoryService>,
            App.GetService<IGalgameSourceCollectionService>,
            App.GetService<IGalgameCollectionService>)
    {
    }

    internal FilterService(
        ILocalSettingsService localSettingsService,
        Func<IStaffService> staffServiceProvider,
        Func<ICategoryService> categoryServiceProvider,
        Func<IGalgameSourceCollectionService> sourceServiceProvider,
        Func<IGalgameCollectionService> galgameServiceProvider)
    {
        _localSettingsService = localSettingsService;
        _staffServiceProvider = staffServiceProvider;
        _categoryServiceProvider = categoryServiceProvider;
        _sourceServiceProvider = sourceServiceProvider;
        _galgameServiceProvider = galgameServiceProvider;
        _localSettingsService.OnSettingChanged += async (key, _) => await OnSettingChangedAsync(key);
        Filters = new ObservableCollection<FilterBase>();
    }

    public async Task InitAsync()
    {
        _isInitializing = true;
        try
        {
            Filters.Clear();
            await RestoreFiltersAsync();
            await SetFiltersAsync();
        }
        finally
        {
            _isInitializing = false;
        }

        await PersistFiltersAsync();
        OnFilterChanged?.Invoke();
    }

    public ObservableCollection<FilterBase> GetFilters() => Filters;

    public bool ApplyFilters(Galgame galgame)
    {
        return Filters.All(filter => filter.Revert ^ filter.Apply(galgame));
    }

    internal Func<Galgame, bool> CompileFilterPredicate()
    {
        if (Filters.Count == 0) return AlwaysTrueFilter;

        List<Func<Galgame, bool>> predicates = new(Filters.Count);
        HashSet<Galgame>? positive = null;
        HashSet<Galgame>? excluded = null;
        foreach (FilterBase filter in Filters)
        {
            Type filterType = filter.GetType();
            if (filterType == typeof(CategoryFilter))
            {
                Category? category = ((CategoryFilter)filter).CategoryOrNull;
                if (category is null)
                {
                    if (filter.Revert) return AlwaysFalseFilter;
                    continue;
                }
                AddSnapshotConstraint(ref positive, ref excluded, BuildGameSet(category.GalgamesX), filter.Revert);
            }
            else if (filterType == typeof(SourceFilter))
            {
                List<Models.Sources.GalgameAndPath> entries = ((SourceFilter)filter).Source.Galgames;
                HashSet<Galgame> members = new(entries.Count, ReferenceEqualityComparer.Instance);
                foreach (Models.Sources.GalgameAndPath entry in entries)
                    if (entry.Galgame is not null) members.Add(entry.Galgame);
                AddSnapshotConstraint(ref positive, ref excluded, members, filter.Revert);
            }
            else if (filterType == typeof(StaffFilter))
            {
                ObservableCollection<StaffGame> games = ((StaffFilter)filter).Staff.Games;
                HashSet<Galgame> members = new(games.Count, ReferenceEqualityComparer.Instance);
                foreach (StaffGame staffGame in games)
                    if (staffGame.Game is not null) members.Add(staffGame.Game);
                AddSnapshotConstraint(ref positive, ref excluded, members, filter.Revert);
            }
            else
            {
                predicates.Add(CompileLiveFilter(filter));
            }
        }

        if (positive is not null)
        {
            if (excluded is not null) positive.ExceptWith(excluded);
            if (positive.Count == 0) return AlwaysFalseFilter;
            predicates.Insert(0, game => positive.Contains(game));
        }
        else if (excluded is not null)
        {
            predicates.Insert(0, game => !excluded.Contains(game));
        }

        if (predicates.Count == 0) return AlwaysTrueFilter;
        if (predicates.Count == 1) return predicates[0];
        Func<Galgame, bool>[] compiled = predicates.ToArray();
        return game =>
        {
            for (var i = 0; i < compiled.Length; i++)
                if (!compiled[i](game)) return false;
            return true;
        };
    }

    private static void AddSnapshotConstraint(ref HashSet<Galgame>? positive, ref HashSet<Galgame>? excluded,
        HashSet<Galgame> members, bool revert)
    {
        if (!revert)
        {
            if (positive is null)
            {
                positive = members;
                return;
            }
            if (positive.Count > members.Count)
                (positive, members) = (members, positive);
            positive.RemoveWhere(game => !members.Contains(game));
            return;
        }

        if (positive is not null)
        {
            foreach (Galgame game in members)
                positive.Remove(game);
            return;
        }

        if (excluded is null)
            excluded = members;
        else
            excluded.UnionWith(members);
    }

    private static HashSet<Galgame> BuildGameSet(IReadOnlyList<Galgame> games)
    {
        HashSet<Galgame> members = new(games.Count, ReferenceEqualityComparer.Instance);
        for (var i = 0; i < games.Count; i++)
            if (games[i] is not null) members.Add(games[i]);
        return members;
    }

    private static Func<Galgame, bool> CompileLiveFilter(FilterBase filter)
    {
        bool revert = filter.Revert;
        Type filterType = filter.GetType();
        if (filterType == typeof(TagFilter))
        {
            string tag = ((TagFilter)filter).Tag;
            return revert
                ? game => !(game.Tags.Value is { } tags && tags.Contains(tag))
                : game => game.Tags.Value is { } tags && tags.Contains(tag);
        }
        if (filterType == typeof(ReleaseYearFilter))
        {
            int? year = ((ReleaseYearFilter)filter).Year;
            return revert
                ? game => CategoryDerivationHelper.TryGetReleaseYear(game) != year
                : game => CategoryDerivationHelper.TryGetReleaseYear(game) == year;
        }
        if (filterType == typeof(PlayTimeFilter))
        {
            PlayTimeBucket bucket = ((PlayTimeFilter)filter).Bucket;
            return revert
                ? game => CategoryDerivationHelper.GetPlayTimeBucket(game.TotalPlayTime) != bucket
                : game => CategoryDerivationHelper.GetPlayTimeBucket(game.TotalPlayTime) == bucket;
        }
        if (filterType == typeof(VirtualGameFilter))
            return revert ? game => !IsLocalGame(game) : static game => IsLocalGame(game);

        return revert ? game => !filter.Apply(game) : game => filter.Apply(game);
    }

    private static bool IsLocalGame(Galgame game)
    {
        ReadOnlyObservableCollection<GalgameAndPath> entries = game.SourceEntries;
        for (var i = 0; i < entries.Count; i++)
            if (entries[i].IsLocalInstallation) return true;
        return false;
    }

    private static readonly Func<Galgame, bool> AlwaysTrueFilter = static _ => true;
    private static readonly Func<Galgame, bool> AlwaysFalseFilter = static _ => false;

    public void AddFilter(FilterBase filter)
    {
        if (FindFilter(filter) is not null) return;
        Filters.Add(filter);
        if (filter is VirtualGameFilter)
            _localSettingsService.SaveSettingAsync(KeyValues.DisplayVirtualGame, false);
        NotifyFiltersChanged();
    }

    public void RemoveFilter(FilterBase filter)
    {
        FilterBase? existingFilter = FindFilter(filter);
        if (existingFilter is null) return;
        Filters.Remove(existingFilter);
        if (existingFilter is VirtualGameFilter)
            _localSettingsService.SaveSettingAsync(KeyValues.DisplayVirtualGame, true);
        NotifyFiltersChanged();
    }

    public void ClearFilters()
    {
        List<FilterBase> toRemove = Filters.Where(filter => filter is not VirtualGameFilter).ToList();
        foreach (FilterBase filter in toRemove)
            Filters.Remove(filter);
        NotifyFiltersChanged();
    }

    public void SetFilter(FilterBase filter) => NotifyFiltersChanged();

    /// <summary>
    /// 批量更新筛选器：期间抑制 OnFilterChanged 与持久化，结束时若发生过变更只通知一次。
    /// </summary>
    internal void RunBatch(Action action)
    {
        _batchDepth++;
        try
        {
            action();
        }
        finally
        {
            _batchDepth--;
            if (_batchDepth == 0 && _batchDirty)
            {
                _batchDirty = false;
                NotifyFiltersChanged();
            }
        }
    }

    private async Task OnSettingChangedAsync(string key)
    {
        if (key == KeyValues.DisplayVirtualGame)
            await SetFiltersAsync();
        else if (key == KeyValues.KeepFilters)
            await HandleKeepFiltersChangedAsync();
    }

    private async Task SetFiltersAsync()
    {
        if (await _localSettingsService.ReadSettingAsync<bool>(KeyValues.DisplayVirtualGame))
            RemoveFilter(typeof(VirtualGameFilter));
        else
            AddFilter(typeof(VirtualGameFilter));
    }

    private void AddFilter(
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] Type type)
    {
        if (Filters.Any(filter => filter.GetType() == type)) return;
        Filters.Add((Activator.CreateInstance(type) as FilterBase)!);
        NotifyFiltersChanged();
    }

    private void RemoveFilter(Type type)
    {
        if (Filters.Any(filter => filter.GetType() == type) == false) return;
        Filters.Remove(Filters.First(filter => filter.GetType() == type));
        NotifyFiltersChanged();
    }

    public async Task<List<FilterBase>> SearchFilters(string str)
    {
        List<FilterBase> result = new();
        if (str.Contains('/'))
            str = str[..(str.LastIndexOf('/') - 1)];
        SearchTextCache.SearchQuery query = SearchTextCache.Instance.CreateQuery(str);

        // 先刷新并快照 UI 线程管理的集合，避免后台 Task.Run 直接枚举引发跨线程集合修改竞争
        IEnumerable<CategoryGroup> categoryGroups = await _categoryServiceProvider().GetCategoryGroupsAsync();
        List<(CategoryGroupType Type, List<Category> Categories)> groupSnapshots = [];
        IReadOnlyList<string> allTags = [];
        List<FilterBase> activeFilters = [];
        IStaffService staffService = _staffServiceProvider();
        Dictionary<Guid, Staff> staffMap = [];

        await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
        {
            foreach (CategoryGroup categoryGroup in categoryGroups)
            {
                if (categoryGroup.Type == CategoryGroupType.Tag) continue;
                List<Category> categories = [.. categoryGroup.Categories];
                if (categoryGroup.Type is CategoryGroupType.Staff or CategoryGroupType.Seiyu)
                {
                    foreach (Category category in categories)
                    {
                        if (staffService.GetStaff(category.Id) is { } staff)
                            staffMap[category.Id] = staff;
                    }
                }
                groupSnapshots.Add((categoryGroup.Type, categories));
            }

            allTags = GetUniqueTagsSnapshot();
            activeFilters = [.. Filters];
        });

        await Task.Run(() =>
        {
            HashSet<int?> activeReleaseYears = [];
            HashSet<PlayTimeBucket> activePlayTimeBuckets = [];
            HashSet<Guid> activeStaffIds = [];
            HashSet<string> activeCategoryNames = new(StringComparer.Ordinal);
            HashSet<string> activeTagNames = new(StringComparer.Ordinal);
            var hasVirtualGameFilter = false;
            foreach (FilterBase filter in activeFilters)
            {
                switch (filter)
                {
                    case ReleaseYearFilter releaseYear:
                        activeReleaseYears.Add(releaseYear.Year);
                        break;
                    case PlayTimeFilter playTime:
                        activePlayTimeBuckets.Add(playTime.Bucket);
                        break;
                    case StaffFilter staff:
                        activeStaffIds.Add(staff.Staff.Id);
                        break;
                    case CategoryFilter category:
                        activeCategoryNames.Add(category.Name);
                        break;
                    case TagFilter tag:
                        activeTagNames.Add(tag.Name);
                        break;
                    case VirtualGameFilter:
                        hasVirtualGameFilter = true;
                        break;
                }
            }

            //Category & 派生过滤维度
            HashSet<string> addedCategories = new();
            HashSet<Guid> addedStaffs = new();
            foreach ((CategoryGroupType groupType, List<Category> categories) in groupSnapshots)
            {
                foreach (Category category in categories)
                {
                    if (!SearchTextCache.Instance.Contains(category.Name, query)) continue;
                    switch (groupType)
                    {
                        case CategoryGroupType.ReleaseYear:
                            int? year = CategoryDerivationHelper.ParseReleaseYearFromCategory(category);
                            if (!activeReleaseYears.Contains(year))
                                result.Add(new ReleaseYearFilter(year));
                            break;
                        case CategoryGroupType.PlayTime:
                            if (CategoryDerivationHelper.GetPlayTimeBucketFromId(category.Id) is { } bucket &&
                                !activePlayTimeBuckets.Contains(bucket))
                                result.Add(new PlayTimeFilter(bucket));
                            break;
                        case CategoryGroupType.Staff:
                        case CategoryGroupType.Seiyu:
                            if (addedStaffs.Add(category.Id) &&
                                staffMap.TryGetValue(category.Id, out Staff? staff) &&
                                !activeStaffIds.Contains(staff.Id))
                                result.Add(new StaffFilter(staff));
                            break;
                        default:
                            if (addedCategories.Add(category.Name) &&
                                !activeCategoryNames.Contains(category.Name))
                                result.Add(new CategoryFilter(category));
                            break;
                    }
                }
            }
            //Tags
            foreach (string tag in SearchTextCache.Instance.FilterValues(allTags, query))
            {
                if (!activeTagNames.Contains(tag))
                    result.Add(new TagFilter(tag));
            }
            result.RemoveAll(filter => activeTagNames.Contains(filter.Name));
            //本地游戏
            if (!hasVirtualGameFilter)
                result.Add(new VirtualGameFilter());
        });
        return result;
    }

    internal void ResetTagSnapshot() => _tagSnapshot = null;

    private IReadOnlyList<string> GetUniqueTagsSnapshot()
    {
        ObservableCollection<Galgame> games = _galgameServiceProvider().Galgames;
        if (_tagSnapshot is { } current && IsTagSnapshotCurrent(current, games)) return current.UniqueTags;

        Galgame[] gameArray = [.. games];
        string[]?[] tags = new string[]?[gameArray.Length];
        HashSet<string> seen = new(StringComparer.Ordinal);
        List<string> uniqueTags = [];
        for (var i = 0; i < gameArray.Length; i++)
        {
            ObservableCollection<string>? gameTags = gameArray[i].Tags.Value;
            tags[i] = gameTags is null ? null : [.. gameTags];
            if (gameTags is null) continue;
            foreach (string tag in gameTags)
            {
                if (seen.Add(tag)) uniqueTags.Add(tag);
            }
        }

        _tagSnapshot = new TagSnapshot(gameArray, tags, uniqueTags.ToArray());
        return _tagSnapshot.UniqueTags;
    }

    private static bool IsTagSnapshotCurrent(TagSnapshot snapshot, ObservableCollection<Galgame> games)
    {
        if (snapshot.Games.Length != games.Count) return false;
        for (var i = 0; i < games.Count; i++)
        {
            Galgame game = games[i];
            if (!ReferenceEquals(game, snapshot.Games[i])) return false;
            string[]? tags = snapshot.Tags[i];
            ObservableCollection<string>? currentTags = game.Tags.Value;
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

    private sealed class TagSnapshot(Galgame[] games, string[]?[] tags, string[] uniqueTags)
    {
        public Galgame[] Games { get; } = games;
        public string[]?[] Tags { get; } = tags;
        public string[] UniqueTags { get; } = uniqueTags;
    }

    private void NotifyFiltersChanged()
    {
        if (_batchDepth > 0)
        {
            _batchDirty = true;
            return;
        }
        OnFilterChanged?.Invoke();
        if (_isInitializing) return;
        _ = PersistFiltersAsync();
    }

    private FilterBase? FindFilter(FilterBase target)
        => Filters.FirstOrDefault(filter => IsSameFilter(filter, target));

    private static bool IsSameFilter(FilterBase left, FilterBase right)
    {
        if (left.GetType() != right.GetType()) return false;

        return left switch
        {
            TagFilter => left.Name == right.Name,
            CategoryFilter leftCategory when right is CategoryFilter rightCategory
                => leftCategory.Category.Id == rightCategory.Category.Id || left.Name == right.Name,
            SourceFilter leftSource when right is SourceFilter rightSource
                => leftSource.Source.Id == rightSource.Source.Id || leftSource.Source.Url == rightSource.Source.Url,
            StaffFilter leftStaff when right is StaffFilter rightStaff
                => leftStaff.Staff.Id == rightStaff.Staff.Id,
            ReleaseYearFilter leftYear when right is ReleaseYearFilter rightYear
                => leftYear.Year == rightYear.Year,
            PlayTimeFilter leftPlayTime when right is PlayTimeFilter rightPlayTime
                => leftPlayTime.Bucket == rightPlayTime.Bucket,
            VirtualGameFilter => true,
            _ => left.Name == right.Name,
        };
    }

    private async Task HandleKeepFiltersChangedAsync()
    {
        if (await _localSettingsService.ReadSettingAsync<bool>(KeyValues.KeepFilters))
            await PersistFiltersAsync();
        else
            await _localSettingsService.RemoveSettingAsync(KeyValues.Filters);
    }

    private async Task RestoreFiltersAsync()
    {
        if (await _localSettingsService.ReadSettingAsync<bool>(KeyValues.KeepFilters) == false)
            return;

        List<PersistedFilter> persistedFilters =
            await _localSettingsService.ReadSettingAsync<List<PersistedFilter>>(KeyValues.Filters) ?? [];
        foreach (PersistedFilter persistedFilter in persistedFilters)
        {
            FilterBase? filter = CreateFilter(persistedFilter);
            if (filter is null || FindFilter(filter) is not null) continue;
            filter.Revert = persistedFilter.Revert;
            Filters.Add(filter);
        }
    }

    private async Task PersistFiltersAsync()
    {
        await _persistLock.WaitAsync();
        try
        {
            if (!await _localSettingsService.ReadSettingAsync<bool>(KeyValues.KeepFilters))
            {
                await _localSettingsService.RemoveSettingAsync(KeyValues.Filters);
                return;
            }

            List<PersistedFilter> persistedFilters = Filters
                .Where(filter => filter is not VirtualGameFilter)
                .Select(CreatePersistedFilter)
                .Where(filter => filter is not null)
                .Cast<PersistedFilter>()
                .ToList();
            await _localSettingsService.SaveSettingAsync(KeyValues.Filters, persistedFilters);
        }
        finally
        {
            _persistLock.Release();
        }
    }

    private static PersistedFilter? CreatePersistedFilter(FilterBase filter)
    {
        return filter switch
        {
            TagFilter => new PersistedFilter
            {
                Type = TagFilterType,
                Name = filter.Name,
                Revert = filter.Revert,
            },
            CategoryFilter categoryFilter => new PersistedFilter
            {
                Type = CategoryFilterType,
                Name = categoryFilter.Name,
                Id = categoryFilter.Category.Id,
                Revert = filter.Revert,
            },
            SourceFilter sourceFilter => new PersistedFilter
            {
                Type = SourceFilterType,
                Name = sourceFilter.Name,
                Id = sourceFilter.Source.Id,
                Extra = sourceFilter.Source.Url,
                Revert = filter.Revert,
            },
            StaffFilter staffFilter => new PersistedFilter
            {
                Type = StaffFilterType,
                Name = staffFilter.Name,
                Id = staffFilter.Staff.Id,
                Revert = filter.Revert,
            },
            ReleaseYearFilter releaseYearFilter => new PersistedFilter
            {
                Type = ReleaseYearFilterType,
                Name = releaseYearFilter.Name,
                Extra = releaseYearFilter.Year?.ToString(),
                Revert = filter.Revert,
            },
            PlayTimeFilter playTimeFilter => new PersistedFilter
            {
                Type = PlayTimeFilterType,
                Name = playTimeFilter.Name,
                Extra = playTimeFilter.Bucket.ToString(),
                Revert = filter.Revert,
            },
            _ => null,
        };
    }

    private FilterBase? CreateFilter(PersistedFilter persistedFilter)
    {
        return persistedFilter.Type switch
        {
            TagFilterType when string.IsNullOrWhiteSpace(persistedFilter.Name) == false
                => new TagFilter(persistedFilter.Name),
            CategoryFilterType => CreateCategoryFilter(persistedFilter),
            SourceFilterType => CreateSourceFilter(persistedFilter),
            StaffFilterType => CreateStaffFilter(persistedFilter),
            ReleaseYearFilterType => new ReleaseYearFilter(
                int.TryParse(persistedFilter.Extra, out var year) ? year : null),
            PlayTimeFilterType when Enum.TryParse<PlayTimeBucket>(persistedFilter.Extra, out var bucket)
                => new PlayTimeFilter(bucket),
            _ => null,
        };
    }

    private FilterBase? CreateCategoryFilter(PersistedFilter persistedFilter)
    {
        ICategoryService categoryService = _categoryServiceProvider();
        Category? category = persistedFilter.Id is null
            ? null
            : categoryService.GetCategory(persistedFilter.Id.Value);
        if (category is null && persistedFilter.Name is not null)
        {
            Category? byName = categoryService.GetCategory(persistedFilter.Name);
            // 名称回退仅面向历史持久化分类，避免已删除的自定义分类误绑到同名虚拟分类
            if (byName is not null && !categoryService.IsVirtualCategory(byName))
                category = byName;
        }
        return category is null ? null : new CategoryFilter(category);
    }

    private FilterBase? CreateSourceFilter(PersistedFilter persistedFilter)
    {
        IGalgameSourceCollectionService sourceService = _sourceServiceProvider();
        Models.Sources.GalgameSourceBase? source = persistedFilter.Id is null
            ? null
            : sourceService.GetGalgameSourceFromId(persistedFilter.Id.Value);
        source ??= persistedFilter.Extra is null ? null : sourceService.GetGalgameSourceFromUrl(persistedFilter.Extra);
        return source is null ? null : new SourceFilter(source);
    }

    private FilterBase? CreateStaffFilter(PersistedFilter persistedFilter)
    {
        if (persistedFilter.Id is null && string.IsNullOrWhiteSpace(persistedFilter.Name)) return null;

        IStaffService staffService = _staffServiceProvider();
        if (persistedFilter.Id is { } staffId)
        {
            Staff? staff = staffService.GetStaff(staffId);
            return staff is null ? null : new StaffFilter(staff);
        }

        // 旧版未保存 Id 时仅在名称唯一命中时回退恢复；多人同名存在歧义时不猜测也不写回
        List<Staff> matches = staffService.GetStaffs()
            .Where(s => s.Name == persistedFilter.Name)
            .Take(2)
            .ToList();
        return matches.Count == 1 ? new StaffFilter(matches[0]) : null;
    }

    private sealed class PersistedFilter
    {
        public string Type { get; set; } = string.Empty;
        public string? Name { get; set; }
        public Guid? Id { get; set; }
        public string? Extra { get; set; }
        public bool Revert { get; set; }
    }
}
