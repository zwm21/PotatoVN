using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using GalgameManager.Core.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using Microsoft.Extensions.Options;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class LocalSettingsHotPathBenchmark
{
    private const int ReadsPerSample = 1_000;

    private string _testDir = null!;
    private LocalSettingsService _service = null!;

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
        Mock<IFileService> fileService = new();
        _service = new LocalSettingsService(fileService.Object, Options.Create(new LocalSettingsOptions()),
            registerLifecycle: false, settingsFolderPath: Path.Combine(_testDir, "Settings"));
        _service.InitSettingDatabase();
        _service.SaveSettingAsync(KeyValues.AutoCategory, true).GetAwaiter().GetResult();
        _service.SaveSettingAsync(KeyValues.MinPlayTimeRecordThreshold, 5).GetAwaiter().GetResult();
        _service.SaveSettingAsync(KeyValues.PrimarySortKey, SortKeys.Name).GetAwaiter().GetResult();
        _service.SaveSettingAsync(KeyValues.RegexPattern, @"^test.*pattern$").GetAwaiter().GetResult();
        _service.SaveSettingAsync(KeyValues.GameFilterClickCnt, new Dictionary<string, int>
        {
            ["Developer 000"] = 3,
            ["Tag_002"] = 2,
            ["Status 1"] = 1,
        }).GetAwaiter().GetResult();
    }

    [TearDown]
    public void TearDown()
    {
        _service?.DisposeSettingDatabase();
        if (Directory.Exists(_testDir)) Directory.Delete(_testDir, recursive: true);
    }

    [Test]
    public void ReadSetting_PortableSmallValues()
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);

        MeasureScenario("LocalSettings.Read.Bool", warmups, iterations, () =>
        {
            long matched = 0;
            for (var i = 0; i < ReadsPerSample; i++)
                if (_service.ReadSettingAsync<bool>(KeyValues.AutoCategory).Result) matched++;
            return matched;
        }, ReadsPerSample);

        MeasureScenario("LocalSettings.Read.Int", warmups, iterations, () =>
        {
            long sum = 0;
            for (var i = 0; i < ReadsPerSample; i++)
                sum += _service.ReadSettingAsync<int>(KeyValues.MinPlayTimeRecordThreshold).Result;
            return sum;
        }, 5L * ReadsPerSample);

        MeasureScenario("LocalSettings.Read.Enum", warmups, iterations, () =>
        {
            long sum = 0;
            for (var i = 0; i < ReadsPerSample; i++)
                sum += (int)_service.ReadSettingAsync<SortKeys>(KeyValues.PrimarySortKey).Result;
            return sum;
        }, (long)(int)SortKeys.Name * ReadsPerSample);

        const string pattern = @"^test.*pattern$";
        MeasureScenario("LocalSettings.Read.String", warmups, iterations, () =>
        {
            long sum = 0;
            for (var i = 0; i < ReadsPerSample; i++)
                sum += _service.ReadSettingAsync<string>(KeyValues.RegexPattern).Result?.Length ?? 0;
            return sum;
        }, (long)pattern.Length * ReadsPerSample);

        MeasureScenario("LocalSettings.Read.Dictionary", warmups, iterations, () =>
        {
            long sum = 0;
            for (var i = 0; i < ReadsPerSample; i++)
                sum += _service.ReadSettingAsync<Dictionary<string, int>>(KeyValues.GameFilterClickCnt).Result?.Count ?? 0;
            return sum;
        }, 3L * ReadsPerSample);

        MeasureScenario("LocalSettings.Read.Missing", warmups, iterations, () =>
        {
            long matched = 0;
            for (var i = 0; i < ReadsPerSample; i++)
                if (_service.ReadSettingAsync<bool>(KeyValues.SearchChildFolder).Result) matched++;
            return matched;
        }, ReadsPerSample);
        ReportEnvironment();
    }

    private static void MeasureScenario(string name, int warmups, int iterations, Func<long> action,
        long expectedChecksum)
    {
        Assert.That(action(), Is.EqualTo(expectedChecksum), $"{name} checksum mismatch");
        for (var i = 0; i < warmups; i++)
            action();

        List<Sample> samples = new(iterations);
        for (var i = 0; i < iterations; i++)
            samples.Add(Measure(action));
        Report(name, samples, ReadsPerSample, iterations);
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
            ReadsPerSample);
        TestContext.Progress.WriteLine($"PERF_ENV {JsonSerializer.Serialize(info)}");
    }

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record BenchmarkSummary(string Name, int Iterations, long OperationsPerSample,
        double MedianMs, double MinMs, double P95Ms, double MaxMs, double MedianAllocatedBytes,
        long TotalAllocatedBytes, double MedianGen0, double MedianGen1, double MedianGen2,
        double OperationsPerSecond);

    private sealed record EnvironmentInfo(string Framework, string Os, int ProcessorCount, bool ServerGc,
        long PeakWorkingSetBytes, long ManagedHeapBytes, int ReadsPerSample);
}
