using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Text.Json;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class StaticJsonDataHotPathBenchmark
{
    private const string ProducerFile = @"Assets\Data\producers.json.gz";
    private const string TagDbFile = @"Assets\Data\vndb-tags-latest.json.gz";
    private const string TagTranslationFile = @"Assets\Data\vndb-tags-translation.json.gz";

    [SetUp]
    public void SetUp()
    {
        if (Environment.GetEnvironmentVariable("POTATOVN_RUN_PERF_BENCHMARKS") != "1")
            Assert.Ignore("设置 POTATOVN_RUN_PERF_BENCHMARKS=1 后运行性能基准。");
    }

    [Test]
    public void Producers_LegacyJToken()
    {
        RunScenario("Producers.LegacyJToken", () => LoadProducersLegacy());
        MeasureResident("Producers.LegacyJToken", () => LoadProducersLegacy());
    }

    [Test]
    public void Tags_LegacyJToken()
    {
        RunScenario("Tags.LegacyJToken.NoTranslation", () => LoadTagsLegacy(translate: false));
        RunScenario("Tags.LegacyJToken.Translation", () => LoadTagsLegacy(translate: true));
        MeasureResident("Tags.LegacyJToken.NoTranslation", () => LoadTagsLegacy(translate: false));
        MeasureResident("Tags.LegacyJToken.Translation", () => LoadTagsLegacy(translate: true));
    }

    [Test]
    public void Producers_Streaming()
    {
        RunScenario("Producers.Streaming", () => ProducerDataHelper.LoadFromPath(ProducerFile));
        MeasureResident("Producers.Streaming", () => ProducerDataHelper.LoadFromPath(ProducerFile));
    }

    [Test]
    public void Tags_Streaming()
    {
        RunScenario("Tags.Streaming.NoTranslation", () => VndbTagDbLoader.Load(translate: false)!);
        RunScenario("Tags.Streaming.Translation", () => VndbTagDbLoader.Load(translate: true)!);
        MeasureResident("Tags.Streaming.NoTranslation", () => VndbTagDbLoader.Load(translate: false)!);
        MeasureResident("Tags.Streaming.Translation", () => VndbTagDbLoader.Load(translate: true)!);
    }

    private static void RunScenario(string name, Func<object> load)
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        for (var i = 0; i < warmups; i++)
            load();

        List<Sample> samples = new(iterations);
        for (var i = 0; i < iterations; i++)
            samples.Add(Measure(load));
        double[] milliseconds = samples.Select(sample => sample.Milliseconds).OrderBy(value => value).ToArray();
        long[] allocated = samples.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        int p95Index = (int)Math.Ceiling(0.95 * milliseconds.Length) - 1;
        BenchmarkSummary summary = new(name, iterations, Median(milliseconds), milliseconds[0],
            milliseconds[p95Index], milliseconds[^1], Median(allocated));
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private static Sample Measure(Func<object> load)
    {
        long timestamp = Stopwatch.GetTimestamp();
        long allocatedBefore = GC.GetTotalAllocatedBytes(true);
        int gen0 = GC.CollectionCount(0);
        int gen1 = GC.CollectionCount(1);
        int gen2 = GC.CollectionCount(2);
        object result = load();
        GC.KeepAlive(result);
        return new Sample(Stopwatch.GetElapsedTime(timestamp).TotalMilliseconds,
            GC.GetTotalAllocatedBytes(true) - allocatedBefore,
            GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1, GC.CollectionCount(2) - gen2);
    }

    private static void MeasureResident(string name, Func<object> load)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetTotalMemory(true);
        object result = load();
        long after = GC.GetTotalMemory(true);
        GC.KeepAlive(result);
        TestContext.Progress.WriteLine(
            $"PERF_RESIDENT {JsonSerializer.Serialize(new ResidentSummary(name, after - before))}");
    }

    private static (List<Producer> Producers, Dictionary<string, Producer?> ByName) LoadProducersLegacy()
    {
        List<Producer> producers = [];
        Dictionary<string, Producer?> byNormalizedName = new(StringComparer.OrdinalIgnoreCase);
        JToken? json = GzipJsonFile.Parse(ProducerFile);
        if (json is null) return (producers, byNormalizedName);

        List<JToken> producersJson = json.ToObject<List<JToken>>()!;
        foreach (JToken dev in producersJson)
        {
            if (string.IsNullOrEmpty(dev["name"]!.ToString())) continue;
            List<string> aliases = (ReadString(dev, "alias") ?? string.Empty)
                .Split('\n')
                .Select(alias => alias.Trim())
                .Where(alias => alias.Length > 0 && !IsNullLiteral(alias))
                .ToList();
            Producer producer = new(
                dev["id"]!.ToString(),
                dev["name"]!.ToString(),
                ReadString(dev, "latin") ?? string.Empty,
                aliases,
                ReadString(dev, "website") ?? string.Empty,
                ReadString(dev, "description") ?? string.Empty);
            producers.Add(producer);
            foreach (string producerName in producer.Names)
            {
                string? normalized = NormalizeName(producerName);
                if (normalized is null) continue;
                if (byNormalizedName.TryGetValue(normalized, out Producer? existing))
                {
                    if (existing is not null && !string.Equals(existing.Id, producer.Id, StringComparison.Ordinal))
                        byNormalizedName[normalized] = null;
                }
                else
                {
                    byNormalizedName[normalized] = producer;
                }
            }
        }
        return (producers, byNormalizedName);
    }

    private static Dictionary<int, JToken> LoadTagsLegacy(bool translate)
    {
        Dictionary<int, JToken> tagDb = new();
        JToken? json = GzipJsonFile.Parse(TagDbFile);
        if (json is null) return tagDb;
        List<JToken> tags = json.ToObject<List<JToken>>()!;
        foreach (JToken tag in tags)
            tagDb.Add(int.Parse(tag["id"]!.ToString()), tag);

        if (translate)
        {
            JToken? translationJson = GzipJsonFile.Parse(TagTranslationFile);
            if (translationJson is not null)
            {
                try
                {
                    foreach (JToken tag in tagDb.Values)
                    {
                        string? originalName = tag["name"]?.ToString();
                        if (originalName != null && translationJson[originalName] != null)
                            tag["name"] = translationJson[originalName]!.ToString();
                    }
                }
                catch (Exception)
                {
                    // 与原实现一致：翻译失败不影响基础标签库
                }
            }
        }

        return tagDb;
    }

    private static string? ReadString(JToken token, string property)
    {
        string? value = token[property]?.ToString();
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return IsNullLiteral(value) ? null : value;
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().Normalize(System.Text.NormalizationForm.FormKC);
        return IsNullLiteral(normalized) ? null : normalized;
    }

    private static bool IsNullLiteral(string value) =>
        string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);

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

    private sealed record ResidentSummary(string Name, long ResidentBytes);
}
