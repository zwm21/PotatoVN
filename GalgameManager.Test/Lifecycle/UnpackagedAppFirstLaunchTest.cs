using System.Diagnostics;
using GalgameManager.Test.Upgrade;

namespace GalgameManager.Test.Lifecycle;

[TestFixture]
[NonParallelizable]
[Category("E2E")]
public sealed class UnpackagedAppFirstLaunchTest
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

    [TestCase(false)]
    [TestCase(true)]
    public async Task FirstLaunch_ShouldWaitForChoiceWithoutCreatingSaveFolders(bool corruptPendingMarker)
    {
        string runRoot = Path.Combine(Path.GetTempPath(), "PotatoVN.E2E", "FirstLaunch", Guid.NewGuid().ToString("N"));
        string localDataPath = Path.Combine(runRoot, "LocalData");
        string settingsPath = Path.Combine(runRoot, "Settings");
        string tempPath = Path.Combine(runRoot, "Temp");
        Directory.CreateDirectory(tempPath);
        if (corruptPendingMarker)
            await File.WriteAllTextAsync(Path.Combine(tempPath, "PotatoVN_FullBackup.json"), "not-json");

        using Process process = StartApp(localDataPath, tempPath);
        try
        {
            IntPtr window = await WaitForMainWindowAsync(process);
            Assert.That(window, Is.Not.EqualTo(IntPtr.Zero), "首次启动选择窗口未在启动超时内出现");
            await Task.Delay(500);

            Assert.Multiple(() =>
            {
                Assert.That(Directory.Exists(localDataPath), Is.False);
                Assert.That(Directory.Exists(settingsPath), Is.False);
            });

            Assert.That(process.CloseMainWindow(), Is.True, "无法关闭首次启动选择窗口");
            Assert.That(await WaitForExitAsync(process), Is.True, "关闭首次启动窗口后应用未退出");
            Assert.Multiple(() =>
            {
                Assert.That(Directory.Exists(localDataPath), Is.False);
                Assert.That(Directory.Exists(settingsPath), Is.False);
            });
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            TryDeleteDirectory(runRoot);
        }
    }

    private static Process StartApp(string localDataPath, string tempPath)
    {
        string exePath = GetExePath();
        Assert.That(File.Exists(exePath), Is.True, $"未找到客户端 exe: {exePath}");

        ProcessStartInfo startInfo = new()
        {
            FileName = exePath,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(exePath)!,
            Environment =
            {
                ["POTATOVN_LOCALDATA_PATH"] = localDataPath,
                ["POTATOVN_TEMP_PATH"] = tempPath,
                ["POTATOVN_PORTABLE"] = "0",
                ["POTATOVN_UPGRADE_UI_TEST"] = "1",
                ["TMP"] = tempPath,
                ["TEMP"] = tempPath
            }
        };
        return Process.Start(startInfo) ?? throw new InvalidOperationException("启动进程失败");
    }

    private static string GetExePath()
    {
        string configuration = AppContext.BaseDirectory.Contains("\\Release\\", StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        return Path.Combine(UpgradeTestData.WorkspaceRoot, "GalgameManager", "bin", "x64", configuration,
            "net8.0-windows10.0.22621.0", "win-x64", "GalgameManager.exe");
    }

    private static async Task<IntPtr> WaitForMainWindowAsync(Process process)
    {
        IntPtr window = IntPtr.Zero;
        await WaitUntilAsync(() =>
        {
            if (process.HasExited) return true;
            process.Refresh();
            window = process.MainWindowHandle;
            return window != IntPtr.Zero;
        }, StartupTimeout);
        return window;
    }

    private static async Task<bool> WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        Stopwatch stopwatch = Stopwatch.StartNew();
        while (stopwatch.Elapsed < timeout)
        {
            if (condition()) return true;
            await Task.Delay(200);
        }
        return condition();
    }

    private static async Task<bool> WaitForExitAsync(Process process)
    {
        using CancellationTokenSource cancellationTokenSource = new(ExitTimeout);
        try
        {
            await process.WaitForExitAsync(cancellationTokenSource.Token);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, true);
        }
        catch
        {
            // 测试结果不应被临时目录清理失败覆盖。
        }
    }
}
