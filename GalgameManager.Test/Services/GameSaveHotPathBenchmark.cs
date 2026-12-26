using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Core.Contracts.Services;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using Moq;
using Newtonsoft.Json;
using JsonSerializer = System.Text.Json.JsonSerializer;

namespace GalgameManager.Test.Services;

[TestFixture]
[Category("Performance")]
[NonParallelizable]
public class GameSaveHotPathBenchmark : ServiceTestBase
{
    private const int CharactersPerGame = 20;

    [SetUp]
    public void SetUp()
    {
        if (Environment.GetEnvironmentVariable("POTATOVN_RUN_PERF_BENCHMARKS") != "1")
            Assert.Ignore("设置 POTATOVN_RUN_PERF_BENCHMARKS=1 后运行性能基准。");
    }

    [Test]
    public async Task SaveGalgameAsync_NoMetaBackup()
    {
        await RunScenarioAsync("SaveGalgameAsync.NoMetaBackup", saveMetaBackup: false);
    }

    [Test]
    public async Task SaveGalgameAsync_WithMetaBackup()
    {
        await RunScenarioAsync("SaveGalgameAsync.WithMetaBackup", saveMetaBackup: true);
    }

    [Test]
    public void SyncBreakdown_BuildDocumentAndDeepClone()
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        Galgame game = CreateBenchmarkGame(CreateDir("breakdown-images"));
        RunSyncScenario("SaveGalgameAsync.ToStorageDocument", warmups, iterations,
            () => ManagedPathHelper.ToStorageDocument(game, AppStoragePaths.LocalDataPath));
        RunSyncScenario("SaveGalgameAsync.DeepClone", warmups, iterations, () => game.DeepClone());
        RunSyncScenario("SaveGalgameAsync.CreateMetaSnapshot", warmups, iterations,
            () => LocalFolderSourceService.CreateMetaSnapshot(game));
    }

    private static void RunSyncScenario(string name, int warmups, int iterations, Func<object> action)
    {
        for (var i = 0; i < warmups; i++)
            action();
        List<Sample> samples = new(iterations);
        for (var i = 0; i < iterations; i++)
        {
            long allocatedBefore = GC.GetTotalAllocatedBytes(true);
            long start = Stopwatch.GetTimestamp();
            object result = action();
            double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            long allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
            GC.KeepAlive(result);
            samples.Add(new Sample(elapsed, elapsed, allocated));
        }
        double[] syncValues = samples.Select(sample => sample.SyncMs).OrderBy(value => value).ToArray();
        long[] allocatedValues = samples.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        BenchmarkSummary summary = new(name, iterations, Median(syncValues), Median(syncValues),
            Median(allocatedValues), syncValues[0], syncValues[^1]);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private async Task RunScenarioAsync(string name, bool saveMetaBackup)
    {
        int warmups = ReadInt("POTATOVN_PERF_WARMUP", 5);
        int iterations = ReadInt("POTATOVN_PERF_ITERATIONS", 9);
        SynchronousFileService fileService = new();
        LocalFolderSourceService sourceService = new(InfoService.Object, fileService);
        SourceServiceFactory.SetResolverForTest(type =>
            type == GalgameSourceType.LocalFolder ? sourceService : null);

        Mock<IJumpListService> jumpListService = new();
        jumpListService.Setup(service => service.CheckJumpListAsync(It.IsAny<IList<Galgame>>()))
            .Returns(Task.CompletedTask);
        Mock<IGalgameSourceCollectionService> sourceCollectionService = new();
        sourceCollectionService.Setup(service =>
                service.MoveOutNoOperate(It.IsAny<GalgameAndPath>(), It.IsAny<bool>()))
            .Returns(Task.CompletedTask);
        GalgameCollectionService collectionService = new(Settings, jumpListService.Object,
            sourceCollectionService.Object, InfoService.Object, BgTaskService.Object, new WeakReferenceMessenger());
        await collectionService.InitAsync();

        string libraryPath = CreateDir("library");
        string gamePath = CreateDir("library/Game");
        string imageRoot = CreateDir("images");
        Galgame game = CreateBenchmarkGame(imageRoot);
        GalgameFolderSource source = new(libraryPath) { SaveMetaBackup = saveMetaBackup };
        source.AddGalgame(game, gamePath, localConfig: new LocalInstallationConfig());
        collectionService.Galgames.Add(game);
        string metaPath = Path.Combine(gamePath, ".PotatoVN");

        List<Sample> samples = new(iterations);
        for (var i = 0; i < warmups + iterations; i++)
        {
            if (saveMetaBackup && Directory.Exists(metaPath))
                Directory.Delete(metaPath, recursive: true);

            long allocatedBefore = GC.GetTotalAllocatedBytes(true);
            long syncStart = Stopwatch.GetTimestamp();
            Task saveTask = collectionService.SaveGalgameAsync(game);
            double syncMs = Stopwatch.GetElapsedTime(syncStart).TotalMilliseconds;
            await saveTask;
            double totalMs = Stopwatch.GetElapsedTime(syncStart).TotalMilliseconds;
            long allocated = GC.GetTotalAllocatedBytes(true) - allocatedBefore;
            if (i < warmups) continue;
            samples.Add(new Sample(syncMs, totalMs, allocated));
        }

        double[] syncValues = samples.Select(sample => sample.SyncMs).OrderBy(value => value).ToArray();
        double[] totalValues = samples.Select(sample => sample.TotalMs).OrderBy(value => value).ToArray();
        long[] allocatedValues = samples.Select(sample => sample.AllocatedBytes).OrderBy(value => value).ToArray();
        BenchmarkSummary summary = new(name, iterations, Median(syncValues), Median(totalValues),
            Median(allocatedValues), syncValues[0], syncValues[^1]);
        TestContext.Progress.WriteLine($"PERF_RESULT {JsonSerializer.Serialize(summary)}");
    }

    private static Galgame CreateBenchmarkGame(string imageRoot)
    {
        Galgame game = new("Benchmark Game");
        string coverPath = CreateFile(Path.Combine(imageRoot, "cover.png"), 200_000);
        string headerPath = CreateFile(Path.Combine(imageRoot, "header.png"), 2_500_000);
        game.ImagePath = new LockableProperty<string>(coverPath);
        game.HeaderImagePath = new LockableProperty<string?>(headerPath);
        for (var i = 0; i < CharactersPerGame; i++)
        {
            string imagePath = CreateFile(Path.Combine(imageRoot, $"char_{i:D2}.png"), 100_000);
            string previewPath = CreateFile(Path.Combine(imageRoot, $"char_{i:D2}_preview.png"), 20_000);
            game.Characters.Add(new GalgameCharacter
            {
                Name = $"Character {i:D2}",
                ImagePath = imagePath,
                PreviewImagePath = previewPath,
            });
        }
        return game;
    }

    private static string CreateFile(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        byte[] data = new byte[size];
        Random.Shared.NextBytes(data);
        File.WriteAllBytes(path, data);
        return path;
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

    private sealed record Sample(double SyncMs, double TotalMs, long AllocatedBytes);

    private sealed record BenchmarkSummary(string Name, int Iterations, double MedianSyncMs,
        double MedianTotalMs, double MedianAllocatedBytes, double MinSyncMs, double MaxSyncMs);

    private sealed class SynchronousFileService : IFileService
    {
        public T? Read<T>(string folderPath, string fileName, JsonSerializerSettings? settings = null) => default;

        public string ReadWithoutJson(string folderPath, string fileName) => string.Empty;

        public void Save<T>(string folderPath, string fileName, T content, JsonSerializerSettings? settings = null)
        {
            if (!Directory.Exists(folderPath)) Directory.CreateDirectory(folderPath);
            File.WriteAllText(Path.Combine(folderPath, fileName), JsonConvert.SerializeObject(content, settings));
        }

        public void SaveNow<T>(string folderPath, string fileName, T content, bool json = true) =>
            Save(folderPath, fileName, content);

        public void SaveWithoutJson(string folderPath, string fileName, string content)
        {
            if (!Directory.Exists(folderPath)) Directory.CreateDirectory(folderPath);
            File.WriteAllText(Path.Combine(folderPath, fileName), content);
        }

        public Task WaitForWriteFinishAsync() => Task.CompletedTask;

        public void Delete(string folderPath, string fileName)
        {
            string path = Path.Combine(folderPath, fileName);
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
