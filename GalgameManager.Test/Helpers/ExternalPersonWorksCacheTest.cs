using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ExternalPersonWorksCacheTest
{
    private string _tempDir = null!;

    [SetUp]
    public void SetUp()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"pvn-person-works-cache-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    [TearDown]
    public void TearDown()
    {
        ExternalPersonWorksCache.ClearMemoryCache(_tempDir);
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Test]
    public void SaveAndTryGet_ReloadsFromDiskAfterMemoryClearAndSeparatesKinds()
    {
        DateTimeOffset timestamp = DateTimeOffset.UtcNow.AddHours(-1);
        ExternalPersonWorksCache.Save(
            _tempDir,
            ExternalPersonWorksKind.Staff,
            7418,
            [new PersonCharacterDto { id = 1, subject_id = 1001, subject_type = 4, name = "Hero", subject_name = "StaffGame" }],
            [new PersonSubjectDto { id = 1002, type = 4, name = "MusicGame", staff = "音乐" }],
            timestamp);
        ExternalPersonWorksCache.Save(
            _tempDir,
            ExternalPersonWorksKind.Company,
            7418,
            [],
            [new PersonSubjectDto { id = 2001, type = 4, name = "CompanyGame", staff = "开发" }],
            timestamp);

        ExternalPersonWorksCache.ClearMemoryCache(_tempDir);

        CachedPersonWorks? staff = ExternalPersonWorksCache.TryGet(_tempDir, ExternalPersonWorksKind.Staff, 7418);
        CachedPersonWorks? company = ExternalPersonWorksCache.TryGet(_tempDir, ExternalPersonWorksKind.Company, 7418);

        Assert.Multiple(() =>
        {
            Assert.That(staff, Is.Not.Null);
            Assert.That(staff!.Characters.Select(c => c.subject_id), Is.EqualTo(new[] { 1001 }));
            Assert.That(staff.Subjects.Select(s => s.id), Is.EqualTo(new[] { 1002 }));
            Assert.That(company, Is.Not.Null);
            Assert.That(company!.Characters, Is.Empty);
            Assert.That(company.Subjects.Select(s => s.id), Is.EqualTo(new[] { 2001 }));
        });
    }

    [Test]
    public void TryGet_CorruptFileReturnsNull()
    {
        string path = ExternalPersonWorksCache.GetCacheFilePath(_tempDir, ExternalPersonWorksKind.Company, 9999);
        File.WriteAllText(path, "{invalid-json");

        CachedPersonWorks? result = ExternalPersonWorksCache.TryGet(_tempDir, ExternalPersonWorksKind.Company, 9999);

        Assert.That(result, Is.Null);
    }

    [Test]
    public void IsFresh_ValidatesTtlAndFutureSkew()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        CachedPersonWorks fresh = new() { UpdatedAtUtc = now - TimeSpan.FromHours(12) };
        CachedPersonWorks stale = new() { UpdatedAtUtc = now - TimeSpan.FromHours(25) };
        CachedPersonWorks futureSkew = new() { UpdatedAtUtc = now + TimeSpan.FromHours(1) };

        Assert.Multiple(() =>
        {
            Assert.That(ExternalPersonWorksCache.IsFresh(fresh, nowUtc: now), Is.True);
            Assert.That(ExternalPersonWorksCache.IsFresh(stale, nowUtc: now), Is.False);
            Assert.That(ExternalPersonWorksCache.IsFresh(futureSkew, nowUtc: now), Is.False);
        });
    }
}
