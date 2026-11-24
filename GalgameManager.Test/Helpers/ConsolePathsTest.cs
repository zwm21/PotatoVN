using System.IO;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsolePaths"/> 测试。<br/>
/// 只用显式注入的 <c>localDataPath</c>，不调默认重载——那条路会碰到
/// <c>AppStoragePaths.LocalDataPath</c>，在没有 WinAppSDK bootstrap 的测试进程里不可靠。
/// </summary>
[TestFixture]
public class ConsolePathsTest
{
    private static readonly string Root =
        Path.Combine(Path.GetTempPath(), "pvn_console_paths_test", Guid.NewGuid().ToString("N"));

    [TearDown]
    public void Cleanup()
    {
        try
        {
            if (Directory.Exists(Root)) Directory.Delete(Root, true);
        }
        catch
        {
            // 临时目录清理失败不影响测试结论
        }
    }

    [Test]
    public void GetLogDirectory_IsUnderLocalDataPath()
    {
        string expected = Path.Combine(Root, "Logs");

        Assert.That(ConsolePaths.GetLogDirectory(Root), Is.EqualTo(expected));
    }

    [Test]
    public void GetDataDatabasePath_UsesDataFileName()
    {
        // 文件名必须与 LocalSettingsService.InitDatabase 用的那个一致，
        // 否则控制台 env 命令打印出来的路径是假的
        Assert.That(ConsolePaths.GetDataDatabasePath(Root), Is.EqualTo(Path.Combine(Root, "pvn_data.db")));
    }

    [Test]
    public void GetSettingsDatabasePath_IsInSiblingSettingsFolder()
    {
        // 设置库在 UserData 的兄弟目录 Settings 下（导出 UserData 时不含它）
        string expected = Path.Combine(Root, "..", "Settings", "pvn_settings.db");

        Assert.That(ConsolePaths.GetSettingsDatabasePath(Root),
            Is.EqualTo(Path.GetFullPath(expected)));
    }

    [Test]
    public void GetSettingsDatabasePath_DiffersFromDataDatabasePath()
    {
        Assert.That(ConsolePaths.GetSettingsDatabasePath(Root),
            Is.Not.EqualTo(ConsolePaths.GetDataDatabasePath(Root)));
    }

    [Test]
    public void Paths_HandleTrailingSeparator()
    {
        string rootWithSlash = Root + Path.DirectorySeparatorChar;

        Assert.Multiple(() =>
        {
            Assert.That(ConsolePaths.GetLogDirectory(rootWithSlash), Is.EqualTo(Path.Combine(Root, "Logs")));
            Assert.That(ConsolePaths.GetDataDatabasePath(rootWithSlash), Is.EqualTo(Path.Combine(Root, "pvn_data.db")));
        });
    }

    [Test]
    public void Constants_MatchLocalSettingsService()
    {
        // 两处必须一致：这里写死期望值，改了任一边另一个测试就会挂
        Assert.Multiple(() =>
        {
            Assert.That(ConsolePaths.LogDirectoryName, Is.EqualTo("Logs"));
            Assert.That(ConsolePaths.LogFileName, Is.EqualTo("log"));
        });
    }
}
