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
using GalgameManager.Services;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class UiInteractionHotPathBenchmark
{
    private const int FilterCount = 5;
    private const int CategoryCount = 5_000;

    [SetUp]
    public void SetUp()
    {
        if (Environment.GetEnvironmentVariable("POTATOVN_RUN_PERF_BENCHMARKS") != "1")
            Assert.Ignore("设置 POTATOVN_RUN_PERF_BENCHMARKS=1 后运行性能基准。");
    }

    [Test]
    public void ClearAllFilters_BeforeAfter()
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(service => service.ReadSettingAsync<bool>(KeyValues.KeepFilters, false, null, false))
            .ReturnsAsync(false);
        settings.Setup(service => service.RemoveSettingAsync(KeyValues.Filters, false))
            .Returns(Task.CompletedTask);
        Mock<IStaffService> staffService = new();
        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IGalgameCollectionService> galgameService = new();
        FilterService filterService = new(settings.Object, () => staffService.Object, () => categoryService.Object,
            () => sourceService.Object, () => galgameService.Object);

        int beforeNotifications = 0;
        int afterNotifications = 0;
        List<Sample> beforeSamples = [];
        List<Sample> afterSamples = [];

        void Prepare()
        {
            filterService.Filters.Clear();
            filterService.Filters.Add(new VirtualGameFilter());
            for (var i = 0; i < FilterCount; i++)
            {
                HomeViewModelFilter filter = new(new TagFilter($"tag{i}"), i, filterService, settings.Object, true);
                filterService.Filters.Add(filter.Filter);
            }
        }

        for (var i = 0; i < warmups + iterations; i++)
        {
            Prepare();
            int count = 0;
            Action handler = () => count++;
            filterService.OnFilterChanged += handler;
            Sample before = Measure(() =>
            {
                foreach (FilterBase filter in filterService.Filters.ToArray())
                {
                    if (filter is VirtualGameFilter) continue;
                    // 旧行为：逐项 RemoveFilter + ClearFilters 每次都会通知
                    filterService.RemoveFilter(filter);
                }
                filterService.ClearFilters();
                return count;
            });
            filterService.OnFilterChanged -= handler;
            if (i == 0) beforeNotifications = count;

            Prepare();
            count = 0;
            handler = () => count++;
            filterService.OnFilterChanged += handler;
            Sample after = Measure(() =>
            {
                filterService.RunBatch(() =>
                {
                    foreach (FilterBase filter in filterService.Filters.ToArray())
                    {
                        if (filter is VirtualGameFilter) continue;
                        filterService.RemoveFilter(filter);
                    }
                    filterService.ClearFilters();
                });
                return count;
            });
            filterService.OnFilterChanged -= handler;
            if (i == 0) afterNotifications = count;

            if (i < warmups) continue;
            beforeSamples.Add(before);
            afterSamples.Add(after);
        }

        BenchmarkSummary beforeSummary = Summarize("ClearAllFilters.Before", beforeSamples, iterations);
        BenchmarkSummary afterSummary = Summarize("ClearAllFilters.After", afterSamples, iterations);
        Report(beforeSummary);
        Report(afterSummary);
        ReportCompare(beforeSummary, afterSummary);
        TestContext.Progress.WriteLine(
            $"PERF_NOTIFICATIONS before={beforeNotifications} after={afterNotifications}");
    }

    [Test]
    public void CategorySearch_LiveVsCompiled()
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        List<Category> categories = CreateCategories();
        string[] queries = ["分类 123", "biaoqian", "Tag_001", "NoSuchCategory"];
        List<Sample> liveSamples = [];
        List<Sample> compiledSamples = [];

        for (var i = 0; i < warmups + iterations; i++)
        {
            Sample live = Measure(() =>
            {
                long checksum = 0;
                foreach (string query in queries)
                {
                    for (var j = 0; j < categories.Count; j++)
                        if (categories[j].ApplySearchKey(query)) checksum++;
                }
                return checksum;
            });
            Sample compiled = Measure(() =>
            {
                long checksum = 0;
                foreach (string query in queries)
                {
                    using SearchTextCache.CompiledQuery compiledQuery =
                        SearchTextCache.Instance.CompileQuery(query);
                    for (var j = 0; j < categories.Count; j++)
                        if (categories[j].ApplySearchKey(compiledQuery)) checksum++;
                }
                return checksum;
            });
            if (i < warmups) continue;
            liveSamples.Add(live);
            compiledSamples.Add(compiled);
        }

        BenchmarkSummary liveSummary = Summarize("CategorySearch.Live", liveSamples, iterations);
        BenchmarkSummary compiledSummary = Summarize("CategorySearch.Compiled", compiledSamples, iterations);
        Report(liveSummary);
        Report(compiledSummary);
        ReportCompare(liveSummary, compiledSummary);
    }

    private static List<Category> CreateCategories()
    {
        List<Category> categories = new(CategoryCount);
        for (var i = 0; i < CategoryCount; i++)
        {
            string name = (i % 4) switch
            {
                0 => $"分类 {i:D4}",
                1 => $"标签 Tag_{i:D4}",
                2 => $"Category {i:D4}",
                _ => $"タグ {i:D4}",
            };
            categories.Add(new Category(name));
        }
        return categories;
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

    private static BenchmarkSummary Summarize(string name, List<Sample> samples, int iterations)
    {
        double[] milliseconds = samples.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = samples.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        int p95Index = (int)Math.Ceiling(0.95 * milliseconds.Length) - 1;
        return new BenchmarkSummary(name, iterations, Median(milliseconds), milliseconds[0], milliseconds[p95Index],
            milliseconds[^1], Median(allocated));
    }

    private static void Report(BenchmarkSummary summary) =>
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");

    private static void ReportCompare(BenchmarkSummary before, BenchmarkSummary after)
    {
        double timeSpeedup = before.MedianMs / after.MedianMs;
        double allocRatio = before.MedianAllocatedBytes == 0
            ? 0
            : (double)before.MedianAllocatedBytes / after.MedianAllocatedBytes;
        TestContext.Progress.WriteLine(
            $"PERF_COMPARE before={before.Name} after={after.Name} " +
            $"time_speedup={timeSpeedup:F2}x alloc_ratio={allocRatio:F2}x");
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

    private static int ReadInt(string name, int fallback) =>
        int.TryParse(Environment.GetEnvironmentVariable(name), out int value) ? value : fallback;

    private sealed record Sample(double Milliseconds, long AllocatedBytes, int Gen0, int Gen1, int Gen2);

    private sealed record BenchmarkSummary(string Name, int Iterations, double MedianMs, double MinMs,
        double P95Ms, double MaxMs, double MedianAllocatedBytes);
}
