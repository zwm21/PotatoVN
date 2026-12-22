using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using GalgameManager.Contracts.Phrase;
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
public class StaffHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int StaffCount = 5_000;
    private const int StaffGamesPerStaff = 4;
    private const int GameLookupCount = 500;
    private const int StaffLookupCount = 1_000;
    private const int MergeStaffCount = 60;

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
    public async Task StaffQueries_AndRelationMerge()
    {
        string databasePath = Path.Combine(_testDir, "staff-benchmark.db");
        List<Galgame> games = CreateGames();
        List<Staff> staffs = CreateStaffs(games);
        using (LiteDatabase database = new(databasePath))
        {
            List<BsonDocument> gameDocuments = games
                .Select(game => ManagedPathHelper.ToStorageDocument(game, AppStoragePaths.LocalDataPath))
                .ToList();
            List<BsonDocument> staffDocuments = staffs
                .Select(staff => ManagedPathHelper.ToStorageDocument(staff, AppStoragePaths.LocalDataPath))
                .ToList();
            database.GetCollection<BsonDocument>("galgame").Upsert(gameDocuments);
            database.GetCollection<BsonDocument>("staff").Upsert(staffDocuments);
        }

        using LiteDatabase benchmarkDatabase = new(databasePath);
        FakeLocalSettingsService settings = new(benchmarkDatabase, _testDir);
        await settings.SaveSettingAsync(KeyValues.DataStatus, new LocalSettingStatus
        {
            ImportStaff = true,
        }, true);
        Dictionary<Guid, Galgame> gameIndex = games.ToDictionary(game => game.Uuid);
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(service => service.Galgames)
            .Returns(new ObservableCollection<Galgame>(games));
        gameService.Setup(service => service.GetGalgameFromUuid(It.IsAny<Guid?>()))
            .Returns((Guid? id) => id is null ? null : gameIndex.GetValueOrDefault(id.Value));
        gameService.SetupGet(service => service.PhraserList)
            .Returns(new Dictionary<int, IGalInfoPhraser>());
        Mock<IBgTaskService> bgTaskService = new();
        Mock<IInfoService> infoService = new();
        StaffService service = new(gameService.Object, bgTaskService.Object, settings, infoService.Object);
        await service.InitAsync();

        Galgame[] gameLookups = Enumerable.Range(0, GameLookupCount)
            .Select(index => games[(index * 37) % GameCount]).ToArray();
        StaffIdentifier[] staffLookups = Enumerable.Range(0, StaffLookupCount)
            .Select(index => CreateLookupIdentifier(staffs, index)).ToArray();
        Assert.That(service.GetStaffs(), Has.Count.EqualTo(StaffCount));
        Assert.That(gameLookups.All(game => service.GetStaffs(game).Count > 0), Is.True);
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);

        RunGameLookups(service, gameLookups);
        RunStaffLookups(service, staffLookups);
        RunMerge();
        for (var i = 1; i < warmups; i++)
        {
            RunGameLookups(service, gameLookups);
            RunStaffLookups(service, staffLookups);
            RunMerge();
        }

        List<Sample> gameSamples = [];
        List<Sample> staffSamples = [];
        List<Sample> mergeSamples = [];
        for (var i = 0; i < iterations; i++)
        {
            gameSamples.Add(Measure(() => RunGameLookups(service, gameLookups)));
            staffSamples.Add(Measure(() => RunStaffLookups(service, staffLookups)));
            mergeSamples.Add(Measure(RunMerge));
        }

        Report("Staff.GetStaffs.Game.500", gameSamples, GameLookupCount);
        Report("Staff.GetStaff.Identifier.1000", staffSamples, StaffLookupCount);
        Report("Staff.MergeRelations.60", mergeSamples);
        ReportEnvironment(games.Count, staffs.Count, staffs.Sum(staff => staff.Games.Count));
    }

    private static List<Galgame> CreateGames()
    {
        List<Galgame> games = [];
        for (var i = 0; i < GameCount; i++)
        {
            games.Add(new Galgame($"Game {i:D4}")
            {
                Uuid = DeterministicGuid(1_000_000 + i),
            });
        }
        return games;
    }

    private static List<Staff> CreateStaffs(List<Galgame> games)
    {
        List<Staff> staffs = [];
        for (var i = 0; i < StaffCount; i++)
        {
            Staff staff = new()
            {
                Id = DeterministicGuid(4_000_000 + i),
                JapaneseName = $"Staff {i:D4}",
                EnglishName = $"English {i:D4}",
                ChineseName = $"中文 {i:D4}",
            };
            staff.Ids[(int)RssType.Bangumi] = $"bgm-{i:D4}";
            staff.Ids[(int)RssType.Vndb] = $"vndb-{i:D4}";
            for (var j = 0; j < StaffGamesPerStaff; j++)
            {
                Galgame game = games[(i * StaffGamesPerStaff + j) % GameCount];
                staff.Games.Add(new StaffGame
                {
                    Game = game,
                    Relation = [j % 2 == 0 ? Career.Painter : Career.Writer],
                });
            }
            staffs.Add(staff);
        }
        return staffs;
    }

    private static StaffIdentifier CreateLookupIdentifier(IReadOnlyList<Staff> staffs, int index)
    {
        Staff staff = staffs[(index * 17) % StaffCount];
        StaffIdentifier identifier = new();
        switch (index % 3)
        {
            case 0:
                identifier.Ids[(int)RssType.Bangumi] = staff.Ids[(int)RssType.Bangumi];
                break;
            case 1:
                identifier.JapaneseName = staff.JapaneseName;
                break;
            default:
                identifier.JapaneseName = $"Missing {index:D4}";
                break;
        }
        return identifier;
    }

    private static void RunGameLookups(StaffService service, IEnumerable<Galgame> games)
    {
        var count = 0;
        foreach (Galgame game in games)
            count += service.GetStaffs(game).Count;
        GC.KeepAlive(count);
    }

    private static void RunStaffLookups(StaffService service, IEnumerable<StaffIdentifier> identifiers)
    {
        var count = 0;
        foreach (StaffIdentifier identifier in identifiers)
        {
            if (service.GetStaff(identifier) is not null) count++;
        }
        GC.KeepAlive(count);
    }

    private static void RunMerge()
    {
        Career[] careers = [Career.Writer, Career.Painter, Career.Seiyu];
        Career[] relations = [Career.Producer, Career.Programmer, Career.Musician];
        List<StaffRelation> staffs = [];
        for (var i = 0; i < MergeStaffCount; i++)
        {
            int group = i / 3;
            StaffRelation staff = new()
            {
                JapaneseName = $"Merge {group:D2}",
                Career = [careers[i % 3]],
                Relation = [relations[(i + 1) % 3]],
            };
            staffs.Add(staff);
        }
        StaffService.MergeStaffRelations(staffs);
        GC.KeepAlive(staffs);
    }

    private static Guid DeterministicGuid(int seed) =>
        Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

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
        return values.Length % 2 == 1 ? values[middle] : (values[middle - 1] + values[middle]) / 2;
    }

    private static void ReportEnvironment(int games, int staffs, int staffGames)
    {
        using Process process = Process.GetCurrentProcess();
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GCSettings.IsServerGC, process.PeakWorkingSet64, GC.GetTotalMemory(true),
            games, staffs, staffGames);
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private readonly record struct SampleStart(long Timestamp, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record BenchmarkSummary(string Name, int Iterations, long OperationsPerSample,
        double MedianMs, double MinMs, double P95Ms, double MaxMs, double MedianAllocatedBytes,
        long TotalAllocatedBytes, double MedianGen0, double MedianGen1, double MedianGen2,
        double OperationsPerSecond);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, bool ServerGc,
        long PeakWorkingSetBytes, long ManagedHeapBytes, int Games, int Staffs, int StaffGames);
}
