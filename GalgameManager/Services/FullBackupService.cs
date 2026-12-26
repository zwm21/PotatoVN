using System.Buffers;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text;
using GalgameManager.Helpers;
using LiteDB;
using LiteDB.Engine;
using Newtonsoft.Json;

namespace GalgameManager.Services;

/// <summary>
/// 完整备份的待处理请求。写入系统临时目录的标记文件，由 <see cref="App.OnLaunched"/>
/// 在打开任何数据库之前读取并执行——运行中的实例独占 pvn_data.db / pvn_settings.db，
/// 备份与恢复都只能在"没有实例在跑"的时刻进行。
/// </summary>
public class FullBackupRequest
{
    public const string BackupKind = "backup";
    public const string RestoreKind = "restore";

    /// <summary><see cref="BackupKind"/> 或 <see cref="RestoreKind"/></summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>备份时的目标文件夹，或恢复时的备份 zip 路径</summary>
    public string Path { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// 完整备份/恢复结果。<see cref="MessageKey"/> 是本地化 key，由调用方本地化后展示。
/// </summary>
public class FullBackupResult
{
    public bool Success { get; init; }
    public string MessageKey { get; init; } = string.Empty;
    public string? MessageArg { get; init; }

    public string GetLocalizedMessage() =>
        MessageArg is null ? MessageKey.GetLocalized() : MessageKey.GetLocalized(MessageArg);

    public static FullBackupResult Ok(string messageKey, string? messageArg = null) =>
        new() { Success = true, MessageKey = messageKey, MessageArg = messageArg };

    public static FullBackupResult Fail(string messageKey, string? messageArg = null) =>
        new() { Success = false, MessageKey = messageKey, MessageArg = messageArg };
}

/// <summary>
/// 完整备份：把 UserData 与 Settings 两个文件夹整体打包/恢复，
/// 覆盖现有「导出数据」只迁移游戏数据、不迁移软件设置的缺口。<br/>
/// 该类不依赖 DI（构造时注入路径），因此可以在启动早期（尚未解析任何服务时）直接使用，也便于测试。
/// </summary>
public sealed class FullBackupService
{
    public const string BackupFileExtension = ".pvnBackup.zip";
    public const string BackupKind = FullBackupRequest.BackupKind;
    public const string RestoreKind = FullBackupRequest.RestoreKind;

    private const string UserDataEntry = "UserData";
    private const string SettingsEntry = "Settings";
    private const string TempEntry = "Temp";
    private const string HotReloadEntry = "_PluginXamlHotReload";
    private const string MarkerFileName = "PotatoVN_FullBackup.json";
    private const string ImagePathRelocationMarkerSuffix = ".imagepath-relocation";
    private const int DefaultMaxRestoreEntryCount = 200_000;
    private const long DefaultMaxRestoreTotalBytes = 32L * 1024 * 1024 * 1024;

    /// <summary>崩溃残留的待处理请求超过该时长后直接丢弃，避免下次启动意外恢复数据</summary>
    private static readonly TimeSpan RequestExpiration = TimeSpan.FromMinutes(30);

    private static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly DirectoryInfo _localFolder;
    private readonly DirectoryInfo _settingsFolder;
    private readonly string _markerPath;

    public FullBackupService(DirectoryInfo localFolder, DirectoryInfo settingsFolder, DirectoryInfo tempFolder,
        string? markerPath = null)
    {
        _localFolder = localFolder;
        _settingsFolder = settingsFolder;
        _ = tempFolder;
        _markerPath = markerPath ?? DefaultMarkerPath;
    }

    /// <summary>待处理请求的标记文件，放在系统临时目录（一定在 UserData/Settings 之外）</summary>
    public static string DefaultMarkerPath => Path.Combine(Path.GetTempPath(), MarkerFileName);

    public static FullBackupService CreateDefault()
    {
        DirectoryInfo localFolder = new(AppStoragePaths.LocalDataPath);
        return new FullBackupService(localFolder, LocalSettingsService.GetSettingsFolder(localFolder),
            new(AppStoragePaths.TempPath));
    }

    public static FullBackupService CreateForStartup()
    {
        DirectoryInfo localFolder = new(AppStoragePaths.LocalDataPathProbe);
        return new FullBackupService(localFolder, LocalSettingsService.GetSettingsFolder(localFolder),
            new(Path.Combine(Path.GetTempPath(), "PotatoVN")));
    }

    public static bool HasDefaultPendingRequest() => File.Exists(DefaultMarkerPath);

    public static string GetImagePathRelocationMarkerPath(string requestMarkerPath) =>
        requestMarkerPath + ImagePathRelocationMarkerSuffix;

    public static string DefaultImagePathRelocationMarkerPath =>
        GetImagePathRelocationMarkerPath(DefaultMarkerPath);

    public static bool HasPendingImagePathRelocationMarker() =>
        File.Exists(DefaultImagePathRelocationMarkerPath);

    public static void ClearPendingImagePathRelocationMarker()
    {
        try
        {
            if (File.Exists(DefaultImagePathRelocationMarkerPath))
                File.Delete(DefaultImagePathRelocationMarkerPath);
        }
        catch (Exception e)
        {
            Serilog.Log.Warning(e, "FullBackupService: 清理托管路径迁移标记失败");
        }
    }

    internal string ImagePathRelocationMarkerPath => GetImagePathRelocationMarkerPath(_markerPath);

    /// <summary>进度上报：(本地化 key, 参数)</summary>
    public Task<FullBackupResult?> RunPendingAsync(Action<string, string?>? report = null)
    {
        FullBackupRequest? request = ReadRequest();
        if (request is null)
        {
            // 标记损坏时一并清掉，否则每次启动都会反复尝试
            if (File.Exists(_markerPath)) DeleteRequest();
            return Task.FromResult<FullBackupResult?>(null);
        }

        if (IsExpired(request))
        {
            DeleteRequest();
            return Task.FromResult<FullBackupResult?>(null);
        }

        if (!IsValidRequestTarget(request))
        {
            DeleteRequest();
            return Task.FromResult<FullBackupResult?>(FullBackupResult.Fail(request.Kind == RestoreKind
                ? "SettingsPage_Other_FullRestore_Missing"
                : "SettingsPage_Other_FullBackup_PathInvalid", request.Path));
        }

        return RunPendingRequestAsync(request, report);
    }

    internal bool TryReadValidPendingRequest([NotNullWhen(true)] out FullBackupRequest? request)
    {
        request = ReadRequest();
        if (request is null || IsExpired(request) || !IsValidRequestTarget(request))
        {
            request = null;
            return false;
        }

        return true;
    }

    internal Task<FullBackupResult?> RunPendingRequestAsync(FullBackupRequest request,
        Action<string, string?>? report = null)
    {
        // 执行前先消费标记：避免任务中途崩溃后下次启动重复触发同一次失败操作
        DeleteRequest();
        var failKey = request.Kind == RestoreKind
            ? "SettingsPage_Other_FullRestore_Fail"
            : "SettingsPage_Other_FullBackup_Fail";
        return RunSafeAsync(() => request.Kind == RestoreKind
            ? Restore(request.Path, report, DefaultMaxRestoreEntryCount, DefaultMaxRestoreTotalBytes)
            : Backup(request.Path, report), failKey);
    }

    public void RequestBackup(string targetDirectory) => WriteRequest(new FullBackupRequest
    {
        Kind = BackupKind, Path = targetDirectory, CreatedAt = DateTime.UtcNow
    });

    public void RequestRestore(string backupFilePath) => WriteRequest(new FullBackupRequest
    {
        Kind = RestoreKind, Path = backupFilePath, CreatedAt = DateTime.UtcNow
    });

    public Task<FullBackupResult?> RestoreAsync(string backupFilePath, Action<string, string?>? report = null) =>
        RestoreAsync(backupFilePath, report, DefaultMaxRestoreEntryCount, DefaultMaxRestoreTotalBytes);

    internal Task<FullBackupResult?> RestoreAsync(string backupFilePath, Action<string, string?>? report,
        int maxEntryCount, long maxTotalBytes)
    {
        if (!File.Exists(backupFilePath))
            return Task.FromResult<FullBackupResult?>(FullBackupResult.Fail(
                "SettingsPage_Other_FullRestore_Missing", backupFilePath));

        return RunSafeAsync(() => Restore(backupFilePath, report, maxEntryCount, maxTotalBytes),
            "SettingsPage_Other_FullRestore_Fail");
    }

    public bool HasPendingRequest() => File.Exists(_markerPath);

    public bool HasValidPendingRequest() => TryReadValidPendingRequest(out _);

    private static Task<FullBackupResult?> RunSafeAsync(Func<FullBackupResult> action, string failKey) =>
        Task.Run<FullBackupResult?>(() =>
        {
            try
            {
                return action();
            }
            catch (BackupValidationException e)
            {
                return FullBackupResult.Fail(e.MessageKey, e.MessageArg);
            }
            catch (Exception e)
            {
                return FullBackupResult.Fail(failKey, e.Message);
            }
        });

    private FullBackupResult Backup(string targetDirectory, Action<string, string?>? report)
    {
        if (!ValidateBackupRoots())
            return FullBackupResult.Fail("SettingsPage_Other_FullBackup_NoData");

        var zipPath = Path.Combine(targetDirectory, CreateFileName());
        if (File.Exists(zipPath)) return FullBackupResult.Fail("SettingsPage_Other_FullBackup_FileExist", zipPath);

        var count = 0;
        try
        {
            using (FileStream stream = new(zipPath, FileMode.CreateNew))
            using (ZipArchive archive = new(stream, ZipArchiveMode.Create))
            {
                foreach ((DirectoryInfo root, string entryName, bool skipTemp) in new[]
                         {
                             (_localFolder, UserDataEntry, true),
                             (_settingsFolder, SettingsEntry, false)
                         })
                {
                    report?.Invoke("FullBackup_Progress_Collecting", entryName);
                    foreach (var file in EnumerateBackupFiles(root, skipTemp))
                    {
                        var relative = Path.GetRelativePath(root.FullName, file);
                        archive.CreateEntryFromFile(file, $"{entryName}/{relative.Replace('\\', '/')}",
                            CompressionLevel.Optimal);
                        count++;
                    }
                }
            }

            if (count == 0)
            {
                File.Delete(zipPath);
                return FullBackupResult.Fail("SettingsPage_Other_FullBackup_NoData");
            }
        }
        catch
        {
            if (File.Exists(zipPath)) File.Delete(zipPath); // 不要留下打不开的半成品
            throw;
        }

        return FullBackupResult.Ok("SettingsPage_Other_FullBackup_Success", zipPath);
    }

    private FullBackupResult Restore(string zipPath, Action<string, string?>? report,
        int maxEntryCount, long maxTotalBytes)
    {
        ZipArchive archive;
        try
        {
            archive = ZipFile.OpenRead(zipPath);
        }
        catch (InvalidDataException)
        {
            return FullBackupResult.Fail("SettingsPage_Other_FullRestore_NotBackup", zipPath);
        }

        using (archive)
        {
            List<(ZipArchiveEntry Entry, bool IsUserData, string Relative)> entries =
                ReadValidatedEntries(archive, zipPath, maxEntryCount, maxTotalBytes);

            var operationId = Guid.NewGuid().ToString("N");
            RestoreSlot userDataSlot = CreateRestoreSlot(UserDataEntry, _localFolder, operationId);
            RestoreSlot settingsSlot = CreateRestoreSlot(SettingsEntry, _settingsFolder, operationId);
            RestoreSlot[] slots = [userDataSlot, settingsSlot];

            try
            {
                report?.Invoke("FullBackup_Progress_Collecting", null);
                foreach (RestoreSlot slot in slots)
                    Directory.CreateDirectory(slot.StagePath);

                HashSet<string> createdDirs = new(StringComparer.OrdinalIgnoreCase);
                var remainingBytes = maxTotalBytes;
                foreach ((ZipArchiveEntry entry, bool isUserData, string relative) in entries)
                {
                    var targetStage = isUserData ? userDataSlot.StagePath : settingsSlot.StagePath;
                    var dest = Path.Combine(targetStage, relative);
                    var destDir = Path.GetDirectoryName(dest)!;
                    if (createdDirs.Add(destDir)) Directory.CreateDirectory(destDir);
                    ExtractEntryWithBudget(entry, dest, zipPath, ref remainingBytes);
                }

                ValidateDatabase(Path.Combine(userDataSlot.StagePath, LocalSettingsService.DatabaseFileName),
                    "SettingsPage_Other_FullRestore_NotBackup", zipPath);
                ValidateDatabase(Path.Combine(settingsSlot.StagePath, LocalSettingsService.SettingDatabaseFileName),
                    "SettingsPage_Other_FullRestore_NotBackup", zipPath);

                // 同卷重命名替换：先把原目录移开（失败时原样移回），再移入已校验好的暂存目录。
                if (slots.Any(slot => slot.OriginalExisted))
                    report?.Invoke("FullBackup_Progress_BackingUp", null);
                foreach (RestoreSlot slot in slots)
                {
                    if (!slot.OriginalExisted) continue;
                    Directory.Move(slot.TargetPath, slot.OldPath);
                }

                report?.Invoke("FullBackup_Progress_Replacing", null);
                foreach (RestoreSlot slot in slots)
                    Directory.Move(slot.StagePath, slot.TargetPath);

                // 替换已完成，清理旧目录属于尽力而为，不能因为清理失败回滚已生效数据。
                foreach (RestoreSlot slot in slots)
                    TryDeleteDirectory(slot.OldPath);

                // 恢复后的设置库可能自带旧的迁移哨兵，写入外部标记强制下次启动重新规范化路径。
                MarkImagePathRelocationRequired();
                return FullBackupResult.Ok("SettingsPage_Other_FullRestore_Success", zipPath);
            }
            catch (Exception e)
            {
                report?.Invoke("FullBackup_Progress_RollingBack", null);
                try
                {
                    RollbackSlots(slots);
                }
                catch (Exception rollbackException)
                {
                    throw new AggregateException(e, rollbackException);
                }

                if (e is BackupValidationException) throw;
                return FullBackupResult.Fail("SettingsPage_Other_FullRestore_Fail", e.Message);
            }
            finally
            {
                foreach (RestoreSlot slot in slots)
                    TryDeleteDirectory(slot.StagePath);
            }
        }
    }

    private void MarkImagePathRelocationRequired()
    {
        try
        {
            File.WriteAllText(ImagePathRelocationMarkerPath, "1");
        }
        catch (Exception e)
        {
            Serilog.Log.Warning(e, "FullBackupService: 写入托管路径迁移标记失败");
        }
    }

    private bool ValidateBackupRoots() =>
        IsValidRoot(_localFolder.FullName, LocalSettingsService.DatabaseFileName) &&
        IsValidRoot(_settingsFolder.FullName, LocalSettingsService.SettingDatabaseFileName);

    private static bool IsValidRoot(string rootPath, string databaseFileName)
    {
        if (!Directory.Exists(rootPath)) return false;
        var databasePath = Path.Combine(rootPath, databaseFileName);
        if (!File.Exists(databasePath)) return false;
        try
        {
            ValidateDatabase(databasePath, "SettingsPage_Other_FullBackup_NoData", null);
            return true;
        }
        catch (BackupValidationException)
        {
            return false;
        }
    }

    private static void ValidateDatabase(string databasePath, string errorKey, string? errorArg)
    {
        try
        {
            using FileStream stream = new(databasePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            EngineSettings settings = new() { DataStream = stream, ReadOnly = true };
            using LiteEngine engine = new(settings);
            using LiteDatabase database = new(engine);
            _ = database.GetCollectionNames();
        }
        catch (Exception e)
        {
            throw new BackupValidationException(errorKey, errorArg, e);
        }
    }

    private static List<(ZipArchiveEntry Entry, bool IsUserData, string Relative)> ReadValidatedEntries(
        ZipArchive archive, string zipPath, int maxEntryCount, long maxTotalBytes)
    {
        List<(ZipArchiveEntry Entry, bool IsUserData, string Relative)> entries = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        var hasUserDataEntry = false;
        var hasSettingsEntry = false;
        long totalDeclaredBytes = 0;

        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            if (string.IsNullOrEmpty(entry.Name)) continue; // 目录条目

            var fullName = entry.FullName.Replace('\\', '/');
            bool isUserData;
            string relative;
            if (fullName.StartsWith($"{UserDataEntry}/", StringComparison.OrdinalIgnoreCase))
            {
                hasUserDataEntry = true;
                isUserData = true;
                relative = fullName[(UserDataEntry.Length + 1)..];
            }
            else if (fullName.StartsWith($"{SettingsEntry}/", StringComparison.OrdinalIgnoreCase))
            {
                hasSettingsEntry = true;
                isUserData = false;
                relative = fullName[(SettingsEntry.Length + 1)..];
            }
            else
            {
                continue; // 其他顶层条目直接忽略
            }

            if (!IsSafeRelativePath(relative))
                throw new BackupValidationException("SettingsPage_Other_FullRestore_WrongFile", zipPath);

            if (entries.Count >= maxEntryCount)
                throw new BackupValidationException("SettingsPage_Other_FullRestore_WrongFile", zipPath);

            if (entry.Length < 0 || entry.Length > maxTotalBytes - totalDeclaredBytes)
                throw new BackupValidationException("SettingsPage_Other_FullRestore_WrongFile", zipPath);
            totalDeclaredBytes += entry.Length;

            var rootName = isUserData ? UserDataEntry : SettingsEntry;
            var key = $"{rootName}/{relative}";
            if (!seen.Add(key))
                throw new BackupValidationException("SettingsPage_Other_FullRestore_WrongFile", zipPath);

            entries.Add((entry, isUserData, relative));
        }

        if (entries.Count == 0)
            throw new BackupValidationException("SettingsPage_Other_FullRestore_NotBackup", zipPath);

        if (!hasUserDataEntry || !hasSettingsEntry ||
            !seen.Contains($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}") ||
            !seen.Contains($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}"))
            throw new BackupValidationException("SettingsPage_Other_FullRestore_Incomplete", zipPath);

        foreach (var key in seen)
        {
            var slash = key.LastIndexOf('/');
            while (slash > 0)
            {
                var parent = key[..slash];
                if (seen.Contains(parent))
                    throw new BackupValidationException("SettingsPage_Other_FullRestore_WrongFile", zipPath);
                slash = parent.LastIndexOf('/');
            }
        }

        return entries;
    }

    private static void ExtractEntryWithBudget(ZipArchiveEntry entry, string destinationPath, string zipPath,
        ref long remainingBytes)
    {
        using Stream source = entry.Open();
        using FileStream destination = new(destinationPath, FileMode.Create, FileAccess.Write, FileShare.None);
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            int bytesRead;
            while ((bytesRead = source.Read(buffer, 0, buffer.Length)) > 0)
            {
                remainingBytes -= bytesRead;
                if (remainingBytes < 0)
                    throw new BackupValidationException("SettingsPage_Other_FullRestore_WrongFile", zipPath);
                destination.Write(buffer, 0, bytesRead);
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static IEnumerable<string> EnumerateBackupFiles(DirectoryInfo root, bool skipTransientFolders)
    {
        Stack<(DirectoryInfo Dir, bool IsRoot)> stack = new();
        stack.Push((root, true));
        while (stack.Count > 0)
        {
            (DirectoryInfo current, bool isRoot) = stack.Pop();
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) continue;

            foreach (FileInfo file in current.EnumerateFiles())
            {
                if ((file.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                yield return file.FullName;
            }

            foreach (DirectoryInfo subDir in current.EnumerateDirectories())
            {
                if ((subDir.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                if (skipTransientFolders && isRoot &&
                    (subDir.Name.Equals(TempEntry, StringComparison.OrdinalIgnoreCase) ||
                     subDir.Name.Equals(HotReloadEntry, StringComparison.OrdinalIgnoreCase)))
                    continue;
                stack.Push((subDir, false));
            }
        }
    }

    private static RestoreSlot CreateRestoreSlot(string name, DirectoryInfo root, string operationId)
    {
        var parent = root.Parent?.FullName
                     ?? throw new InvalidOperationException($"无法为数据目录创建事务目录：{root.FullName}");
        var targetPath = Path.TrimEndingDirectorySeparator(root.FullName);
        return new RestoreSlot(
            targetPath,
            Path.Combine(parent, $".{name}.stage-{operationId}"),
            Path.Combine(parent, $".{name}.old-{operationId}"),
            Directory.Exists(targetPath));
    }

    private static void RollbackSlots(RestoreSlot[] slots)
    {
        for (var i = slots.Length - 1; i >= 0; i--)
        {
            RestoreSlot slot = slots[i];
            if (slot.OriginalExisted)
            {
                if (!Directory.Exists(slot.OldPath)) continue;
                if (Directory.Exists(slot.TargetPath))
                {
                    var moveAsidePath = Directory.Exists(slot.StagePath)
                        ? $"{slot.StagePath}-rollback-{Guid.NewGuid():N}"
                        : slot.StagePath;
                    Directory.Move(slot.TargetPath, moveAsidePath);
                    try
                    {
                        Directory.Move(slot.OldPath, slot.TargetPath);
                    }
                    finally
                    {
                        TryDeleteDirectory(moveAsidePath);
                    }
                }
                else
                {
                    Directory.Move(slot.OldPath, slot.TargetPath);
                }
            }
            else if (Directory.Exists(slot.TargetPath))
            {
                FolderOperations.Delete(slot.TargetPath);
            }
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path)) FolderOperations.Delete(path);
        }
        catch
        {
            // 清理临时目录尽力而为，不能掩盖主流程结果
        }
    }

    private static bool IsSafeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) return false;
        var parts = relativePath.Replace('\\', '/').Split('/');
        return parts.All(part => part.Length > 0 &&
                                 part != "." &&
                                 part != ".." &&
                                 part == part.TrimEnd(' ', '.') &&
                                 part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                                 !IsWindowsReservedName(part));
    }

    private static bool IsWindowsReservedName(string fileName)
    {
        var dot = fileName.IndexOf('.');
        var stem = dot >= 0 ? fileName[..dot] : fileName;
        return ReservedDeviceNames.Contains(stem);
    }

    private static bool IsExpired(FullBackupRequest request)
    {
        DateTime createdUtc = request.CreatedAt.Kind == DateTimeKind.Unspecified
            ? DateTime.SpecifyKind(request.CreatedAt, DateTimeKind.Local).ToUniversalTime()
            : request.CreatedAt.ToUniversalTime();
        return DateTime.UtcNow - createdUtc > RequestExpiration;
    }

    private static bool IsValidRequestTarget(FullBackupRequest request) =>
        !string.IsNullOrWhiteSpace(request.Path) &&
        (request.Kind == RestoreKind
            ? File.Exists(request.Path)
            : request.Kind == BackupKind && Directory.Exists(request.Path));

    private static string CreateFileName() =>
        $"PotatoVN_{DateTime.Now:yy-MM-dd_HH-mm-ss}{BackupFileExtension}";

    private void WriteRequest(FullBackupRequest request)
    {
        var dir = Path.GetDirectoryName(_markerPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(_markerPath, JsonConvert.SerializeObject(request), Encoding.UTF8);
    }

    private FullBackupRequest? ReadRequest()
    {
        try
        {
            if (!File.Exists(_markerPath)) return null;
            return JsonConvert.DeserializeObject<FullBackupRequest>(File.ReadAllText(_markerPath));
        }
        catch
        {
            return null;
        }
    }

    private void DeleteRequest()
    {
        try
        {
            if (File.Exists(_markerPath)) File.Delete(_markerPath);
        }
        catch
        {
            // 删不掉也不影响启动，下次会被过期规则清掉
        }
    }

    private sealed record RestoreSlot(string TargetPath, string StagePath, string OldPath, bool OriginalExisted);

    private sealed class BackupValidationException(string messageKey, string? messageArg = null,
        Exception? innerException = null) : Exception(messageKey, innerException)
    {
        public string MessageKey { get; } = messageKey;
        public string? MessageArg { get; } = messageArg;
    }
}
