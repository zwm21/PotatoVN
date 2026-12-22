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
    private readonly HashSet<Staff> _staffSubscriptionSnapshot = new();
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
        await LiteDbUpgrade();
        await LoadDataAsync();
        await Upgrade();
        await ImportAsync();

        InitStatusGroup();
        InitDeveloperGroup();
        InitEngineGroup();

        foreach (Galgame g in _galgameService.Galgames)
            SubscribeGame(g);
        _galgameService.Galgames.CollectionChanged += (_, args) =>
        {
            if (_isInit == false) return;
            if (args.NewItems is not null)
                foreach (Galgame g in args.NewItems.OfType<Galgame>())
                    SubscribeGame(g);
            if (args.OldItems is not null)
                foreach (Galgame g in args.OldItems.OfType<Galgame>())
                    UnsubscribeGame(g);
            if (args.Action == NotifyCollectionChangedAction.Reset)
            {
                foreach (Galgame game in _gameSubscriptions.Keys.ToList())
                    UnsubscribeGame(game);
                foreach (Galgame game in _galgameService.Galgames)
                    SubscribeGame(game);
            }
            MarkVirtualDirty();
        };
        _galgameService.GalgameMutated += (_, args) =>
        {
            if (_isInit == false) return;
            MarkVirtualDirty();
            Galgame galgame = args.Game;
            if (args.Changes.HasFlag(GalgameChangeKind.Added))
            {
                SubscribeGame(galgame);
                HandleGalPropertyChanged(galgame, nameof(Galgame.Developer), galgame.Developer.Value);
                HandleGalPropertyChanged(galgame, nameof(Galgame.Engine), galgame.Engine.Value);
                HandleGalPropertyChanged(galgame, nameof(Galgame.PlayType), galgame.PlayType);
                HandleGalPropertyChanged(galgame, nameof(Galgame.LastPlayTime), galgame.LastPlayTime);
                return;
            }
            if (args.Changes.HasFlag(GalgameChangeKind.Metadata))
            {
                HandleGalPropertyChanged(galgame, nameof(Galgame.Developer), galgame.Developer.Value);
                HandleGalPropertyChanged(galgame, nameof(Galgame.Engine), galgame.Engine.Value);
            }
        };
        _galgameService.GalgameDeletedEvent += galgame =>
        {
            UnsubscribeGame(galgame);
            List<Category> categories = galgame.Categories.ToList();
            foreach (Category category in categories)
            {
                category.Remove(galgame);
                Save(category);
            }
            MarkVirtualDirty();
        };
        if (_staffService is not null)
        {
            _staffService.OnStaffSaved += _ => MarkVirtualDirty();
            _staffService.OnStaffDeleted += _ => MarkVirtualDirty();
            _staffService.OnGameStaffChanged += _ => MarkVirtualDirty();
        }

        // 给Galgame注入Category
        foreach (Category category in _categoryGroups.SelectMany(group => group.Categories))
            category.GalgamesX.ForEach(g =>
            {
                if (g.Categories.Contains(category)) return;
                g.Categories.Add(category);
            });

        InitVirtualGroups();
        RefreshVirtualGroups();
        lock (_virtualLock)
            MigrateCollidingPersistedCategories(cleanOrphans: true);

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
    public Category? GetDeveloperCategory(Galgame galgame)
    {
        foreach(Category category in galgame.Categories)
            if(_developerGroup!.Categories.Contains(category))
                return category;
        return null;
    }

    /// <summary>
    /// 获取引擎分类，如果没有则返回null
    /// </summary>
    public Category? GetEngineCategory(Galgame galgame)
    {
        foreach(Category category in galgame.Categories)
            if(_engineGroup!.Categories.Contains(category))
                return category;
        return null;
    }

    /// <summary>
    /// 获取状态分类，如果没有则返回null
    /// </summary>
    private Category? GetStatusCategory(IEnumerable<Category> categories)
    {
        return categories.FirstOrDefault(category => _statusGroup!.Categories.Contains(category));
    }

    /// <summary>
    /// 获取状态分类，如果没有则返回null
    /// </summary>
    private Category? GetStatusCategory(Galgame galgame)
    {
        return GetStatusCategory(galgame.Categories);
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

    private void MigrateCollidingPersistedCategories(bool cleanOrphans)
    {
        List<CategoryGroup> persistedGroups = _categoryGroups.Where(group => !IsVirtualGroup(group)).ToList();
        HashSet<Category> migratedCategories = [];
        HashSet<CategoryGroup> dirtyGroups = [];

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
                _categoryDbSet.Delete(category.Id);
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

        List<Guid> orphanCollidingIds = _categoryDbSet.FindAll()
            .Where(c => IsKnownVirtualCategoryId(c.Id))
            .Select(c => c.Id)
            .ToList();
        foreach (Guid orphanId in orphanCollidingIds)
            _categoryDbSet.Delete(orphanId);
        _categoryIndexDirty = true;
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
                foreach (Category category in gal.Categories)
                {
                    category.UpdateLastPlayed();
                    Save(category);
                }
                MarkVirtualDirty();
                break;
            case nameof(Galgame.ReleaseDate):
            case nameof(Galgame.TotalPlayTime):
            case nameof(Galgame.Tags):
                MarkVirtualDirty();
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
            GameSubscription subscription = new();
            subscription.Observe(game, HandleObservedPropertyChanged);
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
            subscription.Detach(HandleObservedPropertyChanged);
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
                subscription.Observe(game, HandleObservedPropertyChanged);
        }
    }

    private void HandleObservedPropertyChanged(object? sender, PropertyChangedEventArgs args) => MarkVirtualDirty();

    private void SyncStaffSubscriptions(List<Staff> staffs)
    {
        _staffSubscriptionSnapshot.Clear();
        foreach (Staff staff in staffs)
            _staffSubscriptionSnapshot.Add(staff);
        var hasRemovedStaff = _staffSubscriptions.Count != _staffSubscriptionSnapshot.Count;
        if (!hasRemovedStaff)
            foreach (Staff staff in _staffSubscriptions.Keys)
                if (!_staffSubscriptionSnapshot.Contains(staff))
                {
                    hasRemovedStaff = true;
                    break;
                }
        if (hasRemovedStaff)
            foreach (Staff staff in _staffSubscriptions.Keys.Where(staff => !_staffSubscriptionSnapshot.Contains(staff)).ToList())
            {
                if (!_staffSubscriptions.Remove(staff, out StaffSubscription? subscription)) continue;
                subscription.Detach(HandleStaffPropertyChanged, HandleStaffGamesChanged);
            }
        foreach (Staff staff in staffs)
        {
            if (!_staffSubscriptions.TryGetValue(staff, out StaffSubscription? subscription))
            {
                subscription = new StaffSubscription();
                _staffSubscriptions.Add(staff, subscription);
            }
            subscription.Observe(staff, HandleStaffPropertyChanged, HandleStaffGamesChanged);
        }
    }

    private void HandleStaffPropertyChanged(object? sender, PropertyChangedEventArgs args)
    {
        if (args.PropertyName is nameof(Staff.Name) or nameof(Staff.ImagePath))
            MarkVirtualDirty();
    }

    private void HandleStaffGamesChanged(object? sender, NotifyCollectionChangedEventArgs args) => MarkVirtualDirty();

    private sealed class GameSubscription
    {
        private LockableProperty<string>? _name;
        private LockableProperty<string>? _imagePath;
        private LockableProperty<float>? _rating;

        public void Observe(Galgame game, PropertyChangedEventHandler handler)
        {
            if (ReferenceEquals(_name, game.Name) && ReferenceEquals(_imagePath, game.ImagePath) &&
                ReferenceEquals(_rating, game.Rating)) return;
            Detach(handler);
            _name = game.Name;
            _imagePath = game.ImagePath;
            _rating = game.Rating;
            _name.PropertyChanged += handler;
            _imagePath.PropertyChanged += handler;
            _rating.PropertyChanged += handler;
        }

        public void Detach(PropertyChangedEventHandler handler)
        {
            if (_name is not null) _name.PropertyChanged -= handler;
            if (_imagePath is not null) _imagePath.PropertyChanged -= handler;
            if (_rating is not null) _rating.PropertyChanged -= handler;
            _name = null;
            _imagePath = null;
            _rating = null;
        }
    }

    private sealed class StaffSubscription
    {
        private Staff? _staff;
        private ObservableCollection<StaffGame>? _games;
        private bool _propertyObserved;

        public void Observe(Staff staff, PropertyChangedEventHandler propertyHandler,
            NotifyCollectionChangedEventHandler gamesHandler)
        {
            if (!_propertyObserved)
            {
                _staff = staff;
                staff.PropertyChanged += propertyHandler;
                _propertyObserved = true;
            }
            if (ReferenceEquals(_games, staff.Games)) return;
            if (_games is not null) _games.CollectionChanged -= gamesHandler;
            _games = staff.Games;
            _games.CollectionChanged += gamesHandler;
        }

        public void Detach(PropertyChangedEventHandler propertyHandler, NotifyCollectionChangedEventHandler gamesHandler)
        {
            if (_staff is not null) _staff.PropertyChanged -= propertyHandler;
            if (_games is not null) _games.CollectionChanged -= gamesHandler;
            _staff = null;
            _games = null;
            _propertyObserved = false;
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

    private void MarkVirtualDirty() => Interlocked.Increment(ref _virtualDirtyVersion);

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
        if (Volatile.Read(ref _virtualSyncedVersion) != Volatile.Read(ref _virtualDirtyVersion) || NeedsStaffSync())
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
            // 先捕获版本号再读取游戏快照，避免刷新期间的并发变更被同步完成后的写回覆盖
            long targetVersion = Volatile.Read(ref _virtualDirtyVersion);
            List<Galgame> games = SnapshotCollection(_galgameService.Galgames);
            bool hasNewVirtualIds = RefreshReleaseYearGroup(games, notifyCategories);
            hasNewVirtualIds |= RefreshTagGroup(games, notifyCategories);
            hasNewVirtualIds |= RefreshPlayTimeGroup(games, notifyCategories);
            hasNewVirtualIds |= RefreshStaffGroup(out bool staffInitClean, notifyCategories);

            // 在释放 _virtualLock 且置位已同步/已预热前迁移历史冲突副本，
            // 避免并发线程在已注册新虚拟 ID 后、迁移尚未完成前将其误判并从持久化组剥离。
            if (_isInit && (hasNewVirtualIds || staffInitClean))
                MigrateCollidingPersistedCategories(cleanOrphans: staffInitClean);

            if (staffInitClean)
                _staffRegistryPrimed = true;
            Volatile.Write(ref _virtualSyncedVersion, targetVersion);
        }

        foreach (Category category in notifyCategories)
            category.NotifyGalgamesChanged();
    }

    private bool RefreshReleaseYearGroup(List<Galgame> games, List<Category> notifyCategories)
    {
        Dictionary<int, List<Galgame>> yearBuckets = new();
        List<Galgame> unknownYearGames = [];
        foreach (Galgame game in games)
        {
            int? year = CategoryDerivationHelper.TryGetReleaseYear(game);
            if (year.HasValue)
            {
                if (!yearBuckets.TryGetValue(year.Value, out List<Galgame>? list))
                {
                    list = [];
                    yearBuckets[year.Value] = list;
                }
                list.Add(game);
            }
            else
            {
                unknownYearGames.Add(game);
            }
        }

        List<VirtualCategorySpec> specs = yearBuckets
            .Select(kv => new VirtualCategorySpec(
                CategoryDerivationHelper.GetReleaseYearCategoryId(kv.Key),
                kv.Key.ToString(),
                kv.Value,
                CategoryDerivationHelper.SelectRepresentativeImage(kv.Value)))
            .ToList();

        if (unknownYearGames.Count > 0)
        {
            specs.Add(new VirtualCategorySpec(
                CategoryDerivationHelper.UnknownYearCategoryId,
                ResourceExtensions.GetLocalized("CategoryService_UnknownYear"),
                unknownYearGames,
                CategoryDerivationHelper.SelectRepresentativeImage(unknownYearGames)));
        }

        return SyncVirtualGroup(_releaseYearGroup, specs, notifyCategories);
    }

    private bool RefreshTagGroup(List<Galgame> games, List<Category> notifyCategories)
    {
        Dictionary<string, (HashSet<Galgame> Seen, List<Galgame> Games)> buckets = new(StringComparer.Ordinal);
        foreach (Galgame game in games)
        {
            if (game.Tags.Value is null) continue;
            List<string> tags = SnapshotCollection(game.Tags.Value);
            foreach (var rawTag in tags)
            {
                if (string.IsNullOrWhiteSpace(rawTag)) continue;
                if (!buckets.TryGetValue(rawTag, out (HashSet<Galgame> Seen, List<Galgame> Games) bucket))
                {
                    bucket = (new HashSet<Galgame>(ReferenceEqualityComparer.Instance), []);
                    buckets[rawTag] = bucket;
                }
                if (bucket.Seen.Add(game)) bucket.Games.Add(game);
            }
        }

        List<VirtualCategorySpec> specs = buckets
            .Select(kv => new VirtualCategorySpec(
                CategoryDerivationHelper.GetTagCategoryId(kv.Key),
                kv.Key,
                kv.Value.Games,
                CategoryDerivationHelper.SelectRepresentativeImage(kv.Value.Games)))
            .ToList();
        return SyncVirtualGroup(_tagGroup, specs, notifyCategories);
    }

    private bool RefreshPlayTimeGroup(List<Galgame> games, List<Category> notifyCategories)
    {
        Dictionary<PlayTimeBucket, List<Galgame>> buckets = new();
        foreach (PlayTimeBucket bucket in Enum.GetValues<PlayTimeBucket>())
            buckets[bucket] = [];

        foreach (Galgame game in games)
        {
            PlayTimeBucket bucket = CategoryDerivationHelper.GetPlayTimeBucket(game.TotalPlayTime);
            buckets[bucket].Add(game);
        }

        List<VirtualCategorySpec> specs = Enum.GetValues<PlayTimeBucket>()
            .Select(bucket => new VirtualCategorySpec(
                CategoryDerivationHelper.GetPlayTimeBucketCategoryId(bucket),
                bucket.GetLocalized(),
                buckets[bucket],
                CategoryDerivationHelper.SelectRepresentativeImage(buckets[bucket])))
            .ToList();
        return SyncVirtualGroup(_playTimeGroup, specs, notifyCategories);
    }

    private bool RefreshStaffGroup(out bool staffInitClean, List<Category> notifyCategories)
    {
        staffInitClean = false;
        if (_staffService is null)
        {
            SyncStaffSubscriptions([]);
            bool staffCleared = SyncVirtualGroup(_staffGroup, [], notifyCategories);
            bool seiyuCleared = SyncVirtualGroup(_seiyuGroup, [], notifyCategories);
            return staffCleared || seiyuCleared;
        }

        const string defaultStaffAvatar = "ms-appx:///Assets/Pictures/Akkarin.webp";
        List<Staff> staffs = _staffService.GetStaffs();
        SyncStaffSubscriptions(staffs);
        var hasNewStaffIds = false;
        if (staffs.Count > 0 && !_staffRegistryPrimed)
            staffInitClean = true;
        List<VirtualCategorySpec> staffSpecs = [];
        List<VirtualCategorySpec> seiyuSpecs = [];
        foreach (Staff staff in staffs)
        {
            hasNewStaffIds |= RegisterVirtualCategoryId(staff.Id);
            if (string.IsNullOrWhiteSpace(staff.Name)) continue;
            List<StaffGame> staffGames = SnapshotCollection(staff.Games);
            List<Galgame> games = staffGames.Select(g => g?.Game).OfType<Galgame>().Distinct().ToList();
            if (games.Count == 0) continue;

            bool hasSeiyu = false;
            bool hasOther = false;
            foreach (StaffGame? staffGame in staffGames)
            {
                if (staffGame?.Game is null) continue;
                if (staffGame.Relation is null || staffGame.Relation.Count == 0)
                {
                    hasOther = true;
                    continue;
                }

                foreach (Career career in staffGame.Relation)
                {
                    if (career == Career.Seiyu)
                        hasSeiyu = true;
                    else
                        hasOther = true;
                }
            }

            if (!hasSeiyu && !hasOther) continue;
            var imagePath = !string.IsNullOrEmpty(staff.ImagePath) ? staff.ImagePath : defaultStaffAvatar;
            VirtualCategorySpec spec = new(staff.Id, staff.Name!, games, imagePath);
            if (hasSeiyu)
                seiyuSpecs.Add(spec);
            if (hasOther)
                staffSpecs.Add(spec);
        }

        bool staffChanged = SyncVirtualGroup(_staffGroup, staffSpecs, notifyCategories);
        bool seiyuChanged = SyncVirtualGroup(_seiyuGroup, seiyuSpecs, notifyCategories);
        return staffChanged || seiyuChanged || hasNewStaffIds;
    }

    private bool SyncVirtualGroup(CategoryGroup? group, List<VirtualCategorySpec> specs,
        List<Category> notifyCategories)
    {
        if (group is null) return false;
        var hasNewIds = false;
        Dictionary<Guid, Category> existing = group.Categories.ToDictionary(c => c.Id);
        List<Category> next = new(specs.Count);
        bool isOnUiThread = IsOnUiThreadCheck();

        foreach (VirtualCategorySpec spec in specs)
        {
            hasNewIds |= RegisterVirtualCategoryId(spec.Id);
            DateTime lastPlayed = spec.Games.Count > 0 ? spec.Games.Max(g => g.LastPlayTime) : DateTime.MinValue;
            if (!existing.TryGetValue(spec.Id, out Category? category))
            {
                // 新实例尚未进入群组和 UI 绑定，直接完成属性初始化以免排序读到 DateTime.MinValue
                next.Add(CreateVirtualCategory(spec, lastPlayed));
                continue;
            }

            category.IsVirtual = true;
            bool nameChanged = !string.Equals(category.Name, spec.Name, StringComparison.Ordinal);
            bool gamesChanged = !AreSameGameList(category.GalgamesX, spec.Games);
            bool imageChanged = !string.Equals(category.ImagePath, spec.ImagePath, StringComparison.Ordinal);
            bool lastPlayedChanged = category.LastPlayed != lastPlayed;

            if (!nameChanged && !gamesChanged && !imageChanged && !lastPlayedChanged)
            {
                next.Add(category);
                continue;
            }

            if (isOnUiThread)
            {
                if (gamesChanged)
                {
                    category.GalgamesX.Clear();
                    category.GalgamesX.AddRange(spec.Games);
                }
                if (nameChanged) category.Name = spec.Name;
                if (imageChanged) category.ImagePath = spec.ImagePath;
                if (lastPlayedChanged) category.LastPlayed = lastPlayed;
                if (gamesChanged) notifyCategories.Add(category);
                next.Add(category);
            }
            else
            {
                // 后台线程不原地改动可能已被 UI 绑定的实例，也不延迟回写旧快照；
                // 直接替换新实例以兼顾后台即时一致性与 UI 线程安全。
                next.Add(CreateVirtualCategory(spec, lastPlayed, category.LastClicked));
            }
        }

        if (!AreSameCategoryList(group.Categories, next))
        {
            group.Categories = next;
            _categoryIndexDirty = true;
        }
        return hasNewIds;
    }

    private static bool AreSameCategoryList(List<Category> current, List<Category> target)
    {
        if (current.Count != target.Count) return false;
        for (var i = 0; i < current.Count; i++)
            if (!ReferenceEquals(current[i], target[i])) return false;
        return true;
    }

    private static Category CreateVirtualCategory(VirtualCategorySpec spec, DateTime lastPlayed,
        DateTime lastClicked = default)
    {
        Category category = new(spec.Name)
        {
            Id = spec.Id,
            IsVirtual = true,
            ImagePath = spec.ImagePath,
            LastPlayed = lastPlayed,
            LastClicked = lastClicked,
        };
        category.GalgamesX.AddRange(spec.Games);
        return category;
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

    private sealed record VirtualCategorySpec(Guid Id, string Name, List<Galgame> Games, string ImagePath);
}
