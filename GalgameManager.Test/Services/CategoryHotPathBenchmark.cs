using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI.Collections;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Models.Filters;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts;
using LiteDB;
using Moq;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class CategoryHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int StaffCount = 5_000;
    private const int StaffGamesPerStaff = 4;
    private const int DeveloperCount = 250;
    private const int EngineCount = 20;
    private const int CustomCategoryCount = 50;
    private const int CommonTagCount = 20;
    private const int LongTailTagCount = 500;
    private const int CommonTagsPerGame = 8;
    private const int LongTailTagsPerGame = 4;

    private static readonly Guid[] StatusCategoryIds =
    [
        new("00000000-0000-0000-0000-000000000001"),
        new("00000000-0000-0000-0000-000000000002"),
        new("00000000-0000-0000-0000-000000000003"),
        new("00000000-0000-0000-0000-000000000004"),
        new("00000000-0000-0000-0000-000000000005"),
        new("00000000-0000-0000-0000-000000000006"),
    ];

    private string _testDir = null!;

    [SetUp]
    public void SetUp()
    {
        if (Environment.GetEnvironmentVariable("POTATOVN_RUN_PERF_BENCHMARKS") != "1")
            Assert.Ignore("设置 POTATOVN_RUN_PERF_BENCHMARKS=1 后运行性能基准。");

        _testDir = Path.Combine(TestEnvironmentSetup.Root,
            $"{TestContext.CurrentContext.Test.Name}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
        Assert.That(AppStoragePaths.LocalDataPath, Does.StartWith(TestEnvironmentSetup.Root));
        LiteDbMapper.Initialize();
    }

    [Test]
    public async Task ColdStartup_RealServices()
    {
        DataShape shape = CreateTemplateDatabase();
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 2);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 7);

        for (var i = 0; i < warmups; i++)
            await RunColdStartupAsync(shape.TemplatePath, $"warmup-{i}");

        List<ColdRun> runs = [];
        for (var i = 0; i < iterations; i++)
            runs.Add(await RunColdStartupAsync(shape.TemplatePath, $"cold-{i}"));

        Report("Cold.DbOpen", runs.Select(run => run.DbOpen));
        Report("Cold.GalgameConstruct", runs.Select(run => run.GalgameConstruct));
        Report("Cold.GalgameInit", runs.Select(run => run.GalgameInit));
        Report("Cold.StaffConstruct", runs.Select(run => run.StaffConstruct));
        Report("Cold.StaffInit", runs.Select(run => run.StaffInit));
        Report("Cold.CategoryConstruct", runs.Select(run => run.CategoryConstruct));
        Report("Cold.CategoryInit", runs.Select(run => run.CategoryInit));
        Report("Cold.CategoryFirstQueryAfterStaff", runs.Select(run => run.FirstCategoryQuery));
        Report("Cold.ServiceLoadTotal", runs.Select(run => run.Total));
        ReportEnvironment(shape);
    }

    [Test]
    public void ColdStartup_LiteDbReadReference()
    {
        DataShape shape = CreateTemplateDatabase();
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        List<Sample> gameReads = [];
        List<Sample> staffReads = [];
        List<Sample> categoryReads = [];

        void Read(string name, List<Sample> gameSink, List<Sample> staffSink, List<Sample> categorySink)
        {
            string databasePath = CopyDatabase(shape.TemplatePath, name);
            using LiteDatabase database = new(databasePath);
            gameSink.Add(Measure(() =>
                GC.KeepAlive(database.GetCollection<Galgame>("galgame").FindAll().ToList())));
            staffSink.Add(Measure(() =>
                GC.KeepAlive(database.GetCollection<Staff>("staff").FindAll().ToList())));
            categorySink.Add(Measure(() =>
                GC.KeepAlive(database.GetCollection<Category>("category").FindAll().ToList())));
        }

        for (var i = 0; i < warmups; i++)
            Read($"raw-warmup-{i}", [], [], []);
        for (var i = 0; i < iterations; i++)
            Read($"raw-{i}", gameReads, staffReads, categoryReads);

        Report("Cold.RawGameRead.Reference", gameReads);
        Report("Cold.RawStaffRead.Reference", staffReads);
        Report("Cold.RawCategoryRead.Reference", categoryReads);
        ReportEnvironment(shape);
    }

    [Test]
    public async Task ColdStartup_IndexedDependencyBaseline()
    {
        DataShape shape = CreateTemplateDatabase();
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        List<Sample> staffSamples = [];
        List<Sample> categorySamples = [];

        async Task<(Sample Staff, Sample Category)> RunAsync(string name)
        {
            string databasePath = CopyDatabase(shape.TemplatePath, name);
            using LiteDatabase database = new(databasePath);
            FakeLocalSettingsService settings = new(database, _testDir);
            await ConfigureSettingsAsync(settings);
            List<Galgame> games = database.GetCollection<Galgame>("galgame").FindAll().ToList();
            Dictionary<Guid, Galgame> gameIndex = games.ToDictionary(game => game.Uuid);
            Mock<IGalgameCollectionService> gameService = new();
            gameService.SetupGet(service => service.Galgames).Returns(new ObservableCollection<Galgame>(games));
            gameService.Setup(service => service.GetGalgameFromUuid(It.IsAny<Guid?>()))
                .Returns((Guid? id) => id is null ? null : gameIndex.GetValueOrDefault(id.Value));
            Mock<IInfoService> infoService = new();
            Mock<IBgTaskService> bgTaskService = new();
            bgTaskService.Setup(service => service.AddBgTask(It.IsAny<BgTaskBase>())).Returns(Task.CompletedTask);

            StaffService staffService = new(gameService.Object, bgTaskService.Object, settings, infoService.Object);
            Sample staffSample = await MeasureAsync(() => staffService.InitAsync());

            Mock<IStaffService> emptyStaffService = new();
            emptyStaffService.Setup(service => service.GetStaffs()).Returns([]);
            CategoryService categoryService = new(settings, gameService.Object, infoService.Object,
                new WeakReferenceMessenger(), bgTaskService.Object, emptyStaffService.Object)
            {
                IsOnUiThreadCheck = () => true
            };
            Sample categorySample = await MeasureAsync(() => categoryService.Init());
            Assert.That(staffService.GetStaffs(), Has.Count.EqualTo(StaffCount));
            return (staffSample, categorySample);
        }

        for (var i = 0; i < warmups; i++)
            await RunAsync($"indexed-warmup-{i}");
        for (var i = 0; i < iterations; i++)
        {
            (Sample staffSample, Sample categorySample) = await RunAsync($"indexed-{i}");
            staffSamples.Add(staffSample);
            categorySamples.Add(categorySample);
        }

        Report("Cold.StaffInit.IndexedDependencyBaseline", staffSamples);
        Report("Cold.CategoryInit.IndexedDependencyBaseline", categorySamples);
        ReportEnvironment(shape);
    }

    [Test]
    public async Task CategoryRefresh_AndLookups()
    {
        DataShape shape = CreateTemplateDatabase();
        await using LibraryContext context = await CreateInitializedContextAsync(shape.TemplatePath, "category-refresh");
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 3);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 15);
        Galgame dirtyGame = context.GameService.Galgames[123];

        for (var i = 0; i < warmups; i++)
            await context.CategoryService.GetCategoryGroupsAsync();
        List<Sample> cleanQuerySamples = [];
        for (var i = 0; i < iterations; i++)
            cleanQuerySamples.Add(await MeasureAsync(() => context.CategoryService.GetCategoryGroupsAsync()));
        Report("Category.GetCategoryGroupsAsync.Clean", cleanQuerySamples);

        async Task DirtyRefreshAsync()
        {
            dirtyGame.Tags.Value!.Add("__benchmark_dirty__");
            await context.CategoryService.GetCategoryGroupsAsync();
            dirtyGame.Tags.Value!.Remove("__benchmark_dirty__");
        }

        for (var i = 0; i < warmups; i++)
            await DirtyRefreshAsync();

        List<Sample> refreshSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            dirtyGame.Tags.Value!.Add("__benchmark_dirty__");
            refreshSamples.Add(await MeasureAsync(() => context.CategoryService.GetCategoryGroupsAsync()));
            dirtyGame.Tags.Value!.Remove("__benchmark_dirty__");
        }
        Report("Category.DirtyRefresh.WithStaff", refreshSamples);

        for (var i = 0; i < warmups; i++)
            dirtyGame.LastPlayTime = dirtyGame.LastPlayTime.AddMinutes(1);
        List<Sample> lastPlaySamples = [];
        for (var i = 0; i < iterations; i++)
            lastPlaySamples.Add(Measure(() => dirtyGame.LastPlayTime = dirtyGame.LastPlayTime.AddMinutes(1)));
        Report("Category.LastPlayMutationOnly", lastPlaySamples);

        await context.CategoryService.GetCategoryGroupsAsync();
        Category[] affectedCategories = dirtyGame.Categories.ToArray();
        for (var i = 0; i < warmups; i++)
        {
            foreach (Category category in affectedCategories)
            {
                category.UpdateLastPlayed();
                context.CategoryService.Save(category);
            }
        }
        List<Sample> persistenceSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            persistenceSamples.Add(Measure(() =>
            {
                foreach (Category category in affectedCategories)
                {
                    category.UpdateLastPlayed();
                    context.CategoryService.Save(category);
                }
            }));
        }
        Report("Category.LastPlayPersistenceOnly", persistenceSamples);

        CategoryService noStaffCategory = new(context.Settings, context.GameService, context.InfoService.Object,
            new WeakReferenceMessenger(), context.BgTaskService.Object)
        {
            IsOnUiThreadCheck = () => true
        };
        await noStaffCategory.Init();
        for (var i = 0; i < warmups; i++)
        {
            dirtyGame.Tags.Value!.Add("__benchmark_dirty__");
            await noStaffCategory.GetCategoryGroupsAsync();
            dirtyGame.Tags.Value!.Remove("__benchmark_dirty__");
        }
        List<Sample> noStaffSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            dirtyGame.Tags.Value!.Add("__benchmark_dirty__");
            noStaffSamples.Add(await MeasureAsync(() => noStaffCategory.GetCategoryGroupsAsync()));
            dirtyGame.Tags.Value!.Remove("__benchmark_dirty__");
        }
        Report("Category.DirtyRefresh.WithoutStaff", noStaffSamples);

        List<Category> staffCategories = context.CategoryService.StaffGroup.Categories
            .Concat(context.CategoryService.SeiyuGroup.Categories)
            .DistinctBy(category => category.Id)
            .ToList();
        List<Sample> representativeImageSamples = [];
        for (var i = 0; i < Math.Min(iterations, 10); i++)
        {
            representativeImageSamples.Add(Measure(() =>
            {
                foreach (Category category in staffCategories)
                    GC.KeepAlive(CategoryDerivationHelper.SelectRepresentativeImage(category.GalgamesX));
            }));
        }
        Report("Category.RepresentativeImage.StaffCategories", representativeImageSamples,
            staffCategories.Count);

        Guid[] lookupIds = staffCategories.Select(category => category.Id).ToArray();
        string[] lookupNames = staffCategories.Select(category => category.Name).ToArray();
        Category[] staleCategories = lookupIds.Select(id => new Category("stale") { Id = id }).ToArray();
        Dictionary<Guid, Category> categoryIndex = staffCategories.ToDictionary(category => category.Id);
        const int lookupsPerSample = 5_000;
        List<Sample> idLookupSamples = [];
        List<Sample> nameLookupSamples = [];
        List<Sample> virtualLookupSamples = [];
        List<Sample> indexedLookupSamples = [];
        for (var i = 0; i < Math.Min(iterations, 7); i++)
        {
            idLookupSamples.Add(Measure(() =>
            {
                for (var j = 0; j < lookupsPerSample; j++)
                    GC.KeepAlive(context.CategoryService.GetCategory(lookupIds[j % lookupIds.Length]));
            }));
            nameLookupSamples.Add(Measure(() =>
            {
                for (var j = 0; j < lookupsPerSample; j++)
                    GC.KeepAlive(context.CategoryService.GetCategory(lookupNames[j % lookupNames.Length]));
            }));
            virtualLookupSamples.Add(Measure(() =>
            {
                for (var j = 0; j < lookupsPerSample; j++)
                    GC.KeepAlive(context.CategoryService.IsVirtualCategory(staleCategories[j % staleCategories.Length]));
            }));
            indexedLookupSamples.Add(Measure(() =>
            {
                for (var j = 0; j < lookupsPerSample; j++)
                    GC.KeepAlive(categoryIndex[lookupIds[j % lookupIds.Length]]);
            }));
        }
        Report("Category.GetCategoryById", idLookupSamples, lookupsPerSample);
        Report("Category.GetCategoryByName", nameLookupSamples, lookupsPerSample);
        Report("Category.IsVirtualCategory.StaleReference", virtualLookupSamples, lookupsPerSample);
        Report("Category.GetCategoryById.DictionaryBaseline", indexedLookupSamples, lookupsPerSample);

        Galgame[] games = context.GameService.Galgames.ToArray();
        Guid[] gameIds = games.Select(game => game.Uuid).ToArray();
        Dictionary<Guid, Galgame> gameIndex = games.ToDictionary(game => game.Uuid);
        const int uuidLookupsPerSample = 30_000;
        List<Sample> linearUuidSamples = [];
        List<Sample> indexedUuidSamples = [];
        for (var i = 0; i < Math.Min(iterations, 7); i++)
        {
            linearUuidSamples.Add(Measure(() =>
            {
                for (var j = 0; j < uuidLookupsPerSample; j++)
                    GC.KeepAlive(context.GameService.GetGalgameFromUuid(gameIds[j % gameIds.Length]));
            }));
            indexedUuidSamples.Add(Measure(() =>
            {
                for (var j = 0; j < uuidLookupsPerSample; j++)
                    GC.KeepAlive(gameIndex[gameIds[j % gameIds.Length]]);
            }));
        }
        Report("Startup.GetGalgameFromUuid.Linear", linearUuidSamples, uuidLookupsPerSample);
        Report("Startup.GetGalgameFromUuid.DictionaryBaseline", indexedUuidSamples, uuidLookupsPerSample);
        ReportEnvironment(shape);
    }

    [Test]
    public async Task CategoryIncrementalMutations()
    {
        DataShape shape = CreateTemplateDatabase();
        await using LibraryContext context = await CreateInitializedContextAsync(shape.TemplatePath, "category-incremental");
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        context.Settings.IsDatabaseUsable = false;
        Galgame game = context.GameService.Galgames[123];
        DateTime initialLastPlayTime = game.LastPlayTime;

        for (var i = 0; i < warmups; i++)
        {
            game.LastPlayTime = initialLastPlayTime.AddMinutes(i + 1);
            await context.CategoryService.GetCategoryGroupsAsync();
        }
        List<Sample> lastPlaySamples = [];
        for (var i = 0; i < iterations; i++)
        {
            lastPlaySamples.Add(await MeasureAsync(async () =>
            {
                game.LastPlayTime = initialLastPlayTime.AddMinutes(warmups + i + 1);
                await context.CategoryService.GetCategoryGroupsAsync();
            }));
        }
        Report("Category.Incremental.LastPlayTime", lastPlaySamples);

        const string dirtyTag = "__incremental_tag__";
        for (var i = 0; i < warmups; i++)
        {
            game.Tags.Value!.Add(dirtyTag);
            await context.CategoryService.GetCategoryGroupsAsync();
            game.Tags.Value!.Remove(dirtyTag);
            await context.CategoryService.GetCategoryGroupsAsync();
        }
        List<Sample> tagSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            game.Tags.Value!.Add(dirtyTag);
            tagSamples.Add(await MeasureAsync(() => context.CategoryService.GetCategoryGroupsAsync()));
            game.Tags.Value!.Remove(dirtyTag);
            await context.CategoryService.GetCategoryGroupsAsync();
        }
        Report("Category.Incremental.Tags", tagSamples);

        Staff staff = context.StaffService.GetStaffs()[0];
        string initialStaffName = staff.JapaneseName!;
        for (var i = 0; i < warmups; i++)
        {
            staff.JapaneseName = $"{initialStaffName}-warmup-{i}";
            await context.CategoryService.GetCategoryGroupsAsync();
        }
        List<Sample> staffSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            staff.JapaneseName = $"{initialStaffName}-{i}";
            staffSamples.Add(await MeasureAsync(() => context.CategoryService.GetCategoryGroupsAsync()));
        }
        Report("Category.Incremental.Staff", staffSamples);
    }

    [Test]
    public async Task HomeView_FilterSort()
    {
        DataShape shape = CreateTemplateDatabase();
        await using LibraryContext context = await CreateInitializedContextAsync(shape.TemplatePath, "home-view");
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 3);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 15);
        Galgame seedGame = context.GameService.Galgames[123];
        Mock<IGalgameSourceCollectionService> sourceService = new();
        FilterService filterService = new(context.Settings,
            () => context.StaffService,
            () => context.CategoryService,
            () => sourceService.Object,
            () => context.GameService);
        await filterService.InitAsync();
        FilterService unfilteredFilterService = new(context.Settings,
            () => context.StaffService,
            () => context.CategoryService,
            () => sourceService.Object,
            () => context.GameService);
        await unfilteredFilterService.InitAsync();

        ObservableCollection<CategoryGroup> groups = await context.CategoryService.GetCategoryGroupsAsync();
        Category customCategory = groups
            .Where(group => group.Type == CategoryGroupType.Custom)
            .SelectMany(group => group.Categories)
            .First(category => category.GalgamesX.Contains(seedGame));
        filterService.Filters.Add(new TagFilter(seedGame.Tags.Value![0]));
        filterService.Filters.Add(new CategoryFilter(customCategory));

        for (var i = 0; i < warmups; i++)
        {
            AdvancedCollectionView warmupView = CreatePopulatedHomeView(context.GameService.Galgames);
            ApplyHomeFilterAndSort(warmupView, unfilteredFilterService);
        }

        List<Sample> createSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            AdvancedCollectionView createdView = CreatePopulatedHomeView(context.GameService.Galgames);
            createSamples.Add(Measure(() => ApplyHomeFilterAndSort(createdView, unfilteredFilterService)));
            Assert.That(createdView.Count, Is.EqualTo(GameCount));
        }
        Report("Home.ApplyFilterSort.Unfiltered2000", createSamples);

        AdvancedCollectionView view = CreatePopulatedHomeView(context.GameService.Galgames);
        ApplyHomeFilterAndSort(view, unfilteredFilterService);
        Assert.That(view.Count, Is.EqualTo(GameCount));
        AdvancedCollectionView filteredView = CreatePopulatedHomeView(context.GameService.Galgames);
        ApplyHomeFilterAndSort(filteredView, filterService);
        Assert.That(filteredView.Count, Is.GreaterThan(0));
        Assert.That(filteredView.Count, Is.LessThan(GameCount));
        TestContext.Progress.WriteLine($"PERF_FILTER_COUNT {filteredView.Count}/{GameCount}");
        List<Sample> filterSamples = [];
        List<Sample> sortSamples = [];
        List<Sample> changeSortSamples = [];
        List<Sample> fullRefreshSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            filterSamples.Add(Measure(filteredView.RefreshFilter));
            sortSamples.Add(Measure(view.RefreshSorting));
            changeSortSamples.Add(Measure(() =>
            {
                HomeViewModel.ApplySortDescriptions(view,
                    new SortDescription(
                        i % 2 == 0 ? nameof(Galgame.Name) : nameof(Galgame.LastPlayTime),
                        SortDirection.Ascending, StringComparer.CurrentCultureIgnoreCase),
                    new SortDescription(nameof(Galgame.Developer), SortDirection.Ascending));
            }));
            fullRefreshSamples.Add(Measure(view.Refresh));
        }
        Report("Home.FilterRefresh", filterSamples);
        Report("Home.SortRefreshNoOp", sortSamples);
        Report("Home.ChangeSort", changeSortSamples);
        Report("Home.FullRefresh", fullRefreshSamples);

        List<Sample> explicitRefreshSamples = [];
        List<Sample> nameMutationOnlySamples = [];
        List<Sample> nameMutationRefreshSamples = [];
        List<Sample> lastPlayMutationOnlySamples = [];
        List<Sample> lastPlayMutationRefreshSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            explicitRefreshSamples.Add(Measure(() =>
                HomeViewModel.RefreshMutatedGame(view, seedGame, SortKeys.LastPlay)));
            nameMutationOnlySamples.Add(Measure(() => seedGame.Name.Value = $"Game {123 + i:D4}"));
            nameMutationRefreshSamples.Add(Measure(() =>
            {
                seedGame.Name.Value = $"Game {123 + i:D4}";
                HomeViewModel.RefreshMutatedGame(view, seedGame, SortKeys.LastPlay);
            }));
            lastPlayMutationOnlySamples.Add(Measure(() =>
                seedGame.LastPlayTime = seedGame.LastPlayTime.AddMinutes(1)));
            lastPlayMutationRefreshSamples.Add(Measure(() =>
            {
                seedGame.LastPlayTime = seedGame.LastPlayTime.AddMinutes(1);
                HomeViewModel.RefreshMutatedGame(view, seedGame, SortKeys.LastPlay);
            }));
        }
        Report("Home.ExplicitRefreshOnly", explicitRefreshSamples);
        Report("Home.NameMutationOnly", nameMutationOnlySamples);
        Report("Home.NameMutationRefresh", nameMutationRefreshSamples);
        Report("Home.LastPlayMutationOnly", lastPlayMutationOnlySamples);
        Report("Home.LastPlayMutationRefresh", lastPlayMutationRefreshSamples);

        AdvancedCollectionView customView = CreatePopulatedHomeView(context.GameService.Galgames);
        ApplyHomeFilterAndSort(customView, unfilteredFilterService);
        customView.SortDescriptions.Clear();
        customView.RefreshSorting();
        List<Sample> customMutationSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            customMutationSamples.Add(Measure(() =>
            {
                seedGame.Name.Value = $"Game {123 + i:D4}";
                HomeViewModel.RefreshMutatedGame(customView, seedGame, SortKeys.Custom);
            }));
        }
        Report("Home.CustomSingleGameMutationRefresh", customMutationSamples);

        List<Sample> customReorderSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            BatchObservableCollection<Galgame> collection = new(context.GameService.Galgames);
            List<Galgame> target = collection.Reverse().ToList();
            customReorderSamples.Add(Measure(() => HomeViewModel.ReorderCollection(collection, target)));
        }
        Report("Home.ReorderCollection.Reverse2000", customReorderSamples);
        ReportEnvironment(shape);
    }

    private static AdvancedCollectionView CreatePopulatedHomeView(ObservableCollection<Galgame> games)
    {
        ObservableCollection<Galgame> source = [];
        AdvancedCollectionView view = new(source, true);
        foreach (Galgame game in games)
            source.Add(game);
        return view;
    }

    private static void ApplyHomeFilterAndSort(AdvancedCollectionView view, FilterService filterService)
    {
        view.Filter = item => item is Galgame game && filterService.ApplyFilters(game);
        HomeViewModel.ApplySortDescriptions(view,
            new SortDescription(nameof(Galgame.LastPlayTime), SortDirection.Descending),
            new SortDescription(nameof(Galgame.Name), SortDirection.Ascending,
                StringComparer.CurrentCultureIgnoreCase));
        view.Refresh();
    }

    private DataShape CreateTemplateDatabase()
    {
        string templatePath = Path.Combine(_testDir, "template.db");
        List<Galgame> games = [];
        Dictionary<string, int> tagCounts = new(StringComparer.Ordinal);
        for (var i = 0; i < GameCount; i++)
        {
            HashSet<string> tags = new(StringComparer.Ordinal);
            for (var j = 0; j < CommonTagsPerGame; j++)
                tags.Add($"Common {(i + j) % CommonTagCount:D2}");
            for (var j = 0; j < LongTailTagsPerGame; j++)
                tags.Add($"Tag {(i * 37 + j * 131) % LongTailTagCount:D3}");

            Galgame game = new($"Game {i:D4}")
            {
                Uuid = DeterministicGuid(1_000_000 + i),
                Developer = $"Developer {i % DeveloperCount:D3}",
                Engine = $"Engine {i % EngineCount:D2}",
                ReleaseDate = new DateTime(1990 + i % 36, 1, 1).AddDays(i % 365),
                TotalPlayTime = i % 3_000,
                PlayType = (PlayType)(i % 6),
                LastPlayTime = new DateTime(2020, 1, 1).AddMinutes(i * 17L),
                LastFetchInfoTime = new DateTime(2021, 1, 1).AddMinutes(i * 13L),
                AddTime = new DateTime(2019, 1, 1).AddMinutes(i * 11L),
                Rating = (i % 101) / 10f,
                ImagePath = i % 10 == 0
                    ? Galgame.DefaultImagePath
                    : $"ms-appx:///Assets/Pictures/cover{i % 32}.webp",
                Tags = new ObservableCollection<string>(tags),
            };
            games.Add(game);
            foreach (string tag in tags)
                tagCounts[tag] = tagCounts.GetValueOrDefault(tag) + 1;
        }

        List<Category> categories = [];
        List<CategoryGroup> groups = [];
        CategoryGroup statusGroup = new("Status", CategoryGroupType.Status)
        {
            Id = DeterministicGuid(3_000_000)
        };
        Category[] statusCategories = StatusCategoryIds.Select((id, index) => new Category($"Status {index}")
        {
            Id = id
        }).ToArray();
        statusGroup.Categories.AddRange(statusCategories);
        groups.Add(statusGroup);
        categories.AddRange(statusCategories);

        CategoryGroup developerGroup = new("Developer", CategoryGroupType.Developer)
        {
            Id = DeterministicGuid(3_000_001)
        };
        Category[] developerCategories = Enumerable.Range(0, DeveloperCount)
            .Select(index => new Category($"Developer {index:D3}")
            {
                Id = DeterministicGuid(2_000_000 + index)
            }).ToArray();
        developerGroup.Categories.AddRange(developerCategories);
        groups.Add(developerGroup);
        categories.AddRange(developerCategories);

        CategoryGroup engineGroup = new("Engine", CategoryGroupType.Engine)
        {
            Id = DeterministicGuid(3_000_002)
        };
        Category[] engineCategories = Enumerable.Range(0, EngineCount)
            .Select(index => new Category($"Engine {index:D2}")
            {
                Id = DeterministicGuid(2_001_000 + index)
            }).ToArray();
        engineGroup.Categories.AddRange(engineCategories);
        groups.Add(engineGroup);
        categories.AddRange(engineCategories);

        CategoryGroup customGroup = new("Custom", CategoryGroupType.Custom)
        {
            Id = DeterministicGuid(3_000_003)
        };
        Category[] customCategories = Enumerable.Range(0, CustomCategoryCount)
            .Select(index => new Category($"Custom {index:D2}")
            {
                Id = DeterministicGuid(2_002_000 + index)
            }).ToArray();
        customGroup.Categories.AddRange(customCategories);
        groups.Add(customGroup);
        categories.AddRange(customCategories);

        for (var i = 0; i < games.Count; i++)
        {
            Galgame game = games[i];
            statusCategories[(int)game.PlayType].Add(game);
            developerCategories[i % DeveloperCount].Add(game);
            engineCategories[i % EngineCount].Add(game);
            customCategories[i % CustomCategoryCount].Add(game);
            customCategories[(i * 7 + 3) % CustomCategoryCount].Add(game);
        }

        List<Staff> staffs = [];
        for (var i = 0; i < StaffCount; i++)
        {
            Staff staff = new()
            {
                Id = DeterministicGuid(4_000_000 + i),
                JapaneseName = $"Staff {i:D4}",
                ImagePath = i % 7 == 0 ? null : $"ms-appx:///Assets/Pictures/staff{i % 32}.webp",
            };
            for (var j = 0; j < StaffGamesPerStaff; j++)
            {
                Galgame game = games[(i * StaffGamesPerStaff + j) % GameCount];
                List<Career> relation = i % 5 == 0
                    ? [Career.Seiyu, Career.Writer]
                    : [j % 2 == 0 ? Career.Painter : Career.Writer];
                staff.Games.Add(new StaffGame { Game = game, Relation = relation });
            }
            staffs.Add(staff);
        }

        using LiteDatabase database = new(templatePath);
        List<BsonDocument> gameDocuments = games
            .Select(game => ManagedPathHelper.ToStorageDocument(game, AppStoragePaths.LocalDataPath))
            .ToList();
        List<BsonDocument> staffDocuments = staffs
            .Select(staff => ManagedPathHelper.ToStorageDocument(staff, AppStoragePaths.LocalDataPath))
            .ToList();
        List<BsonDocument> categoryDocuments = categories
            .Select(category => ManagedPathHelper.ToStorageDocument(category, AppStoragePaths.LocalDataPath))
            .ToList();
        List<BsonDocument> groupDocuments = groups
            .Select(group => ManagedPathHelper.ToStorageDocument(group, AppStoragePaths.LocalDataPath))
            .ToList();
        database.GetCollection<BsonDocument>("galgame").Upsert(gameDocuments);
        database.GetCollection<BsonDocument>("staff").Upsert(staffDocuments);
        database.GetCollection<BsonDocument>("category").Upsert(categoryDocuments);
        database.GetCollection<BsonDocument>("category_group").Upsert(groupDocuments);

        long tagContainsComparisons = tagCounts.Values.Sum(count => (long)count * (count - 1) / 2);
        return new DataShape(templatePath, games.Count, staffs.Count, staffs.Count * StaffGamesPerStaff,
            categories.Count, games.Count * 5, tagCounts.Count, tagCounts.Values.Sum(), tagContainsComparisons,
            staffs.Count + staffs.Count / 5);
    }

    private async Task<LibraryContext> CreateInitializedContextAsync(string templatePath, string name)
    {
        string databasePath = CopyDatabase(templatePath, name);
        LiteDatabase database = new(databasePath);
        FakeLocalSettingsService settings = new(database, _testDir);
        await ConfigureSettingsAsync(settings);
        Mock<IInfoService> infoService = new();
        Mock<IBgTaskService> bgTaskService = new();
        bgTaskService.Setup(service => service.AddBgTask(It.IsAny<BgTaskBase>())).Returns(Task.CompletedTask);
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IJumpListService> jumpListService = new();
        jumpListService.Setup(service => service.CheckJumpListAsync(It.IsAny<IList<Galgame>>()))
            .Returns(Task.CompletedTask);
        GalgameCollectionService gameService = new(settings, jumpListService.Object, sourceService.Object,
            infoService.Object, bgTaskService.Object, new WeakReferenceMessenger());
        await gameService.InitAsync();
        StaffService staffService = new(gameService, bgTaskService.Object, settings, infoService.Object);
        CategoryService categoryService = new(settings, gameService, infoService.Object, new WeakReferenceMessenger(),
            bgTaskService.Object, staffService)
        {
            IsOnUiThreadCheck = () => true
        };
        await categoryService.Init();
        await staffService.InitAsync();
        await categoryService.GetCategoryGroupsAsync();
        return new LibraryContext(database, settings, gameService, staffService, categoryService, infoService,
            bgTaskService);
    }

    private async Task<ColdRun> RunColdStartupAsync(string templatePath, string name)
    {
        string databasePath = CopyDatabase(templatePath, name);
        SampleStart dbStart = StartSample();
        LiteDatabase database = new(databasePath);
        Sample dbOpen = EndSample(dbStart);
        try
        {
            FakeLocalSettingsService settings = new(database, _testDir);
            await ConfigureSettingsAsync(settings);
            Mock<IInfoService> infoService = new();
            Mock<IBgTaskService> bgTaskService = new();
            bgTaskService.Setup(service => service.AddBgTask(It.IsAny<BgTaskBase>())).Returns(Task.CompletedTask);
            Mock<IGalgameSourceCollectionService> sourceService = new();
            Mock<IJumpListService> jumpListService = new();
            jumpListService.Setup(service => service.CheckJumpListAsync(It.IsAny<IList<Galgame>>()))
                .Returns(Task.CompletedTask);

            SampleStart totalStart = StartSample();
            SampleStart constructStart = StartSample();
            GalgameCollectionService gameService = new(settings, jumpListService.Object, sourceService.Object,
                infoService.Object, bgTaskService.Object, new WeakReferenceMessenger());
            Sample gameConstruct = EndSample(constructStart);
            SampleStart gameInitStart = StartSample();
            await gameService.InitAsync();
            Sample gameInit = EndSample(gameInitStart);

            SampleStart staffConstructStart = StartSample();
            StaffService staffService = new(gameService, bgTaskService.Object, settings, infoService.Object);
            Sample staffConstruct = EndSample(staffConstructStart);
            SampleStart categoryConstructStart = StartSample();
            CategoryService categoryService = new(settings, gameService, infoService.Object, new WeakReferenceMessenger(),
                bgTaskService.Object, staffService)
            {
                IsOnUiThreadCheck = () => true
            };
            Sample categoryConstruct = EndSample(categoryConstructStart);
            SampleStart categoryInitStart = StartSample();
            await categoryService.Init();
            Sample categoryInit = EndSample(categoryInitStart);
            SampleStart staffInitStart = StartSample();
            await staffService.InitAsync();
            Sample staffInit = EndSample(staffInitStart);
            SampleStart firstCategoryQueryStart = StartSample();
            await categoryService.GetCategoryGroupsAsync();
            Sample firstCategoryQuery = EndSample(firstCategoryQueryStart);
            Sample total = EndSample(totalStart);

            Assert.Multiple(() =>
            {
                Assert.That(gameService.Galgames, Has.Count.EqualTo(GameCount));
                Assert.That(staffService.GetStaffs(), Has.Count.EqualTo(StaffCount));
                Assert.That(categoryService.StaffGroup.Categories.Count +
                            categoryService.SeiyuGroup.Categories.Count,
                    Is.EqualTo(StaffCount + StaffCount / 5));
            });
            return new ColdRun(dbOpen, gameConstruct, gameInit, staffConstruct, staffInit, categoryConstruct,
                categoryInit, firstCategoryQuery, total);
        }
        finally
        {
            database.Dispose();
        }
    }

    private string CopyDatabase(string templatePath, string name)
    {
        string destination = Path.Combine(_testDir, $"{name}.db");
        File.Copy(templatePath, destination);
        return destination;
    }

    private static async Task ConfigureSettingsAsync(FakeLocalSettingsService settings)
    {
        await settings.SaveSettingAsync(KeyValues.DataStatus, new LocalSettingStatus
        {
            GameLiteDbUpgrade = true,
            CategoryLiteDbUpgrade = true,
            CategoryGameIndexUpgrade = true,
            CategoryAddLastPlayed = true,
            CategoryAddWantToPlay = true,
            ImportGalgame = true,
            ImportCategory = true,
            ImportStaff = true,
        }, true);
        await settings.SaveSettingAsync(KeyValues.IdFromMixedUpgraded, true);
        await settings.SaveSettingAsync(KeyValues.SavePathUpgraded, true);
        await settings.SaveSettingAsync(KeyValues.AutoCategory, false);
        await settings.SaveSettingAsync(KeyValues.DisplayVirtualGame, true);
    }

    private static Guid DeterministicGuid(int seed) => Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private static SampleStart StartSample() => new(Stopwatch.GetTimestamp(), GC.GetTotalAllocatedBytes(true),
        GC.CollectionCount(0), GC.CollectionCount(1), GC.CollectionCount(2));

    private static Sample EndSample(SampleStart start)
    {
        return new Sample(Stopwatch.GetElapsedTime(start.Timestamp).TotalMilliseconds,
            GC.GetTotalAllocatedBytes(true) - start.AllocatedBytes,
            GC.CollectionCount(0) - start.Gen0,
            GC.CollectionCount(1) - start.Gen1,
            GC.CollectionCount(2) - start.Gen2);
    }

    private static Sample Measure(Action action)
    {
        SampleStart start = StartSample();
        action();
        return EndSample(start);
    }

    private static async Task<Sample> MeasureAsync(Func<Task> action)
    {
        SampleStart start = StartSample();
        await action();
        return EndSample(start);
    }

    private static void Report(string name, IEnumerable<Sample> samples, long operationsPerSample = 1)
    {
        BenchmarkSummary summary = Summarize(name, samples, operationsPerSample);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private static BenchmarkSummary Summarize(string name, IEnumerable<Sample> samples, long operationsPerSample)
    {
        List<Sample> list = samples.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException($"No samples for {name}");

        double[] milliseconds = list.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = list.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        int p95Index = (int)Math.Ceiling(0.95 * milliseconds.Length) - 1;
        double medianMs = Median(milliseconds);
        return new BenchmarkSummary(name, list.Count, operationsPerSample, medianMs, milliseconds[0],
            milliseconds[p95Index], milliseconds[^1], Median(allocated), allocated.Sum(),
            Median(list.Select(sample => (double)sample.Gen0).ToArray()),
            Median(list.Select(sample => (double)sample.Gen1).ToArray()),
            Median(list.Select(sample => (double)sample.Gen2).ToArray()),
            operationsPerSample * 1_000 / medianMs);
    }

    private static double Median(IReadOnlyList<double> values)
    {
        int middle = values.Count / 2;
        return values.Count % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    private static double Median(long[] values)
    {
        int middle = values.Length / 2;
        return values.Length % 2 == 1 ? values[middle] : (values[middle - 1] + (double)values[middle]) / 2;
    }

    private static void ReportEnvironment(DataShape shape)
    {
        using Process process = Process.GetCurrentProcess();
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GCSettings.IsServerGC, process.PeakWorkingSet64, GC.GetTotalMemory(true),
            shape.Games, shape.Staffs, shape.StaffGames, shape.PersistedCategories,
            shape.PersistedCategoryGameLinks, shape.DistinctTags, shape.TagEdges,
            shape.TagContainsComparisons, shape.VirtualStaffCategories);
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private sealed record DataShape(string TemplatePath, int Games, int Staffs, int StaffGames,
        int PersistedCategories, int PersistedCategoryGameLinks, int DistinctTags, int TagEdges,
        long TagContainsComparisons, int VirtualStaffCategories);

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private readonly record struct SampleStart(long Timestamp, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record ColdRun(Sample DbOpen, Sample GalgameConstruct, Sample GalgameInit,
        Sample StaffConstruct, Sample StaffInit, Sample CategoryConstruct, Sample CategoryInit,
        Sample FirstCategoryQuery, Sample Total);

    private sealed record BenchmarkSummary(string Name, int Iterations, long OperationsPerSample,
        double MedianMs, double MinMs, double P95Ms, double MaxMs, double MedianAllocatedBytes,
        long TotalAllocatedBytes, double MedianGen0, double MedianGen1, double MedianGen2,
        double OperationsPerSecond);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, bool ServerGc,
        long PeakWorkingSetBytes, long ManagedHeapBytes, int Games, int Staffs, int StaffGames,
        int PersistedCategories, int PersistedCategoryGameLinks, int DistinctTags, int TagEdges,
        long TagContainsComparisons, int VirtualStaffCategories);

    private sealed class LibraryContext : IAsyncDisposable
    {
        private readonly LiteDatabase _database;

        public LibraryContext(LiteDatabase database, FakeLocalSettingsService settings,
            GalgameCollectionService gameService, StaffService staffService, CategoryService categoryService,
            Mock<IInfoService> infoService, Mock<IBgTaskService> bgTaskService)
        {
            _database = database;
            Settings = settings;
            GameService = gameService;
            StaffService = staffService;
            CategoryService = categoryService;
            InfoService = infoService;
            BgTaskService = bgTaskService;
        }

        public FakeLocalSettingsService Settings { get; }
        public GalgameCollectionService GameService { get; }
        public StaffService StaffService { get; }
        public CategoryService CategoryService { get; }
        public Mock<IInfoService> InfoService { get; }
        public Mock<IBgTaskService> BgTaskService { get; }

        public ValueTask DisposeAsync()
        {
            _database.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
