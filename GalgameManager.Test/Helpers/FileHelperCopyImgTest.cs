using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class FileHelperCopyImgTest
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "PotatoVN.Test", "FileHelperCopyImg",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Test]
    public void CopyImg_SameContentSkipsCopy_ChangedSourceRecopies()
    {
        string src = Path.Combine(_root, "cover.png");
        string meta = Path.Combine(_root, "meta");
        Directory.CreateDirectory(meta);
        File.WriteAllBytes(src, [1, 2, 3, 4]);

        FileInfo? first = FileHelper.CopyImg(src, meta);

        Assert.That(first, Is.Not.Null);
        string target = first!.FullName;
        Assert.That(File.ReadAllBytes(target), Is.EqualTo(new byte[] { 1, 2, 3, 4 }));
        DateTime oldWriteTime = new(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(target, oldWriteTime);

        FileInfo? second = FileHelper.CopyImg(src, meta);

        Assert.Multiple(() =>
        {
            Assert.That(second?.FullName, Is.EqualTo(target));
            Assert.That(File.GetLastWriteTimeUtc(target), Is.EqualTo(oldWriteTime),
                "同名同内容应跳过拷贝，保留原目标文件");
        });

        File.WriteAllBytes(src, [4, 3, 2, 1]);

        FileHelper.CopyImg(src, meta);

        Assert.That(File.ReadAllBytes(target), Is.EqualTo(new byte[] { 4, 3, 2, 1 }),
            "源文件内容变化后即使长度相同也应重新拷贝");
    }
}
