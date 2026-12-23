using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using CommunityToolkit.Mvvm.Messaging;
using CommunityToolkit.WinUI.Collections;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Models.Filters;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using LiteDB;
using Moq;
using SourceFilter = GalgameManager.Models.Filters.SourceFilter;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class SearchFilterHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int TagCount = 520;
    private const int TagsPerGame = 12;
    private const int StaffCount = 5_000;
    private const int StaffGamesPerStaff = 4;
    private const int DeveloperCount = 250;
    private const int EngineCount = 20;
    private const int CustomCategoryCount = 50;
    private const int StatusCategoryCount = 6;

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
    public async Task SearchSuggestions_FilterSearch_AndHomePanel()
    {
        BenchmarkData data = await CreateDataAsync();
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        int coldIterations = ReadInt("POTATOVN_PERF_COLD_ITERATIONS", 3);
        bool resetSearchIndexes = ReadBool("POTATOVN_PERF_RESET_SEARCH_INDEXES", true);
        string[] queries = CreateQueries(data.Prefix);

        List<Sample> suggestionCold = [];
        List<Sample> suggestionWarm = [];
        List<Sample> filterCold = [];
        List<Sample> filterWarm = [];
        foreach (string query in queries)
        {
            List<Sample> suggestionColdSamples = [];
            List<Sample> filterColdSamples = [];
            for (var i = 0; i < coldIterations; i++)
            {
                SearchTextCache.Instance.Clear();
                if (resetSearchIndexes) data.GameService.ResetSearchSuggestionIndex();
                suggestionColdSamples.Add(await MeasureAsync(async () =>
                    await data.GameService.GetSearchSuggestions(query)));
                SearchTextCache.Instance.Clear();
                if (resetSearchIndexes) data.FilterService.ResetTagSnapshot();
                filterColdSamples.Add(await MeasureAsync(async () => await data.FilterService.SearchFilters(query)));
            }
            suggestionCold.Add(MedianSample(suggestionColdSamples));
            filterCold.Add(MedianSample(filterColdSamples));
            for (var i = 0; i < warmups; i++)
            {
                await data.GameService.GetSearchSuggestions(query);
                await data.FilterService.SearchFilters(query);
            }
            List<Sample> suggestionSamples = [];
            List<Sample> filterSamples = [];
            for (var i = 0; i < iterations; i++)
            {
                suggestionSamples.Add(await MeasureAsync(async () => await data.GameService.GetSearchSuggestions(query)));
                filterSamples.Add(await MeasureAsync(async () => await data.FilterService.SearchFilters(query)));
            }
            suggestionWarm.Add(MedianSample(suggestionSamples));
            filterWarm.Add(MedianSample(filterSamples));
        }

        for (var i = 0; i < suggestionCold.Count; i++)
        {
            Report($"Search.Suggestions.Cold.{QueryName(queries[i])}", [suggestionCold[i]],
                iterationsOverride: coldIterations);
            Report($"Search.Suggestions.Warm.{QueryName(queries[i])}", [suggestionWarm[i]],
                iterationsOverride: iterations);
            Report($"Search.Filters.Cold.{QueryName(queries[i])}", [filterCold[i]],
                iterationsOverride: coldIterations);
            Report($"Search.Filters.Warm.{QueryName(queries[i])}", [filterWarm[i]],
                iterationsOverride: iterations);
        }

        List<Sample> homeCold = [];
        List<Sample> homeWarm = [];
        var homeReads = new List<int>();
        for (var i = 0; i < Math.Min(iterations, 5); i++)
        {
            HomePanelContext panel = CreateHomePanel(data);
            int readsBefore = CountClickCountReads(panel.Settings);
            Sample sample = await MeasureAsync(panel.BuildAsync);
            int readsAfter = CountClickCountReads(panel.Settings);
            if (i == 0) homeCold.Add(sample);
            else homeWarm.Add(sample);
            homeReads.Add(readsAfter - readsBefore);
            Assert.That(panel.TagView.Count, Is.EqualTo(TagCount));
        }

        Report("Home.FilterPanel.Cold", homeCold);
        Report("Home.FilterPanel.Warm", homeWarm);
        Report("Home.FilterPanel.ClickCountReads", homeReads.Select(value => new Sample(value, 0, 0, 0, 0)));
        ReportEnvironment(data);
        data.Database.Dispose();
    }

    private async Task<BenchmarkData> CreateDataAsync()
    {
        string prefix = TestContext.CurrentContext.Test.Name;
        string databasePath = Path.Combine(_testDir, "search-filter.db");
        List<Galgame> games = CreateGames(prefix);
        string[] tags = CreateTags(prefix);
        for (var i = 0; i < games.Count; i++)
        {
            ObservableCollection<string> gameTags = [];
            for (var j = 0; j < TagsPerGame; j++)
                gameTags.Add(tags[(i * TagsPerGame + j) % TagCount]);
            games[i].Tags = gameTags;
        }
        List<Staff> staffs = CreateStaffs(prefix, games);
        CategoryGroups groups = CreateCategories(games);

        using (LiteDatabase database = new(databasePath))
        {
            database.GetCollection<BsonDocument>("galgame").Upsert(games
                .Select(game => ManagedPathHelper.ToStorageDocument(game, AppStoragePaths.LocalDataPath))
                .ToList());
            database.GetCollection<BsonDocument>("staff").Upsert(staffs
                .Select(staff => ManagedPathHelper.ToStorageDocument(staff, AppStoragePaths.LocalDataPath))
                .ToList());
        }

        using LiteDatabase benchmarkDatabase = new(databasePath);
        FakeLocalSettingsService settings = new(benchmarkDatabase, _testDir);
        await ConfigureSettingsAsync(settings);
        Mock<IInfoService> infoService = new();
        Mock<IBgTaskService> bgTaskService = new();
        bgTaskService.Setup(service => service.AddBgTask(It.IsAny<BgTaskBase>())).Returns(Task.CompletedTask);
        Mock<IGalgameSourceCollectionService> sourceService = new();
        sourceService.Setup(service => service.GetGalgameSources())
            .Returns(new ObservableCollection<GalgameSourceBase>());
        Mock<IJumpListService> jumpListService = new();
        jumpListService.Setup(service => service.CheckJumpListAsync(It.IsAny<IList<Galgame>>()))
            .Returns(Task.CompletedTask);
        GalgameCollectionService gameService = new(settings, jumpListService.Object, sourceService.Object,
            infoService.Object, bgTaskService.Object, new WeakReferenceMessenger());
        await gameService.InitAsync();
        StaffService staffService = new(gameService, bgTaskService.Object, settings, infoService.Object);
        await staffService.InitAsync();

        Mock<ICategoryService> categoryService = new();
        categoryService.SetupGet(service => service.DeveloperGroup).Returns(groups.Developer);
        categoryService.SetupGet(service => service.EngineGroup).Returns(groups.Engine);
        categoryService.SetupGet(service => service.StatusGroup).Returns(groups.Status);
        categoryService.Setup(service => service.GetCategoryGroupsAsync())
            .ReturnsAsync(new ObservableCollection<CategoryGroup>(groups.All));
        FilterService filterService = new(settings, () => staffService, () => categoryService.Object,
            () => sourceService.Object, () => gameService);
        await filterService.InitAsync();
        AddActiveFilters(filterService, groups, tags);

        return new BenchmarkData(prefix, benchmarkDatabase, games, tags, groups, gameService, staffService,
            categoryService.Object, sourceService.Object, filterService, infoService.Object, bgTaskService.Object);
    }

    private static List<Galgame> CreateGames(string prefix)
    {
        List<Galgame> games = [];
        for (var i = 0; i < GameCount; i++)
        {
            games.Add(new Galgame($"{prefix} Game {i:D4}")
            {
                Uuid = DeterministicGuid(1_000_000 + i),
                Developer = $"{prefix} Developer {i % DeveloperCount:D3}",
                ChineseName = $"{prefix} 中文名 {i:D4}",
                OriginalName = $"{prefix} 原名 {i:D4}",
            });
        }
        return games;
    }

    private static string[] CreateTags(string prefix)
    {
        string[] tags = new string[TagCount];
        for (var i = 0; i < TagCount; i++)
        {
            tags[i] = (i % 4) switch
            {
                0 => $"{prefix} 标签 {i:D3}",
                1 => $"{prefix} タグ {i:D3}",
                2 => $"{prefix} Tag_{i:D3}",
                _ => $"{prefix} A-B {i:D3}",
            };
        }
        return tags;
    }

    private static List<Staff> CreateStaffs(string prefix, List<Galgame> games)
    {
        List<Staff> staffs = [];
        for (var i = 0; i < StaffCount; i++)
        {
            Staff staff = new()
            {
                Id = DeterministicGuid(4_000_000 + i),
                JapaneseName = $"{prefix} Staff {i:D4}",
            };
            for (var j = 0; j < StaffGamesPerStaff; j++)
            {
                staff.Games.Add(new StaffGame
                {
                    Game = games[(i * StaffGamesPerStaff + j) % GameCount],
                    Relation = [Career.Painter],
                });
            }
            staffs.Add(staff);
        }
        return staffs;
    }

    private static CategoryGroups CreateCategories(List<Galgame> games)
    {
        CategoryGroup developer = new("Developer", CategoryGroupType.Developer);
        for (var i = 0; i < DeveloperCount; i++)
        {
            Category category = new($"Developer {i:D3}") { Id = DeterministicGuid(2_000_000 + i) };
            for (var j = i; j < games.Count; j += DeveloperCount)
                category.Add(games[j]);
            developer.Categories.Add(category);
        }
        CategoryGroup engine = new("Engine", CategoryGroupType.Engine);
        for (var i = 0; i < EngineCount; i++)
        {
            Category category = new($"Engine {i:D2}") { Id = DeterministicGuid(2_001_000 + i) };
            for (var j = i; j < games.Count; j += EngineCount)
                category.Add(games[j]);
            engine.Categories.Add(category);
        }
        CategoryGroup custom = new("Custom", CategoryGroupType.Custom);
        for (var i = 0; i < CustomCategoryCount; i++)
        {
            Category category = new($"Custom {i:D2}") { Id = DeterministicGuid(2_002_000 + i) };
            for (var j = i; j < games.Count; j += CustomCategoryCount)
                category.Add(games[j]);
            custom.Categories.Add(category);
        }
        CategoryGroup status = new("Status", CategoryGroupType.Status);
        for (var i = 0; i < StatusCategoryCount; i++)
        {
            Category category = new($"Status {i}") { Id = DeterministicGuid(3_000_000 + i) };
            for (var j = i; j < games.Count; j += StatusCategoryCount)
                category.Add(games[j]);
            status.Categories.Add(category);
        }
        return new CategoryGroups(developer, engine, custom, status,
            [developer, engine, custom, status]);
    }

    private static void AddActiveFilters(FilterService filterService, CategoryGroups groups, string[] tags)
    {
        for (var i = 0; i < 8; i++)
            filterService.Filters.Add(new TagFilter(tags[i]));
        for (var i = 0; i < 4; i++)
            filterService.Filters.Add(new CategoryFilter(groups.Developer.Categories[i]));
        filterService.Filters.Add(new VirtualGameFilter());
    }

    private static string[] CreateQueries(string prefix) =>
    [
        $"{prefix} 标签 001",
        "bq",
        "biaoqian",
        "__no_such_tag__",
        "",
    ];

    private static string QueryName(string query) => query switch
    {
        "" => "Empty",
        "__no_such_tag__" => "Miss",
        "bq" => "Initials",
        "biaoqian" => "Pinyin",
        _ => "Original",
    };

    private HomePanelContext CreateHomePanel(BenchmarkData data)
    {
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(service => service.ReadSettingAsync<Dictionary<string, int>>(
                KeyValues.GameFilterClickCnt, false, null, false))
            .ReturnsAsync(new Dictionary<string, int>
            {
                ["Developer 000"] = 3,
                ["Tag_002"] = 2,
            });
        Mock<IFilterService> filterService = new();
        filterService.Setup(service => service.GetFilters()).Returns(data.FilterService.GetFilters());
        AdvancedCollectionView tagView = CreateFilterView();
        AdvancedCollectionView developerView = CreateFilterView();
        AdvancedCollectionView engineView = CreateFilterView();
        AdvancedCollectionView categoryView = CreateFilterView();
        AdvancedCollectionView sourceView = CreateFilterView();
        AdvancedCollectionView statusView = CreateFilterView();
        Dictionary<Category, int> developers = data.Groups.Developer.Categories
            .ToDictionary(category => category, category => category.GalgamesX.Count);
        Dictionary<Category, int> engines = data.Groups.Engine.Categories
            .ToDictionary(category => category, category => category.GalgamesX.Count);
        Dictionary<Category, int> categories = data.Groups.Custom.Categories
            .ToDictionary(category => category, category => category.GalgamesX.Count);
        Dictionary<Category, int> statuses = data.Groups.Status.Categories
            .ToDictionary(category => category, category => category.GalgamesX.Count);
        Dictionary<GalgameSourceBase, int> sources = [];
        Dictionary<string, FilterBase> activeTags = [];
        Dictionary<Guid, FilterBase> activeCategories = [];
        Dictionary<GalgameSourceBase, FilterBase> activeSources = new(ReferenceEqualityComparer.Instance);
        foreach (FilterBase filter in data.FilterService.GetFilters())
        {
            switch (filter)
            {
                case TagFilter tag:
                    activeTags.TryAdd(tag.Name, tag);
                    break;
                case CategoryFilter category:
                    activeCategories.TryAdd(category.Category.Id, category);
                    break;
                case SourceFilter source:
                    activeSources.TryAdd(source.Source, source);
                    break;
            }
        }

        async Task BuildAsync()
        {
            Dictionary<string, int> clickCount = await settings.Object
                .ReadSettingAsync<Dictionary<string, int>>(KeyValues.GameFilterClickCnt) ?? [];
            Dictionary<string, int> tags = await Task.Run(() =>
                HomeFilterPanelBuilder.BuildTagCounts(data.Games));
            HomeFilterPanelBuilder.BuildFilterList(tagView, tags, tag => tag, activeTags,
                tag => new TagFilter(tag), filterService.Object, settings.Object, clickCount, deferRefresh: false);
            HomeFilterPanelBuilder.BuildFilterList(developerView, developers, category => category.Id,
                activeCategories, category => new CategoryFilter(category),
                filterService.Object, settings.Object, clickCount, deferRefresh: false);
            HomeFilterPanelBuilder.BuildFilterList(engineView, engines, category => category.Id,
                activeCategories, category => new CategoryFilter(category),
                filterService.Object, settings.Object, clickCount, deferRefresh: false);
            HomeFilterPanelBuilder.BuildFilterList(categoryView, categories, category => category.Id,
                activeCategories, category => new CategoryFilter(category),
                filterService.Object, settings.Object, clickCount, deferRefresh: false);
            HomeFilterPanelBuilder.BuildFilterList(sourceView, sources, source => source,
                activeSources, source => new SourceFilter(source),
                filterService.Object, settings.Object, clickCount, deferRefresh: false);
            HomeFilterPanelBuilder.BuildFilterList(statusView, statuses, category => category.Id,
                activeCategories, category => new CategoryFilter(category),
                filterService.Object, settings.Object, clickCount, deferRefresh: false);
        }

        return new HomePanelContext(BuildAsync, settings, tagView);
    }

    private static AdvancedCollectionView CreateFilterView()
    {
        AdvancedCollectionView view = new();
        view.Source = new ObservableCollection<HomeViewModelFilter>();
        return view;
    }

    private static int CountClickCountReads(Mock<ILocalSettingsService> settings) =>
        settings.Invocations.Count(invocation =>
            invocation.Method.Name == nameof(ILocalSettingsService.ReadSettingAsync) &&
            invocation.Arguments.Count > 0 &&
            Equals(invocation.Arguments[0], KeyValues.GameFilterClickCnt));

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

    private static Guid DeterministicGuid(int seed) =>
        Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private static bool ReadBool(string name, bool fallback) =>
        bool.TryParse(Environment.GetEnvironmentVariable(name), out bool value) ? value : fallback;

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

    private static Sample MedianSample(IReadOnlyList<Sample> samples)
    {
        Sample[] ordered = samples.OrderBy(sample => sample.Milliseconds).ToArray();
        return ordered[ordered.Length / 2];
    }

    private static void Report(string name, IEnumerable<Sample> samples, long operationsPerSample = 1,
        int? iterationsOverride = null)
    {
        BenchmarkSummary summary = Summarize(name, samples, operationsPerSample, iterationsOverride);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private static BenchmarkSummary Summarize(string name, IEnumerable<Sample> samples, long operationsPerSample,
        int? iterationsOverride = null)
    {
        List<Sample> list = samples.ToList();
        if (list.Count == 0)
            throw new InvalidOperationException($"No samples for {name}");

        double[] milliseconds = list.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = list.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        int p95Index = (int)Math.Ceiling(0.95 * milliseconds.Length) - 1;
        double medianMs = Median(milliseconds);
        return new BenchmarkSummary(name, iterationsOverride ?? list.Count, operationsPerSample, medianMs, milliseconds[0],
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
        return values.Length % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    private static void ReportEnvironment(BenchmarkData data)
    {
        using Process process = Process.GetCurrentProcess();
        List<Staff> staffs = data.StaffService.GetStaffs();
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GCSettings.IsServerGC, process.PeakWorkingSet64, GC.GetTotalMemory(true),
            data.Games.Count, data.Tags.Length, data.Games.Sum(game => game.Tags!.Value!.Count), staffs.Count,
            staffs.Sum(staff => staff.Games.Count), DeveloperCount + EngineCount +
                CustomCategoryCount + StatusCategoryCount);
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private readonly record struct SampleStart(long Timestamp, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record BenchmarkSummary(string Name, int Iterations, long OperationsPerSample,
        double MedianMs, double MinMs, double P95Ms, double MaxMs, double MedianAllocatedBytes,
        long TotalAllocatedBytes, double MedianGen0, double MedianGen1, double MedianGen2,
        double OperationsPerSecond);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, bool ServerGc,
        long PeakWorkingSetBytes, long ManagedHeapBytes, int Games, int Tags, int TagLinks, int Staffs,
        int StaffGames, int Categories);

    private sealed record CategoryGroups(CategoryGroup Developer, CategoryGroup Engine, CategoryGroup Custom,
        CategoryGroup Status, IReadOnlyList<CategoryGroup> All);

    private sealed record HomePanelContext(Func<Task> BuildAsync, Mock<ILocalSettingsService> Settings,
        AdvancedCollectionView TagView);

    private sealed class BenchmarkData : IDisposable
    {
        public BenchmarkData(string prefix, LiteDatabase database, List<Galgame> games, string[] tags,
            CategoryGroups groups, GalgameCollectionService gameService, StaffService staffService,
            ICategoryService categoryService, IGalgameSourceCollectionService sourceService,
            FilterService filterService, IInfoService infoService, IBgTaskService bgTaskService)
        {
            Prefix = prefix;
            Database = database;
            Games = games;
            Tags = tags;
            Groups = groups;
            GameService = gameService;
            StaffService = staffService;
            CategoryService = categoryService;
            SourceService = sourceService;
            FilterService = filterService;
            InfoService = infoService;
            BgTaskService = bgTaskService;
        }

        public string Prefix { get; }
        public LiteDatabase Database { get; }
        public List<Galgame> Games { get; }
        public string[] Tags { get; }
        public CategoryGroups Groups { get; }
        public GalgameCollectionService GameService { get; }
        public StaffService StaffService { get; }
        public ICategoryService CategoryService { get; }
        public IGalgameSourceCollectionService SourceService { get; }
        public FilterService FilterService { get; }
        public IInfoService InfoService { get; }
        public IBgTaskService BgTaskService { get; }

        public void Dispose() => Database.Dispose();
    }
}
