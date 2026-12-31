using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using Newtonsoft.Json;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ExternalCacheManagerTest
{
    private string _tempDir = null!;
    private string _coverDir = null!;
    private string _personWorksDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"pvn-external-cache-test-{Guid.NewGuid():N}");
        _coverDir = Path.Combine(_tempDir, "BgmSubjectCovers");
        _personWorksDir = Path.Combine(_tempDir, "BgmPersonWorks");
        Directory.CreateDirectory(_coverDir);
        Directory.CreateDirectory(_personWorksDir);
    }

    [TearDown]
    public void TearDown()
    {
        ExternalPersonWorksCache.ClearMemoryCache(_personWorksDir);
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Test]
    public void CoverCache_StatsAndClear_OnlyTouchCacheFilesInFolder()
    {
        WriteFile(Path.Combine(_coverDir, "bgm_1.jpg"), 10);
        WriteFile(Path.Combine(_coverDir, "bgm_2.png"), 20);
        WriteFile(Path.Combine(_coverDir, "bgm_3.abc.tmp"), 5);
        WriteFile(Path.Combine(_coverDir, "notes.txt"), 100);
        string nested = Path.Combine(_coverDir, "nested", "bgm_4.jpg");
        WriteFile(nested, 50);

        ExternalCacheStats stats = ExternalCoverCache.GetCacheStats(_coverDir);
        ExternalCacheStats cleared = ExternalCoverCache.ClearCache(_coverDir);

        Assert.Multiple(() =>
        {
            Assert.That(stats, Is.EqualTo(new ExternalCacheStats(3, 35)));
            Assert.That(cleared, Is.EqualTo(new ExternalCacheStats(3, 35)));
            Assert.That(File.Exists(Path.Combine(_coverDir, "bgm_1.jpg")), Is.False);
            Assert.That(File.Exists(Path.Combine(_coverDir, "bgm_2.png")), Is.False);
            Assert.That(File.Exists(Path.Combine(_coverDir, "bgm_3.abc.tmp")), Is.False);
            Assert.That(File.Exists(Path.Combine(_coverDir, "notes.txt")), Is.True);
            Assert.That(File.Exists(nested), Is.True);
            Assert.That(ExternalCoverCache.GetCacheStats(_coverDir), Is.EqualTo(new ExternalCacheStats(0, 0)));
        });
    }

    [Test]
    public void PersonWorksCache_StatsAndClear_RemoveFilesAndMemoryEntries()
    {
        DateTimeOffset timestamp = DateTimeOffset.UtcNow;
        ExternalPersonWorksCache.Save(_personWorksDir, ExternalPersonWorksKind.Staff, 10,
            [new PersonCharacterDto { id = 1, subject_id = 1001 }],
            [new PersonSubjectDto { id = 1002, name = "Game" }],
            timestamp);
        ExternalPersonWorksCache.Save(_personWorksDir, ExternalPersonWorksKind.Company, 20, [], [], timestamp);
        WriteFile(Path.Combine(_personWorksDir, "staff_10.json.abc.tmp"), 7);
        WriteFile(Path.Combine(_personWorksDir, "other.json"), 9);

        ExternalCacheStats stats = ExternalPersonWorksCache.GetCacheStats(_personWorksDir);
        ExternalCacheStats cleared = ExternalPersonWorksCache.ClearCache(_personWorksDir);

        string staffPath = ExternalPersonWorksCache.GetCacheFilePath(_personWorksDir, ExternalPersonWorksKind.Staff, 10);
        File.WriteAllText(staffPath, JsonConvert.SerializeObject(new CachedPersonWorks
        {
            UpdatedAtUtc = timestamp,
            Characters = [new PersonCharacterDto { id = 99 }],
        }));
        CachedPersonWorks? reloaded = ExternalPersonWorksCache.TryGet(_personWorksDir, ExternalPersonWorksKind.Staff, 10);

        Assert.Multiple(() =>
        {
            Assert.That(stats.FileCount, Is.EqualTo(3));
            Assert.That(stats.TotalBytes, Is.GreaterThan(0));
            Assert.That(cleared, Is.EqualTo(stats));
            Assert.That(File.Exists(staffPath), Is.True);
            Assert.That(File.Exists(Path.Combine(_personWorksDir, "company_20.json")), Is.False);
            Assert.That(File.Exists(Path.Combine(_personWorksDir, "staff_10.json.abc.tmp")), Is.False);
            Assert.That(File.Exists(Path.Combine(_personWorksDir, "other.json")), Is.True);
            Assert.That(reloaded, Is.Not.Null);
            Assert.That(reloaded!.Characters.Select(c => c.id), Is.EqualTo(new[] { 99 }));
        });
    }

    [Test]
    public void MissingFolder_ReturnsEmptyStatsAndNoThrow()
    {
        string missing = Path.Combine(_tempDir, "missing");
        Assert.Multiple(() =>
        {
            Assert.That(ExternalCoverCache.GetCacheStats(missing), Is.EqualTo(new ExternalCacheStats(0, 0)));
            Assert.That(ExternalCoverCache.ClearCache(missing), Is.EqualTo(new ExternalCacheStats(0, 0)));
            Assert.That(ExternalPersonWorksCache.GetCacheStats(missing), Is.EqualTo(new ExternalCacheStats(0, 0)));
            Assert.That(ExternalPersonWorksCache.ClearCache(missing), Is.EqualTo(new ExternalCacheStats(0, 0)));
        });
    }

    [Test]
    public void ClearAll_ClearsDefaultCachesWithoutTouchingImages()
    {
        string coverFolder = ExternalCoverCache.GetDefaultCacheFolder();
        string worksFolder = ExternalPersonWorksCache.GetDefaultCacheFolder();
        string imagesFolder = Path.Combine(AppStoragePaths.LocalDataPath, "Images");
        string coverFile = Path.Combine(coverFolder, "bgm_987654.jpg");
        string worksFile = Path.Combine(worksFolder, "staff_987654.json");
        string imageFile = Path.Combine(imagesFolder, "cover.jpg");
        try
        {
            ExternalCacheManager.ClearAll();
            WriteFile(coverFile, 12);
            WriteFile(worksFile, 13);
            WriteFile(imageFile, 14);

            ExternalCacheStats cleared = ExternalCacheManager.ClearAll();

            Assert.Multiple(() =>
            {
                Assert.That(cleared, Is.EqualTo(new ExternalCacheStats(2, 25)));
                Assert.That(File.Exists(coverFile), Is.False);
                Assert.That(File.Exists(worksFile), Is.False);
                Assert.That(File.Exists(imageFile), Is.True);
                Assert.That(ExternalCacheManager.GetCoverCacheStats(), Is.EqualTo(new ExternalCacheStats(0, 0)));
                Assert.That(ExternalCacheManager.GetPersonWorksCacheStats(), Is.EqualTo(new ExternalCacheStats(0, 0)));
            });
        }
        finally
        {
            if (File.Exists(imageFile)) File.Delete(imageFile);
        }
    }

    private static void WriteFile(string path, int size)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[size]);
    }
}
