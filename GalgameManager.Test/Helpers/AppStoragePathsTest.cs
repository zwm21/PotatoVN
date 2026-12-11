using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class AppStoragePathsTest
{
    [Test]
    public void CanWriteToFolder_ExistingFile_ReturnsFalseAndKeepsFile()
    {
        string root = Path.Combine(Path.GetTempPath(), "potatovn-storage-probe-" + Guid.NewGuid().ToString("N"));
        string candidate = Path.Combine(root, "UserData");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(candidate, "not-a-directory");

            bool result = AppStoragePaths.CanWriteToFolder(candidate);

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
        string root = Path.Combine(Path.GetTempPath(), "potatovn-storage-probe-" + Guid.NewGuid().ToString("N"));
        string candidate = Path.Combine(root, "UserData");
        Directory.CreateDirectory(root);
        try
        {
            bool result = AppStoragePaths.CanWriteToFolder(candidate);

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
