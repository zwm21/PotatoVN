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

    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void IsFirstRun_EmptyDirectories_ReturnsTrue(bool localExists, bool settingsExists)
    {
        if (localExists) _localFolder.Create();
        if (settingsExists) _settingsFolder.Create();

        var result = FirstRunStorageProbe.IsFirstRun(_localFolder.FullName);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.True);
            Assert.That(Directory.Exists(_localFolder.FullName), Is.EqualTo(localExists));
            Assert.That(Directory.Exists(_settingsFolder.FullName), Is.EqualTo(settingsExists));
        });
    }

    [TestCase(true, false)]
    [TestCase(false, true)]
    [TestCase(true, true)]
    public void IsFirstRun_AnyExistingFile_ReturnsFalse(bool localHasFile, bool settingsHasFile)
    {
        if (localHasFile) WriteFile(_localFolder, "pvn_data.db");
        if (settingsHasFile) WriteFile(_settingsFolder, "pvn_settings.db");

        Assert.That(FirstRunStorageProbe.IsFirstRun(_localFolder.FullName), Is.False);
    }

    [Test]
    public void IsFirstRun_LegacyDataWithoutSettings_ReturnsFalse()
    {
        WriteFile(_localFolder, "data.DataStatus.json");

        Assert.That(FirstRunStorageProbe.IsFirstRun(_localFolder.FullName + Path.DirectorySeparatorChar), Is.False);
    }

    private static void WriteFile(DirectoryInfo root, string name)
    {
        root.Create();
        File.WriteAllText(Path.Combine(root.FullName, name), "data");
    }
}
