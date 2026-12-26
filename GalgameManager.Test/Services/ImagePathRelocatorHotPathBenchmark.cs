using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using LiteDB;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class ImagePathRelocatorHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int CharactersPerGame = 20;
    private const int StaffCount = 5_000;
    private const int CategoryCount = 300;
    private const int PluginCount = 100;
    private const int SkipIterationsPerSample = 40_000;

    private string _root = null!;
    private string _dataRoot = null!;
    private string _dbPath = null!;

    [SetUp]
    public void SetUp()
    {
        if (Environment.GetEnvironmentVariable("POTATOVN_RUN_PERF_BENCHMARKS") != "1")
            Assert.Ignore("设置 POTATOVN_RUN_PERF_BENCHMARKS=1 后运行性能基准。");

        _root = Path.Combine(TestEnvironmentSetup.Root,
            $"{nameof(ImagePathRelocatorHotPathBenchmark)}-{Guid.NewGuid():N}");
        _dataRoot = Path.Combine(_root, "UserData");
        Directory.CreateDirectory(_dataRoot);
        _dbPath = Path.Combine(_dataRoot, LocalSettingsService.DatabaseFileName);
        LiteDbMapper.Initialize();
        SeedDatabase();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Test]
    public void RelocateAndSkipHotPath()
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        using LiteDatabase db = new(_dbPath);
        ImagePathRelocationState completedState = ImagePathRelocator.CreateCompletedState(_dataRoot);

        MeasureScenario("ImagePathRelocator.Relocate.FullScan", warmups, iterations, () =>
        {
            return ImagePathRelocator.Relocate(db, _dataRoot) ? 1 : 0;
        }, 1);

        MeasureScenario("ImagePathRelocator.RelocateIfNeeded.Skip", warmups, iterations, () =>
        {
            long checksum = 0;
            for (var i = 0; i < SkipIterationsPerSample; i++)
            {
                bool relocated = ImagePathRelocator.RelocateIfNeededAsync(
                    _dataRoot, completedState, restoreMarkerPending: false,
                    () => Task.FromResult(false), _ => Task.CompletedTask).GetAwaiter().GetResult();
                if (relocated) checksum++;
            }
            return checksum;
        }, SkipIterationsPerSample);

        MeasureScenario("ImagePathRelocator.ColdReadAllCollections", warmups, iterations, () =>
        {
            long count = 0;
            count += db.GetCollection<Galgame>("galgame").FindAll().Count();
            count += db.GetCollection<Staff>("staff").FindAll().Count();
            count += db.GetCollection<Category>("category").FindAll().Count();
            count += db.GetCollection<BsonDocument>("plugin").FindAll().Count();
            return count;
        }, 1);

        ReportEnvironment();
    }

    private void SeedDatabase()
    {
        using LiteDatabase db = new(_dbPath);
        List<Galgame> games = new(GameCount);
        for (var i = 0; i < GameCount; i++)
        {
            Galgame game = new($"Benchmark Game {i:D4}") { Uuid = DeterministicGuid(i + 1) };
            game.ImagePath.ForceSet($"Images/covers/cover_{i:D4}.jpg");
            game.HeaderImagePath.ForceSet($"Images/headers/header_{i:D4}.png");
            for (var j = 0; j < CharactersPerGame; j++)
            {
                game.Characters.Add(new GalgameCharacter
                {
                    Name = $"Character {j:D2}",
                    ImagePath = $"Images/characters/{i:D4}_{j:D2}.png",
                    PreviewImagePath = $"Images/characters/{i:D4}_{j:D2}_preview.png",
                });
            }
            games.Add(game);
        }
        db.GetCollection<Galgame>("galgame").InsertBulk(games);

        List<Staff> staffs = new(StaffCount);
        for (var i = 0; i < StaffCount; i++)
        {
            staffs.Add(new Staff
            {
                JapaneseName = $"Staff {i:D4}",
                ImagePath = $"Images/staff/staff_{i:D4}.jpg",
            });
        }
        db.GetCollection<Staff>("staff").InsertBulk(staffs);

        List<Category> categories = new(CategoryCount);
        for (var i = 0; i < CategoryCount; i++)
        {
            categories.Add(new Category($"Category {i:D3}")
            {
                ImagePath = $"Images/categories/category_{i:D3}.jpg",
            });
        }
        db.GetCollection<Category>("category").InsertBulk(categories);

        List<BsonDocument> plugins = new(PluginCount);
        for (var i = 0; i < PluginCount; i++)
        {
            plugins.Add(new BsonDocument
            {
                ["_id"] = DeterministicGuid(100_000 + i),
                ["Path"] = $"Plugins/StorePlugin/plugin_{i:D3}",
                ["LogoPath"] = $"Images/plugins/plugin_{i:D3}.png",
                ["IsDevMode"] = false,
            });
        }
        db.GetCollection<BsonDocument>("plugin").InsertBulk(plugins);
    }

    private static void MeasureScenario(string name, int warmups, int iterations, Func<long> action,
        long operationsPerSample)
    {
        for (var i = 0; i < warmups; i++)
            action();

        List<Sample> samples = new(iterations);
        for (var i = 0; i < iterations; i++)
            samples.Add(Measure(action));
        Report(name, samples, operationsPerSample, iterations);
    }

    private static Sample Measure(Func<long> action)
    {
        long timestamp = Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetTotalAllocatedBytes(true);
        long checksum = action();
        GC.KeepAlive(checksum);
        return new Sample(Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds,
            GC.GetTotalAllocatedBytes(true) - allocatedBefore);
    }

    private static void Report(string name, IEnumerable<Sample> samples, long operationsPerSample, int iterations)
    {
        List<Sample> list = samples.ToList();
        double[] milliseconds = list.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = list.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        double medianMs = Median(milliseconds);
        BenchmarkSummary summary = new(name, iterations, operationsPerSample, medianMs, milliseconds[0],
            milliseconds[^1], Median(allocated), allocated.Sum(), operationsPerSample * 1_000 / medianMs);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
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

    private static void ReportEnvironment()
    {
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GameCount, CharactersPerGame, StaffCount, CategoryCount, PluginCount);
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private static Guid DeterministicGuid(int seed) =>
        Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

    private sealed record Sample(double Milliseconds, long AllocatedBytes);

    private sealed record BenchmarkSummary(string Name, int Iterations, long OperationsPerSample,
        double MedianMs, double MinMs, double MaxMs, double MedianAllocatedBytes, long TotalAllocatedBytes,
        double OperationsPerSecond);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, int GameCount,
        int CharactersPerGame, int StaffCount, int CategoryCount, int PluginCount);
}
