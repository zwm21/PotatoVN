using GalgameManager.Services;

namespace GalgameManager.Test.Services;

[TestFixture]
public class FirstRunStorageProbeTest
{
    private string _root = null!;
    private DirectoryInfo _localFolder = null!;
    private DirectoryInfo _settingsFolder = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "potatovn-firstrun-" + Guid.NewGuid().ToString("N"));
        _localFolder = new DirectoryInfo(Path.Combine(_root, "UserData"));
        _settingsFolder = LocalSettingsService.GetSettingsFolder(_localFolder);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [TestCase(false, false, true)]
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(true, true, false)]
    public void IsFirstRun_RequiresBothFoldersToBeMissing(bool localExists, bool settingsExists, bool expected)
    {
        if (localExists) _localFolder.Create();
        if (settingsExists) _settingsFolder.Create();

        bool result = FirstRunStorageProbe.IsFirstRun(_localFolder.FullName);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(expected));
            Assert.That(Directory.Exists(_localFolder.FullName), Is.EqualTo(localExists));
            Assert.That(Directory.Exists(_settingsFolder.FullName), Is.EqualTo(settingsExists));
        });
    }
}
