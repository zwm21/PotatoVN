using GalgameManager.Services;

namespace GalgameManager.Helpers;

/// <summary>
/// 控制台 <c>env</c> 命令要打印的路径拼装。<br/>
/// 刻意把 <paramref name="localDataPath"/> 做成可注入参数（默认走
/// <c>AppStoragePaths.LocalDataPath</c>），这样单测可以在进程里直接跑，
/// 不必依赖 WinAppSDK bootstrap。<br/>
/// 文件名与目录结构复用 <see cref="LocalSettingsService"/> 提升为 internal 的常量，
/// 避免两处硬编码漂移。
/// </summary>
public static class ConsolePaths
{
    /// <summary>日志目录名，与 <c>InfoService</c> 构造时创建的那个目录一致。</summary>
    public const string LogDirectoryName = "Logs";

    /// <summary>Serilog 日志文件名（滚动日志的前缀）。</summary>
    public const string LogFileName = "log";

    /// <summary>
    /// 日志目录：<c>&lt;localDataPath&gt;/Logs</c>。
    /// </summary>
    public static string GetLogDirectory(string? localDataPath = null)
        => Path.Combine(localDataPath ?? AppStoragePaths.LocalDataPath, LogDirectoryName);

    /// <summary>
    /// 数据数据库文件：<c>&lt;localDataPath&gt;/pvn_data.db</c>。
    /// </summary>
    public static string GetDataDatabasePath(string? localDataPath = null)
        => Path.Combine(localDataPath ?? AppStoragePaths.LocalDataPath,
            LocalSettingsService.DatabaseFileName);

    /// <summary>
    /// 设置数据库文件：<c>&lt;localDataPath&gt;/../Settings/pvn_settings.db</c>。<br/>
    /// 注意设置库在 UserData 的<b>兄弟目录</b> <c>Settings</c> 下（见
    /// <see cref="LocalSettingsService.GetSettingsFolder"/>），导出 UserData 时不含它。
    /// </summary>
    public static string GetSettingsDatabasePath(string? localDataPath = null)
    {
        string root = localDataPath ?? AppStoragePaths.LocalDataPath;
        DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(new DirectoryInfo(root));
        return Path.Combine(settingsFolder.FullName, LocalSettingsService.SettingDatabaseFileName);
    }
}
