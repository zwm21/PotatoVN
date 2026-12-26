using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using LiteDB;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Services;

public class CategoryService : ICategoryService
{
    private ObservableCollection<CategoryGroup> _categoryGroups = new();
    private readonly IGalgameCollectionService _galgameService;
    private readonly IBgTaskService _bgTaskService;
    private readonly IInfoService _infoService;
    private readonly IStaffService? _staffService;
    private CategoryGroup? _developerGroup, _statusGroup, _engineGroup,
        _releaseYearGroup, _tagGroup, _playTimeGroup, _staffGroup, _seiyuGroup;
    private readonly Category[] _statusCategory = new Category[6];
    private bool _isInit;
    private volatile bool _staffRegistryPrimed;
    internal Func<bool> IsOnUiThreadCheck { get; set; } = () => UiThreadInvokeHelper.IsOnUiThread;
    private long _virtualDirtyVersion = 1;
    private long _virtualSyncedVersion;
    private readonly HashSet<Guid> _knownVirtualCategoryIds = [];
    private readonly object _virtualLock = new();
    private readonly Dictionary<Galgame, GameSubscription> _gameSubscriptions = new();
    private readonly Dictionary<Staff, StaffSubscription> _staffSubscriptions = new();
    private readonly Dictionary<Galgame, GameVirtualState> _gameVirtualStates = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<int, VirtualBucket> _yearBuckets = new();
    private VirtualBucket? _unknownYearBucket;
    private readonly Dictionary<string, VirtualBucket> _tagBuckets = new(StringComparer.Ordinal);
    private readonly Dictionary<PlayTimeBucket, VirtualBucket> _playTimeBuckets = new();
    private readonly Dictionary<Guid, StaffVirtualState> _staffStates = new();
    private readonly Dictionary<Galgame, HashSet<Guid>> _staffIdsByGame = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Guid, Staff> _knownStaffs = new();
    private readonly HashSet<Galgame> _dirtyGames = new(ReferenceEqualityComparer.Instance);
    private readonly HashSet<Guid> _dirtyStaffIds = [];
    private readonly HashSet<Galgame> _indexedGames = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Galgame, int> _gameOrder = new(ReferenceEqualityComparer.Instance);
    private bool _fullVirtualRebuildNeeded = true;
    private bool _virtualStateInitialized;
    private bool _pureReorderPending;
    private readonly Dictionary<CategoryGroup, List<Category>> _pendingGroupCategories = new();
    private readonly HashSet<Category> _categorySubscriptions = new(ReferenceEqualityComparer.Instance);
    private bool _categoryIndexDirty = true;
    private Dictionary<Guid, CategoryGroup> _groupsById = new();
    private Dictionary<Guid, Category> _virtualCategoriesById = new();
    private Dictionary<Guid, Category> _persistedCategoriesById = new();
    private Dictionary<string, Category> _virtualCategoriesByName = new(StringComparer.Ordinal);
    private Dictionary<string, Category> _persistedCategoriesByName = new(StringComparer.Ordinal);
    private HashSet<Category> _virtualCategories = new(ReferenceEqualityComparer.Instance);
    private Dictionary<Guid, (List<Category> Categories, int Count)> _groupCategorySnapshots = new();
    private readonly ILocalSettingsService _localSettings;
    private ILiteCollection<CategoryGroup> _groupDbSet = null!;
    private ILiteCollection<Category> _categoryDbSet = null!;
    private ILiteCollection<BsonDocument> _rawCategoryDbSet = null!;
    private readonly IMessenger _bus;

    public CategoryGroup? GetGroup(Guid id)
    {
        EnsureVirtualGroupsUpToDate();
        lock (_virtualLock)
        {
            EnsureCategoryIndexesCurrent();
            return _groupsById.GetValueOrDefault(id);
        }
    }

    public CategoryGroup StatusGroup => _statusGroup!;
    public CategoryGroup DeveloperGroup => _developerGroup!;
    public CategoryGroup EngineGroup => _engineGroup!;
    public CategoryGroup ReleaseYearGroup => _releaseYearGroup!;
    public CategoryGroup TagGroup => _tagGroup!;
    public CategoryGroup PlayTimeGroup => _playTimeGroup!;
    public CategoryGroup StaffGroup => _staffGroup!;
    public CategoryGroup SeiyuGroup => _seiyuGroup!;

    public CategoryService(ILocalSettingsService localSettings, IGalgameCollectionService galgameService,
        IInfoService infoService, IMessenger bus, IBgTaskService bgTaskService, IStaffService? staffService = null)
    {
        _localSettings = localSettings;
        _infoService = infoService;
        // 只依赖接口成员，不再向下转型为具体类，便于单元测试注入mock
        _galgameService = galgameService;
        _bus = bus;
        _bgTaskService = bgTaskService;
        _staffService = staffService;
        SeedStaticVirtualCategoryIds();
    }

    public async Task Init()
    {
        if (_isInit) return;

        _groupDbSet = _localSettings.Database.GetCollection<CategoryGroup>("category_group");
        _categoryDbSet = _localSettings.Database.GetCollection<Category>("category");
        _rawCategoryDbSet = _localSettings.Database.GetCollection<BsonDocument>("category");
        HashSet<Guid>? persistedCategoryIds = null;
        await LiteDbUpgrade();
        await LoadDataAsync();
        await Upgrade();
        await ImportAsync();

        InitStatusGroup();
        InitDeveloperGroup();
        InitEngineGroup();

        foreach (Galgame g in _galgameService.Galgames)
            SubscribeGame(g);
        _galgameService.Galgames.CollectionChanged += (_, args) => HandleGameCollectionChanged(args);
        _galgameService.GalgameMutated += (_, args) => HandleGalgameMutated(args);
        _galgameService.GalgameDeletedEvent += HandleGalgameDeleted;
        if (_staffService is not null)
        {
            _staffService.OnStaffSaved += HandleStaffSaved;
            _staffService.OnStaffDeleted += HandleStaffDeleted;
            _staffService.OnGameStaffChanged += HandleGameStaffChanged;
        }

        // 给Galgame注入Category
        Dictionary<Galgame, HashSet<Category>> injectedCategories = new(ReferenceEqualityComparer.Instance);
        foreach (Category category in _categoryGroups.SelectMany(group => group.Categories))
        {
            foreach (Galgame g in category.GalgamesX)
            {
                if (!injectedCategories.TryGetValue(g, out HashSet<Category>? categories))
                {
                    categories = new HashSet<Category>(ReferenceEqualityComparer.Instance);
                    foreach (Category existing in g.Categories)
                        categories.Add(existing);
                    injectedCategories.Add(g, categories);
                }

                if (categories.Add(category))
                    g.Categories.Add(category);
            }
        }

        InitVirtualGroups();
        RefreshVirtualGroups();
        lock (_virtualLock)
            MigrateCollidingPersistedCategories(cleanOrphans: true, persistedCategoryIds);

        _isInit = true;
        // 迁移须在初始化完成后执行，避免 Save 触发的虚拟分类刷新清空尚未建立的游戏关系。
        try
        {
            await MigrateCombinedDeveloperCategories();
        }
        catch (Exception e)
        {
            Serilog.Log.Error(e, "CategoryService: migrate combined developer categories failed");
        }
        return;

        async Task LoadDataAsync()
        {
            await Task.Run(() =>
            {
                List<Category> categories = _categoryDbSet.FindAll().ToList();
                persistedCategoryIds = categories.Select(category => category.Id).ToHashSet();
                Dictionary<Guid, Category> categoryById = new();
                foreach (Category category in categories)
                {
                    ManagedPathHelper.HydrateCategory(category, AppStoragePaths.LocalDataPath);
                    categoryById.TryAdd(category.Id, category);
                }
                foreach(Category category in categories)
                foreach (Guid uuid in category.GetLoadedGalgameIds())
                {
                    Galgame? galgame = _galgameService.GetGalgameFromUuid(uuid);
                    if (galgame is not null) category.GalgamesX.Add(galgame);
                    else //不应该发生
                        _infoService.Event(EventType.NotCriticalUnexpectedError, InfoBarSeverity.Error,
                            $"Galgame {uuid} not found");
                }
                _categoryGroups = new ObservableCollection<CategoryGroup>(_groupDbSet.FindAll());
                List<CategoryGroup> leakedVirtualGroups = _categoryGroups.Where(IsVirtualGroup).ToList();
                foreach (CategoryGroup leakedGroup in leakedVirtualGroups)
                {
                    _categoryGroups.Remove(leakedGroup);
                    if (_localSettings.IsDatabaseUsable)
                        _groupDbSet.Delete(leakedGroup.Id);
                }
                foreach (CategoryGroup group in _categoryGroups)
                foreach (Guid id in group.GetLoadedCategoryIds())
                {
                    Category? category = categoryById.GetValueOrDefault(id);
                    if (category is not null) group.Categories.Add(category);
                    else //不应该发生
                        _infoService.Event(EventType.NotCriticalUnexpectedError, InfoBarSeverity.Error,
                            $"Category {id} not found");
                }
            });
        }
    }

    public async Task<ObservableCollection<CategoryGroup>> GetCategoryGroupsAsync()
    {
        if (_isInit == false)
            await Init();
        else
            await UiThreadInvokeHelper.RunOnUiThreadAsync(EnsureVirtualGroupsUpToDate);
        return _categoryGroups;
    }

    /// <summary>
    /// 新增分类组
    /// </summary>
    /// <param name="name">分类组名</param>
    /// <returns>创建的分类组</returns>
    public CategoryGroup AddCategoryGroup(string name)
    {
        CategoryGroup newGroup = new(name, CategoryGroupType.Custom);
        lock (_virtualLock)
        {
            _categoryGroups.Add(newGroup);
            _categoryIndexDirty = true;
        }
        Save(categoryGroup: newGroup);
        NotifyCategoryGroupChanged(newGroup, CategoryGroupChangeType.GroupAdded);
        return newGroup;
    }

    /// <summary>
    /// 删除分类组
    /// </summary>
    /// <param name="categoryGroup">分类组</param>
    public void DeleteCategoryGroup(CategoryGroup categoryGroup)
    {
        if (IsVirtualGroup(categoryGroup)) return;
        lock (_virtualLock)
        {
            foreach (Category category in categoryGroup.Categories) // 删除分类组里的分类（如果没有其他分类组在用的话）
            {
                if (_categoryGroups.Count(group => group.Categories.Contains(category)) == 1)
                {
                    category.Delete();
                    _categoryDbSet.Delete(category.Id);
                }
            }
            _categoryGroups.Remove(categoryGroup);
            _categoryIndexDirty = true;
        }
        _groupDbSet.Delete(categoryGroup.Id);
        NotifyCategoryGroupChanged(categoryGroup, CategoryGroupChangeType.GroupRemoved);
    }

    /// <summary>
    /// 将源分类合并到目标分类，然后删除源分类 <br/>
    /// 如果目标分类和源分类相同，则不进行任何操作
    /// </summary>
    /// <param name="target">目标分类</param>
    /// <param name="source">源分类</param>
    public void Merge(Category target, Category source)
    {
        EnsureVirtualGroupsUpToDate();
        if (target == source || IsProtectedVirtualCategory(target) || IsProtectedVirtualCategory(source)) return;
        target.Add(source);
        if (source.Ids is not null)
            target.Ids = ExternalWebsiteHelper.MergeIds(target.Ids, source.Ids);
        Save(target);
        DeleteCategory(source);
    }

    public Category? GetCategory(Guid id)
    {
        EnsureVirtualGroupsUpToDate();
        lock (_virtualLock)
        {
            EnsureCategoryIndexesCurrent();
            return _virtualCategoriesById.GetValueOrDefault(id)
                   ?? _persistedCategoriesById.GetValueOrDefault(id);
        }
    }

    public Category? GetCategory(string name)
    {
        EnsureVirtualGroupsUpToDate();
        lock (_virtualLock)
        {
            EnsureCategoryIndexesCurrent();
            return _persistedCategoriesByName.GetValueOrDefault(name)
                   ?? _virtualCategoriesByName.GetValueOrDefault(name);
        }
    }

    /// <summary>
    /// 删除分类
    /// </summary>
    /// <param name="category">分类</param>
    public void DeleteCategory(Category category)
    {
        if (IsVirtualCategory(category)) return;
        List<CategoryGroup> affectedGroups = [];
        lock (_virtualLock)
        {
            category.Delete();
            foreach (CategoryGroup categoryGroup in _categoryGroups)
            {
                if (IsVirtualGroup(categoryGroup)) continue;
                if (categoryGroup.Categories.Remove(category))
                {
                    affectedGroups.Add(categoryGroup);
                    _categoryIndexDirty = true;
                }
            }
        }
        foreach (CategoryGroup categoryGroup in affectedGroups)
        {
            Save(categoryGroup: categoryGroup);
            NotifyCategoryGroupChanged(categoryGroup, CategoryGroupChangeType.CategoryRemoved, category);
        }
        _categoryDbSet.Delete(category.Id);
    }

    public void AddCategoryToGroup(CategoryGroup categoryGroup, Category category)
    {
        EnsureVirtualGroupsUpToDate();
        if (IsVirtualGroup(categoryGroup)) return;
        if (IsProtectedVirtualCategory(category)) return;
        lock (_virtualLock)
        {
            if (categoryGroup.Categories.Contains(category)) return;
            categoryGroup.Categories.Add(category);
            _categoryIndexDirty = true;
        }
        Save(categoryGroup: categoryGroup);
        NotifyCategoryGroupChanged(categoryGroup, CategoryGroupChangeType.CategoryAdded, category);
    }

    public void RemoveCategoryFromGroup(CategoryGroup categoryGroup, Category category)
    {
        if (IsVirtualGroup(categoryGroup)) return;
        lock (_virtualLock)
        {
            if (categoryGroup.Categories.Remove(category) == false) return;
            _categoryIndexDirty = true;
        }

        Save(categoryGroup: categoryGroup);
        NotifyCategoryGroupChanged(categoryGroup, CategoryGroupChangeType.CategoryRemoved, category);
    }

    /// <summary>
    /// 更新某个分类的信息（目前只有开发商的图片）
    /// </summary>
    /// <param name="category"></param>
    public void UpdateCategory(Category category)
    {
        _ = EnqueueCategoryImageDownloadAsync(category);
    }

    /// <summary>
    /// 更新所有游戏的分类（开发商及游玩状态）
    /// </summary>
    public async Task UpdateAllGames()
    {
        IList<Galgame> games = _galgameService.Galgames;
        foreach (Galgame game in games)
        {
            try
            {
                await UpdateCategory(game, updateDeveloper: true, updateStatus: true, updateEngine: true);
            }
            catch (Exception e)
            {
                _infoService.DeveloperEvent(msg: $"failed to update category for game {game.Name.Value}", e: e);
            }
        }
        //todo:空Category删除
    }

    /// <summary>
    /// 根据某个游戏的信息更新各种分类（受设置中自动分类控制，若关闭自动分类则什么都不做）
    /// </summary>
    /// <param name="galgame">游戏</param>
    /// <param name="updateDeveloper">是否根据开发商信息更新开发商分类组</param>
    /// <param name="updateStatus">是否根据游玩状态信息更新游玩状态分类组</param>
    private async Task UpdateCategory(Galgame galgame, bool updateDeveloper = false, bool updateStatus = false, bool updateEngine = false)
    {
        if (_isInit == false) await Init();
        // 更新开发商分类组
        if (updateDeveloper && await _localSettings.ReadSettingAsync<bool>(KeyValues.AutoCategory))
        {
            //移除旧的开发商分类
            RemoveDeveloperCategories(galgame);

            if (!string.IsNullOrWhiteSpace(galgame.Developer?.Value) && galgame.Developer.Value != Galgame.DefaultString)
            {
                foreach (string developerStr in SplitDevelopers(galgame.Developer.Value))
                {
                    Category developer = await GetOrCreateDeveloperCategory(developerStr);
                    developer.Add(galgame);
                    Save(category: developer);
                }
            }
        }
        // 更新游玩状态分类
        if (updateStatus && await _localSettings.ReadSettingAsync<bool>(KeyValues.AutoCategory))
        {
            Category? playType = GetStatusCategory(galgame);
            if (playType == _statusCategory[(int)galgame.PlayType]) return;
            if (playType is not null)
            {
                playType.Remove(galgame);
                Save(category: playType);
            }
            _statusCategory[(int)galgame.PlayType].Add(galgame);
            Save(category: _statusCategory[(int)galgame.PlayType]);
        }
        // 更新引擎分类组
        if (updateEngine && await _localSettings.ReadSettingAsync<bool>(KeyValues.AutoCategory)
            && !string.IsNullOrWhiteSpace(galgame.Engine?.Value) && galgame.Engine.Value != Galgame.DefaultString)
        {
            //移除旧的引擎分类
            Category? old = GetEngineCategory(galgame);
            if (old is not null)
            {
                old.Remove(galgame);
                Save(category: old);
            }

            var engineString = galgame.Engine.Value!;
            Category? engine = _engineGroup!.Categories.FirstOrDefault(c =>
                string.Equals(c.Name, engineString, StringComparison.CurrentCultureIgnoreCase));
            if (engine is null)
            {
                engine = new Category(engineString);
                Save(category: engine);
                AddCategoryToGroup(_engineGroup!, engine);
            }
            engine.Add(galgame);
            Save(category: engine);
        }

    }

    private async Task EnqueueCategoryImageDownloadAsync(Category category)
    {
        try
        {
            if (_isInit == false) await Init();
            if (IsInCategoryGroup(category, CategoryGroupType.Developer) == false) return;

            DownloadCategoryImageTask? task = _bgTaskService.GetBgTask<DownloadCategoryImageTask>(string.Empty);
            var isNew = false;
            if (task is null)
            {
                task = _bgTaskService.CreateBgTask<DownloadCategoryImageTask>();
                isNew = true;
            }
            task.AddCategory(category);
            if (isNew) _ = _bgTaskService.AddBgTask(task);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(msg: "failed to enqueue category image download task", e: e);
        }
    }

    /// <summary>
    /// 保存分类信息
    /// </summary>
    /// <param name="category">要保存的分类</param>
    /// <param name="categoryGroup">要保存的分类组</param>
    public void Save(Category? category = null, CategoryGroup? categoryGroup = null)
    {
        if (!_localSettings.IsDatabaseUsable) return;
        EnsureVirtualGroupsUpToDate();
        if (category is not null)
        {
            if (!IsProtectedVirtualCategory(category))
                _rawCategoryDbSet.Upsert(ManagedPathHelper.ToStorageDocument(category, AppStoragePaths.LocalDataPath));
        }
        else if (categoryGroup is not null && !IsVirtualGroup(categoryGroup))
        {
            List<Category> categoriesToSave;
            lock (_virtualLock)
            {
                RemoveVirtualCategories(categoryGroup);
                categoriesToSave = [.. categoryGroup.Categories];
            }
            _groupDbSet.Upsert(categoryGroup);
            MarkCategoryIndexDirty();
            foreach (Category c in categoriesToSave)
                _rawCategoryDbSet.Upsert(ManagedPathHelper.ToStorageDocument(c, AppStoragePaths.LocalDataPath));
        }
    }

    private void NotifyCategoryGroupChanged(CategoryGroup group, CategoryGroupChangeType changeType,
        Category? category = null)
    {
        if (!_isInit) return;

        _bus.Send(new CategoryGroupChangedArg
        {
            Group = group,
            Category = category,
            ChangeType = changeType
        });
    }

    /// <summary>
    /// 保存所有分类信息
    /// </summary>
    private async Task SaveAllAsync()
    {
        if (!_localSettings.IsDatabaseUsable) return;
        List<CategoryGroup> persistedGroups;
        List<Category> persistedCategories = [];
        lock (_virtualLock)
        {
            persistedGroups = _categoryGroups
                .Where(g => !IsVirtualGroup(g))
                .ToList();
            foreach (CategoryGroup group in persistedGroups)
            {
                RemoveVirtualCategories(group);
                persistedCategories.AddRange(group.Categories);
            }
        }
        await Task.Run(() =>
        {
            _groupDbSet.Upsert(persistedGroups);
            List<BsonDocument> categoryDocuments = persistedCategories
                .Select(category => ManagedPathHelper.ToStorageDocument(category, AppStoragePaths.LocalDataPath))
                .ToList();
            _rawCategoryDbSet.Upsert(categoryDocuments);
        }); //防止阻塞UI线程
    }

    private static string[] SplitDevelopers(string? value) => DeveloperParser.Parse(value).ToArray();

    private void RemoveDeveloperCategories(Galgame galgame)
    {
        List<Category> oldCategories = galgame.Categories
            .Where(category => _developerGroup!.Categories.Contains(category))
            .ToList();
        foreach (Category oldCategory in oldCategories)
        {
            oldCategory.Remove(galgame);
            Save(oldCategory);
        }
    }

    private async Task<Category> GetOrCreateDeveloperCategory(string developerStr)
    {
        Producer producer = ProducerDataHelper.FindUniqueByName(developerStr) ?? new Producer(developerStr);
        Category? developer = _developerGroup!.Categories.FirstOrDefault(category =>
            producer.Names.Any(name => string.Equals(name, category.Name, StringComparison.CurrentCultureIgnoreCase)));
        if (developer is not null)
            return developer;

        developer = new Category(producer.Name);
        Save(developer);
        AddCategoryToGroup(_developerGroup!, developer);
        await EnqueueCategoryImageDownloadAsync(developer);
        return developer;
    }

    private async Task MigrateCombinedDeveloperCategories()
    {
        if (!await _localSettings.ReadSettingAsync<bool>(KeyValues.AutoCategory))
            return;

        List<Category> combinedCategories = _developerGroup!.Categories
            .Where(category => DeveloperParser.ContainsSeparator(category.Name) &&
                               SplitDevelopers(category.Name).Length > 1)
            .ToList();
        foreach (Category combinedCategory in combinedCategories)
        {
            string[] categoryDevelopers = SplitDevelopers(combinedCategory.Name);
            List<(Galgame Game, string[] Developers)> matchedGames = combinedCategory.GalgamesX
                .Select(game => (Game: game, Developers: SplitDevelopers(game.Developer?.Value)))
                .Where(item => item.Developers.Length > 1 &&
                               item.Developers.SequenceEqual(categoryDevelopers, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (matchedGames.Count == 0)
                continue;

            foreach ((Galgame game, string[] developers) in matchedGames)
            {
                foreach (string developer in developers)
                {
                    Category developerCategory = await GetOrCreateDeveloperCategory(developer);
                    developerCategory.Add(game);
                    Save(developerCategory);
                }
                combinedCategory.Remove(game);
            }

            if (combinedCategory.GalgamesX.Count == 0)
                DeleteCategory(combinedCategory);
            else
                Save(combinedCategory);
        }
    }

    /// <summary>
    /// 获取开发商分类，如果没有则返回null
    /// </summary>
    public Category? GetDeveloperCategory(Galgame galgame) =>
        GetCategoryInGroup(galgame.Categories, _developerGroup!);

    /// <summary>
    /// 获取引擎分类，如果没有则返回null
    /// </summary>
    public Category? GetEngineCategory(Galgame galgame) =>
        GetCategoryInGroup(galgame.Categories, _engineGroup!);

    /// <summary>
    /// 获取状态分类，如果没有则返回null
    /// </summary>
    private Category? GetStatusCategory(Galgame galgame) =>
        GetCategoryInGroup(galgame.Categories, _statusGroup!);

    private static Category? GetCategoryInGroup(ObservableCollection<Category> categories, CategoryGroup group)
    {
        foreach (Category category in categories)
            if (group.Categories.Contains(category))
                return category;
        return null;
    }

    private void InitStatusGroup()
    {
        // 不知道为什么会保存多个游玩状态，先把多余的删了，临时解决方案
        // todo: 找到真正bug来源
        try
        {
            List<CategoryGroup> status = _categoryGroups.Where(g => g.Type == CategoryGroupType.Status).ToList();
            if (status.Count > 1)
            {
                CategoryGroup toKeep = status.First();
                foreach (CategoryGroup group in status.Skip(1))
                    if (group.GamesCount > toKeep.GamesCount)
                        toKeep = group;
                foreach (CategoryGroup group in status.Where(g => g != toKeep))
                {
                    _categoryGroups.Remove(group);
                    _groupDbSet.Delete(group.Id);
                }
            }
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }

        _statusGroup = _categoryGroups.FirstOrDefault(group => group.Type == CategoryGroupType.Status);
        if (_statusGroup is null)
        {
            _statusGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_Status"),
                CategoryGroupType.Status);
            _categoryGroups.Add(_statusGroup);
            SetStatusCategory();
            foreach(Galgame game in _galgameService.Galgames.Where(g => GetStatusCategory(g) is null))
                _statusCategory[(int)game.PlayType].Add(game);
        }
        else
            SetStatusCategory();

        return;

        void SetStatusCategory()
        {
            (Guid, PlayType)[] statusGuids =
            [
                (new Guid("00000000-0000-0000-0000-000000000001"), PlayType.None),
                (new Guid("00000000-0000-0000-0000-000000000002"), PlayType.Played),
                (new Guid("00000000-0000-0000-0000-000000000003"), PlayType.Playing),
                (new Guid("00000000-0000-0000-0000-000000000004"), PlayType.Shelved),
                (new Guid("00000000-0000-0000-0000-000000000005"), PlayType.Abandoned),
                (new Guid("00000000-0000-0000-0000-000000000006"), PlayType.WantToPlay),
            ];
            foreach ((Guid guid, PlayType type) in statusGuids)
            {
                Category? category = _statusGroup!.Categories.FirstOrDefault(c => c.Id == guid);
                if (category is null)
                {
                    category = new Category(type.GetLocalized()) { Id = guid };
                    Save(category: category);
                    AddCategoryToGroup(_statusGroup, category);
                }
                _statusCategory[(int)type] = category;
            }
        }
    }

    private void InitDeveloperGroup()
    {
        try
        {
            _developerGroup = _categoryGroups.First(cg => cg.Type == CategoryGroupType.Developer);
            _developerGroup.Name = ResourceExtensions.GetLocalized("CategoryService_Developer");
        }
        catch
        {
            _developerGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_Developer"),
                CategoryGroupType.Developer);
            _categoryGroups.Add(_developerGroup);
            Save(categoryGroup: _developerGroup);
        }
    }

    private void InitEngineGroup()
    {
        try
        {
            _engineGroup = _categoryGroups.First(cg => cg.Type == CategoryGroupType.Engine);
            _engineGroup.Name = ResourceExtensions.GetLocalized("CategoryService_Engine");
        }
        catch
        {
            _engineGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_Engine"),
                CategoryGroupType.Engine);
            _categoryGroups.Add(_engineGroup);
            Save(categoryGroup: _engineGroup);
        }
    }

    private async Task ImportAsync()
    {
        LocalSettingStatus? status =
            await _localSettings.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true);
        if (status?.ImportCategory is not false) return;
        foreach (CategoryGroup group in _categoryGroups)
        foreach (Category category in group.Categories)
        {
            if (await _localSettings.GetImageFromImportAsync(category.ImagePath) is { } path)
                category.ImagePath = path;
        }
        status.ImportCategory = true;
        await SaveAllAsync();
        await _localSettings.SaveSettingAsync(KeyValues.DataStatus, status, true);
    }

    #region UPGRADE

    /// <summary>
    /// 旧的存储格式与新的存储格式不兼容，需要升级
    /// </summary>
    private async Task Upgrade()
    {
        LocalSettingStatus status =
            await _localSettings.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true)
            ?? new();
        // 改变游戏索引格式，since v1.8.0
        await UpdateGameIndexFormat(status);
        // 添加“想玩”分类，since v1.8.0
        await AddWantToPlayCategory(status);
        // 给各分类添加LastPlayed字段, since v1.8.0
        if (!status.CategoryAddLastPlayed)
        {
            foreach (CategoryGroup group in _categoryGroups)
            foreach (Category category in group.Categories)
                category.UpdateLastPlayed();
            await SaveAllAsync();
            status.CategoryAddLastPlayed = true;
            await _localSettings.SaveSettingAsync(KeyValues.DataStatus, status, true);
        }
    }

    private async Task UpdateGameIndexFormat(LocalSettingStatus status)
    {
        if (status.CategoryGameIndexUpgrade) return;
        try
        {
            var template = new[]
            {
                // CategoryGroup
                new
                {
                    Categories = new[]
                    {
                        // Category
                        new
                        {
                            Galgames = new[] { string.Empty }, //List of paths
                        },
                    },
                },
            };
            var tmp = await _localSettings.ReadOldSettingAsync(KeyValues.CategoryGroups, template);
            if (tmp is not null)
            {
                for (var i = 0; i < tmp.Length && i < _categoryGroups.Count; i++)
                {
                    // ReSharper disable once ConditionIsAlwaysTrueOrFalse
                    if (tmp[i].Categories is null) continue;
                    for (var j = 0; j < tmp[i].Categories.Length && j < _categoryGroups[i].Categories.Count; j++)
                    {
                        // ReSharper disable once ConditionIsAlwaysTrueOrFalse
                        if (tmp[i].Categories[j].Galgames is null) continue;
                        foreach (var path in tmp[i].Categories[j].Galgames)
                        {
                            // ActivationService会先完成GalgameSourceCollectionService.InitAsync，
                            // 再初始化CategoryService，因此旧版路径升级执行到这里时SourceEntries已经重建完成。
                            Galgame? galgame = _galgameService.Galgames.FirstOrDefault(g =>
                                g.SourceEntries.Any(e => Utils.ArePathsEqual(e.Path, path)));
                            if (galgame is not null) _categoryGroups[i].Categories[j].Add(galgame);
                        }
                    }
                }
            }
            await SaveAllAsync();
            status.CategoryGameIndexUpgrade = true;
            await _localSettings.SaveSettingAsync(KeyValues.DataStatus, status, true);
        }
        catch (Exception e)
        {
            _infoService.Event(EventType.UpgradeError, InfoBarSeverity.Warning, "升级分类存储格式（游戏索引方案）失败", e);
        }
    }

    private async Task AddWantToPlayCategory(LocalSettingStatus status)
    {
        if (status.CategoryAddWantToPlay) return;
        try
        {
            CategoryGroup? statusGroup = _categoryGroups.FirstOrDefault(g => g.Type == CategoryGroupType.Status);
            if (statusGroup is not null)
            {
                var containsWantToPlay =
                    statusGroup.Categories.Any(c => c.Id == new Guid("00000000-0000-0000-0000-000000000006"));
                if (!containsWantToPlay)
                {
                    AddCategoryToGroup(statusGroup, new Category(PlayType.WantToPlay.GetLocalized())
                        { Id = new Guid("00000000-0000-0000-0000-000000000006") });
                }
            }
            status.CategoryAddWantToPlay = true;
            await _localSettings.SaveSettingAsync(KeyValues.DataStatus, status, true);
        }
        catch (Exception e)
        {
            _infoService.Event(EventType.UpgradeError, InfoBarSeverity.Warning, "添加“想玩”分类失败", e);
        }
    }

    private async Task LiteDbUpgrade()
    {
        LocalSettingStatus status =
            await _localSettings.ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true) ?? new();
        if (status.CategoryLiteDbUpgrade) return;
        try
        {
            //读取旧JSON格式数据
            _categoryGroups = await _localSettings.ReadSettingAsync<ObservableCollection<CategoryGroup>>
                                  (KeyValues.CategoryGroups, true, converters: new() { new GalgameAndUidConverter() })
                              ?? new ObservableCollection<CategoryGroup>();
            // 旧路径索引依赖 data.categoryGroups.json，必须在删除旧 JSON 前完成迁移。
            await UpdateGameIndexFormat(status);
            foreach (CategoryGroup group in _categoryGroups)
                group.Categories.ForEach(c => c.GalgamesX.RemoveNull());
            //升级为LiteDB保存
            await Task.Run(() =>
            {
                _groupDbSet.Upsert(_categoryGroups);
                foreach (CategoryGroup group in _categoryGroups)
                {
                    List<BsonDocument> categoryDocuments = group.Categories
                        .Select(category => ManagedPathHelper.ToStorageDocument(category, AppStoragePaths.LocalDataPath))
                        .ToList();
                    _rawCategoryDbSet.Upsert(categoryDocuments);
                }
            });
            await _localSettings.RemoveSettingAsync(KeyValues.CategoryGroups, true);
        }
        catch (Exception e)
        {
            _infoService.Event(EventType.AppError, InfoBarSeverity.Error, "升级为LiteDB失败", e);
        }
        status.CategoryLiteDbUpgrade = true;
        await _localSettings.SaveSettingAsync(KeyValues.DataStatus, status, true);
    }

    #endregion

    /// <summary>
    /// 是否在某个type的分类组中
    /// </summary>
    /// <param name="category">分类</param>
    /// <param name="type">type</param>
    public bool IsInCategoryGroup(Category category, CategoryGroupType type)
    {
        lock (_virtualLock)
            return _categoryGroups.Any(g => g.Type == type &&
                (g.Categories.Contains(category) ||
                 (IsVirtualGroup(g) && category.IsVirtual && g.Categories.Any(c => c.Id == category.Id))));
    }

    private static bool IsVirtualGroup(CategoryGroup group) =>
        CategoryDerivationHelper.IsVirtualGroupType(group.Type)
        || CategoryDerivationHelper.IsVirtualGroupId(group.Id);

    public bool IsVirtualCategory(Category category)
    {
        lock (_virtualLock)
        {
            EnsureCategoryIndexesCurrent();
            return category.IsVirtual || _virtualCategories.Contains(category);
        }
    }

    private bool IsProtectedVirtualCategory(Category category) =>
        IsVirtualCategory(category) || IsKnownVirtualCategoryId(category.Id);

    private bool IsKnownVirtualCategoryId(Guid id)
    {
        lock (_virtualLock)
        {
            if (_knownVirtualCategoryIds.Contains(id)) return true;
            EnsureCategoryIndexesCurrent();
            if (_virtualCategoriesById.ContainsKey(id)) return true;
        }
        return _staffService?.GetStaff(id) is not null;
    }

    private void SeedStaticVirtualCategoryIds()
    {
        lock (_virtualLock)
        {
            _knownVirtualCategoryIds.Add(CategoryDerivationHelper.UnknownYearCategoryId);
            foreach (PlayTimeBucket bucket in Enum.GetValues<PlayTimeBucket>())
                _knownVirtualCategoryIds.Add(CategoryDerivationHelper.GetPlayTimeBucketCategoryId(bucket));
        }
    }

    private bool RegisterVirtualCategoryId(Guid id) => _knownVirtualCategoryIds.Add(id);

    private void RemoveVirtualCategories(CategoryGroup group)
    {
        if (group.Categories.RemoveAll(IsProtectedVirtualCategory) > 0)
            MarkCategoryIndexDirty();
    }

    private void MigrateCollidingPersistedCategories(bool cleanOrphans,
        IReadOnlyCollection<Guid>? persistedCategoryIds = null)
    {
        List<CategoryGroup> persistedGroups = _categoryGroups.Where(group => !IsVirtualGroup(group)).ToList();
        HashSet<Category> migratedCategories = [];
        HashSet<CategoryGroup> dirtyGroups = [];
        HashSet<Guid> migratedOldIds = [];

        foreach (CategoryGroup group in persistedGroups)
        {
            foreach (Category category in group.Categories)
            {
                if (IsKnownVirtualCategoryId(category.Id))
                {
                    migratedCategories.Add(category);
                    dirtyGroups.Add(group);
                }
            }
        }

        if (_localSettings.IsDatabaseUsable)
        {
            foreach (Category category in migratedCategories)
            {
                migratedOldIds.Add(category.Id);
                _categoryDbSet.Delete(category.Id);
            }
        }

        foreach (Category category in migratedCategories)
        {
            Guid nextId;
            do
            {
                nextId = Guid.NewGuid();
            } while (IsKnownVirtualCategoryId(nextId));
            category.Id = nextId;
        }

        if (!_localSettings.IsDatabaseUsable) return;

        foreach (Category category in migratedCategories)
            _rawCategoryDbSet.Upsert(ManagedPathHelper.ToStorageDocument(category, AppStoragePaths.LocalDataPath));
        foreach (CategoryGroup group in dirtyGroups)
            _groupDbSet.Upsert(group);

        if (!cleanOrphans && migratedCategories.Count == 0) return;

        List<Guid> orphanCollidingIds = persistedCategoryIds is not null
            ? persistedCategoryIds
                .Where(id => IsKnownVirtualCategoryId(id) && !migratedOldIds.Contains(id))
                .ToList()
            : _categoryDbSet.FindAll()
                .Where(c => IsKnownVirtualCategoryId(c.Id))
                .Select(c => c.Id)
                .ToList();
        foreach (Guid orphanId in orphanCollidingIds)
            _categoryDbSet.Delete(orphanId);
        _categoryIndexDirty = true;
    }

    private void HandleGameCollectionChanged(NotifyCollectionChangedEventArgs args)
    {
        if (!_isInit) return;
        if (args.Action == NotifyCollectionChangedAction.Reset)
        {
            HashSet<Galgame> current = new(_galgameService.Galgames, ReferenceEqualityComparer.Instance);
            lock (_virtualLock)
            {
                if (current.SetEquals(_indexedGames))
                {
                    _pureReorderPending = true;
                    Interlocked.Increment(ref _virtualDirtyVersion);
                    return;
                }
                List<Galgame> removed = _indexedGames.Where(game => !current.Contains(game)).ToList();
                List<Galgame> added = current.Where(game => !_indexedGames.Contains(game)).ToList();
                _indexedGames.Clear();
                _indexedGames.UnionWith(current);
                foreach (Galgame game in removed) UnsubscribeGame(game);
                foreach (Galgame game in added) SubscribeGame(game);
                _fullVirtualRebuildNeeded = true;
                Interlocked.Increment(ref _virtualDirtyVersion);
            }
            return;
        }

        if (args.Action == NotifyCollectionChangedAction.Move)
        {
            lock (_virtualLock)
            {
                RebuildGameOrder();
                _pureReorderPending = true;
                Interlocked.Increment(ref _virtualDirtyVersion);
            }
            return;
        }

        List<Galgame> oldGames = args.OldItems?.OfType<Galgame>().ToList() ?? [];
        List<Galgame> newGames = args.NewItems?.OfType<Galgame>().ToList() ?? [];
        lock (_virtualLock)
        {
            foreach (Galgame game in oldGames) _indexedGames.Remove(game);
            foreach (Galgame game in newGames) _indexedGames.Add(game);
            RebuildGameOrder();
        }
        foreach (Galgame game in oldGames)
        {
            UnsubscribeGame(game);
            MarkGameDirty(game);
        }
        foreach (Galgame game in newGames)
        {
            SubscribeGame(game);
            MarkGameDirty(game);
        }
    }

    private void RebuildGameOrder()
    {
        Dictionary<Galgame, int> order = new(ReferenceEqualityComparer.Instance);
        var index = 0;
        foreach (Galgame game in _galgameService.Galgames)
            order[game] = index++;
        _gameOrder = order;
    }

    private void HandlePureGameReorder(List<Category> notifyCategories)
    {
        RebuildGameOrder();
        foreach (VirtualBucket bucket in EnumerateBuckets())
        {
            bucket.OrderedGames.Sort((left, right) =>
                _gameOrder.GetValueOrDefault(left, int.MaxValue)
                    .CompareTo(_gameOrder.GetValueOrDefault(right, int.MaxValue)));
            RescanBucket(bucket);
            SyncBucket(bucket, notifyCategories);
        }
    }

    private IEnumerable<VirtualBucket> EnumerateBuckets()
    {
        foreach (VirtualBucket bucket in _yearBuckets.Values) yield return bucket;
        if (_unknownYearBucket is not null) yield return _unknownYearBucket;
        foreach (VirtualBucket bucket in _tagBuckets.Values) yield return bucket;
        foreach (VirtualBucket bucket in _playTimeBuckets.Values) yield return bucket;
    }

    private void HandleGalgameMutated(GalgameMutationEventArgs args)
    {
        if (!_isInit) return;
        Galgame game = args.Game;
        if (args.Changes.HasFlag(GalgameChangeKind.Added))
        {
            lock (_virtualLock)
            {
                if (_indexedGames.Add(game))
                    RebuildGameOrder();
            }
            SubscribeGame(game);
            MarkGameDirty(game);
            HandleGalPropertyChanged(game, nameof(Galgame.Developer), game.Developer.Value);
            HandleGalPropertyChanged(game, nameof(Galgame.Engine), game.Engine.Value);
            HandleGalPropertyChanged(game, nameof(Galgame.PlayType), game.PlayType);
            HandleGalPropertyChanged(game, nameof(Galgame.LastPlayTime), game.LastPlayTime);
            return;
        }

        if (args.Changes.HasFlag(GalgameChangeKind.Metadata))
        {
            HandleGalPropertyChanged(game, nameof(Galgame.Developer), game.Developer.Value);
            HandleGalPropertyChanged(game, nameof(Galgame.Engine), game.Engine.Value);
        }
        const GalgameChangeKind virtualChanges = GalgameChangeKind.Metadata | GalgameChangeKind.Images |
                                                GalgameChangeKind.PlayStatus;
        if ((args.Changes & virtualChanges) != 0)
            MarkGameDirty(game);
    }

    private void HandleGalgameDeleted(Galgame game)
    {
        UnsubscribeGame(game);
        lock (_virtualLock)
        {
            if (_indexedGames.Remove(game))
                RebuildGameOrder();
        }
        List<Category> categories = game.Categories.ToList();
        foreach (Category category in categories)
        {
            category.Remove(game);
            Save(category);
        }
        MarkGameDirty(game);
    }

    private void HandleStaffSaved(Staff staff) => TrackStaff(staff);

    private void TrackStaff(Staff staff)
    {
        lock (_virtualLock)
        {
            if (_knownStaffs.TryGetValue(staff.Id, out Staff? previous) && !ReferenceEquals(previous, staff))
                UnsubscribeStaff(previous);
            _knownStaffs[staff.Id] = staff;
        }
        SubscribeStaff(staff);
        MarkStaffDirty(staff.Id);
    }

    private void HandleStaffDeleted(Staff staff)
    {
        UnsubscribeStaff(staff);
        lock (_virtualLock)
        {
            if (_knownStaffs.TryGetValue(staff.Id, out Staff? current) && ReferenceEquals(current, staff))
                _knownStaffs.Remove(staff.Id);
        }
        MarkStaffDirty(staff.Id);
    }

    private void HandleGameStaffChanged(Galgame game)
    {
        HashSet<Guid> previousStaffIds = [];
        lock (_virtualLock)
        {
            if (_staffIdsByGame.TryGetValue(game, out HashSet<Guid>? staffIds))
                previousStaffIds.UnionWith(staffIds);
        }

        if (_staffService is not null)
        {
            List<Staff>? staffs = _staffService.GetStaffs(game);
            if (staffs is not null)
                foreach (Staff staff in staffs)
                    TrackStaff(staff);
        }
        foreach (Guid staffId in previousStaffIds)
            MarkStaffDirty(staffId);
    }

    private void MarkGameDirty(Galgame game)
    {
        lock (_virtualLock)
        {
            _dirtyGames.Add(game);
            Interlocked.Increment(ref _virtualDirtyVersion);
        }
    }

    private void MarkStaffDirty(Guid staffId, Staff? staff = null)
    {
        lock (_virtualLock)
        {
            if (staff is not null &&
                (!_knownStaffs.TryGetValue(staffId, out Staff? current) || ReferenceEquals(current, staff)))
                _knownStaffs[staffId] = staff;
            _dirtyStaffIds.Add(staffId);
            Interlocked.Increment(ref _virtualDirtyVersion);
        }
    }

    private void HandleGalPropertyChanged(Galgame gal, string name, object? _)
    {
        switch (name)
        {
            case nameof(Galgame.Developer):
                Task __ = UpdateCategory(gal, updateDeveloper: true);
                break;
            case nameof(Galgame.Engine):
                Task ____ = UpdateCategory(gal, updateEngine: true);
                break;
            case nameof(Galgame.PlayType):
                Task ___ = UpdateCategory(gal, updateStatus: true);
                break;
            case nameof(Galgame.LastPlayTime):
                foreach (Category category in gal.Categories.ToList())
                {
                    if (IsProtectedVirtualCategory(category)) continue;
                    category.UpdateLastPlayed();
                    Save(category);
                }
                MarkGameDirty(gal);
                break;
            case nameof(Galgame.ReleaseDate):
            case nameof(Galgame.TotalPlayTime):
            case nameof(Galgame.Tags):
                MarkGameDirty(gal);
                break;
        }
    }

    private void SubscribeGame(Galgame game)
    {
        lock (_virtualLock)
        {
            if (_gameSubscriptions.ContainsKey(game)) return;
            game.GalPropertyChanged -= HandleGalPropertyChanged;
            game.GalPropertyChanged += HandleGalPropertyChanged;
            game.PropertyChanged -= HandleGamePropertyChanged;
            game.PropertyChanged += HandleGamePropertyChanged;
            GameSubscription subscription = new(game, MarkGameDirty);
            subscription.Observe(game);
            _gameSubscriptions.Add(game, subscription);
        }
    }

    private void UnsubscribeGame(Galgame game)
    {
        lock (_virtualLock)
        {
            if (!_gameSubscriptions.Remove(game, out GameSubscription? subscription)) return;
            game.GalPropertyChanged -= HandleGalPropertyChanged;
            game.PropertyChanged -= HandleGamePropertyChanged;
            subscription.Detach();
        }
    }

    private void HandleGamePropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (sender is not Galgame game) return;
        if (args.PropertyName is not (nameof(Galgame.Name) or nameof(Galgame.ImagePath) or nameof(Galgame.Rating)))
            return;
        lock (_virtualLock)
        {
            if (_gameSubscriptions.TryGetValue(game, out GameSubscription? subscription))
                subscription.Observe(game);
        }
        MarkGameDirty(game);
    }

    private void SyncStaffSubscriptions(List<Staff> staffs)
    {
        HashSet<Staff> target = new(staffs);
        foreach (Staff staff in _staffSubscriptions.Keys.Where(staff => !target.Contains(staff)).ToList())
            UnsubscribeStaff(staff);
        foreach (Staff staff in staffs)
            SubscribeStaff(staff);
    }

    private void SubscribeStaff(Staff staff)
    {
        lock (_virtualLock)
        {
            if (_knownStaffs.TryGetValue(staff.Id, out Staff? previous) && !ReferenceEquals(previous, staff))
                UnsubscribeStaff(previous);
            if (!_staffSubscriptions.TryGetValue(staff, out StaffSubscription? subscription))
            {
                subscription = new StaffSubscription(staff, MarkStaffDirty);
                _staffSubscriptions.Add(staff, subscription);
            }
            subscription.Observe(staff);
        }
    }

    private void UnsubscribeStaff(Staff staff)
    {
        lock (_virtualLock)
        {
            if (!_staffSubscriptions.Remove(staff, out StaffSubscription? subscription)) return;
            subscription.Detach();
        }
    }

    private sealed class GameSubscription
    {
        private readonly Galgame _game;
        private readonly Action<Galgame> _changed;
        private readonly PropertyChangedEventHandler _handler;
        private LockableProperty<string>? _name;
        private LockableProperty<string>? _imagePath;
        private LockableProperty<float>? _rating;

        public GameSubscription(Galgame game, Action<Galgame> changed)
        {
            _game = game;
            _changed = changed;
            _handler = (_, _) => _changed(_game);
        }

        public void Observe(Galgame game)
        {
            if (ReferenceEquals(_name, game.Name) && ReferenceEquals(_imagePath, game.ImagePath) &&
                ReferenceEquals(_rating, game.Rating)) return;
            Detach();
            _name = game.Name;
            _imagePath = game.ImagePath;
            _rating = game.Rating;
            _name.PropertyChanged += _handler;
            _imagePath.PropertyChanged += _handler;
            _rating.PropertyChanged += _handler;
        }

        public void Detach()
        {
            if (_name is not null) _name.PropertyChanged -= _handler;
            if (_imagePath is not null) _imagePath.PropertyChanged -= _handler;
            if (_rating is not null) _rating.PropertyChanged -= _handler;
            _name = null;
            _imagePath = null;
            _rating = null;
        }
    }

    private sealed class StaffSubscription
    {
        private readonly Staff _staff;
        private readonly Action<Guid, Staff?> _changed;
        private readonly PropertyChangedEventHandler _propertyHandler;
        private readonly NotifyCollectionChangedEventHandler _gamesHandler;
        private Staff? _observedStaff;
        private ObservableCollection<StaffGame>? _games;

        public StaffSubscription(Staff staff, Action<Guid, Staff?> changed)
        {
            _staff = staff;
            _changed = changed;
            _propertyHandler = (_, args) =>
            {
                if (args.PropertyName is nameof(Staff.Name) or nameof(Staff.ImagePath))
                    _changed(_staff.Id, _staff);
            };
            _gamesHandler = (_, _) => _changed(_staff.Id, _staff);
        }

        public void Observe(Staff staff)
        {
            if (!ReferenceEquals(_observedStaff, staff))
            {
                Detach();
                _observedStaff = staff;
                staff.PropertyChanged += _propertyHandler;
            }
            if (ReferenceEquals(_games, staff.Games)) return;
            if (_games is not null) _games.CollectionChanged -= _gamesHandler;
            _games = staff.Games;
            _games.CollectionChanged += _gamesHandler;
        }

        public void Detach()
        {
            if (_observedStaff is not null) _observedStaff.PropertyChanged -= _propertyHandler;
            if (_games is not null) _games.CollectionChanged -= _gamesHandler;
            _observedStaff = null;
            _games = null;
        }
    }

    private void MarkCategoryIndexDirty()
    {
        lock (_virtualLock)
            _categoryIndexDirty = true;
    }

    private void EnsureCategoryIndexesCurrent()
    {
        if (!_categoryIndexDirty && !HaveGroupCategorySnapshotsChanged()) return;
        RebuildCategoryIndexesCore();
    }

    private bool HaveGroupCategorySnapshotsChanged()
    {
        if (_groupCategorySnapshots.Count != _categoryGroups.Count) return true;
        foreach (CategoryGroup group in _categoryGroups)
        {
            if (!_groupCategorySnapshots.TryGetValue(group.Id, out (List<Category> Categories, int Count) snapshot) ||
                !ReferenceEquals(snapshot.Categories, group.Categories) || snapshot.Count != group.Categories.Count)
                return true;
        }
        return false;
    }

    private void RebuildCategoryIndexesCore()
    {
        foreach (Category category in _categorySubscriptions)
            category.PropertyChanged -= HandleCategoryPropertyChanged;
        _categorySubscriptions.Clear();
        _groupsById = new Dictionary<Guid, CategoryGroup>();
        _virtualCategoriesById = new Dictionary<Guid, Category>();
        _persistedCategoriesById = new Dictionary<Guid, Category>();
        _virtualCategoriesByName = new Dictionary<string, Category>(StringComparer.Ordinal);
        _persistedCategoriesByName = new Dictionary<string, Category>(StringComparer.Ordinal);
        _virtualCategories = new HashSet<Category>(ReferenceEqualityComparer.Instance);
        _groupCategorySnapshots = new Dictionary<Guid, (List<Category>, int)>();

        foreach (CategoryGroup group in _categoryGroups)
        {
            _groupsById.TryAdd(group.Id, group);
            _groupCategorySnapshots.TryAdd(group.Id, (group.Categories, group.Categories.Count));
            bool isVirtual = IsVirtualGroup(group);
            foreach (Category category in group.Categories)
            {
                if (_categorySubscriptions.Add(category))
                    category.PropertyChanged += HandleCategoryPropertyChanged;
                if (!isVirtual) continue;
                _virtualCategories.Add(category);
                _virtualCategoriesById.TryAdd(category.Id, category);
                _virtualCategoriesByName.TryAdd(category.Name, category);
            }
            if (isVirtual) continue;
            foreach (Category category in group.Categories)
            {
                _persistedCategoriesById.TryAdd(category.Id, category);
                _persistedCategoriesByName.TryAdd(category.Name, category);
            }
        }
        _categoryIndexDirty = false;
    }

    private void HandleCategoryPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName == nameof(Category.Name))
            MarkCategoryIndexDirty();
    }

    private void InitVirtualGroups()
    {
        _releaseYearGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_ReleaseYear"),
            CategoryGroupType.ReleaseYear) { Id = CategoryDerivationHelper.ReleaseYearGroupId };
        _tagGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_Tag"),
            CategoryGroupType.Tag) { Id = CategoryDerivationHelper.TagGroupId };
        _playTimeGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_PlayTime"),
            CategoryGroupType.PlayTime) { Id = CategoryDerivationHelper.PlayTimeGroupId };
        _staffGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_Staff"),
            CategoryGroupType.Staff) { Id = CategoryDerivationHelper.StaffGroupId };
        _seiyuGroup = new CategoryGroup(ResourceExtensions.GetLocalized("CategoryService_Seiyu"),
            CategoryGroupType.Seiyu) { Id = CategoryDerivationHelper.SeiyuGroupId };

        _categoryGroups.Add(_releaseYearGroup);
        _categoryGroups.Add(_tagGroup);
        _categoryGroups.Add(_playTimeGroup);
        _categoryGroups.Add(_staffGroup);
        _categoryGroups.Add(_seiyuGroup);
        _categoryIndexDirty = true;
    }

    private void EnsureVirtualGroupsUpToDate()
    {
        if (!_isInit) return;
        if (NeedsStaffSync())
        {
            lock (_virtualLock)
            {
                _fullVirtualRebuildNeeded = true;
                Interlocked.Increment(ref _virtualDirtyVersion);
            }
        }
        if (Volatile.Read(ref _virtualSyncedVersion) != Volatile.Read(ref _virtualDirtyVersion) ||
            Volatile.Read(ref _fullVirtualRebuildNeeded))
            RefreshVirtualGroups();
    }

    private bool NeedsStaffSync()
    {
        if (_staffService is null) return false;
        bool groupsEmpty = _staffGroup is { Categories.Count: 0 } &&
                           _seiyuGroup is { Categories.Count: 0 };
        if (_staffRegistryPrimed && !groupsEmpty) return false;

        List<Staff> staffs = _staffService.GetStaffs();
        if (!_staffRegistryPrimed && staffs.Count > 0) return true;
        return groupsEmpty && staffs.Any(IsEligibleStaff);
    }

    private bool IsEligibleStaff(Staff staff) =>
        !string.IsNullOrWhiteSpace(staff.Name)
        && SnapshotCollection(staff.Games).Any(g => g?.Game is not null);

    private void RefreshVirtualGroups()
    {
        List<Category> notifyCategories = [];
        lock (_virtualLock)
        {
            try
            {
                // 先捕获版本号再消费脏队列，刷新期间新增的变更会留在下一轮。
                long targetVersion = Volatile.Read(ref _virtualDirtyVersion);
                int knownVirtualIdCount = _knownVirtualCategoryIds.Count;
                bool staffInitClean = false;
                if (!_virtualStateInitialized || Volatile.Read(ref _fullVirtualRebuildNeeded))
                {
                    _dirtyGames.Clear();
                    _dirtyStaffIds.Clear();
                    _fullVirtualRebuildNeeded = false;
                    _pureReorderPending = false;
                    List<Galgame> games = SnapshotCollection(_galgameService.Galgames);
                    List<Staff> staffs = _staffService?.GetStaffs() ?? [];
                    RebuildVirtualState(games, staffs, out staffInitClean, notifyCategories);
                    _virtualStateInitialized = true;
                }
                else
                {
                    List<Galgame> dirtyGames = _dirtyGames.ToList();
                    List<Guid> dirtyStaffIds = _dirtyStaffIds.ToList();
                    _dirtyGames.Clear();
                    _dirtyStaffIds.Clear();
                    HashSet<Guid> staffsToRefresh = new(dirtyStaffIds);
                    foreach (Galgame game in dirtyGames)
                    {
                        bool staffAggregateChanged = !_indexedGames.Contains(game) ||
                            (_gameVirtualStates.TryGetValue(game, out GameVirtualState? state) &&
                             state.LastPlayTime != game.LastPlayTime);
                        RefreshDirtyGame(game, notifyCategories);
                        if (staffAggregateChanged && _staffIdsByGame.TryGetValue(game, out HashSet<Guid>? staffIds))
                            staffsToRefresh.UnionWith(staffIds);
                    }
                    foreach (Guid staffId in staffsToRefresh)
                        RefreshDirtyStaff(staffId, notifyCategories);
                    if (_pureReorderPending)
                    {
                        _pureReorderPending = false;
                        HandlePureGameReorder(notifyCategories);
                    }
                }

                FlushPendingGroupCategories();
                bool hasNewVirtualIds = _knownVirtualCategoryIds.Count != knownVirtualIdCount;
                // 在释放 _virtualLock 且置位已同步/已预热前迁移历史冲突副本，
                // 避免并发线程在已注册新虚拟 ID 后、迁移尚未完成前将其误判并从持久化组剥离。
                if (_isInit && (hasNewVirtualIds || staffInitClean))
                    MigrateCollidingPersistedCategories(cleanOrphans: staffInitClean);

                if (staffInitClean)
                    _staffRegistryPrimed = true;
                Volatile.Write(ref _virtualSyncedVersion, targetVersion);
            }
            catch
            {
                Volatile.Write(ref _fullVirtualRebuildNeeded, true);
                throw;
            }
            finally
            {
                _pendingGroupCategories.Clear();
            }
        }

        foreach (Category category in notifyCategories)
            category.NotifyGalgamesChanged();
    }

    private void RebuildVirtualState(List<Galgame> games, List<Staff> staffs, out bool staffInitClean,
        List<Category> notifyCategories)
    {
        Dictionary<Guid, Category> yearCategories = IndexCategories(_releaseYearGroup!.Categories);
        Dictionary<Guid, Category> tagCategories = IndexCategories(_tagGroup!.Categories);
        Dictionary<Guid, Category> playTimeCategories = IndexCategories(_playTimeGroup!.Categories);
        Dictionary<Guid, Category> staffCategories = IndexCategories(_staffGroup!.Categories);
        Dictionary<Guid, Category> seiyuCategories = IndexCategories(_seiyuGroup!.Categories);

        _gameVirtualStates.Clear();
        _yearBuckets.Clear();
        _unknownYearBucket = null;
        _tagBuckets.Clear();
        _playTimeBuckets.Clear();
        _staffStates.Clear();
        _staffIdsByGame.Clear();
        _indexedGames.Clear();
        _gameOrder = new Dictionary<Galgame, int>(ReferenceEqualityComparer.Instance);

        foreach (PlayTimeBucket bucketType in Enum.GetValues<PlayTimeBucket>())
        {
            Guid id = CategoryDerivationHelper.GetPlayTimeBucketCategoryId(bucketType);
            RegisterVirtualCategoryId(id);
            _playTimeBuckets.Add(bucketType, new VirtualBucket(_playTimeGroup!, id, bucketType.GetLocalized(), true,
                playTimeCategories.GetValueOrDefault(id)));
        }

        for (var index = 0; index < games.Count; index++)
        {
            Galgame game = games[index];
            _indexedGames.Add(game);
            _gameOrder.Add(game, index);
            GameVirtualState state = ComputeGameState(game);
            _gameVirtualStates.Add(game, state);
            AddGameToVirtualBuckets(game, state, yearCategories, tagCategories);
        }

        staffInitClean = _staffService is not null && staffs.Count > 0 && !_staffRegistryPrimed;
        if (_staffService is null)
        {
            SyncStaffSubscriptions([]);
            _knownStaffs.Clear();
        }
        else
        {
            SyncStaffSubscriptions(staffs);
            _knownStaffs.Clear();
            foreach (Staff staff in staffs)
            {
                _knownStaffs[staff.Id] = staff;
                RegisterVirtualCategoryId(staff.Id);
                StaffVirtualState state = ComputeStaffState(staff);
                _staffStates[staff.Id] = state;
                UpdateStaffGameIndex(staff.Id, [], state.Games);
                state.StaffCategory = SyncVirtualCategory(_staffGroup!, staff.Id, state.Name, state.ImagePath,
                    state.LastPlayed, state.InStaff ? state.Games : [], false,
                    staffCategories.GetValueOrDefault(staff.Id), notifyCategories);
                state.SeiyuCategory = SyncVirtualCategory(_seiyuGroup!, staff.Id, state.Name, state.ImagePath,
                    state.LastPlayed, state.InSeiyu ? state.Games : [], false,
                    seiyuCategories.GetValueOrDefault(staff.Id), notifyCategories);
            }
        }

        foreach (VirtualBucket bucket in _yearBuckets.Values) SyncBucket(bucket, notifyCategories);
        if (_unknownYearBucket is not null) SyncBucket(_unknownYearBucket, notifyCategories);
        foreach (VirtualBucket bucket in _tagBuckets.Values) SyncBucket(bucket, notifyCategories);
        foreach (VirtualBucket bucket in _playTimeBuckets.Values) SyncBucket(bucket, notifyCategories);

        PruneVirtualGroup(_releaseYearGroup!, _yearBuckets.Values.Select(bucket => bucket.Id)
            .Append(_unknownYearBucket?.Id ?? Guid.Empty).Where(id => id != Guid.Empty));
        PruneVirtualGroup(_tagGroup!, _tagBuckets.Values.Select(bucket => bucket.Id));
        PruneVirtualGroup(_playTimeGroup!, _playTimeBuckets.Values.Select(bucket => bucket.Id));
        PruneVirtualGroup(_staffGroup!, _staffStates.Values.Where(state => state.InStaff).Select(state => state.Staff.Id));
        PruneVirtualGroup(_seiyuGroup!, _staffStates.Values.Where(state => state.InSeiyu).Select(state => state.Staff.Id));
    }

    private static Dictionary<Guid, Category> IndexCategories(IEnumerable<Category> categories)
    {
        Dictionary<Guid, Category> result = new();
        foreach (Category category in categories)
            result.TryAdd(category.Id, category);
        return result;
    }

    private GameVirtualState ComputeGameState(Galgame game)
    {
        HashSet<string> tagSet = new(StringComparer.Ordinal);
        if (game.Tags.Value is not null)
        {
            IEnumerable<string> tags = IsOnUiThreadCheck()
                ? game.Tags.Value
                : SnapshotCollection(game.Tags.Value);
            foreach (string rawTag in tags)
                if (!string.IsNullOrWhiteSpace(rawTag))
                    tagSet.Add(rawTag);
        }
        return new GameVirtualState
        {
            Year = CategoryDerivationHelper.TryGetReleaseYear(game),
            PlayTime = CategoryDerivationHelper.GetPlayTimeBucket(game.TotalPlayTime),
            TagSet = tagSet,
            LastPlayTime = game.LastPlayTime,
            Rating = game.Rating.Value,
            Name = game.Name.Value ?? string.Empty,
            ImagePath = game.ImagePath.Value ?? string.Empty,
        };
    }

    private void AddGameToVirtualBuckets(Galgame game, GameVirtualState state,
        Dictionary<Guid, Category> yearCategories, Dictionary<Guid, Category> tagCategories)
    {
        VirtualBucket yearBucket = GetOrCreateYearBucket(state.Year, yearCategories);
        AddGameToBucket(yearBucket, game);
        foreach (string tag in state.TagSet)
            AddGameToBucket(GetOrCreateTagBucket(tag, tagCategories), game);
        AddGameToBucket(_playTimeBuckets[state.PlayTime], game);
    }

    private VirtualBucket GetOrCreateYearBucket(int? year, Dictionary<Guid, Category>? existing = null)
    {
        if (year is null)
        {
            _unknownYearBucket ??= new VirtualBucket(_releaseYearGroup!, CategoryDerivationHelper.UnknownYearCategoryId,
                ResourceExtensions.GetLocalized("CategoryService_UnknownYear"), false,
                existing?.GetValueOrDefault(CategoryDerivationHelper.UnknownYearCategoryId) ??
                GetGroupCategories(_releaseYearGroup!).FirstOrDefault(category =>
                    category.Id == CategoryDerivationHelper.UnknownYearCategoryId));            RegisterVirtualCategoryId(CategoryDerivationHelper.UnknownYearCategoryId);
            return _unknownYearBucket;
        }

        if (!_yearBuckets.TryGetValue(year.Value, out VirtualBucket? bucket))
        {
            Guid id = CategoryDerivationHelper.GetReleaseYearCategoryId(year.Value);
            bucket = new VirtualBucket(_releaseYearGroup!, id, year.Value.ToString(), false,
                existing?.GetValueOrDefault(id) ??
                GetGroupCategories(_releaseYearGroup!).FirstOrDefault(category => category.Id == id), year.Value);
            _yearBuckets.Add(year.Value, bucket);
            RegisterVirtualCategoryId(id);
        }
        return bucket;
    }

    private VirtualBucket GetOrCreateTagBucket(string tag, Dictionary<Guid, Category>? existing = null)
    {
        if (!_tagBuckets.TryGetValue(tag, out VirtualBucket? bucket))
        {
            Guid id = CategoryDerivationHelper.GetTagCategoryId(tag);
            bucket = new VirtualBucket(_tagGroup!, id, tag, false,
                existing?.GetValueOrDefault(id) ?? GetGroupCategories(_tagGroup!).FirstOrDefault(category => category.Id == id));
            _tagBuckets.Add(tag, bucket);
            RegisterVirtualCategoryId(id);
        }
        return bucket;
    }

    private void AddGameToBucket(VirtualBucket bucket, Galgame game)
    {
        if (!bucket.Games.Add(game)) return;
        int order = _gameOrder.GetValueOrDefault(game, int.MaxValue);
        int index = bucket.OrderedGames.Count;
        while (index > 0 && _gameOrder.GetValueOrDefault(bucket.OrderedGames[index - 1], int.MaxValue) > order)
            index--;
        bucket.OrderedGames.Insert(index, game);
        ConsiderGameForBucket(bucket, game);
    }

    private static void RemoveGameFromBucket(VirtualBucket bucket, Galgame game, GameVirtualState oldState)
    {
        if (!bucket.Games.Remove(game)) return;
        bucket.OrderedGames.Remove(game);
        if (ReferenceEquals(bucket.Representative, game) || bucket.LastPlayed == oldState.LastPlayTime)
            RescanBucket(bucket);
    }

    private void SyncBucket(VirtualBucket bucket, List<Category> notifyCategories)
    {
        bucket.Category = SyncVirtualCategory(bucket.Group, bucket.Id, bucket.Name,
            bucket.Representative?.ImagePath.Value ?? string.Empty, bucket.LastPlayed, bucket.OrderedGames,
            bucket.KeepWhenEmpty, bucket.Category, notifyCategories);
    }

    private void RefreshDirtyGame(Galgame game, List<Category> notifyCategories)
    {
        if (!_gameVirtualStates.TryGetValue(game, out GameVirtualState? oldState))
        {
            if (!_indexedGames.Contains(game)) return;
            GameVirtualState addedState = ComputeGameState(game);
            _gameVirtualStates.Add(game, addedState);
            HashSet<VirtualBucket> affected = new(ReferenceEqualityComparer.Instance);
            VirtualBucket yearBucket = GetOrCreateYearBucket(addedState.Year);
            AddGameToBucket(yearBucket, game);
            affected.Add(yearBucket);
            foreach (string tag in addedState.TagSet)
            {
                VirtualBucket tagBucket = GetOrCreateTagBucket(tag);
                AddGameToBucket(tagBucket, game);
                affected.Add(tagBucket);
            }
            VirtualBucket playTimeBucket = _playTimeBuckets[addedState.PlayTime];
            AddGameToBucket(playTimeBucket, game);
            affected.Add(playTimeBucket);
            foreach (VirtualBucket bucket in affected) SyncBucket(bucket, notifyCategories);
            return;
        }

        if (!_indexedGames.Contains(game))
        {
            HashSet<VirtualBucket> affected = new(ReferenceEqualityComparer.Instance);
            VirtualBucket? removedYearBucket = oldState.Year is null
                ? _unknownYearBucket
                : _yearBuckets.GetValueOrDefault(oldState.Year.Value);
            if (removedYearBucket is not null)
            {
                RemoveGameFromBucket(removedYearBucket, game, oldState);
                affected.Add(removedYearBucket);
            }
            foreach (string tag in oldState.TagSet)
            {
                if (!_tagBuckets.TryGetValue(tag, out VirtualBucket? tagBucket)) continue;
                RemoveGameFromBucket(tagBucket, game, oldState);
                affected.Add(tagBucket);
            }
            VirtualBucket oldPlayTimeBucket = _playTimeBuckets[oldState.PlayTime];
            RemoveGameFromBucket(oldPlayTimeBucket, game, oldState);
            affected.Add(oldPlayTimeBucket);
            _gameVirtualStates.Remove(game);
            foreach (VirtualBucket bucket in affected)
            {
                SyncBucket(bucket, notifyCategories);
                RemoveEmptyBucket(bucket);
            }
            return;
        }

        GameVirtualState newState = ComputeGameState(game);
        HashSet<VirtualBucket> affectedBuckets = new(ReferenceEqualityComparer.Instance);
        HashSet<VirtualBucket> membershipChanged = new(ReferenceEqualityComparer.Instance);
        VirtualBucket oldYearBucket = GetYearBucket(oldState.Year);
        VirtualBucket newYearBucket = GetOrCreateYearBucket(newState.Year);
        affectedBuckets.Add(oldYearBucket);
        affectedBuckets.Add(newYearBucket);
        if (oldState.Year != newState.Year)
        {
            RemoveGameFromBucket(oldYearBucket, game, oldState);
            AddGameToBucket(newYearBucket, game);
            membershipChanged.Add(oldYearBucket);
            membershipChanged.Add(newYearBucket);
        }

        VirtualBucket oldPlayTime = _playTimeBuckets[oldState.PlayTime];
        VirtualBucket newPlayTime = _playTimeBuckets[newState.PlayTime];
        affectedBuckets.Add(oldPlayTime);
        affectedBuckets.Add(newPlayTime);
        if (oldState.PlayTime != newState.PlayTime)
        {
            RemoveGameFromBucket(oldPlayTime, game, oldState);
            AddGameToBucket(newPlayTime, game);
            membershipChanged.Add(oldPlayTime);
            membershipChanged.Add(newPlayTime);
        }

        foreach (string tag in oldState.TagSet.Where(tag => !newState.TagSet.Contains(tag)))
        {
            VirtualBucket bucket = _tagBuckets[tag];
            RemoveGameFromBucket(bucket, game, oldState);
            affectedBuckets.Add(bucket);
            membershipChanged.Add(bucket);
        }
        foreach (string tag in newState.TagSet.Where(tag => !oldState.TagSet.Contains(tag)))
        {
            VirtualBucket bucket = GetOrCreateTagBucket(tag);
            AddGameToBucket(bucket, game);
            affectedBuckets.Add(bucket);
            membershipChanged.Add(bucket);
        }
        foreach (string tag in oldState.TagSet.Where(tag => newState.TagSet.Contains(tag)))
            affectedBuckets.Add(_tagBuckets[tag]);

        _gameVirtualStates[game] = newState;
        foreach (VirtualBucket bucket in affectedBuckets)
        {
            if (bucket.Games.Contains(game) && !membershipChanged.Contains(bucket))
                UpdateBucketForChangedGame(bucket, game, oldState, newState);
            SyncBucket(bucket, notifyCategories);
            RemoveEmptyBucket(bucket);
        }
    }

    private VirtualBucket GetYearBucket(int? year) => year is null
        ? _unknownYearBucket ?? throw new InvalidOperationException("Unknown-year bucket is missing.")
        : _yearBuckets[year.Value];

    private void RemoveEmptyBucket(VirtualBucket bucket)
    {
        if (bucket.KeepWhenEmpty || bucket.Games.Count != 0) return;
        if (bucket.Group == _releaseYearGroup)
        {
            if (bucket.Id == CategoryDerivationHelper.UnknownYearCategoryId)
                _unknownYearBucket = null;
            else if (bucket.YearKey is int year)
                _yearBuckets.Remove(year);
        }
        else if (bucket.Group == _tagGroup)
        {
            _tagBuckets.Remove(bucket.Name);
        }
    }

    private void UpdateBucketForChangedGame(VirtualBucket bucket, Galgame game, GameVirtualState oldState,
        GameVirtualState newState)
    {
        if (ReferenceEquals(bucket.Representative, game))
        {
            if (string.IsNullOrEmpty(newState.ImagePath) || newState.ImagePath == Galgame.DefaultImagePath ||
                newState.LastPlayTime < oldState.LastPlayTime || newState.Rating != oldState.Rating ||
                !string.Equals(newState.Name, oldState.Name, StringComparison.Ordinal))
                RescanBucket(bucket);
        }
        else if (IsBetterRepresentative(game, bucket.Representative, bucket))
        {
            bucket.Representative = game;
        }

        if (newState.LastPlayTime > bucket.LastPlayed)
            bucket.LastPlayed = newState.LastPlayTime;
        else if (oldState.LastPlayTime == bucket.LastPlayed && newState.LastPlayTime != oldState.LastPlayTime)
            RescanBucketLastPlayed(bucket);
    }

    private static void ConsiderGameForBucket(VirtualBucket bucket, Galgame game)
    {
        if (game.LastPlayTime > bucket.LastPlayed)
            bucket.LastPlayed = game.LastPlayTime;
        if (IsBetterRepresentative(game, bucket.Representative, bucket))
            bucket.Representative = game;
    }

    private static bool IsBetterRepresentative(Galgame candidate, Galgame? current, VirtualBucket bucket)
    {
        string imagePath = candidate.ImagePath.Value ?? string.Empty;
        if (string.IsNullOrEmpty(imagePath) || imagePath == Galgame.DefaultImagePath) return false;
        if (current is null) return true;
        int comparison = candidate.LastPlayTime.CompareTo(current.LastPlayTime);
        if (comparison != 0) return comparison > 0;
        comparison = candidate.Rating.Value.CompareTo(current.Rating.Value);
        if (comparison != 0) return comparison > 0;
        comparison = StringComparer.CurrentCultureIgnoreCase.Compare(candidate.Name.Value, current.Name.Value);
        if (comparison != 0) return comparison < 0;
        return bucket.OrderedGames.IndexOf(candidate) < bucket.OrderedGames.IndexOf(current);
    }

    private static void RescanBucket(VirtualBucket bucket)
    {
        bucket.Representative = null;
        bucket.LastPlayed = DateTime.MinValue;
        foreach (Galgame game in bucket.OrderedGames)
            ConsiderGameForBucket(bucket, game);
    }

    private static void RescanBucketLastPlayed(VirtualBucket bucket)
    {
        bucket.LastPlayed = DateTime.MinValue;
        foreach (Galgame game in bucket.OrderedGames)
            if (game.LastPlayTime > bucket.LastPlayed)
                bucket.LastPlayed = game.LastPlayTime;
    }

    private void UpdateStaffGameIndex(Guid staffId, IEnumerable<Galgame> oldGames, IEnumerable<Galgame> newGames)
    {
        foreach (Galgame game in oldGames)
        {
            if (!_staffIdsByGame.TryGetValue(game, out HashSet<Guid>? staffIds)) continue;
            staffIds.Remove(staffId);
            if (staffIds.Count == 0) _staffIdsByGame.Remove(game);
        }
        foreach (Galgame game in newGames)
        {
            if (!_staffIdsByGame.TryGetValue(game, out HashSet<Guid>? staffIds))
                _staffIdsByGame[game] = staffIds = new HashSet<Guid>();
            staffIds.Add(staffId);
        }
    }

    private void RefreshDirtyStaff(Guid staffId, List<Category> notifyCategories)
    {
        if (!_knownStaffs.TryGetValue(staffId, out Staff? staff))
        {
            if (!_staffStates.Remove(staffId, out StaffVirtualState? removed)) return;
            UpdateStaffGameIndex(staffId, removed.Games, []);
            removed.StaffCategory = SyncVirtualCategory(_staffGroup!, staffId, removed.Name, removed.ImagePath,
                DateTime.MinValue, [], false, removed.StaffCategory, notifyCategories);
            removed.SeiyuCategory = SyncVirtualCategory(_seiyuGroup!, staffId, removed.Name, removed.ImagePath,
                DateTime.MinValue, [], false, removed.SeiyuCategory, notifyCategories);
            return;
        }

        SubscribeStaff(staff);
        RegisterVirtualCategoryId(staffId);
        _staffStates.TryGetValue(staffId, out StaffVirtualState? previous);
        StaffVirtualState state = ComputeStaffState(staff);
        if (previous is null || !AreSameGameList(previous.Games, state.Games))
            UpdateStaffGameIndex(staffId, previous?.Games ?? [], state.Games);
        _staffStates[staffId] = state;
        state.StaffCategory = SyncVirtualCategory(_staffGroup!, staffId, state.Name, state.ImagePath,
            state.LastPlayed, state.InStaff ? state.Games : [], false, previous?.StaffCategory, notifyCategories);
        state.SeiyuCategory = SyncVirtualCategory(_seiyuGroup!, staffId, state.Name, state.ImagePath,
            state.LastPlayed, state.InSeiyu ? state.Games : [], false, previous?.SeiyuCategory, notifyCategories);
    }

    private StaffVirtualState ComputeStaffState(Staff staff)
    {
        const string defaultStaffAvatar = "ms-appx:///Assets/Pictures/Akkarin.webp";
        IEnumerable<StaffGame> staffGames = IsOnUiThreadCheck()
            ? staff.Games
            : SnapshotCollection(staff.Games);
        List<Galgame> games = [];
        bool hasSeiyu = false;
        bool hasOther = false;
        foreach (StaffGame? staffGame in staffGames)
        {
            if (staffGame?.Game is null) continue;
            if (!games.Contains(staffGame.Game)) games.Add(staffGame.Game);
            if (staffGame.Relation is null || staffGame.Relation.Count == 0)
            {
                hasOther = true;
                continue;
            }
            foreach (Career career in staffGame.Relation)
            {
                if (career == Career.Seiyu) hasSeiyu = true;
                else hasOther = true;
            }
        }

        bool eligible = !string.IsNullOrWhiteSpace(staff.Name) && games.Count > 0 && (hasSeiyu || hasOther);
        return new StaffVirtualState
        {
            Staff = staff,
            Name = staff.Name ?? string.Empty,
            ImagePath = !string.IsNullOrEmpty(staff.ImagePath) ? staff.ImagePath : defaultStaffAvatar,
            Games = eligible ? games : [],
            LastPlayed = eligible && games.Count > 0 ? games.Max(game => game.LastPlayTime) : DateTime.MinValue,
            InStaff = eligible && hasOther,
            InSeiyu = eligible && hasSeiyu,
        };
    }

    private List<Category> GetGroupCategories(CategoryGroup group) =>
        _pendingGroupCategories.TryGetValue(group, out List<Category>? categories) ? categories : group.Categories;

    private List<Category> GetMutableGroupCategories(CategoryGroup group)
    {
        if (IsOnUiThreadCheck()) return group.Categories;
        if (!_pendingGroupCategories.TryGetValue(group, out List<Category>? categories))
        {
            categories = group.Categories.ToList();
            _pendingGroupCategories.Add(group, categories);
        }
        return categories;
    }

    private void FlushPendingGroupCategories()
    {
        try
        {
            foreach ((CategoryGroup group, List<Category> categories) in _pendingGroupCategories)
            {
                group.Categories = categories;
                _categoryIndexDirty = true;
            }
        }
        finally
        {
            _pendingGroupCategories.Clear();
        }
    }

    private Category? SyncVirtualCategory(CategoryGroup group, Guid id, string name, string imagePath,
        DateTime lastPlayed, List<Galgame> games, bool keepWhenEmpty, Category? current,
        List<Category> notifyCategories)
    {
        if (!keepWhenEmpty && games.Count == 0)
        {
            if (current is null) return null;
            GetMutableGroupCategories(group).Remove(current);
            _categoryIndexDirty = true;
            return null;
        }

        if (current is null)
        {
            Category created = CreateVirtualCategory(id, name, imagePath, lastPlayed, games);
            GetMutableGroupCategories(group).Add(created);
            _categoryIndexDirty = true;
            return created;
        }

        current.IsVirtual = true;
        bool nameChanged = !string.Equals(current.Name, name, StringComparison.Ordinal);
        bool gamesChanged = !AreSameGameList(current.GalgamesX, games);
        bool imageChanged = !string.Equals(current.ImagePath, imagePath, StringComparison.Ordinal);
        bool lastPlayedChanged = current.LastPlayed != lastPlayed;
        if (!nameChanged && !gamesChanged && !imageChanged && !lastPlayedChanged)
            return current;

        if (!IsOnUiThreadCheck())
        {
            Category replacement = CreateVirtualCategory(id, name, imagePath, lastPlayed, games, current.LastClicked);
            List<Category> categories = GetMutableGroupCategories(group);
            int index = categories.IndexOf(current);
            if (index >= 0) categories[index] = replacement;
            else categories.Add(replacement);
            _categoryIndexDirty = true;
            return replacement;
        }

        if (gamesChanged)
        {
            current.GalgamesX.Clear();
            current.GalgamesX.AddRange(games);
        }
        if (nameChanged) current.Name = name;
        if (imageChanged) current.ImagePath = imagePath;
        if (lastPlayedChanged) current.LastPlayed = lastPlayed;
        if (gamesChanged) notifyCategories.Add(current);
        return current;
    }

    private static Category CreateVirtualCategory(Guid id, string name, string imagePath, DateTime lastPlayed,
        List<Galgame> games, DateTime lastClicked = default)
    {
        Category category = new(name)
        {
            Id = id,
            IsVirtual = true,
            ImagePath = imagePath,
            LastPlayed = lastPlayed,
            LastClicked = lastClicked,
        };
        category.GalgamesX.AddRange(games);
        return category;
    }

    private void PruneVirtualGroup(CategoryGroup group, IEnumerable<Guid> validIds)
    {
        HashSet<Guid> valid = new(validIds);
        List<Category> current = GetGroupCategories(group);
        if (current.All(category => valid.Contains(category.Id))) return;
        List<Category> categories = GetMutableGroupCategories(group);
        for (var index = categories.Count - 1; index >= 0; index--)
        {
            if (valid.Contains(categories[index].Id)) continue;
            categories.RemoveAt(index);
            _categoryIndexDirty = true;
        }
    }

    private List<T> SnapshotCollection<T>(IEnumerable<T> source)
    {
        if (IsOnUiThreadCheck())
            return source is List<T> list ? [.. list] : [.. source];

        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                return [.. source];
            }
            catch (InvalidOperationException) when (attempt < 2)
            {
                // UI 线程并发改动集合时重试一次快照
            }
        }
        return [.. source];
    }

    private static bool AreSameGameList(List<Galgame> current, List<Galgame> target)
    {
        if (current.Count != target.Count) return false;
        for (var i = 0; i < current.Count; i++)
        {
            if (!ReferenceEquals(current[i], target[i])) return false;
        }
        return true;
    }

    private sealed class GameVirtualState
    {
        public int? Year;
        public PlayTimeBucket PlayTime;
        public HashSet<string> TagSet = new(StringComparer.Ordinal);
        public DateTime LastPlayTime;
        public float Rating;
        public string Name = string.Empty;
        public string ImagePath = string.Empty;
    }

    private sealed class VirtualBucket
    {
        public CategoryGroup Group;
        public Guid Id;
        public string Name;
        public int? YearKey;
        public bool KeepWhenEmpty;
        public Category? Category;
        public HashSet<Galgame> Games = new(ReferenceEqualityComparer.Instance);
        public List<Galgame> OrderedGames = [];
        public Galgame? Representative;
        public DateTime LastPlayed = DateTime.MinValue;

        public VirtualBucket(CategoryGroup group, Guid id, string name, bool keepWhenEmpty, Category? category,
            int? yearKey = null)
        {
            Group = group;
            Id = id;
            Name = name;
            YearKey = yearKey;
            KeepWhenEmpty = keepWhenEmpty;
            Category = category;
        }
    }

    private sealed class StaffVirtualState
    {
        public Staff Staff = null!;
        public string Name = string.Empty;
        public string ImagePath = string.Empty;
        public List<Galgame> Games = [];
        public DateTime LastPlayed;
        public bool InStaff;
        public bool InSeiyu;
        public Category? StaffCategory;
        public Category? SeiyuCategory;
    }
}
