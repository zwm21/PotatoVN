using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using LiteDB;
using Moq;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class GameLookupHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int QueriesPerSample = 1_000;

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
    public void GetGalgameLookups_HitAndMiss()
    {
        using LiteDatabase database = new(Path.Combine(_testDir, "lookup.db"));
        FakeLocalSettingsService settings = new(database, _testDir);
        Mock<IJumpListService> jumpListService = new();
        jumpListService.Setup(service => service.CheckJumpListAsync(It.IsAny<IList<Galgame>>()))
            .Returns(Task.CompletedTask);
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IInfoService> infoService = new();
        Mock<IBgTaskService> bgTaskService = new();
        GalgameCollectionService service = new(settings, jumpListService.Object, sourceService.Object,
            infoService.Object, bgTaskService.Object, new WeakReferenceMessenger());
        string prefix = TestContext.CurrentContext.Test.Name;
        List<Galgame> games = CreateGames(prefix);
        foreach (Galgame game in games)
            service.Galgames.Add(game);

        Galgame idTarget = games[1501];
        Galgame nameTarget = games[1501];
        string idHit = idTarget.Ids[(int)RssType.Bangumi]!;
        string nameHit = nameTarget.Name.Value!;
        GalgameUid uidHit = new()
        {
            BangumiId = idTarget.Ids[(int)RssType.Bangumi],
            VndbId = idTarget.Ids[(int)RssType.Vndb],
        };
        GalgameUid uidConflict = new()
        {
            BangumiId = idTarget.Ids[(int)RssType.Bangumi],
            VndbId = "conflict-vndb-id",
        };
        GalgameUid uidNameOnly = new() { Name = nameHit };
        GalgameUid uidMiss = new()
        {
            BangumiId = "missing-uid-bgm",
            Name = "missing-uid-name",
        };
        Assert.That(ReferenceEquals(service.GetGalgameFromId(idHit, RssType.Bangumi), idTarget), Is.True);
        Assert.That(service.GetGalgameFromId("missing-bgm-id", RssType.Bangumi), Is.Null);
        Assert.That(ReferenceEquals(service.GetGalgameFromName(nameHit), nameTarget), Is.True);
        Assert.That(service.GetGalgameFromName("missing-name"), Is.Null);
        Assert.That(ReferenceEquals(service.GetGalgameFromUid(uidHit), idTarget), Is.True);
        Assert.That(service.GetGalgameFromUid(uidConflict), Is.Null);
        Assert.That(ReferenceEquals(service.GetGalgameFromUid(uidNameOnly), nameTarget), Is.True);
        Assert.That(service.GetGalgameFromUid(uidMiss), Is.Null);

        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        MeasureScenario("GameLookup.Id.Hit", warmups, iterations,
            () => service.GetGalgameFromId(idHit, RssType.Bangumi) == idTarget);
        MeasureScenario("GameLookup.Id.Miss", warmups, iterations,
            () => service.GetGalgameFromId("missing-bgm-id", RssType.Bangumi) is null);
        MeasureScenario("GameLookup.Name.Hit", warmups, iterations,
            () => service.GetGalgameFromName(nameHit) == nameTarget);
        MeasureScenario("GameLookup.Name.Miss", warmups, iterations,
            () => service.GetGalgameFromName("missing-name") is null);
        MeasureScenario("GameLookup.Uid.ExternalIdHit", warmups, iterations,
            () => service.GetGalgameFromUid(uidHit) == idTarget);
        MeasureScenario("GameLookup.Uid.ConflictReject", warmups, iterations,
            () => service.GetGalgameFromUid(uidConflict) is null);
        MeasureScenario("GameLookup.Uid.NameOnlyHit", warmups, iterations,
            () => service.GetGalgameFromUid(uidNameOnly) == nameTarget);
        MeasureScenario("GameLookup.Uid.Miss", warmups, iterations,
            () => service.GetGalgameFromUid(uidMiss) is null);
        ReportEnvironment(games);
    }

    private static List<Galgame> CreateGames(string prefix)
    {
        List<Galgame> games = new(GameCount);
        for (var i = 0; i < GameCount; i++)
        {
            Galgame game = new($"{prefix} Game {i:D4}")
            {
                Uuid = DeterministicGuid(1_000_000 + i),
            };
            int duplicateOf = i >= GameCount - 10 ? i - (GameCount - 10) : -1;
            if (duplicateOf >= 0)
            {
                game.Name.Value = $"{prefix} Game {duplicateOf:D4}";
                game.Ids[(int)RssType.Bangumi] = $"bgm-{duplicateOf:D4}";
            }
            else
            {
                game.Ids[(int)RssType.Bangumi] = $"bgm-{i:D4}";
            }
            if (i % 5 != 0) game.Ids[(int)RssType.Vndb] = $"vndb-{i:D4}";
            if (i % 3 != 0) game.Ids[(int)RssType.Ymgal] = $"ym-{i:D4}";
            if (i % 4 != 0) game.Ids[(int)RssType.PotatoVn] = $"pvn-{i:D4}";
            if (i % 2 != 0) game.Ids[(int)RssType.Steam] = $"steam-{i:D4}";
            games.Add(game);
        }
        return games;
    }

    private static void MeasureScenario(string name, int warmups, int iterations, Func<bool> action)
    {
        Assert.That(action(), Is.True, $"{name} checksum mismatch");
        for (var i = 0; i < warmups; i++)
            RunQueries(action);
        List<Sample> samples = new(iterations);
        for (var i = 0; i < iterations; i++)
            samples.Add(Measure(action));
        Report(name, samples);
    }

    private static void RunQueries(Func<bool> action)
    {
        for (var i = 0; i < QueriesPerSample; i++)
            if (!action()) throw new InvalidOperationException("lookup checksum mismatch");
    }

    private static Sample Measure(Func<bool> action)
    {
        long timestamp = Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetTotalAllocatedBytes(true);
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        RunQueries(action);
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
        return new BenchmarkSummary(name, list.Count, QueriesPerSample, medianMs, milliseconds[0],
            milliseconds[p95Index], milliseconds[^1], Median(allocated), allocated.Sum(),
            Median(list.Select(sample => (double)sample.Gen0).ToArray()),
            Median(list.Select(sample => (double)sample.Gen1).ToArray()),
            Median(list.Select(sample => (double)sample.Gen2).ToArray()),
            QueriesPerSample * 1_000 / medianMs);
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

    private static void ReportEnvironment(List<Galgame> games)
    {
        using Process process = Process.GetCurrentProcess();
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GCSettings.IsServerGC, process.PeakWorkingSet64, GC.GetTotalMemory(true),
            games.Count, games.Count(game => !string.IsNullOrEmpty(game.Ids[(int)RssType.Bangumi])),
            games.Count(game => !string.IsNullOrEmpty(game.Ids[(int)RssType.Vndb])),
            games.Count(game => !string.IsNullOrEmpty(game.Ids[(int)RssType.Ymgal])),
            games.Count(game => !string.IsNullOrEmpty(game.Ids[(int)RssType.PotatoVn])),
            games.Count(game => !string.IsNullOrEmpty(game.Ids[(int)RssType.Steam])));
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private static Guid DeterministicGuid(int seed) =>
        Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record BenchmarkSummary(string Name, int Iterations, long OperationsPerSample,
        double MedianMs, double MinMs, double P95Ms, double MaxMs, double MedianAllocatedBytes,
        long TotalAllocatedBytes, double MedianGen0, double MedianGen1, double MedianGen2,
        double OperationsPerSecond);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, bool ServerGc,
        long PeakWorkingSetBytes, long ManagedHeapBytes, int Games, int BangumiIds, int VndbIds, int YmgalIds,
        int PvnIds, int SteamIds);
}
