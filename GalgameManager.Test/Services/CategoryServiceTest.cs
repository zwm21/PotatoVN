using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using LiteDB;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class CategoryServiceTest : ServiceTestBase
{
    private static readonly Guid StatusNoneId = new("00000000-0000-0000-0000-000000000001");
    private static readonly Guid StatusPlayedId = new("00000000-0000-0000-0000-000000000002");

    private IMessenger _bus = null!;

    [SetUp]
    public void CategoryServiceTestSetUp()
    {
        // 每个用例用独立的Messenger实例，避免跨用例串消息
        _bus = new WeakReferenceMessenger();
    }

    private CategoryService CreateService(FakeLocalSettingsService? settings = null, IStaffService? staffService = null) =>
        new(settings ?? Settings, GalgameCollectionService.Object, InfoService.Object, _bus, BgTaskService.Object, staffService);

    [Test]
    public async Task Save_PersistsManagedImageAsRelative()
    {
        CategoryService service = CreateService();
        await service.Init();
        Category category = new() { Name = "自定义分类" };
        category.ImagePath = Path.Combine(AppStoragePaths.LocalDataPath, "Images", "category.jpg");

        service.Save(category: category);

        Category? stored = Settings.Database.GetCollection<Category>("category").FindById(category.Id);
        Assert.That(stored, Is.Not.Null);
        Assert.That(stored!.ImagePath, Is.EqualTo("Images/category.jpg"));
    }

    [Test]
    public async Task SaveAndMerge_PersistsAndMergesCategoryIds()
    {
        CategoryService service = CreateService();
        await service.Init();
        Category target = new("SMEE") { Ids = ExternalWebsiteHelper.SetId(null, RssType.Vndb, "p328") };
        Category source = new("SMEE_old") { Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, "7418") };
        service.AddCategoryToGroup(service.DeveloperGroup, target);
        service.AddCategoryToGroup(service.DeveloperGroup, source);

        service.Merge(target, source);

        Category? stored = Settings.Database.GetCollection<Category>("category").FindById(target.Id);
        Assert.Multiple(() =>
        {
            Assert.That(stored, Is.Not.Null);
            Assert.That(stored!.Ids?[(int)RssType.Vndb], Is.EqualTo("p328"));
            Assert.That(stored.Ids?[(int)RssType.Bangumi], Is.EqualTo("7418"));
        });
    }

    // 验证全新数据库首次初始化：自动创建游玩状态/开发商/引擎三个内置分类组，
    // 游玩状态组内含6个固定Guid的状态分类，且全部分组与状态分类都写入LiteDB
    [Test]
    public async Task Init_FreshDatabase_CreatesBuiltInGroupsAndStatusCategories()
    {
        CategoryService service = CreateService();

        ObservableCollection<CategoryGroup> groups = await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.Status), Is.EqualTo(1));
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.Developer), Is.EqualTo(1));
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.Engine), Is.EqualTo(1));
            Assert.That(service.StatusGroup.Categories.Select(c => c.Id), Is.EquivalentTo(new[]
            {
                new Guid("00000000-0000-0000-0000-000000000001"),
                new Guid("00000000-0000-0000-0000-000000000002"),
                new Guid("00000000-0000-0000-0000-000000000003"),
                new Guid("00000000-0000-0000-0000-000000000004"),
                new Guid("00000000-0000-0000-0000-000000000005"),
                new Guid("00000000-0000-0000-0000-000000000006"),
            }));
        });
        Assert.Multiple(() =>
        {
            Assert.That(Database.GetCollection<CategoryGroup>("category_group").FindAll().Count(),
                Is.EqualTo(3));
            Assert.That(Database.GetCollection<Category>("category").FindAll().Count(), Is.EqualTo(6));
        });
    }

    // 验证新增分类组：组加入内存列表并能按Id取回、写入LiteDB、通过IMessenger广播GroupAdded
    [Test]
    public async Task AddCategoryGroup_PersistsAndNotifies()
    {
        CategoryService service = CreateService();
        await service.Init();
        CategoryGroupChangedArg? received = null;
        _bus.Register<CategoryGroupChangedArg>(this, (_, m) => received = m);

        CategoryGroup group = service.AddCategoryGroup("我的分组");

        Assert.Multiple(() =>
        {
            Assert.That(service.GetGroup(group.Id), Is.SameAs(group));
            Assert.That(received?.ChangeType, Is.EqualTo(CategoryGroupChangeType.GroupAdded));
            Assert.That(received?.Group, Is.SameAs(group));
        });
        CategoryGroup? persisted = Database.GetCollection<CategoryGroup>("category_group")
            .FindById(group.Id);
        Assert.That(persisted?.Name, Is.EqualTo("我的分组"));
    }

    // 验证删除分类组：组被移除并广播GroupRemoved；只属该组的分类一并从内存与LiteDB删除，
    // 同时属于其他组的共享分类保留
    [Test]
    public async Task DeleteCategoryGroup_RemovesOrphanCategoryButKeepsShared()
    {
        CategoryService service = CreateService();
        await service.Init();
        CategoryGroup group1 = service.AddCategoryGroup("组一");
        CategoryGroup group2 = service.AddCategoryGroup("组二");
        Category shared = new("共享分类");
        Category orphan = new("独占分类");
        service.AddCategoryToGroup(group1, shared);
        service.AddCategoryToGroup(group2, shared);
        service.AddCategoryToGroup(group1, orphan);
        CategoryGroupChangedArg? received = null;
        _bus.Register<CategoryGroupChangedArg>(this, (_, m) => received = m);

        service.DeleteCategoryGroup(group1);

        Assert.Multiple(() =>
        {
            Assert.That(service.GetGroup(group1.Id), Is.Null);
            Assert.That(service.GetCategory(orphan.Id), Is.Null);
            Assert.That(service.GetCategory(shared.Id), Is.SameAs(shared));
            Assert.That(group2.Categories, Does.Contain(shared));
            Assert.That(received?.ChangeType, Is.EqualTo(CategoryGroupChangeType.GroupRemoved));
        });
        ILiteCollection<Category> categoryDb = Database.GetCollection<Category>("category");
        Assert.Multiple(() =>
        {
            Assert.That(categoryDb.FindById(orphan.Id), Is.Null);
            Assert.That(categoryDb.FindById(shared.Id), Is.Not.Null);
            Assert.That(Database.GetCollection<CategoryGroup>("category_group").FindById(group1.Id), Is.Null);
        });
    }

    // 验证向组添加/移除分类：组与分类的关联写入LiteDB（通过CategoryIds），
    // 重复添加是空操作，增删各自广播CategoryAdded/CategoryRemoved
    [Test]
    public async Task AddAndRemoveCategoryToGroup_PersistsRelationAndNotifies()
    {
        CategoryService service = CreateService();
        await service.Init();
        CategoryGroup group = service.AddCategoryGroup("组");
        Category category = new("分类");
        List<CategoryGroupChangeType> received = new();
        _bus.Register<CategoryGroupChangedArg>(this, (_, m) => received.Add(m.ChangeType));

        service.AddCategoryToGroup(group, category);
        service.AddCategoryToGroup(group, category); // 重复添加应直接返回

        Assert.Multiple(() =>
        {
            Assert.That(group.Categories, Does.Contain(category));
            Assert.That(received, Is.EqualTo(new[] { CategoryGroupChangeType.CategoryAdded }));
            Assert.That(Database.GetCollection<CategoryGroup>("category_group").FindById(group.Id)
                .GetLoadedCategoryIds(), Does.Contain(category.Id));
        });

        service.RemoveCategoryFromGroup(group, category);

        Assert.Multiple(() =>
        {
            Assert.That(group.Categories, Does.Not.Contain(category));
            Assert.That(received,
                Is.EqualTo(new[] { CategoryGroupChangeType.CategoryAdded, CategoryGroupChangeType.CategoryRemoved }));
            Assert.That(Database.GetCollection<CategoryGroup>("category_group").FindById(group.Id)
                .GetLoadedCategoryIds(), Is.Empty);
        });
    }

    // 验证删除分类：分类从所有引用它的组中移除、从LiteDB删除、可按Id/名字都查不到
    [Test]
    public async Task DeleteCategory_RemovesFromAllGroupsAndDb()
    {
        CategoryService service = CreateService();
        await service.Init();
        CategoryGroup group1 = service.AddCategoryGroup("组一");
        CategoryGroup group2 = service.AddCategoryGroup("组二");
        Category category = new("待删分类");
        service.AddCategoryToGroup(group1, category);
        service.AddCategoryToGroup(group2, category);

        service.DeleteCategory(category);

        Assert.Multiple(() =>
        {
            Assert.That(group1.Categories, Does.Not.Contain(category));
            Assert.That(group2.Categories, Does.Not.Contain(category));
            Assert.That(service.GetCategory(category.Id), Is.Null);
            Assert.That(service.GetCategory("待删分类"), Is.Null);
            Assert.That(Database.GetCollection<Category>("category").FindById(category.Id), Is.Null);
        });
    }

    // 验证合并分类：源分类的游戏并入目标分类，源分类从组与LiteDB中删除
    [Test]
    public async Task Merge_MovesGamesAndDeletesSource()
    {
        CategoryService service = CreateService();
        await service.Init();
        CategoryGroup group = service.AddCategoryGroup("组");
        Category target = new("目标分类");
        Category source = new("源分类");
        service.AddCategoryToGroup(group, target);
        service.AddCategoryToGroup(group, source);
        Galgame game = new("游戏");
        source.Add(game);
        service.Save(category: source);

        service.Merge(target, source);

        Assert.Multiple(() =>
        {
            Assert.That(target.GalgamesX, Does.Contain(game));
            Assert.That(game.Categories, Does.Contain(target));
            Assert.That(game.Categories, Does.Not.Contain(source));
            Assert.That(group.Categories, Does.Contain(target));
            Assert.That(group.Categories, Does.Not.Contain(source));
            Assert.That(Database.GetCollection<Category>("category").FindById(source.Id), Is.Null);
        });
    }

    // 验证开启自动分类后新增游戏：按开发商名在开发商组中自动创建分类并把游戏挂进去。
    // 注：新建开发商分类会尝试创建DownloadCategoryImageTask下载图片，该任务静态构造依赖App.GetService，
    // 在测试进程中必抛TypeInitializationException，由生产代码的try/catch吞掉（既有行为），不影响分类创建。
    // 开发商名用producers.json里不存在的虚构名，否则会被ProducerDataHelper规范化成别名（测试输出目录含该数据文件）
    [Test]
    public async Task GalgameMutation_Added_AttachesAndCreatesDeveloperCategory()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏") { Developer = "虚构开发商甲" };
        ObservableCollection<Galgame> games = [];
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(games);
        CategoryService service = CreateService();
        await service.Init();

        games.Add(game);
        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Added, GalgameChangeOrigin.LocalOperation));

        await WaitUntilAsync(() => service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲"),
            "等待自动创建开发商分类超时");
        Category developer = service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲");
        Assert.Multiple(() =>
        {
            Assert.That(developer.GalgamesX, Does.Contain(game));
            Assert.That(game.Categories, Does.Contain(developer));
            Assert.That(Database.GetCollection<Category>("category").FindById(developer.Id), Is.Not.Null);
        });
    }

    // 验证开启自动分类后修改游玩状态：游戏从旧状态分类移入新状态分类
    // （状态分类Guid尾号002对应Played，见CategoryService.InitStatusGroup的映射表）
    [Test]
    public async Task PlayTypeChanged_MovesGameBetweenStatusCategories()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏"); // PlayType默认None
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();
        // 全新初始化会把没有状态分类的游戏放进当前状态对应的分类
        Category noneCategory = service.StatusGroup.Categories.First(c => c.Id == StatusNoneId);
        Category playedCategory = service.StatusGroup.Categories.First(c => c.Id == StatusPlayedId);
        Assert.That(noneCategory.GalgamesX, Does.Contain(game));

        game.PlayType = PlayType.Played;

        await WaitUntilAsync(() => playedCategory.GalgamesX.Contains(game), "等待状态分类移动超时");
        Assert.Multiple(() =>
        {
            Assert.That(noneCategory.GalgamesX, Does.Not.Contain(game));
            Assert.That(game.Categories, Does.Contain(playedCategory));
            Assert.That(game.Categories, Does.Not.Contain(noneCategory));
        });
    }

    // 验证删除游戏事件：游戏被移出其所属的所有分类
    [Test]
    public async Task GalgameDeleted_RemovesGameFromCategories()
    {
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();
        CategoryGroup group = service.AddCategoryGroup("组");
        Category category = new("分类");
        service.AddCategoryToGroup(group, category);
        category.Add(game);
        service.Save(category: category);
        Assert.That(game.Categories, Is.Not.Empty);

        GalgameCollectionService.Raise(x => x.GalgameDeletedEvent += null, game);

        Assert.Multiple(() =>
        {
            Assert.That(category.GalgamesX, Does.Not.Contain(game));
            Assert.That(game.Categories, Is.Empty);
        });
    }

    // 验证持久化闭环：第一个实例写入的自定义组/分类/游戏关联，
    // 在模拟重启（重建LiteDB连接与新实例）后能完整恢复，游戏通过GetGalgameFromUuid重新挂接
    [Test]
    public async Task Init_SecondInstance_RestoresGroupsAndGameRelations()
    {
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        GalgameCollectionService.Setup(x => x.GetGalgameFromUuid(It.IsAny<Guid?>()))
            .Returns((Guid? id) => id == game.Uuid ? game : null);
        CategoryService first = CreateService();
        await first.Init();
        CategoryGroup group = first.AddCategoryGroup("组一");
        Category category = new("分类一");
        first.AddCategoryToGroup(group, category);
        category.Add(game);
        first.Save(category: category);

        // 模拟应用重启：关掉旧连接（TearDown会dispose这里换上的新连接），用新设置实例再Init
        Database.Dispose();
        Database = new LiteDatabase(Path.Combine(TestDir, "data.db"));
        FakeLocalSettingsService settings2 = new(Database, TestDir);
        CategoryService second = CreateService(settings2);
        await second.Init();

        CategoryGroup? restoredGroup = second.GetGroup(group.Id);
        Category? restoredCategory = second.GetCategory(category.Id);
        Assert.Multiple(() =>
        {
            Assert.That(restoredGroup?.Name, Is.EqualTo("组一"));
            Assert.That(restoredCategory, Is.Not.Null);
            Assert.That(restoredGroup!.Categories, Does.Contain(restoredCategory));
            Assert.That(restoredCategory!.GalgamesX, Has.Count.EqualTo(1));
            Assert.That(restoredCategory.GalgamesX[0], Is.SameAs(game));
        });
    }

    // 验证手动编辑开发商字段（LockableProperty.Value）：游戏挂入新开发商分类；
    // 再次修改后从旧分类移除、挂入新分类
    [Test]
    public async Task DeveloperEdited_MovesGameToNewDeveloperCategory()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲";
        await WaitUntilAsync(() => service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲"),
            "等待开发商分类创建超时");

        game.Developer.Value = "虚构开发商乙";
        await WaitUntilAsync(() => service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商乙"),
            "等待开发商分类移动超时");
        Category oldCategory = service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲");
        Category newCategory = service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商乙");
        Assert.Multiple(() =>
        {
            Assert.That(newCategory.GalgamesX, Does.Contain(game));
            Assert.That(oldCategory.GalgamesX, Does.Not.Contain(game));
            Assert.That(game.Categories, Does.Not.Contain(oldCategory));
        });
    }

    // 验证开发商字段含逗号分割的多个开发商时，每个开发商各建一个分类且都挂上游戏
    [Test]
    public async Task DeveloperEdited_MultipleDevelopers_CreatesCategoryForEach()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲,虚构开发商乙";

        await WaitUntilAsync(() =>
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲") &&
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商乙"),
            "等待多开发商分类创建超时");
        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲").GalgamesX,
                Does.Contain(game));
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商乙").GalgamesX,
                Does.Contain(game));
        });
    }

    [Test]
    public async Task DeveloperEdited_MultipleDevelopersWithJapaneseSeparator_CreatesCategoryForEach()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲、虚构开发商乙";

        await WaitUntilAsync(() =>
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲") &&
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商乙"),
            "等待日文顿号拆分后的开发商分类超时");
        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲、虚构开发商乙"), Is.False);
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲").GalgamesX,
                Does.Contain(game));
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商乙").GalgamesX,
                Does.Contain(game));
        });
    }

    [Test]
    public async Task DeveloperEdited_KnownCompanyNameContainingComma_CreatesSingleCanonicalCategory()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "Akabei Soft2 Co., Ltd.";
        await WaitUntilAsync(() => service.DeveloperGroup.Categories.Any(c => c.Name == "有限会社AKABEiSOFT2"),
            "等待含逗号公司名创建规范分类超时");
        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.Any(c => c.Name == "Ltd."), Is.False);
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "有限会社AKABEiSOFT2").GalgamesX,
                Does.Contain(game));
        });
    }

    [Test]
    public async Task DeveloperEdited_RemovesAllPreviousDeveloperCategories()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲,虚构开发商乙";
        await WaitUntilAsync(() =>
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲") &&
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商乙"),
            "等待初始开发商分类创建超时");
        game.Developer.Value = "虚构开发商丙";
        await WaitUntilAsync(() => service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商丙"),
            "等待新开发商分类创建超时");

        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商丙").GalgamesX,
                Does.Contain(game));
            Assert.That(game.Categories.Any(c => c.Name is "虚构开发商甲" or "虚构开发商乙"), Is.False);
        });
    }

    [Test]
    public async Task DeveloperEdited_Cleared_RemovesAllPreviousDeveloperCategories()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲";
        await WaitUntilAsync(() => service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲"),
            "等待初始开发商分类创建超时");
        game.Developer.Value = Galgame.DefaultString;

        await WaitUntilAsync(() => game.Categories.All(c =>
            !service.DeveloperGroup.Categories.Contains(c)), "等待清空开发商后移除旧分类超时");
        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲").GalgamesX,
                Does.Not.Contain(game));
            Assert.That(game.Categories.Any(c => c.Name == "虚构开发商甲"), Is.False);
        });
    }

    [Test]
    public async Task Init_MigratesExistingCombinedDeveloperCategory()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏") { Developer = "虚构开发商甲、虚构开发商乙" };
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        GalgameCollectionService.Setup(x => x.GetGalgameFromUuid(game.Uuid)).Returns(game);
        CategoryGroup developerGroup = new("开发商", CategoryGroupType.Developer);
        Category combinedCategory = new("虚构开发商甲、虚构开发商乙");
        combinedCategory.Add(game);
        developerGroup.Categories.Add(combinedCategory);
        Settings.Database.GetCollection<CategoryGroup>("category_group").Upsert(developerGroup);
        Settings.Database.GetCollection<Category>("category").Upsert(combinedCategory);
        CategoryService service = CreateService();

        await service.Init();

        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲、虚构开发商乙"), Is.False);
            Assert.That(Settings.Database.GetCollection<Category>("category").FindById(combinedCategory.Id), Is.Null);
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲").GalgamesX
                .Any(g => g.Uuid == game.Uuid), Is.True);
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商乙").GalgamesX
                .Any(g => g.Uuid == game.Uuid), Is.True);
        });
    }

    [Test]
    public async Task Init_AutoCategoryDisabled_DoesNotMigrateCombinedDeveloperCategory()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, false);
        Galgame game = new("测试游戏") { Developer = "虚构开发商甲、虚构开发商乙" };
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        GalgameCollectionService.Setup(x => x.GetGalgameFromUuid(game.Uuid)).Returns(game);
        CategoryGroup developerGroup = new("开发商", CategoryGroupType.Developer);
        Category combinedCategory = new("虚构开发商甲、虚构开发商乙");
        combinedCategory.Add(game);
        developerGroup.Categories.Add(combinedCategory);
        Settings.Database.GetCollection<CategoryGroup>("category_group").Upsert(developerGroup);
        Settings.Database.GetCollection<Category>("category").Upsert(combinedCategory);
        CategoryService service = CreateService();

        await service.Init();

        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲、虚构开发商乙"), Is.True);
            Assert.That(Settings.Database.GetCollection<Category>("category").FindById(combinedCategory.Id), Is.Not.Null);
            Assert.That(service.DeveloperGroup.Categories.Any(c => c.Name is "虚构开发商甲" or "虚构开发商乙"), Is.False);
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲、虚构开发商乙").GalgamesX
                .Any(g => g.Uuid == game.Uuid), Is.True);
        });
    }

    // 验证手动编辑引擎字段：游戏挂入新引擎分类；再次修改后从旧分类移除、挂入新分类
    [Test]
    public async Task EngineEdited_MovesGameToNewEngineCategory()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Engine.Value = "Unity";
        await WaitUntilAsync(() => service.EngineGroup.Categories.Any(c => c.Name == "Unity"),
            "等待引擎分类创建超时");

        game.Engine.Value = "KiriKiri";
        await WaitUntilAsync(() => service.EngineGroup.Categories.Any(c => c.Name == "KiriKiri"),
            "等待引擎分类移动超时");
        Assert.Multiple(() =>
        {
            Assert.That(service.EngineGroup.Categories.First(c => c.Name == "KiriKiri").GalgamesX,
                Does.Contain(game));
            Assert.That(service.EngineGroup.Categories.First(c => c.Name == "Unity").GalgamesX,
                Does.Not.Contain(game));
        });
    }

    // 验证修改最后游玩时间：游戏所属所有分类的LastPlayed同步更新为最新游玩时间
    // （LastPlayTime分支是同步执行的，无需轮询；也不受AutoCategory开关控制）
    [Test]
    public async Task LastPlayTimeChanged_UpdatesCategoryLastPlayed()
    {
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();
        // 全新初始化已把游戏放进None状态分类；再手动挂一个自定义分类
        Category noneCategory = service.StatusGroup.Categories.First(c => c.Id == StatusNoneId);
        CategoryGroup group = service.AddCategoryGroup("组");
        Category category = new("分类");
        service.AddCategoryToGroup(group, category);
        category.Add(game);
        Assert.That(noneCategory.GalgamesX, Does.Contain(game));

        DateTime playTime = new(2024, 5, 1);
        game.LastPlayTime = playTime;

        Assert.Multiple(() =>
        {
            Assert.That(noneCategory.LastPlayed, Is.EqualTo(playTime));
            Assert.That(category.LastPlayed, Is.EqualTo(playTime));
        });
    }

    // 验证关闭自动分类（未设置AutoCategory，默认false）时，编辑开发商字段不会创建任何分类
    [Test]
    public async Task DeveloperEdited_AutoCategoryDisabled_DoesNotCategorize()
    {
        Galgame game = new("测试游戏");
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲";
        await Task.Delay(500); // 负向断言：留给fire-and-forget足够的时间窗，证明确实不会发生

        Assert.That(service.DeveloperGroup.Categories, Is.Empty);
    }

    // 验证统一变更事件的Metadata通知：对已存在于库中、
    // 初始化时未分类的游戏按当前开发商/引擎补充分类
    [Test]
    public async Task GalgameMutation_Metadata_CategorizesExistingGame()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("测试游戏") { Developer = "虚构开发商甲", Engine = "Unity" };
        GalgameCollectionService.SetupGet(x => x.Galgames)
            .Returns(new ObservableCollection<Galgame> { game });
        CategoryService service = CreateService();
        await service.Init();
        // 初始化不会主动给已有游戏做开发商/引擎分类
        Assert.That(service.DeveloperGroup.Categories, Is.Empty);

        GalgameCollectionService.Raise(x => x.GalgameMutated += null,
            new GalgameMutationEventArgs(game, GalgameChangeKind.Metadata, GalgameChangeOrigin.PvnSync));

        await WaitUntilAsync(() =>
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲") &&
                service.EngineGroup.Categories.Any(c => c.Name == "Unity"),
            "等待Changed事件触发的分类超时");
        Assert.Multiple(() =>
        {
            Assert.That(service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲").GalgamesX,
                Does.Contain(game));
            Assert.That(service.EngineGroup.Categories.First(c => c.Name == "Unity").GalgamesX,
                Does.Contain(game));
        });
    }

    [Test]
    public async Task Init_CreatesVirtualGroupsInMemoryWithoutPersistingToLiteDb()
    {
        CategoryService service = CreateService();

        ObservableCollection<CategoryGroup> groups = await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.ReleaseYear), Is.EqualTo(1));
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.Tag), Is.EqualTo(1));
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.PlayTime), Is.EqualTo(1));
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.Staff), Is.EqualTo(1));
            Assert.That(groups.Count(g => g.Type == CategoryGroupType.Seiyu), Is.EqualTo(1));
            Assert.That(service.ReleaseYearGroup.Id, Is.EqualTo(CategoryDerivationHelper.ReleaseYearGroupId));
            Assert.That(service.TagGroup.Id, Is.EqualTo(CategoryDerivationHelper.TagGroupId));
            Assert.That(service.PlayTimeGroup.Id, Is.EqualTo(CategoryDerivationHelper.PlayTimeGroupId));
            Assert.That(service.StaffGroup.Id, Is.EqualTo(CategoryDerivationHelper.StaffGroupId));
            Assert.That(service.SeiyuGroup.Id, Is.EqualTo(CategoryDerivationHelper.SeiyuGroupId));
            // 仅3个持久化内置组写入 LiteDB，虚拟派生组不落库
            Assert.That(Database.GetCollection<CategoryGroup>("category_group").FindAll().Count(), Is.EqualTo(3));
            Assert.That(Database.GetCollection<Category>("category").FindAll().Count(), Is.EqualTo(6));
        });
    }

    [Test]
    public async Task GetCategoryGroupsAsync_Clean_DoesNotRefreshVirtualGroups()
    {
        Galgame game = new("Game");
        Staff staff = new() { JapaneseName = "画师" };
        staff.AddGame(game, [Career.Painter]);
        ObservableCollection<Galgame> games = [game];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        Mock<IStaffService> staffService = new();
        var staffReads = 0;
        staffService.Setup(x => x.GetStaffs()).Returns(() =>
        {
            staffReads++;
            return new List<Staff> { staff };
        });
        CategoryService service = CreateService(staffService: staffService.Object);

        await service.GetCategoryGroupsAsync();
        int readsAfterInit = staffReads;
        await service.GetCategoryGroupsAsync();

        Assert.That(staffReads, Is.EqualTo(readsAfterInit));
    }

    [Test]
    public async Task CategoryIndexes_PreservePriorityFirstHitAndObserveGroupAndNameChanges()
    {
        Galgame game = new("Game") { Tags = new ObservableCollection<string> { "virtual" } };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Guid virtualId = CategoryDerivationHelper.GetTagCategoryId("virtual");
        Category virtualCategory = service.GetCategory(virtualId)!;

        CategoryGroup first = service.AddCategoryGroup("第一组");
        CategoryGroup second = service.AddCategoryGroup("第二组");
        Guid duplicateId = Guid.NewGuid();
        Category firstCategory = new("同名") { Id = duplicateId };
        Category secondCategory = new("同名") { Id = duplicateId };
        service.AddCategoryToGroup(first, firstCategory);
        service.AddCategoryToGroup(second, secondCategory);

        Assert.Multiple(() =>
        {
            Assert.That(service.GetCategory(duplicateId), Is.SameAs(firstCategory));
            Assert.That(service.GetCategory("同名"), Is.SameAs(firstCategory));
            Assert.That(service.IsVirtualCategory(new Category("副本") { Id = virtualId }), Is.False);
        });

        firstCategory.Name = "新名字";
        Assert.Multiple(() =>
        {
            Assert.That(service.GetCategory("新名字"), Is.SameAs(firstCategory));
            Assert.That(service.GetCategory("同名"), Is.SameAs(secondCategory));
        });

        Category leaked = new("历史副本") { Id = virtualId };
        first.Categories.Add(leaked);
        Assert.That(service.GetCategory(virtualId), Is.SameAs(virtualCategory));
        first.Categories.Remove(leaked);
        Assert.That(service.GetCategory(virtualId), Is.SameAs(virtualCategory));

        Guid directId = Guid.NewGuid();
        Category direct = new("直接修改") { Id = directId };
        first.Categories.Add(direct);
        Assert.That(service.GetCategory(directId), Is.SameAs(direct));
        first.Categories.Remove(direct);
        Assert.That(service.GetCategory(directId), Is.Null);
    }

    [Test]
    public async Task VirtualGroups_GamePresentationPropertyChanges_InvalidateRepresentativeImage()
    {
        DateTime lastPlayed = new(2025, 1, 1);
        Galgame gameA = new("A")
        {
            ImagePath = "image-a",
            Rating = 5,
            LastPlayTime = lastPlayed,
            Tags = new ObservableCollection<string> { "tag" },
        };
        Galgame gameB = new("B")
        {
            ImagePath = "image-b",
            Rating = 5,
            LastPlayTime = lastPlayed,
            Tags = new ObservableCollection<string> { "tag" },
        };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([gameA, gameB]);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Guid tagId = CategoryDerivationHelper.GetTagCategoryId("tag");

        Category tag = service.TagGroup.Categories.Single(category => category.Id == tagId);
        Assert.That(tag.ImagePath, Is.EqualTo("image-a"));

        gameA.Name.Value = "Z";
        await service.GetCategoryGroupsAsync();
        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-b"));

        gameB.Rating.Value = 4;
        await service.GetCategoryGroupsAsync();
        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-a"));

        gameA.ImagePath.Value = string.Empty;
        await service.GetCategoryGroupsAsync();
        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-b"));

        gameA.Tags.Value!.Add("new-tag");
        await service.GetCategoryGroupsAsync();
        Assert.That(service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("new-tag"))!.GalgamesX,
            Does.Contain(gameA));
        gameA.Tags.Value!.Remove("new-tag");
        await service.GetCategoryGroupsAsync();
        Assert.That(service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("new-tag")), Is.Null);
    }

    [Test]
    public async Task VirtualGroups_PureReorder_DoesNotSynchronizeInCollectionCallback()
    {
        Galgame gameA = new("A") { ImagePath = "image-a", Tags = new ObservableCollection<string> { "tag" } };
        Galgame gameB = new("B") { ImagePath = "image-b", Tags = new ObservableCollection<string> { "tag" } };
        BatchObservableCollection<Galgame> games = [gameA, gameB];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        var refreshChecks = 0;
        service.IsOnUiThreadCheck = () =>
        {
            refreshChecks++;
            return true;
        };

        HomeViewModel.ReorderCollection(games, [gameB, gameA]);
        Assert.That(refreshChecks, Is.Zero);
        await service.GetCategoryGroupsAsync();
        gameA.ImagePath.Value = string.Empty;
        await service.GetCategoryGroupsAsync();
        Assert.That(service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("tag"))!.ImagePath,
            Is.EqualTo("image-b"));
    }

    [Test]
    public async Task VirtualGroups_PureReorder_UpdatesRepresentativeImageOnFullTie()
    {
        Galgame gameA = new("Same")
        {
            ImagePath = "image-a",
            Rating = 3,
            LastPlayTime = new DateTime(2024, 1, 1),
            Tags = new ObservableCollection<string> { "tag" }
        };
        Galgame gameB = new("same")
        {
            ImagePath = "image-b",
            Rating = 3,
            LastPlayTime = new DateTime(2024, 1, 1),
            Tags = new ObservableCollection<string> { "tag" }
        };
        BatchObservableCollection<Galgame> games = [gameA, gameB];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Guid tagId = CategoryDerivationHelper.GetTagCategoryId("tag");
        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-a"));

        HomeViewModel.ReorderCollection(games, [gameB, gameA]);
        Assert.That(service.TagGroup.Categories.Single().ImagePath, Is.EqualTo("image-a"));
        await service.GetCategoryGroupsAsync();

        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-b"));
    }

    [Test]
    public async Task BackgroundVirtualRefresh_CopyOnWriteReplacesGroupListsWithoutMutatingBoundInstances()
    {
        Galgame gameA = new("A") { Tags = new ObservableCollection<string> { "tag" } };
        Galgame gameB = new("B");
        ObservableCollection<Galgame> games = [gameA, gameB];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Guid tagId = CategoryDerivationHelper.GetTagCategoryId("tag");
        List<Category> boundList = service.TagGroup.Categories;
        Category boundCategory = boundList.Single();

        service.IsOnUiThreadCheck = () => false;
        gameB.Tags.Value!.Add("tag");
        Category? updated = service.GetCategory(tagId);

        Assert.Multiple(() =>
        {
            Assert.That(service.TagGroup.Categories, Is.Not.SameAs(boundList));
            Assert.That(boundList, Has.Count.EqualTo(1));
            Assert.That(boundCategory.GalgamesX, Is.EquivalentTo(new[] { gameA }));
            Assert.That(updated, Is.Not.SameAs(boundCategory));
            Assert.That(updated!.GalgamesX, Is.EquivalentTo(new[] { gameA, gameB }));
        });
    }

    [Test]
    public async Task UiThreadVirtualRefresh_KeepsGroupListAndCategoryInstances()
    {
        Galgame gameA = new("A") { Tags = new ObservableCollection<string> { "tag" } };
        Galgame gameB = new("B");
        ObservableCollection<Galgame> games = [gameA, gameB];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Guid tagId = CategoryDerivationHelper.GetTagCategoryId("tag");
        List<Category> boundList = service.TagGroup.Categories;
        Category boundCategory = boundList.Single();

        gameB.Tags.Value!.Add("tag");
        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.TagGroup.Categories, Is.SameAs(boundList));
            Assert.That(service.GetCategory(tagId), Is.SameAs(boundCategory));
            Assert.That(boundCategory.GalgamesX, Is.EquivalentTo(new[] { gameA, gameB }));
        });
    }

    [Test]
    public async Task GameStaffChanged_RemovedAssociationMarksPreviousStaffDirty()
    {
        Galgame game = new("Game");
        ObservableCollection<Galgame> games = [game];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        Staff staff = new() { JapaneseName = "画师" };
        staff.AddGame(game, [Career.Painter]);
        List<Staff> staffs = [staff];
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => staffs.ToList());
        staffService.Setup(x => x.GetStaffs(It.IsAny<Galgame>()))
            .Returns((Galgame target) => staffs.Where(item => item.Games.Any(link => link.Game == target)).ToList());
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();
        Assert.That(service.StaffGroup.Categories, Has.Count.EqualTo(1));

        staff.Games = new ObservableCollection<StaffGame>();
        staffService.Raise(x => x.OnGameStaffChanged += null!, game);
        await service.GetCategoryGroupsAsync();

        Assert.That(service.StaffGroup.Categories, Is.Empty);
    }

    [Test]
    public async Task StaffSaved_SameIdReplacementUnsubscribesPreviousInstance()
    {
        Galgame game = new("Game");
        ObservableCollection<Galgame> games = [game];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        Staff previous = new() { JapaneseName = "旧实例" };
        previous.AddGame(game, [Career.Painter]);
        List<Staff> staffs = [previous];
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => staffs.ToList());
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();

        Staff replacement = new()
        {
            Id = previous.Id,
            JapaneseName = "新实例",
            Games = new ObservableCollection<StaffGame>(previous.Games)
        };
        staffs[0] = replacement;
        staffService.Raise(x => x.OnStaffSaved += null!, replacement);
        await service.GetCategoryGroupsAsync();
        Assert.That(service.StaffGroup.Categories.Single().Name, Is.EqualTo("新实例"));

        var refreshChecks = 0;
        service.IsOnUiThreadCheck = () =>
        {
            refreshChecks++;
            return true;
        };
        previous.JapaneseName = "旧实例不应再触发刷新";
        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(refreshChecks, Is.Zero);
            Assert.That(service.StaffGroup.Categories.Single().Name, Is.EqualTo("新实例"));
        });
    }

    [Test]
    public async Task StaffCategory_LastPlayedFollowsGameMutation()
    {
        Galgame game = new("Game") { LastPlayTime = new DateTime(2024, 1, 1) };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame> { game });
        Staff staff = new() { JapaneseName = "画师" };
        staff.AddGame(game, [Career.Painter]);
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([staff]);
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();
        Category category = service.StaffGroup.Categories.Single();

        game.LastPlayTime = new DateTime(2024, 1, 2);
        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.StaffGroup.Categories.Single(), Is.SameAs(category));
            Assert.That(category.LastPlayed, Is.EqualTo(game.LastPlayTime));
        });
    }

    [Test]
    public async Task StaffAndSeiyuGroups_RelationChangeRemovesFormerGroupMembership()
    {
        Galgame game = new("Game");
        Staff staff = new() { JapaneseName = "兼任" };
        staff.AddGame(game, [Career.Seiyu, Career.Writer]);
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([staff]);
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();
        Assert.That(service.SeiyuGroup.Categories, Has.Count.EqualTo(1));

        staff.Games[0].Relation = [Career.Writer];
        staffService.Raise(x => x.OnStaffSaved += null!, staff);
        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.StaffGroup.Categories.Select(category => category.Id), Does.Contain(staff.Id));
            Assert.That(service.SeiyuGroup.Categories.Select(category => category.Id), Does.Not.Contain(staff.Id));
        });
    }

    [Test]
    public async Task VirtualGroups_MultipleGamesRemovedFromSameBucket_UpdatesIncrementally()
    {
        Galgame gameA = new("A")
        {
            ReleaseDate = new DateTime(2024, 1, 1),
            Tags = new ObservableCollection<string> { "tag" }
        };
        Galgame gameB = new("B")
        {
            ReleaseDate = new DateTime(2024, 1, 1),
            Tags = new ObservableCollection<string> { "tag" }
        };
        Galgame gameC = new("C")
        {
            ReleaseDate = new DateTime(2024, 1, 1),
            Tags = new ObservableCollection<string> { "tag" }
        };
        BatchObservableCollection<Galgame> games = [gameA, gameB, gameC];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();

        games.Remove(gameA);
        games.Remove(gameB);
        games.Remove(gameC);
        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.ReleaseYearGroup.Categories, Is.Empty);
            Assert.That(service.TagGroup.Categories, Is.Empty);
        });
    }

    [Test]
    public async Task VirtualGroups_BatchReorder_RebindsGamePropertySubscriptions()
    {
        Galgame gameA = new("A")
        {
            ImagePath = "image-a",
            Tags = new ObservableCollection<string> { "tag" },
        };
        Galgame gameB = new("B")
        {
            ImagePath = "image-b",
            Tags = new ObservableCollection<string> { "tag" },
        };
        BatchObservableCollection<Galgame> games = [gameA, gameB];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Guid tagId = CategoryDerivationHelper.GetTagCategoryId("tag");
        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-a"));

        HomeViewModel.ReorderCollection(games, [gameB, gameA]);
        gameA.ImagePath.Value = string.Empty;
        await service.GetCategoryGroupsAsync();

        Assert.That(service.GetCategory(tagId)!.ImagePath, Is.EqualTo("image-b"));
    }

    [Test]
    public async Task StaffGroup_DirectStaffMutations_InvalidateVirtualGroups()
    {
        Galgame game1 = new("Game1");
        Galgame game2 = new("Game2");
        Staff staff = new() { JapaneseName = "画师", ImagePath = "staff-image" };
        staff.AddGame(game1, [Career.Painter]);
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => new List<Staff> { staff });
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();
        Category category = service.StaffGroup.Categories.Single();

        staff.JapaneseName = "新画师";
        await service.GetCategoryGroupsAsync();
        Assert.That(service.StaffGroup.Categories.Single(), Is.SameAs(category));
        Assert.That(category.Name, Is.EqualTo("新画师"));

        staff.ImagePath = "new-staff-image";
        await service.GetCategoryGroupsAsync();
        Assert.That(category.ImagePath, Is.EqualTo("new-staff-image"));

        staff.Games.Add(new StaffGame { Game = game2, Relation = [Career.Painter] });
        await service.GetCategoryGroupsAsync();
        Assert.That(category.GalgamesX, Is.EquivalentTo(new[] { game1, game2 }));

        staff.Games.RemoveAt(0);
        await service.GetCategoryGroupsAsync();
        Assert.That(category.GalgamesX, Is.EquivalentTo(new[] { game2 }));
    }

    [Test]
    public async Task VirtualGroups_ReleaseYear_Tag_PlayTime_ReflectGamePropertiesAndMutations()
    {
        Galgame g2024 = new("Game2024")
        {
            ReleaseDate = new DateTime(2024, 5, 20),
            TotalPlayTime = 150,
            Tags = new ObservableCollection<string> { "纯爱", "校园" },
        };
        Galgame g2020 = new("Game2020")
        {
            ReleaseDate = new DateTime(2020, 11, 1),
            TotalPlayTime = 2000,
            Tags = new ObservableCollection<string> { "悬疑", "校园" },
        };
        Galgame gUnknown = new("GameUnknown")
        {
            ReleaseDate = new DateTime(1900, 1, 1), // DateTimeExtensions.ToDateTime 失败哨兵
            TotalPlayTime = 0,
        };
        ObservableCollection<Galgame> games = [g2024, g2020, gUnknown];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService();

        await service.GetCategoryGroupsAsync();

        Category? year2024 = service.ReleaseYearGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetReleaseYearCategoryId(2024));
        Category? year2020 = service.ReleaseYearGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetReleaseYearCategoryId(2020));
        Category? yearUnknown = service.ReleaseYearGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.UnknownYearCategoryId);
        Category? tagCampus = service.TagGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetTagCategoryId("校园"));
        Category? playZero = service.PlayTimeGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetPlayTimeBucketCategoryId(PlayTimeBucket.Zero));
        Category? playOver30 = service.PlayTimeGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetPlayTimeBucketCategoryId(PlayTimeBucket.Over30Hours));

        Assert.Multiple(() =>
        {
            Assert.That(year2024?.GalgamesX, Is.EquivalentTo(new[] { g2024 }));
            Assert.That(year2024?.Name, Is.EqualTo("2024"));
            Assert.That(year2020?.GalgamesX, Is.EquivalentTo(new[] { g2020 }));
            Assert.That(yearUnknown?.GalgamesX, Is.EquivalentTo(new[] { gUnknown }));
            Assert.That(tagCampus?.GalgamesX, Is.EquivalentTo(new[] { g2024, g2020 }));
            Assert.That(playZero?.GalgamesX, Is.EquivalentTo(new[] { gUnknown }));
            Assert.That(playOver30?.GalgamesX, Is.EquivalentTo(new[] { g2020 }));
        });

        // 修改年份后，未知年份消失，2024 年分类复用同一个 Category 实例并更新包含的游戏
        gUnknown.ReleaseDate.Value = new DateTime(2024, 12, 1);
        gUnknown.TotalPlayTime = 30;
        await service.GetCategoryGroupsAsync();

        Category? year2024After = service.ReleaseYearGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetReleaseYearCategoryId(2024));
        Category? under2h = service.PlayTimeGroup.Categories
            .FirstOrDefault(c => c.Id == CategoryDerivationHelper.GetPlayTimeBucketCategoryId(PlayTimeBucket.Under2Hours));

        Assert.Multiple(() =>
        {
            Assert.That(year2024After, Is.SameAs(year2024));
            Assert.That(year2024After?.GalgamesX, Is.EquivalentTo(new[] { g2024, gUnknown }));
            Assert.That(service.ReleaseYearGroup.Categories.Any(c => c.Id == CategoryDerivationHelper.UnknownYearCategoryId),
                Is.False);
            Assert.That(under2h?.GalgamesX, Is.EquivalentTo(new[] { gUnknown }));
        });
    }

    [Test]
    public async Task StaffGroup_PopulatesAndDeduplicatesStaffGames_AndIgnoresEmptyStaff()
    {
        Galgame game1 = new("Game1");
        Galgame game2 = new("Game2");
        Staff painter = new() { JapaneseName = "画师甲" };
        painter.AddGame(game1, [Career.Painter]);
        painter.AddGame(game2, [Career.Painter, Career.Writer]);
        Staff unused = new() { JapaneseName = "无作品人员" };
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([painter, unused]);
        CategoryService service = CreateService(staffService: staffService.Object);

        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.StaffGroup.Categories, Has.Count.EqualTo(1));
            Assert.That(service.StaffGroup.Categories[0].Id, Is.EqualTo(painter.Id));
            Assert.That(service.StaffGroup.Categories[0].Name, Is.EqualTo("画师甲"));
            Assert.That(service.StaffGroup.Categories[0].GalgamesX, Is.EquivalentTo(new[] { game1, game2 }));
        });
    }

    [Test]
    public async Task StaffAndSeiyuGroups_ClassifyByGameRelationsAndKeepAllDeduplicatedGames()
    {
        Galgame seiyuGame = new("声优游戏");
        Galgame writerGame = new("剧本游戏");
        Galgame unknownGame = new("未知职位游戏");
        Galgame dualGame1 = new("兼任游戏一");
        Galgame dualGame2 = new("兼任游戏二");
        Galgame sameGameDual = new("同游戏兼任");
        Galgame emptyRelationGame = new("空职位游戏");
        Galgame nullRelationGame = new("空引用职位游戏");

        Staff pureSeiyu = new() { JapaneseName = "纯声优" };
        pureSeiyu.Career.Add(Career.Musician);
        pureSeiyu.AddGame(seiyuGame, [Career.Seiyu]);
        Staff writer = new() { JapaneseName = "剧本家" };
        writer.Career.Add(Career.Seiyu);
        writer.AddGame(writerGame, [Career.Writer]);
        Staff unknown = new() { JapaneseName = "未知职位" };
        unknown.AddGame(unknownGame, [Career.Unknown]);
        Staff dual = new() { JapaneseName = "跨游戏兼任" };
        dual.AddGame(dualGame1, [Career.Seiyu]);
        dual.AddGame(dualGame2, [Career.Writer, Career.Unknown]);
        Staff sameGameDualStaff = new() { JapaneseName = "同游戏兼任" };
        sameGameDualStaff.AddGame(sameGameDual, [Career.Seiyu, Career.Writer]);
        Staff emptyRelation = new() { JapaneseName = "空职位" };
        emptyRelation.AddGame(emptyRelationGame, []);
        Staff nullRelation = new() { JapaneseName = "空引用职位" };
        nullRelation.AddGame(nullRelationGame, [Career.Seiyu]);
        nullRelation.Games[0].Relation = null!;
        Staff orphan = new() { JapaneseName = "孤儿人员" };
        orphan.Games.Add(new StaffGame { Game = null! });

        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs())
            .Returns([pureSeiyu, writer, unknown, dual, sameGameDualStaff, emptyRelation, nullRelation, orphan]);
        CategoryService service = CreateService(staffService: staffService.Object);

        await service.GetCategoryGroupsAsync();

        Category? pureSeiyuCategory = service.SeiyuGroup.Categories.SingleOrDefault(c => c.Id == pureSeiyu.Id);
        Category? writerCategory = service.StaffGroup.Categories.SingleOrDefault(c => c.Id == writer.Id);
        Category? unknownCategory = service.StaffGroup.Categories.SingleOrDefault(c => c.Id == unknown.Id);
        Category? dualSeiyuCategory = service.SeiyuGroup.Categories.SingleOrDefault(c => c.Id == dual.Id);
        Category? dualStaffCategory = service.StaffGroup.Categories.SingleOrDefault(c => c.Id == dual.Id);
        Category? sameGameSeiyuCategory = service.SeiyuGroup.Categories.SingleOrDefault(c => c.Id == sameGameDualStaff.Id);
        Category? sameGameStaffCategory = service.StaffGroup.Categories.SingleOrDefault(c => c.Id == sameGameDualStaff.Id);
        Category? emptyRelationCategory = service.StaffGroup.Categories.SingleOrDefault(c => c.Id == emptyRelation.Id);
        Category? nullRelationCategory = service.StaffGroup.Categories.SingleOrDefault(c => c.Id == nullRelation.Id);

        Assert.Multiple(() =>
        {
            Assert.That(pureSeiyuCategory, Is.Not.Null);
            Assert.That(pureSeiyuCategory!.GalgamesX, Is.EquivalentTo(new[] { seiyuGame }));
            Assert.That(service.StaffGroup.Categories.Any(c => c.Id == pureSeiyu.Id), Is.False);
            Assert.That(writerCategory, Is.Not.Null);
            Assert.That(writerCategory!.GalgamesX, Is.EquivalentTo(new[] { writerGame }));
            Assert.That(service.SeiyuGroup.Categories.Any(c => c.Id == writer.Id), Is.False);
            Assert.That(unknownCategory, Is.Not.Null);
            Assert.That(unknownCategory!.GalgamesX, Is.EquivalentTo(new[] { unknownGame }));
            Assert.That(service.SeiyuGroup.Categories.Any(c => c.Id == unknown.Id), Is.False);
            Assert.That(dualSeiyuCategory, Is.Not.Null);
            Assert.That(dualStaffCategory, Is.Not.Null);
            Assert.That(dualSeiyuCategory!.GalgamesX, Is.EquivalentTo(new[] { dualGame1, dualGame2 }));
            Assert.That(dualStaffCategory!.GalgamesX, Is.EquivalentTo(new[] { dualGame1, dualGame2 }));
            Assert.That(sameGameSeiyuCategory, Is.Not.Null);
            Assert.That(sameGameStaffCategory, Is.Not.Null);
            Assert.That(sameGameSeiyuCategory!.GalgamesX, Is.EquivalentTo(new[] { sameGameDual }));
            Assert.That(sameGameStaffCategory!.GalgamesX, Is.EquivalentTo(new[] { sameGameDual }));
            Assert.That(emptyRelationCategory, Is.Not.Null);
            Assert.That(emptyRelationCategory!.GalgamesX, Is.EquivalentTo(new[] { emptyRelationGame }));
            Assert.That(nullRelationCategory, Is.Not.Null);
            Assert.That(nullRelationCategory!.GalgamesX, Is.EquivalentTo(new[] { nullRelationGame }));
            Assert.That(service.SeiyuGroup.Categories.Any(c => c.Id == emptyRelation.Id), Is.False);
            Assert.That(service.SeiyuGroup.Categories.Any(c => c.Id == nullRelation.Id), Is.False);
            Assert.That(service.StaffGroup.Categories.Any(c => c.Id == orphan.Id), Is.False);
            Assert.That(service.SeiyuGroup.Categories.Any(c => c.Id == orphan.Id), Is.False);
            Assert.That(service.IsInCategoryGroup(dualSeiyuCategory, CategoryGroupType.Staff), Is.True);
            Assert.That(service.IsInCategoryGroup(dualSeiyuCategory, CategoryGroupType.Seiyu), Is.True);
            Assert.That(service.IsInCategoryGroup(dualStaffCategory, CategoryGroupType.Staff), Is.True);
            Assert.That(service.IsInCategoryGroup(dualStaffCategory, CategoryGroupType.Seiyu), Is.True);
        });
    }

    [Test]
    public async Task StaffAndSeiyuGroups_OnlySeiyuDoesNotTriggerRepeatedEmptyStaffSync()
    {
        Galgame game = new("声优游戏");
        Staff staff = new() { JapaneseName = "纯声优" };
        staff.AddGame(game, [Career.Seiyu]);
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => [staff]);
        var galgamesReadCount = 0;
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(() =>
        {
            galgamesReadCount++;
            return new ObservableCollection<Galgame> { game };
        });
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.Init();
        int readsAfterInit = galgamesReadCount;

        for (var i = 0; i < 5; i++)
        {
            _ = service.GetGroup(CategoryDerivationHelper.StaffGroupId);
            _ = service.GetGroup(CategoryDerivationHelper.SeiyuGroupId);
        }

        Assert.Multiple(() =>
        {
            Assert.That(service.StaffGroup.Categories, Is.Empty);
            Assert.That(service.SeiyuGroup.Categories, Has.Count.EqualTo(1));
            Assert.That(galgamesReadCount, Is.EqualTo(readsAfterInit));
        });
    }

    [Test]
    public async Task VirtualGroups_GuardAgainstMutationsAndPreferPersistedCategoryOnNameCollision()
    {
        Galgame game = new("Game2024") { ReleaseDate = new DateTime(2024, 1, 1) };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();
        Category virtual2024 = service.ReleaseYearGroup.Categories.Single();

        // 对虚拟组与虚拟分类的增删改合并均应安全空操作，不写库、不移除游戏
        service.Save(category: virtual2024);
        service.Save(categoryGroup: service.ReleaseYearGroup);
        service.DeleteCategory(virtual2024);
        service.DeleteCategoryGroup(service.ReleaseYearGroup);
        service.AddCategoryToGroup(service.ReleaseYearGroup, new Category("Extra"));
        service.RemoveCategoryFromGroup(service.ReleaseYearGroup, virtual2024);
        CategoryGroup custom = service.AddCategoryGroup("自定义");
        Category custom2024 = new("2024");
        service.AddCategoryToGroup(custom, custom2024);
        service.Merge(custom2024, virtual2024);

        Assert.Multiple(() =>
        {
            Assert.That(service.IsVirtualCategory(virtual2024), Is.True);
            Assert.That(service.IsVirtualCategory(custom2024), Is.False);
            Assert.That(service.GetGroup(service.ReleaseYearGroup.Id), Is.SameAs(service.ReleaseYearGroup));
            Assert.That(service.ReleaseYearGroup.Categories, Does.Contain(virtual2024));
            Assert.That(service.GetCategory("2024"), Is.SameAs(custom2024));
            Assert.That(service.GetCategory(virtual2024.Id), Is.SameAs(virtual2024));
            Assert.That(Database.GetCollection<Category>("category").FindById(virtual2024.Id), Is.Null);
        });
    }

    [Test]
    public async Task AddCategoryToGroup_AndSave_RejectVirtualCategories_AndKeepStaleReferencesProtected()
    {
        Galgame game = new("Game1")
        {
            ReleaseDate = new DateTime(2024, 1, 1),
            Tags = new ObservableCollection<string> { "校园" },
        };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();

        Category virtualTag = service.TagGroup.Categories.Single();
        Category shallowClone = virtualTag.ShallowClone();
        Category deepClone = virtualTag.DeepClone();
        Category craftedSameId = new("伪造虚拟分类") { Id = virtualTag.Id };
        CategoryGroup custom = service.AddCategoryGroup("自定义");

        // 1. AddCategoryToGroup 与直接 Save 均拒绝虚拟分类实例、浅/深克隆及同 ID 构造对象
        service.AddCategoryToGroup(custom, virtualTag);
        service.AddCategoryToGroup(custom, shallowClone);
        service.AddCategoryToGroup(custom, deepClone);
        service.AddCategoryToGroup(custom, craftedSameId);
        service.Save(category: deepClone);
        service.Save(category: craftedSameId);

        // 2. 即使外部直接塞进组集合再调用 Save(categoryGroup)，也会被过滤且不落库（含深克隆）
        custom.Categories.Add(virtualTag);
        custom.Categories.Add(deepClone);
        service.Save(categoryGroup: custom);

        CategoryGroup? persistedCustom = Database.GetCollection<CategoryGroup>("category_group").FindById(custom.Id);
        Assert.Multiple(() =>
        {
            Assert.That(custom.Categories, Is.Empty);
            Assert.That(persistedCustom?.GetLoadedCategoryIds(), Is.Empty);
            Assert.That(Database.GetCollection<Category>("category").FindById(virtualTag.Id), Is.Null);
        });

        // 3. 当虚拟分类因游戏数据变化离开虚拟组后，原引用与深克隆/同 ID 对象仍保持虚拟身份保护
        game.Tags.Value!.Clear();
        await service.GetCategoryGroupsAsync();
        Assert.That(service.TagGroup.Categories, Is.Empty);

        service.AddCategoryToGroup(custom, virtualTag);
        service.AddCategoryToGroup(custom, deepClone);
        service.AddCategoryToGroup(custom, craftedSameId);
        service.Save(category: virtualTag);
        service.Save(category: deepClone);
        custom.Categories.Add(deepClone);
        service.Save(categoryGroup: custom);
        Assert.Multiple(() =>
        {
            Assert.That(service.IsVirtualCategory(virtualTag), Is.True);
            Assert.That(custom.Categories, Is.Empty);
            Assert.That(Database.GetCollection<Category>("category").FindById(virtualTag.Id), Is.Null);
        });
    }

    [Test]
    public async Task LegacyPersistedCategoryWithVirtualIdCollision_RemainsEditableAndDeletable()
    {
        Guid collidedId = CategoryDerivationHelper.GetTagCategoryId("校园");
        Category leaked = new("校园(旧副本)") { Id = collidedId };
        CategoryGroup customGroup = new("自定义", CategoryGroupType.Custom);
        CategoryGroup secondCustomGroup = new("自定义二", CategoryGroupType.Custom);
        customGroup.Categories.Add(leaked);
        Database.GetCollection<Category>("category").Upsert(leaked);
        Database.GetCollection<CategoryGroup>("category_group").Upsert(customGroup);
        Database.GetCollection<CategoryGroup>("category_group").Upsert(secondCustomGroup);

        Galgame game = new("Game1") { Tags = new ObservableCollection<string> { "校园" } };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService();
        await service.GetCategoryGroupsAsync();

        Category virtualTag = service.TagGroup.Categories.Single();
        CategoryGroup restoredCustom = service.GetGroup(customGroup.Id)!;
        CategoryGroup restoredSecondCustom = service.GetGroup(secondCustomGroup.Id)!;
        Category persistedCopy = restoredCustom.Categories.Single();

        Assert.Multiple(() =>
        {
            Assert.That(persistedCopy, Is.Not.SameAs(virtualTag));
            Assert.That(persistedCopy.Id, Is.Not.EqualTo(collidedId));
            Assert.That(service.GetCategory(collidedId), Is.SameAs(virtualTag));
            Assert.That(service.GetCategory(persistedCopy.Id), Is.SameAs(persistedCopy));
            Assert.That(service.IsVirtualCategory(virtualTag), Is.True);
            Assert.That(service.IsVirtualCategory(persistedCopy), Is.False);
            Assert.That(Database.GetCollection<Category>("category").FindById(collidedId), Is.Null);
        });

        // 迁移后的历史副本可正常跨组添加、编辑保存与删除
        service.AddCategoryToGroup(restoredSecondCustom, persistedCopy);
        Assert.That(restoredSecondCustom.Categories, Does.Contain(persistedCopy));

        service.DeleteCategory(persistedCopy);

        Assert.Multiple(() =>
        {
            Assert.That(restoredCustom.Categories, Is.Empty);
            Assert.That(restoredSecondCustom.Categories, Is.Empty);
            Assert.That(Database.GetCollection<Category>("category").FindById(collidedId), Is.Null);
            Assert.That(Database.GetCollection<Category>("category").FindById(persistedCopy.Id), Is.Null);
            Assert.That(service.TagGroup.Categories, Does.Contain(virtualTag));
        });
    }

    [Test]
    public async Task LegacyStaffIdCollision_WhenStaffLoadsAfterCategoryInit_PrioritizesVirtualAndMigratesCopy()
    {
        Galgame game = new("Game1");
        Staff staff = new() { JapaneseName = "画师甲" };
        staff.AddGame(game, [Career.Painter]);

        Category leaked = new("画师甲(旧副本)") { Id = staff.Id };
        CategoryGroup customGroup = new("自定义", CategoryGroupType.Custom);
        customGroup.Categories.Add(leaked);
        Database.GetCollection<Category>("category").Upsert(leaked);
        Database.GetCollection<CategoryGroup>("category_group").Upsert(customGroup);

        // 模拟真实启动顺序：CategoryService.Init() 先于 StaffService.InitAsync()
        List<Staff> loadedStaffs = [];
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => loadedStaffs.ToList());
        staffService.Setup(x => x.GetStaff(It.IsAny<Guid?>()))
            .Returns((Guid? id) => loadedStaffs.FirstOrDefault(s => s.Id == id));

        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.Init();

        loadedStaffs.Add(staff);

        Category? resolved = service.GetCategory(staff.Id);
        CategoryGroup restoredCustom = service.GetGroup(customGroup.Id)!;
        Category persistedCopy = restoredCustom.Categories.Single();

        Assert.Multiple(() =>
        {
            Assert.That(resolved, Is.Not.Null);
            Assert.That(service.IsVirtualCategory(resolved!), Is.True);
            Assert.That(resolved, Is.Not.SameAs(persistedCopy));
            Assert.That(persistedCopy.Id, Is.Not.EqualTo(staff.Id));
            Assert.That(Database.GetCollection<Category>("category").FindById(staff.Id), Is.Null);
            Assert.That(Database.GetCollection<Category>("category").FindById(persistedCopy.Id), Is.Not.Null);
        });
    }

    [Test]
    public async Task PvnStyleReleaseDateAndTagMutations_WithoutGalgameMutated_InvalidateVirtualGroups()
    {
        Galgame game = new("Game")
        {
            ReleaseDate = new DateTime(2020, 1, 1),
            Tags = new ObservableCollection<string> { "旧标签" },
        };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService();
        await service.Init();

        // 模拟 PVN 同步路径：整体替换 ReleaseDate + 原地修改 Tags，不发 GalgameMutated，不改 TotalPlayTime
        game.ReleaseDate = new DateTime(2024, 8, 1);
        game.Tags.Value!.Clear();
        game.Tags.Value.Add("新标签");

        // 直接通过走 EnsureVirtualGroupsUpToDate 的查询接口读取，不调用 GetCategoryGroupsAsync
        Category? y2024 = service.GetCategory(CategoryDerivationHelper.GetReleaseYearCategoryId(2024));
        Category? y2020 = service.GetCategory(CategoryDerivationHelper.GetReleaseYearCategoryId(2020));
        Category? newTag = service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("新标签"));
        Category? oldTag = service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("旧标签"));

        Assert.Multiple(() =>
        {
            Assert.That(y2024?.GalgamesX, Is.EquivalentTo(new[] { game }));
            Assert.That(y2020, Is.Null);
            Assert.That(newTag?.GalgamesX, Is.EquivalentTo(new[] { game }));
            Assert.That(oldTag, Is.Null);
        });
    }

    [Test]
    public async Task RefreshVirtualGroups_ConcurrentMutationDuringSnapshot_DoesNotLoseDirtyVersion()
    {
        Galgame game = new("Game") { Tags = new ObservableCollection<string> { "初始" } };
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        bool injectConcurrentMutation = false;
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() =>
        {
            if (injectConcurrentMutation)
            {
                injectConcurrentMutation = false;
                // 在 RefreshVirtualGroups 已读取游戏快照后、写回同步版本号前模拟并发修改并置脏
                game.Tags.Value!.Add("并发标签");
            }
            return [];
        });

        CategoryService service = CreateService(staffService: staffService.Object);
        await service.Init();

        game.Tags.Value!.Add("第一次修改");
        injectConcurrentMutation = true;

        // 触发第一次刷新（快照仅含 "初始" 与 "第一次修改"，刷新尾声注入 "并发标签"）
        Category? first = service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("第一次修改"));
        // 若存在丢脏窗口，此次查询会误判干净并返回 null
        Category? concurrent = service.GetCategory(CategoryDerivationHelper.GetTagCategoryId("并发标签"));

        Assert.Multiple(() =>
        {
            Assert.That(first?.GalgamesX, Is.EquivalentTo(new[] { game }));
            Assert.That(concurrent?.GalgamesX, Is.EquivalentTo(new[] { game }));
        });
    }

    [Test]
    public async Task DeveloperAndEngineReplaced_WithoutGalgameMutated_UpdatesCategories()
    {
        await Settings.SaveSettingAsync(KeyValues.AutoCategory, true);
        Galgame game = new("Game");
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService();
        await service.Init();

        game.Developer.Value = "虚构开发商甲";
        game.Engine.Value = "Unity";
        await WaitUntilAsync(() =>
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商甲") &&
                service.EngineGroup.Categories.Any(c => c.Name == "Unity"),
            "等待初始开发商与引擎分类超时");

        // 模拟 PVN 同步路径：整体替换 Developer / Engine 属性，不发 GalgameMutated
        game.Developer = "虚构开发商乙";
        game.Engine = "KiriKiri";

        await WaitUntilAsync(() =>
                service.DeveloperGroup.Categories.Any(c => c.Name == "虚构开发商乙") &&
                service.EngineGroup.Categories.Any(c => c.Name == "KiriKiri"),
            "等待整体替换后的开发商与引擎分类更新超时");

        Category oldDev = service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商甲");
        Category newDev = service.DeveloperGroup.Categories.First(c => c.Name == "虚构开发商乙");
        Category oldEngine = service.EngineGroup.Categories.First(c => c.Name == "Unity");
        Category newEngine = service.EngineGroup.Categories.First(c => c.Name == "KiriKiri");
        Assert.Multiple(() =>
        {
            Assert.That(oldDev.GalgamesX, Is.Empty);
            Assert.That(newDev.GalgamesX, Is.EquivalentTo(new[] { game }));
            Assert.That(oldEngine.GalgamesX, Is.Empty);
            Assert.That(newEngine.GalgamesX, Is.EquivalentTo(new[] { game }));
        });
    }

    [Test]
    public async Task StaffRenamed_UpdatesVirtualCategoryNameAndRaisesPropertyChanged()
    {
        Galgame game = new("Game1");
        Staff staff = new() { JapaneseName = "旧画师名" };
        staff.AddGame(game, [Career.Painter]);

        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => [staff]);
        staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);

        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();
        Category staffCategory = service.StaffGroup.Categories.Single();

        List<string?> changedProps = [];
        staffCategory.PropertyChanged += (_, e) => changedProps.Add(e.PropertyName);

        staff.JapaneseName = "新画师名";
        staffService.Raise(x => x.OnStaffSaved += null!, staff);
        await service.GetCategoryGroupsAsync();

        Assert.Multiple(() =>
        {
            Assert.That(service.StaffGroup.Categories.Single(), Is.SameAs(staffCategory));
            Assert.That(staffCategory.Name, Is.EqualTo("新画师名"));
            Assert.That(changedProps, Does.Contain(nameof(Category.Name)));
        });
    }

    [Test]
    public async Task LegacyStaffIdCollision_SaveGroupAfterStaffLoad_MigratesInsteadOfStrippingCopy()
    {
        Galgame game = new("Game1");
        Staff staff = new() { JapaneseName = "画师甲" };
        staff.AddGame(game, [Career.Painter]);

        Category leaked = new("画师甲(旧副本)") { Id = staff.Id };
        CategoryGroup customGroup = new("自定义", CategoryGroupType.Custom);
        customGroup.Categories.Add(leaked);
        Database.GetCollection<Category>("category").Upsert(leaked);
        Database.GetCollection<CategoryGroup>("category_group").Upsert(customGroup);

        List<Staff> loadedStaffs = [];
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => loadedStaffs.ToList());
        staffService.Setup(x => x.GetStaff(It.IsAny<Guid?>()))
            .Returns((Guid? id) => loadedStaffs.FirstOrDefault(s => s.Id == id));

        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.Init();

        // 模拟 StaffService 晚于 CategoryService 加载完成后直接调用 Save(categoryGroup)
        loadedStaffs.Add(staff);
        CategoryGroup restoredCustom = service.GetGroup(customGroup.Id)!;
        service.Save(categoryGroup: restoredCustom);

        CategoryGroup? persistedCustom = Database.GetCollection<CategoryGroup>("category_group").FindById(customGroup.Id);
        Assert.Multiple(() =>
        {
            Assert.That(restoredCustom.Categories, Has.Count.EqualTo(1));
            Assert.That(restoredCustom.Categories[0].Id, Is.Not.EqualTo(staff.Id));
            Assert.That(persistedCustom?.GetLoadedCategoryIds(), Is.EqualTo(new[] { restoredCustom.Categories[0].Id }));
        });
    }

    [Test]
    public async Task BackgroundSync_ReturnsUpToDateCategoriesImmediately_WithoutMutatingUiBoundInstances()
    {
        Galgame game1 = new("Game1") { Tags = new ObservableCollection<string> { "校园" } };
        Galgame game2 = new("Game2");
        Staff staff = new() { JapaneseName = "旧画师名" };
        staff.AddGame(game1, [Career.Painter]);

        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => [staff]);
        staffService.Setup(x => x.GetStaff(staff.Id)).Returns(staff);

        ObservableCollection<Galgame> games = [game1, game2];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(games);
        CategoryService service = CreateService(staffService: staffService.Object);
        await service.GetCategoryGroupsAsync();

        Category boundStaffCategory = service.StaffGroup.Categories.Single();
        Category boundTagCategory = service.TagGroup.Categories.Single();
        DateTime clickedTime = new(2025, 1, 2, 3, 4, 5);
        boundStaffCategory.LastClicked = clickedTime;

        List<string?> boundEvents = [];
        boundStaffCategory.PropertyChanged += (_, e) => boundEvents.Add($"staff:{e.PropertyName}");
        boundStaffCategory.OnGalgamesChanged += () => boundEvents.Add("staff:games");
        boundTagCategory.PropertyChanged += (_, e) => boundEvents.Add($"tag:{e.PropertyName}");
        boundTagCategory.OnGalgamesChanged += () => boundEvents.Add("tag:games");

        // 模拟后台线程修改并触发读取：旧实例不得在后台被原地改动/触发事件，新查询应立即可见最新结果
        service.IsOnUiThreadCheck = () => false;
        staff.JapaneseName = "新画师名";
        staffService.Raise(x => x.OnStaffSaved += null!, staff);
        game2.Tags.Value!.Add("校园");

        Category? byNewName = service.GetCategory("新画师名");
        Category? byId = service.GetCategory(staff.Id);
        Category? updatedTag = service.GetCategory(boundTagCategory.Id);

        Assert.Multiple(() =>
        {
            Assert.That(boundEvents, Is.Empty);
            Assert.That(boundStaffCategory.Name, Is.EqualTo("旧画师名"));
            Assert.That(boundTagCategory.GalgamesX, Is.EquivalentTo(new[] { game1 }));

            Assert.That(byNewName, Is.Not.Null);
            Assert.That(byId, Is.SameAs(byNewName));
            Assert.That(byNewName, Is.Not.SameAs(boundStaffCategory));
            Assert.That(byNewName!.Name, Is.EqualTo("新画师名"));
            Assert.That(byNewName.LastClicked, Is.EqualTo(clickedTime));
            Assert.That(service.IsInCategoryGroup(boundStaffCategory, CategoryGroupType.Staff), Is.True);
            Assert.That(updatedTag?.GalgamesX, Is.EquivalentTo(new[] { game1, game2 }));
        });

        // 切回 UI 线程刷新后应保持最新状态，不存在延迟回写旧快照
        service.IsOnUiThreadCheck = () => true;
        game2.Tags.Value!.Remove("校园");
        await service.GetCategoryGroupsAsync();
        Category? finalTag = service.GetCategory(boundTagCategory.Id);
        Assert.That(finalTag?.GalgamesX, Is.EquivalentTo(new[] { game1 }));
    }

    [Test]
    public async Task IneligibleStaffEntries_DoNotTriggerRepeatedVirtualRefreshes()
    {
        Galgame game = new("Game1");
        Staff blankNameStaff = new() { JapaneseName = "   " };
        blankNameStaff.AddGame(game, [Career.Painter]);

        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns(() => [blankNameStaff]);

        var galgamesReadCount = 0;
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(() =>
        {
            galgamesReadCount++;
            return new ObservableCollection<Galgame> { game };
        });

        CategoryService service = CreateService(staffService: staffService.Object);
        await service.Init();
        int readsAfterInit = galgamesReadCount;

        for (var i = 0; i < 5; i++)
        {
            _ = service.GetGroup(CategoryDerivationHelper.StaffGroupId);
            _ = service.GetCategory(blankNameStaff.Id);
        }

        Assert.Multiple(() =>
        {
            Assert.That(service.StaffGroup.Categories, Is.Empty);
            Assert.That(galgamesReadCount, Is.EqualTo(readsAfterInit));
        });
    }

    [Test]
    public async Task Init_ColdStartPersistedSnapshot_RemovesOrphanCollidingIdAndKeepsRelations()
    {
        Galgame game = new("Game1");
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([game]);
        GalgameCollectionService.Setup(x => x.GetGalgameFromUuid(game.Uuid)).Returns(game);

        Category normal = new("正常分类") { Id = Guid.NewGuid() };
        normal.GalgamesX.Add(game);
        Category orphan = new("孤立冲突分类") { Id = CategoryDerivationHelper.UnknownYearCategoryId };
        CategoryGroup customGroup = new("自定义", CategoryGroupType.Custom);
        customGroup.Categories.Add(normal);
        Database.GetCollection<Category>("category").Upsert(normal);
        Database.GetCollection<Category>("category").Upsert(orphan);
        Database.GetCollection<CategoryGroup>("category_group").Upsert(customGroup);

        CategoryService service = CreateService();
        await service.Init();

        CategoryGroup restoredGroup = service.GetGroup(customGroup.Id)!;
        Category restoredNormal = restoredGroup.Categories.Single();
        Assert.Multiple(() =>
        {
            Assert.That(Database.GetCollection<Category>("category").FindById(orphan.Id), Is.Null);
            Assert.That(Database.GetCollection<Category>("category").FindById(normal.Id), Is.Not.Null);
            Assert.That(restoredNormal.Name, Is.EqualTo("正常分类"));
            Assert.That(restoredNormal.GalgamesX, Is.EquivalentTo(new[] { game }));
            Assert.That(game.Categories, Does.Contain(restoredNormal));
        });
    }
}
