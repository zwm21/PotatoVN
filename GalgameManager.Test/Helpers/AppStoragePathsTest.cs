using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class AppStoragePathsTest
{
    [Test]
    public void CanWriteToFolder_ExistingFile_ReturnsFalseAndKeepsFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "potatovn-storage-probe-" + Guid.NewGuid().ToString("N"));
        var candidate = Path.Combine(root, "UserData");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(candidate, "not-a-directory");

            var result = AppStoragePaths.CanWriteToFolder(candidate);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.False);
                Assert.That(File.ReadAllText(candidate), Is.EqualTo("not-a-directory"));
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void CanWriteToFolder_MissingCandidate_DoesNotCreateCandidate()
    {
        var root = Path.Combine(Path.GetTempPath(), "potatovn-storage-probe-" + Guid.NewGuid().ToString("N"));
        var candidate = Path.Combine(root, "UserData");
        Directory.CreateDirectory(root);
        try
        {
            var result = AppStoragePaths.CanWriteToFolder(candidate);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.True);
                Assert.That(Directory.Exists(candidate), Is.False);
                Assert.That(Directory.GetFiles(root), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Test]
    public void CanWriteToFolder_MissingCandidateWithTrailingSeparator_ReturnsTrueWithoutCreating()
    {
        var root = Path.Combine(Path.GetTempPath(), "potatovn-storage-probe-" + Guid.NewGuid().ToString("N"));
        var candidate = Path.Combine(root, "UserData") + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        try
        {
            var result = AppStoragePaths.CanWriteToFolder(candidate);

            Assert.Multiple(() =>
            {
                Assert.That(result, Is.True);
                Assert.That(Directory.Exists(candidate), Is.False);
                Assert.That(Directory.GetFiles(root), Is.Empty);
            });
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
