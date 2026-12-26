using System.Buffers;
using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class ManagedPathHelperHotPathBenchmark
{
    private const int GameCount = 2_000;
    private const int CharactersPerGame = 20;
    private const int HydratedPathCount = 40_000;

    private static readonly SearchValues<char> BenchmarkInvalidFileNameChars =
        SearchValues.Create(Path.GetInvalidFileNameChars());

    private string _dataRoot = null!;
    private List<Galgame> _games = null!;
    private string[] _relativePaths = null!;

    [SetUp]
    public void SetUp()
    {
        if (Environment.GetEnvironmentVariable("POTATOVN_RUN_PERF_BENCHMARKS") != "1")
            Assert.Ignore("设置 POTATOVN_RUN_PERF_BENCHMARKS=1 后运行性能基准。");

        _dataRoot = Path.Combine(TestEnvironmentSetup.Root,
            $"{nameof(ManagedPathHelperHotPathBenchmark)}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_dataRoot);
        Assert.That(AppStoragePaths.LocalDataPath, Does.StartWith(TestEnvironmentSetup.Root));
        LiteDbMapper.Initialize();
        _games = CreateGames();
        _relativePaths = CreateRelativePaths();
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, recursive: true);
    }

    [Test]
    public void HydrateAndNormalizePaths()
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);

        // 首次水合把相对路径解析为绝对路径，后续样本测量稳态绝对路径解析
        foreach (Galgame game in _games)
            ManagedPathHelper.HydrateGalgame(game, _dataRoot);

        MeasureScenario("ManagedPathHelper.HydrateGalgame", warmups, iterations, () =>
        {
            long checksum = 0;
            for (var i = 0; i < _games.Count; i++)
            {
                Galgame game = _games[i];
                ManagedPathHelper.HydrateGalgame(game, _dataRoot);
                checksum += game.ImagePath.Value?.Length ?? 0;
            }
            return checksum;
        }, GameCount);

        MeasureScenario("ManagedPathHelper.ToStorageDocument", warmups, iterations, () =>
        {
            long checksum = 0;
            for (var i = 0; i < _games.Count; i++)
            {
                var document = ManagedPathHelper.ToStorageDocument(_games[i], _dataRoot);
                checksum += document["ImagePath"].AsDocument["Value"].AsString?.Length ?? 0;
            }
            return checksum;
        }, GameCount);

        MeasureScenario("ManagedPathHelper.ResolveOrRelocateManagedPath", warmups, iterations, () =>
        {
            long checksum = 0;
            for (var i = 0; i < _relativePaths.Length; i++)
            {
                string? resolved = ManagedPathHelper.ResolveOrRelocateManagedPath(_relativePaths[i], _dataRoot);
                checksum += resolved?.Length ?? 0;
            }
            return checksum;
        }, _relativePaths.Length);

        string[] hydratedPaths = CreateHydratedPaths(_games);
        MeasureScenario("ManagedPathHelper.ResolveOrRelocateManagedPath.HydratedAbsolute.Legacy", warmups,
            iterations, () =>
            {
                long checksum = 0;
                for (var i = 0; i < hydratedPaths.Length; i++)
                    checksum += ResolveHydratedLegacy(hydratedPaths[i], _dataRoot).Length;
                return checksum;
            }, hydratedPaths.Length);

        MeasureScenario("ManagedPathHelper.ResolveOrRelocateManagedPath.HydratedAbsolute.FastPath", warmups,
            iterations, () =>
            {
                long checksum = 0;
                for (var i = 0; i < hydratedPaths.Length; i++)
                    checksum += ManagedPathHelper.ResolveOrRelocateManagedPath(hydratedPaths[i], _dataRoot)?.Length ?? 0;
                return checksum;
            }, hydratedPaths.Length);

        ReportEnvironment();
    }

    private static string[] CreateHydratedPaths(List<Galgame> games)
    {
        string[] paths = new string[HydratedPathCount];
        for (var i = 0; i < paths.Length; i++)
        {
            Galgame game = games[i / CharactersPerGame];
            GalgameCharacter character = game.Characters[i % CharactersPerGame];
            paths[i] = (i & 1) == 0 ? character.ImagePath! : character.PreviewImagePath!;
        }
        return paths;
    }

    private static string ResolveHydratedLegacy(string path, string dataRoot)
    {
        string? fullRoot = TryGetFullRootLegacy(dataRoot);
        if (fullRoot is null) return path;
        try
        {
            string full = Path.GetFullPath(path);
            if (!IsWithinRootLegacy(fullRoot, full)) return path;
            string currentRelative = Path.GetRelativePath(fullRoot, full).Replace('\\', '/');
            if (!TryNormalizeManagedRelativeLegacy(currentRelative, out string? managed)) return path;
            string resolved = Path.GetFullPath(Path.Combine(fullRoot,
                managed!.Replace('/', Path.DirectorySeparatorChar)));
            return IsWithinRootLegacy(fullRoot, resolved) ? resolved : path;
        }
        catch (Exception)
        {
            return path;
        }
    }

    private static string? TryGetFullRootLegacy(string dataRoot)
    {
        try
        {
            return Path.GetFullPath(dataRoot);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool IsWithinRootLegacy(string root, string fullPath)
    {
        string relative = Path.GetRelativePath(root, fullPath);
        return relative != "." && relative != ".." &&
               !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
               !Path.IsPathRooted(relative);
    }

    private static bool TryNormalizeManagedRelativeLegacy(string path, out string? relative)
    {
        relative = null;
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathRooted(path)) return false;
        string normalized = path.Replace('\\', '/');
        string[] segments = normalized.Split('/');
        if (segments.Length < 2 ||
            !(segments[0].Equals("Images", StringComparison.OrdinalIgnoreCase) ||
              segments[0].Equals("Plugins", StringComparison.OrdinalIgnoreCase)))
            return false;
        for (var i = 0; i < segments.Length; i++)
        {
            string segment = segments[i];
            if (string.IsNullOrEmpty(segment) || segment is "." or "..") return false;
            if (segment.EndsWith(' ') || segment.EndsWith('.')) return false;
            if (segment.AsSpan().ContainsAny(BenchmarkInvalidFileNameChars)) return false;
            if (IsReservedNameLegacy(segment)) return false;
        }
        segments[0] = string.Equals(segments[0], "Images", StringComparison.OrdinalIgnoreCase)
            ? "Images"
            : "Plugins";
        relative = string.Join('/', segments);
        return true;
    }

    private static bool IsReservedNameLegacy(string segment)
    {
        int dot = segment.IndexOf('.');
        string stem = dot >= 0 ? segment[..dot] : segment;
        return stem.Equals("CON", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("PRN", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("AUX", StringComparison.OrdinalIgnoreCase) ||
               stem.Equals("NUL", StringComparison.OrdinalIgnoreCase) ||
               (stem.Length == 4 &&
                (stem.StartsWith("COM", StringComparison.OrdinalIgnoreCase) ||
                 stem.StartsWith("LPT", StringComparison.OrdinalIgnoreCase)) &&
                stem[3] is >= '1' and <= '9');
    }

    private List<Galgame> CreateGames()
    {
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
        return games;
    }

    private static string[] CreateRelativePaths()
    {
        string[] paths = new string[GameCount * CharactersPerGame];
        for (var i = 0; i < GameCount; i++)
        {
            for (var j = 0; j < CharactersPerGame; j++)
            {
                int index = i * CharactersPerGame + j;
                paths[index] = (index % 2) switch
                {
                    0 => $"Images/characters/{i:D4}_{j:D2}.png",
                    _ => $"Plugins/StorePlugin/asset_{i:D4}_{j:D2}.png",
                };
            }
        }
        return paths;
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
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        long checksum = action();
        GC.KeepAlive(checksum);
        return new Sample(Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds,
            GC.GetTotalAllocatedBytes(true) - allocatedBefore,
            GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2);
    }

    private static void Report(string name, IEnumerable<Sample> samples, long operationsPerSample,
        int iterations)
    {
        BenchmarkSummary summary = Summarize(name, samples, operationsPerSample, iterations);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private static BenchmarkSummary Summarize(string name, IEnumerable<Sample> samples, long operationsPerSample,
        int iterations)
    {
        List<Sample> list = samples.ToList();
        double[] milliseconds = list.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = list.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        int p95Index = (int)Math.Ceiling(0.95 * milliseconds.Length) - 1;
        double medianMs = Median(milliseconds);
        return new BenchmarkSummary(name, iterations, operationsPerSample, medianMs, milliseconds[0],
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

    private static void ReportEnvironment()
    {
        using Process process = Process.GetCurrentProcess();
        EnvironmentInfo info = new(RuntimeInformation.FrameworkDescription, RuntimeInformation.OSDescription,
            Environment.ProcessorCount, GCSettings.IsServerGC, process.PeakWorkingSet64, GC.GetTotalMemory(true),
            GameCount, CharactersPerGame);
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
        long PeakWorkingSetBytes, long ManagedHeapBytes, int GameCount, int CharactersPerGame);
}
