using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using GalgameManager.Services;
using GalgameManager.Test.Upgrade;
using Win32Exception = System.ComponentModel.Win32Exception;

namespace GalgameManager.Test.Lifecycle;

[TestFixture]
[NonParallelizable]
[Category("E2E")]
public sealed class UnpackagedAppFirstLaunchTest
{
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan UiCommandTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(10);

    [Test]
    public async Task FirstLaunch_DirectChoice_StartsAppAndCreatesDatabases()
    {
        await EnsureWinAppCliAvailableAsync();

        string runRoot = Path.Combine(Path.GetTempPath(), "PotatoVN.E2E", "FirstLaunch", Guid.NewGuid().ToString("N"));
        string localDataPath = Path.Combine(runRoot, "LocalData");
        string tempPath = Path.Combine(runRoot, "Temp");
        Directory.CreateDirectory(tempPath);

        using Process process = StartApp(localDataPath, tempPath);
        try
        {
            IntPtr window = await WaitForMainWindowAsync(process);
            Assert.That(window, Is.Not.EqualTo(IntPtr.Zero), "首次启动选择窗口未在启动超时内出现");

            string app = process.Id.ToString();
            await RunWinAppUiAsync(UiCommandTimeout,
                "invoke", "FirstRunDirectButton", "--app", app, "--json");
            await RunWinAppUiAsync(StartupTimeout,
                "wait-for", "AppNavigation", "--app", app,
                "--timeout", ((int)StartupTimeout.TotalMilliseconds).ToString(), "--json");

            DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(new DirectoryInfo(localDataPath));
            Assert.Multiple(() =>
            {
                Assert.That(File.Exists(Path.Combine(localDataPath, "pvn_data.db")), Is.True);
                Assert.That(File.Exists(Path.Combine(settingsFolder.FullName, "pvn_settings.db")), Is.True);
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

            Assert.That(NativeMethods.PostMessage(window, NativeMethods.WmClose, IntPtr.Zero, IntPtr.Zero),
                Is.True, "无法关闭首次启动选择窗口");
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

    private static async Task EnsureWinAppCliAvailableAsync()
    {
        bool required = Environment.GetEnvironmentVariable("POTATOVN_REQUIRE_E2E") == "1";
        try
        {
            await RunWinAppUiAsync(TimeSpan.FromSeconds(10), "--help");
        }
        catch (Win32Exception e) when (e.NativeErrorCode is 2 or 3)
        {
            if (required) Assert.Fail("POTATOVN_REQUIRE_E2E=1，但未找到 WinApp CLI");
            Assert.Ignore("未找到 WinApp CLI；本地跳过首次启动 UI E2E");
        }
    }

    private static async Task<(int ExitCode, string StdOut, string StdErr)> RunWinAppUiAsync(
        TimeSpan timeout, params string[] arguments)
    {
        ProcessStartInfo startInfo = new()
        {
            FileName = "winapp",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add("ui");
        foreach (string argument in arguments) startInfo.ArgumentList.Add(argument);

        using Process process = Process.Start(startInfo)
            ?? throw new InvalidOperationException("无法启动 WinApp CLI 进程");
        Task<string> standardOutput = process.StandardOutput.ReadToEndAsync();
        Task<string> standardError = process.StandardError.ReadToEndAsync();
        using CancellationTokenSource cancellationTokenSource = new(timeout);
        try
        {
            await process.WaitForExitAsync(cancellationTokenSource.Token);
        }
        catch (OperationCanceledException)
        {
            try
            {
                process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
            }
            catch (InvalidOperationException)
            {
                // 进程已在超时和终止之间退出。
            }

            throw new TimeoutException($"winapp ui 在 {timeout.TotalSeconds}s 内未完成");
        }

        string stdout = await standardOutput;
        string stderr = await standardError;
        Assert.That(process.ExitCode, Is.EqualTo(0), $"winapp ui 退出码为 {process.ExitCode}。\nstdout:\n{stdout}\nstderr:\n{stderr}");
        return (process.ExitCode, stdout, stderr);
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
            "net10.0-windows10.0.22621.0", "win-x64", "GalgameManager.exe");
    }

    private static async Task<IntPtr> WaitForMainWindowAsync(Process process)
    {
        var window = IntPtr.Zero;
        await WaitUntilAsync(() =>
        {
            if (process.HasExited) return true;
            window = FindWinUiWindow(process.Id);
            return window != IntPtr.Zero;
        }, StartupTimeout);
        return window;
    }

    private static IntPtr FindWinUiWindow(int processId)
    {
        var found = IntPtr.Zero;
        NativeMethods.EnumWindows((hWnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hWnd, out var pid);
            if (pid != processId || !NativeMethods.IsWindowVisible(hWnd)) return true;
            StringBuilder className = new(256);
            _ = NativeMethods.GetClassName(hWnd, className, className.Capacity);
            if (!string.Equals(className.ToString(), "WinUIDesktopWin32WindowClass", StringComparison.Ordinal))
                return true;
            found = hWnd;
            return false;
        }, IntPtr.Zero);
        return found;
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

    private static class NativeMethods
    {
        public const uint WmClose = 0x0010;

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);
    }
}
