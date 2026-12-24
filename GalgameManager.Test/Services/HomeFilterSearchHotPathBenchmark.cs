using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;
using SourceFilter = GalgameManager.Models.Filters.SourceFilter;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class HomeFilterSearchHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int TagCount = 520;
    private const int TagsPerGame = 12;
    private const int StaffCount = 5_000;
    private const int StaffGamesPerStaff = 4;
    private const int CategoryCount = 326;
    private const int LocalGameCount = 1_900;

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

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_testDir)) Directory.Delete(_testDir, recursive: true);
    }

    [Test]
    public void HomeFilterSearch_CombinedFiltersAndQueries()
    {
        Dataset data = CreateDataset();
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        string[] queries =
        [
            string.Empty,
            $"{data.Prefix} 标签 000",
            "bq",
            "biaoqian",
            $"__missing_{data.Prefix}__",
        ];
        string[] queryNames = ["Empty", "Original", "Initials", "FullPinyin", "Miss"];
        int passCount = EvaluateOriginal(data, string.Empty);
        Assert.That(passCount, Is.GreaterThan(0));

        for (var i = 0; i < queries.Length; i++)
        {
            string query = queries[i];
            int expected = i == queries.Length - 1 ? 0 : passCount;
            Assert.That(EvaluateOriginal(data, query), Is.EqualTo(expected),
                $"baseline checksum mismatch for {queryNames[i]}");
            Assert.That(EvaluateCompiled(data, query), Is.EqualTo(expected),
                $"compiled checksum mismatch for {queryNames[i]}");
            for (var warmup = 0; warmup < warmups; warmup++)
            {
                EvaluateOriginal(data, query);
                EvaluateCompiled(data, query);
            }

            List<Sample> originalSamples = new(iterations);
            List<Sample> compiledSamples = new(iterations);
            for (var iteration = 0; iteration < iterations; iteration++)
            {
                originalSamples.Add(Measure(() => EvaluateOriginal(data, query)));
                compiledSamples.Add(Measure(() => EvaluateCompiled(data, query)));
            }
            Report($"Home.FilterSearch.Original.{queryNames[i]}", originalSamples);
            Report($"Home.FilterSearch.Compiled.{queryNames[i]}", compiledSamples);
        }

        ReportEnvironment(data);
    }

    private static int EvaluateOriginal(Dataset data, string searchKey)
    {
        var matched = 0;
        foreach (Galgame game in data.Games)
        {
            if (!data.FilterService.ApplyFilters(game)) continue;
            if (!string.IsNullOrEmpty(searchKey) && !game.ApplySearchKey(searchKey)) continue;
            matched++;
        }
        return matched;
    }

    private static int EvaluateCompiled(Dataset data, string searchKey)
    {
        Func<Galgame, bool> predicate = data.FilterService.CompileFilterPredicate();
        using SearchTextCache.CompiledQuery? query = string.IsNullOrEmpty(searchKey)
            ? null
            : SearchTextCache.Instance.CompileQuery(searchKey);
        var matched = 0;
        foreach (Galgame game in data.Games)
        {
            if (!predicate(game)) continue;
            if (query is not null && !game.ApplySearchKey(query)) continue;
            matched++;
        }
        return matched;
    }

    private static Dataset CreateDataset()
    {
        string prefix = TestContext.CurrentContext.Test.Name;
        string[] tags = CreateTags(prefix);
        List<Galgame> games = CreateGames(prefix, tags);
        List<Category> categories = CreateCategories(prefix, games);
        BenchmarkSource localSource = CreateLocalSource(prefix, games);
        CreateVirtualSource(games);
        Staff filterStaff = CreateStaffs(prefix, games);

        Mock<ILocalSettingsService> settings = new();
        Mock<IStaffService> staffService = new();
        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IGalgameCollectionService> galgameService = new();
        FilterService filterService = new(settings.Object, () => staffService.Object,
            () => categoryService.Object, () => sourceService.Object, () => galgameService.Object);
        filterService.Filters.Add(new CategoryFilter(categories[0]));
        filterService.Filters.Add(new SourceFilter(localSource));
        filterService.Filters.Add(new StaffFilter(filterStaff));
        filterService.Filters.Add(new TagFilter(tags[0]));
        filterService.Filters.Add(new VirtualGameFilter());
        filterService.Filters.Add(new CategoryFilter(categories[1]) { Revert = true });
        filterService.Filters.Add(new TagFilter(tags[1]) { Revert = true });
        return new Dataset(prefix, games, filterService);
    }

    private static List<Galgame> CreateGames(string prefix, string[] tags)
    {
        List<Galgame> games = new(GameCount);
        for (var i = 0; i < GameCount; i++)
        {
            Galgame game = new($"{prefix} Game {i:D4}")
            {
                Uuid = DeterministicGuid(1_000_000 + i),
                Developer = $"{prefix} Developer {i % 250:D3}",
                ChineseName = $"{prefix} 中文名 {i:D4}",
                OriginalName = $"{prefix} 原名 {i:D4}",
                ReleaseDate = new DateTime(2000 + i % 25, 1, 1),
                TotalPlayTime = (i % 10) * 60,
            };
            ObservableCollection<string> gameTags = [];
            if (i % 2 == 0) gameTags.Add(tags[0]);
            if (i % 4 == 0) gameTags.Add(tags[1]);
            for (var j = 0; gameTags.Count < TagsPerGame; j++)
            {
                string candidate = tags[2 + ((i * 11 + j) % (TagCount - 2))];
                if (!gameTags.Contains(candidate)) gameTags.Add(candidate);
            }
            game.Tags = gameTags;
            games.Add(game);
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

    private static List<Category> CreateCategories(string prefix, List<Galgame> games)
    {
        List<Category> categories = new(CategoryCount);
        for (var i = 0; i < CategoryCount; i++)
            categories.Add(new Category($"{prefix} Category {i:D3}") { Id = DeterministicGuid(2_000_000 + i) });

        Category large = categories[0];
        for (var i = 0; i < games.Count; i++)
        {
            if (i % 10 != 9) large.Add(games[i]);
        }
        Category exclude = categories[1];
        for (var i = 0; i < games.Count; i++)
        {
            if (i % 7 == 0) exclude.Add(games[i]);
        }
        for (var c = 2; c < categories.Count; c++)
        {
            for (var i = c; i < games.Count; i += categories.Count)
                categories[c].Add(games[i]);
        }
        return categories;
    }

    private static BenchmarkSource CreateLocalSource(string prefix, List<Galgame> games)
    {
        BenchmarkSource source = new(prefix + " Local Source");
        for (var i = 0; i < LocalGameCount; i++)
        {
            GalgameAndPath entry = new(games[i], $"{prefix}/game-{i:D4}", source);
            source.Galgames.Add(entry);
            games[i].AttachSourceEntry(entry);
        }
        return source;
    }

    private static void CreateVirtualSource(List<Galgame> games)
    {
        VirtualSource source = new();
        for (var i = LocalGameCount; i < games.Count; i++)
        {
            GalgameAndPath entry = new(games[i], string.Empty, source);
            source.Galgames.Add(entry);
            games[i].AttachSourceEntry(entry);
        }
    }

    private static Staff CreateStaffs(string prefix, List<Galgame> games)
    {
        List<Staff> staffs = new(StaffCount);
        for (var i = 0; i < StaffCount; i++)
        {
            staffs.Add(new Staff
            {
                Id = DeterministicGuid(4_000_000 + i),
                JapaneseName = $"{prefix} Staff {i:D4}",
            });
        }
        Staff filterStaff = staffs[0];
        for (var i = 0; i < games.Count; i += 2)
            filterStaff.Games.Add(new StaffGame { Game = games[i] });
        for (var i = 1; i < staffs.Count; i++)
        {
            for (var j = 0; j < StaffGamesPerStaff; j++)
                staffs[i].Games.Add(new StaffGame { Game = games[(i * StaffGamesPerStaff + j) % games.Count] });
        }
        return filterStaff;
    }

    private static Sample Measure(Func<int> action)
    {
        long timestamp = Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetTotalAllocatedBytes(true);
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        int checksum = action();
        GC.KeepAlive(checksum);
        return new Sample(Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds,
            GC.GetTotalAllocatedBytes(true) - allocatedBefore,
            GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2);
    }

    private static void Report(string name, IEnumerable<Sample> samples)
    {
        BenchmarkSummary summary = Summarize(name, samples);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private static BenchmarkSummary Summarize(string name, IEnumerable<Sample> samples)
    {
        List<Sample> list = samples.ToList();
        double[] milliseconds = list.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = list.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        int p95Index = (int)Math.Ceiling(0.95 * milliseconds.Length) - 1;
        double medianMs = Median(milliseconds);
        return new BenchmarkSummary(name, list.Count, medianMs, milliseconds[0], milliseconds[p95Index],
            milliseconds[^1], Median(allocated), allocated.Sum(),
            Median(list.Select(sample => (double)sample.Gen0).ToArray()),
            Median(list.Select(sample => (double)sample.Gen1).ToArray()),
            Median(list.Select(sample => (double)sample.Gen2).ToArray()));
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

    private static void ReportEnvironment(Dataset data)
    {
        using Process process = Process.GetCurrentProcess();
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GCSettings.IsServerGC, process.PeakWorkingSet64, GC.GetTotalMemory(true),
            data.Games.Count, TagCount, data.Games.Sum(game => game.Tags.Value?.Count ?? 0), StaffCount,
            CategoryCount, data.FilterService.Filters.Count);
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private static Guid DeterministicGuid(int seed) =>
        Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

    private sealed record Dataset(string Prefix, List<Galgame> Games, FilterService FilterService);

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record BenchmarkSummary(string Name, int Iterations, double MedianMs, double MinMs,
        double P95Ms, double MaxMs, double MedianAllocatedBytes, long TotalAllocatedBytes,
        double MedianGen0, double MedianGen1, double MedianGen2);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, bool ServerGc,
        long PeakWorkingSetBytes, long ManagedHeapBytes, int Games, int Tags, int TagLinks, int Staffs,
        int Categories, int ActiveFilters);

    private sealed class BenchmarkSource : GalgameSourceBase, ILocalGalgameSource
    {
        public BenchmarkSource(string name)
        {
            Name = name;
        }

        public override GalgameSourceType SourceType => GalgameSourceType.LocalFolder;
        public override bool CanChangeScanOnStart => true;
        public override bool CanChangeCheckOnStart => true;
        public override bool CanChangeDetect => true;
        public override bool CanChangeSaveMetaBackup => true;
        public override bool IsGameAddable => true;
        public override bool IsSourceScanable => true;
        public override bool IsDelectable => true;
        public override bool ApplySearchKey(string searchKey) => true;
    }
}
