using System.IO.Compression;
using System.Security.Cryptography;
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

    /// <see cref="BackupKind"/> 或 <see cref="RestoreKind"/></summary>
    public string Kind { get; set; } = string.Empty;

    /// 备份时的目标文件夹，或恢复时的备份 zip 路径</summary>
    public string Path { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }
}

/// <summary>
/// 完整备份/恢复结果。<see cref="MessageKey"/> 是本地化 key，由调用方本地化后展示。
/// </summary>
public class FullBackupResult
{
    public bool Success { get; init; }
    public bool IsFatal { get; init; }
    public string MessageKey { get; init; } = string.Empty;
    public string? MessageArg { get; init; }

    public static FullBackupResult Ok(string messageKey, string? messageArg = null) =>
        new() { Success = true, MessageKey = messageKey, MessageArg = messageArg };

    public static FullBackupResult Fail(string messageKey, string? messageArg = null, bool isFatal = false) =>
        new() { Success = false, IsFatal = isFatal, MessageKey = messageKey, MessageArg = messageArg };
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
    private const string ImportBackupFolderName = "ImportBackup";
    private const string MarkerFileName = "PotatoVN_FullBackup.json";
    private const string RestoreWorkspaceName = ".PotatoVN.Restore";
    private const string RestoreJournalFileName = "journal.json";
    private const int RestoreJournalVersion = 1;

    /// <summary>崩溃残留的待处理请求超过该时长后直接丢弃，避免下次启动意外恢复数据</summary>
    private static readonly TimeSpan RequestExpiration = TimeSpan.FromMinutes(30);

    private readonly DirectoryInfo _localFolder;
    private readonly DirectoryInfo _settingsFolder;
    private readonly DirectoryInfo _tempFolder;
    private readonly string _markerPath;

    public FullBackupService(DirectoryInfo localFolder, DirectoryInfo settingsFolder, DirectoryInfo tempFolder,
        string? markerPath = null)
    {
        _localFolder = localFolder;
        _settingsFolder = settingsFolder;
        _tempFolder = tempFolder;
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
            new(GetStartupTempPath(localFolder.FullName)));
    }

    internal static string GetStartupTempPath(string localDataPath)
    {
        string normalizedPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(localDataPath)).ToUpperInvariant();
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedPath)))[..16];
        return Path.Combine(Path.GetTempPath(), "PotatoVN", $"StartupTemp-{hash}");
    }

    public static bool HasDefaultPendingRequest() => File.Exists(DefaultMarkerPath);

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

        if (DateTime.Now - request.CreatedAt > RequestExpiration)
        {
            DeleteRequest();
            return Task.FromResult<FullBackupResult?>(null);
        }

        bool valid = !string.IsNullOrWhiteSpace(request.Path) &&
                     (request.Kind == RestoreKind
                         ? File.Exists(request.Path)
                         : request.Kind == BackupKind && Directory.Exists(request.Path));
        if (!valid)
        {
            DeleteRequest();
            return Task.FromResult<FullBackupResult?>(FullBackupResult.Fail(request.Kind == RestoreKind
                ? "SettingsPage_Other_FullRestore_Missing"
                : "SettingsPage_Other_FullBackup_PathInvalid", request.Path));
        }

        return Task.Run(() =>
        {
            try
            {
                FullBackupResult result = request.Kind == RestoreKind
                    ? Restore(request.Path, report)
                    : Backup(request.Path, report);
                DeleteRequest();
                return (FullBackupResult?)result;
            }
            catch (Exception e)
            {
                // 无论成败都清掉标记，否则每次启动都会反复重试同一次操作
                DeleteRequest();
                return FullBackupResult.Fail(request.Kind == RestoreKind
                    ? "SettingsPage_Other_FullRestore_Fail"
                    : "SettingsPage_Other_FullBackup_Fail", e.Message);
            }
        });
    }

    public void RequestBackup(string targetDirectory) => WriteRequest(new FullBackupRequest
    {
        Kind = BackupKind, Path = targetDirectory, CreatedAt = DateTime.Now
    });

    public void RequestRestore(string backupFilePath) => WriteRequest(new FullBackupRequest
    {
        Kind = RestoreKind, Path = backupFilePath, CreatedAt = DateTime.Now
    });

    public Task<FullBackupResult?> RestoreAsync(string backupFilePath, Action<string, string?>? report = null)
    {
        if (!File.Exists(backupFilePath))
            return Task.FromResult<FullBackupResult?>(FullBackupResult.Fail(
                "SettingsPage_Other_FullRestore_Missing", backupFilePath));

        return Task.Run(() =>
        {
            try
            {
                return (FullBackupResult?)Restore(backupFilePath, report);
            }
            catch (Exception e)
            {
                return FullBackupResult.Fail("SettingsPage_Other_FullRestore_Fail", e.Message);
            }
        });
    }

    public bool HasPendingRequest() => File.Exists(_markerPath);

    public bool HasValidPendingRequest()
    {
        FullBackupRequest? request = ReadRequest();
        if (request is null || DateTime.Now - request.CreatedAt > RequestExpiration) return false;
        return !string.IsNullOrWhiteSpace(request.Path) &&
               (request.Kind == RestoreKind
                   ? File.Exists(request.Path)
                   : request.Kind == BackupKind && Directory.Exists(request.Path));
    }

    public FullBackupResult? RecoverInterruptedRestore()
    {
        string journalPath = GetJournalPath();
        if (!File.Exists(journalPath))
        {
            CleanupJournalTempFiles();
            return HasTransactionArtifacts()
                ? FullBackupResult.Fail("FullBackup_Fail", GetRestoreWorkspace(), true)
                : null;
        }

        try
        {
            RestoreJournal journal = ReadJournal(journalPath);
            if (journal.Phase == RestorePhase.Committed)
            {
                try
                {
                    CleanupCommittedRoots(journal);
                    DeleteJournal();
                    return null;
                }
                catch (Exception cleanupException)
                {
                    return FullBackupResult.Fail("FullBackup_Fail",
                        $"{GetRestoreWorkspace()}{Environment.NewLine}{cleanupException.Message}");
                }
            }

            if (journal.Phase is RestorePhase.Staging or RestorePhase.BackingUp)
            {
                CleanupStagingRoots(journal);
                DeleteJournal();
                return FullBackupResult.Fail("SettingsPage_Other_FullRestore_Fail", GetRestoreWorkspace());
            }

            journal.Phase = RestorePhase.RollingBack;
            TryWriteJournal(journal);
            RollbackRoots(journal);
            CleanupStagingRoots(journal);
            DeleteJournal();
            return FullBackupResult.Fail("SettingsPage_Other_FullRestore_Fail", GetRestoreWorkspace());
        }
        catch (Exception e)
        {
            return FullBackupResult.Fail("FullBackup_Fail", $"{GetRestoreWorkspace()}{Environment.NewLine}{e.Message}", true);
        }
    }

    private FullBackupResult Backup(string targetDirectory, Action<string, string?>? report)
    {
        try
        {
            ValidateBackupRoots();
        }
        catch (Exception e)
        {
            return FullBackupResult.Fail("SettingsPage_Other_FullBackup_NoData", e.Message);
        }

        string zipPath = Path.Combine(targetDirectory, CreateFileName());
        if (File.Exists(zipPath)) return FullBackupResult.Fail("SettingsPage_Other_FullBackup_FileExist", zipPath);

        var count = 0;
        try
        {
            using FileStream stream = new(zipPath, FileMode.CreateNew);
            using ZipArchive archive = new(stream, ZipArchiveMode.Create);
            foreach ((DirectoryInfo root, string entryName) in new[]
                     { (_localFolder, UserDataEntry), (_settingsFolder, SettingsEntry) })
            {
                report?.Invoke("FullBackup_Progress_Collecting", entryName);
                foreach (string file in Directory.EnumerateFiles(root.FullName, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(root.FullName, file);
                    // 非便携（且非 MSIX）时 Temp 位于 UserData 内部，不应进入备份
                    if (relative.Split('\\', '/')[0].Equals(TempEntry, StringComparison.OrdinalIgnoreCase)) continue;
                    archive.CreateEntryFromFile(file, $"{entryName}/{relative.Replace('\\', '/')}",
                        CompressionLevel.Optimal);
                    count++;
                }
            }

            if (count == 0)
            {
                stream.Dispose();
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

    private FullBackupResult Restore(string zipPath, Action<string, string?>? report)
    {
        if (HasActiveTransaction())
            return FullBackupResult.Fail("FullBackup_Fail", GetRestoreWorkspace(), true);

        List<(string EntryName, DirectoryInfo Root, string Relative)> entries = ReadValidatedEntries(zipPath);
        string operationId = Guid.NewGuid().ToString("N");
        List<RestoreRootJournal> roots =
        [
            CreateRootJournal(UserDataEntry, _localFolder, operationId),
            CreateRootJournal(SettingsEntry, _settingsFolder, operationId)
        ];
        RestoreJournal journal = new() { Version = RestoreJournalVersion, Phase = RestorePhase.Staging, Roots = roots };

        try
        {
            WriteJournal(journal);
            report?.Invoke("FullBackup_Progress_Collecting", null);
            foreach (RestoreRootJournal root in roots)
                Directory.CreateDirectory(root.StagePath);

            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                foreach ((string entryName, DirectoryInfo root, string relative) in entries)
                {
                    RestoreRootJournal target = ReferenceEquals(root, _localFolder) ? roots[0] : roots[1];
                    ZipArchiveEntry? entry = archive.GetEntry(entryName) ??
                                             throw new InvalidDataException($"备份包中找不到条目 {entryName}");
                    string dest = Path.Combine(target.StagePath, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                    entry.ExtractToFile(dest, true);
                }
            }

            ValidateStagedRoots(roots);
            journal.Phase = RestorePhase.BackingUp;
            WriteJournal(journal);

            report?.Invoke("FullBackup_Progress_BackingUp", null);
            BackupCurrentRoots(roots);

            journal.Phase = RestorePhase.Swapping;
            WriteJournal(journal);
            report?.Invoke("FullBackup_Progress_Replacing", null);
            SwapRoots(journal);

            journal.Phase = RestorePhase.Committed;
            WriteJournal(journal);
            try
            {
                CleanupCommittedRoots(journal);
                DeleteJournal();
            }
            catch
            {
                // 数据已提交；清理失败留给下次启动的 Committed 恢复流程，不能回滚已生效数据。
            }

            return FullBackupResult.Ok("SettingsPage_Other_FullRestore_Success", zipPath);
        }
        catch (Exception e)
        {
            report?.Invoke("FullBackup_Progress_RollingBack", null);
            bool isFatal = false;
            try
            {
                journal.Phase = RestorePhase.RollingBack;
                TryWriteJournal(journal);
                RollbackRoots(journal);
                CleanupStagingRoots(journal);
                DeleteJournal();
            }
            catch (Exception rollbackException)
            {
                isFatal = true;
                e = new AggregateException(e, rollbackException);
            }

            return FullBackupResult.Fail("SettingsPage_Other_FullRestore_Fail",
                isFatal ? $"{GetRestoreWorkspace()}{Environment.NewLine}{e.Message}" : e.Message, isFatal);
        }
    }

    private void ValidateBackupRoots()
    {
        ValidateRoot(_localFolder, LocalSettingsService.DatabaseFileName);
        ValidateRoot(_settingsFolder, LocalSettingsService.SettingDatabaseFileName);
    }

    private static void ValidateRoot(DirectoryInfo root, string databaseFileName)
    {
        if (!root.Exists) throw new InvalidDataException($"缺少数据目录 {root.FullName}");
        string databasePath = Path.Combine(root.FullName, databaseFileName);
        if (!File.Exists(databasePath)) throw new InvalidDataException($"缺少数据库文件 {databasePath}");
        ValidateDatabase(databasePath);
    }

    private static void ValidateStagedRoots(IEnumerable<RestoreRootJournal> roots)
    {
        foreach (RestoreRootJournal root in roots)
        {
            string databaseFileName = root.Name == UserDataEntry
                ? LocalSettingsService.DatabaseFileName
                : LocalSettingsService.SettingDatabaseFileName;
            ValidateRoot(new DirectoryInfo(root.StagePath), databaseFileName);
        }
    }

    private static void ValidateDatabase(string databasePath)
    {
        try
        {
            // 在内存副本上校验，避免损坏数据库占住正式或暂存文件句柄。
            byte[] bytes = File.ReadAllBytes(databasePath);
            using MemoryStream stream = new(bytes, writable: false);
            EngineSettings settings = new() { DataStream = stream, ReadOnly = true };
            using LiteEngine engine = new(settings);
            using LiteDatabase database = new(engine);
            _ = database.GetCollectionNames();
        }
        catch (Exception e)
        {
            throw new InvalidDataException($"数据库文件无效：{databasePath}", e);
        }
    }

    private List<(string EntryName, DirectoryInfo Root, string Relative)> ReadValidatedEntries(string zipPath)
    {
        List<(string EntryName, DirectoryInfo Root, string Relative)> entries = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        bool hasUserDataEntry = false;
        bool hasSettingsEntry = false;
        using (ZipArchive archive = ZipFile.OpenRead(zipPath))
        {
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue; // 目录条目
                string fullName = entry.FullName.Replace('\\', '/');
                DirectoryInfo? root = null;
                string? relative = null;
                if (fullName.StartsWith($"{UserDataEntry}/", StringComparison.OrdinalIgnoreCase))
                {
                    hasUserDataEntry = true;
                    root = _localFolder;
                    relative = fullName[(UserDataEntry.Length + 1)..];
                }
                else if (fullName.StartsWith($"{SettingsEntry}/", StringComparison.OrdinalIgnoreCase))
                {
                    hasSettingsEntry = true;
                    root = _settingsFolder;
                    relative = fullName[(SettingsEntry.Length + 1)..];
                }

                if (root is null || relative is null) continue; // 其他顶层条目直接忽略
                if (!IsSafeRelativePath(relative))
                    throw new InvalidDataException($"备份包含非法路径：{entry.FullName}");

                string rootName = ReferenceEquals(root, _localFolder) ? UserDataEntry : SettingsEntry;
                string key = $"{rootName}/{relative}";
                if (!seen.Add(key)) throw new InvalidDataException($"备份包含重复条目：{entry.FullName}");
                entries.Add((entry.FullName, root, relative));
            }
        }

        if (entries.Count == 0) throw new InvalidDataException("备份不包含可恢复数据");
        if (!hasUserDataEntry || !hasSettingsEntry ||
            !seen.Contains($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}") ||
            !seen.Contains($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}"))
            throw new InvalidDataException("备份缺少 UserData 或 Settings 数据库");

        foreach (string key in seen)
        {
            string? parent = Path.GetDirectoryName(key);
            while (parent is not null)
            {
                string normalizedParent = parent.Replace('\\', '/');
                if (seen.Contains(normalizedParent))
                    throw new InvalidDataException($"备份条目存在文件/目录冲突：{key}");
                parent = Path.GetDirectoryName(parent);
            }
        }

        return entries;
    }

    private void BackupCurrentRoots(IEnumerable<RestoreRootJournal> roots)
    {
        string importBackupPath = Path.Combine(_tempFolder.FullName, ImportBackupFolderName);
        if (IsPathInside(_localFolder.FullName, importBackupPath) ||
            IsPathInside(_settingsFolder.FullName, importBackupPath))
            importBackupPath = Path.Combine(GetStartupTempPath(_localFolder.FullName), ImportBackupFolderName);

        if (Directory.Exists(importBackupPath)) FolderOperations.Delete(importBackupPath);
        Directory.CreateDirectory(importBackupPath);
        foreach (RestoreRootJournal root in roots.Where(item => item.OriginalExisted))
            FolderOperations.Copy(root.TargetPath, Path.Combine(importBackupPath, root.Name));
    }

    private void SwapRoots(RestoreJournal journal)
    {
        foreach (RestoreRootJournal root in journal.Roots)
        {
            if (root.OriginalExisted)
            {
                if (!Directory.Exists(root.TargetPath)) throw new DirectoryNotFoundException(root.TargetPath);
                Directory.Move(root.TargetPath, root.OldPath);
                root.OldSaved = true;
                WriteJournal(journal);
            }

            if (!Directory.Exists(root.StagePath)) throw new DirectoryNotFoundException(root.StagePath);
            Directory.Move(root.StagePath, root.TargetPath);
            root.Installed = true;
            WriteJournal(journal);
        }
    }

    private void RollbackRoots(RestoreJournal journal)
    {
        foreach (RestoreRootJournal root in journal.Roots.AsEnumerable().Reverse())
        {
            bool oldExists = Directory.Exists(root.OldPath);
            if (oldExists && Directory.Exists(root.TargetPath))
            {
                if (Directory.Exists(root.StagePath)) throw new IOException($"回滚目标目录已存在：{root.StagePath}");
                Directory.Move(root.TargetPath, root.StagePath);
                root.Installed = false;
                TryWriteJournal(journal);
            }

            if (oldExists)
            {
                if (Directory.Exists(root.TargetPath)) throw new IOException($"回滚目标目录已存在：{root.TargetPath}");
                Directory.Move(root.OldPath, root.TargetPath);
                root.OldSaved = false;
                root.Installed = false;
                TryWriteJournal(journal);
            }
            else if (root.OldSaved && Directory.Exists(root.TargetPath) && Directory.Exists(root.StagePath))
            {
                // 原目录已迁回但 journal 未更新；stage 中存在被替换的新数据，按已完成回滚处理。
                root.OldSaved = false;
                root.Installed = false;
                TryWriteJournal(journal);
            }

            if (root.OriginalExisted && (root.OldSaved || root.Installed) &&
                !Directory.Exists(root.OldPath) && !Directory.Exists(root.StagePath))
                throw new DirectoryNotFoundException($"找不到导入前数据：{root.OldPath}");

            if (root.OriginalExisted && !Directory.Exists(root.TargetPath))
                throw new DirectoryNotFoundException($"无法恢复原数据目录：{root.TargetPath}");

            if (!root.OriginalExisted && Directory.Exists(root.TargetPath))
            {
                FolderOperations.Delete(root.TargetPath);
                root.Installed = false;
                TryWriteJournal(journal);
            }
        }
    }

    private static void CleanupCommittedRoots(RestoreJournal journal)
    {
        foreach (RestoreRootJournal root in journal.Roots)
        {
            if (Directory.Exists(root.OldPath)) FolderOperations.Delete(root.OldPath);
            if (Directory.Exists(root.StagePath)) FolderOperations.Delete(root.StagePath);
        }
    }

    private static void CleanupStagingRoots(RestoreJournal journal)
    {
        foreach (RestoreRootJournal root in journal.Roots)
            if (Directory.Exists(root.StagePath)) FolderOperations.Delete(root.StagePath);
    }

    private static RestoreRootJournal CreateRootJournal(string name, DirectoryInfo root, string operationId)
    {
        string? parent = root.Parent?.FullName;
        if (parent is null) throw new InvalidOperationException($"无法为数据目录创建事务目录：{root.FullName}");
        return new RestoreRootJournal
        {
            Name = name,
            TargetPath = root.FullName,
            StagePath = Path.Combine(parent, $".{name}.stage-{operationId}"),
            OldPath = Path.Combine(parent, $".{name}.old-{operationId}"),
            OriginalExisted = Directory.Exists(root.FullName)
        };
    }

    private string GetRestoreWorkspace() =>
        Path.Combine(_localFolder.Parent?.FullName ?? throw new InvalidOperationException("数据目录没有父目录"),
            RestoreWorkspaceName);

    private string GetJournalPath() => Path.Combine(GetRestoreWorkspace(), RestoreJournalFileName);

    private bool HasActiveTransaction() => File.Exists(GetJournalPath()) || HasTransactionArtifacts();

    private bool HasTransactionArtifacts()
    {
        foreach ((string name, DirectoryInfo root) in new[] { (UserDataEntry, _localFolder), (SettingsEntry, _settingsFolder) })
        {
            string? parent = root.Parent?.FullName;
            if (parent is null || !Directory.Exists(parent)) continue;
            string stagePrefix = $".{name}.stage-";
            string oldPrefix = $".{name}.old-";
            if (Directory.EnumerateDirectories(parent).Any(path =>
                    Path.GetFileName(path).StartsWith(stagePrefix, StringComparison.OrdinalIgnoreCase) ||
                    Path.GetFileName(path).StartsWith(oldPrefix, StringComparison.OrdinalIgnoreCase)))
                return true;
        }

        return false;
    }

    private RestoreJournal ReadJournal(string journalPath)
    {
        RestoreJournal? journal = JsonConvert.DeserializeObject<RestoreJournal>(File.ReadAllText(journalPath));
        if (journal is null || journal.Version != RestoreJournalVersion || journal.Roots is not { Count: 2 })
            throw new InvalidDataException("恢复事务记录无效");
        return journal;
    }

    private void WriteJournal(RestoreJournal journal)
    {
        string journalPath = GetJournalPath();
        Directory.CreateDirectory(GetRestoreWorkspace());
        string tempPath = journalPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (FileStream stream = new(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(journal));
                stream.Write(bytes);
                stream.Flush(true);
            }

            File.Move(tempPath, journalPath, true);
        }
        finally
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
        }
    }

    private void TryWriteJournal(RestoreJournal journal)
    {
        try
        {
            WriteJournal(journal);
        }
        catch
        {
            // 回滚应以磁盘现场为准，不能因为 journal 写入失败而放弃恢复原数据。
        }
    }

    private void DeleteJournal()
    {
        string journalPath = GetJournalPath();
        File.Delete(journalPath);
        CleanupJournalTempFiles();
        string workspace = GetRestoreWorkspace();
        if (Directory.Exists(workspace) && !Directory.EnumerateFileSystemEntries(workspace).Any())
            Directory.Delete(workspace);
    }

    private void CleanupJournalTempFiles()
    {
        string workspace = GetRestoreWorkspace();
        if (!Directory.Exists(workspace)) return;
        foreach (string file in Directory.EnumerateFiles(workspace, $"{RestoreJournalFileName}.*.tmp"))
            File.Delete(file);
    }

    private static bool IsSafeRelativePath(string relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath) || Path.IsPathRooted(relativePath)) return false;
        string[] parts = relativePath.Replace('\\', '/').Split('/');
        return parts.All(part => part.Length > 0 &&
                                part != "." &&
                                part != ".." &&
                                part == part.TrimEnd(' ', '.') &&
                                part.IndexOfAny(Path.GetInvalidFileNameChars()) < 0);
    }

    private static bool IsPathInside(string parentPath, string childPath)
    {
        string parent = Path.TrimEndingDirectorySeparator(Path.GetFullPath(parentPath));
        string child = Path.GetFullPath(childPath);
        return child.Equals(parent, StringComparison.OrdinalIgnoreCase) ||
               child.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private static string CreateFileName() =>
        $"PotatoVN_{DateTime.Now:yy-MM-dd_HH-mm-ss}{BackupFileExtension}";

    private void WriteRequest(FullBackupRequest request)
    {
        string? dir = Path.GetDirectoryName(_markerPath);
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

    private enum RestorePhase
    {
        Staging,
        BackingUp,
        Swapping,
        RollingBack,
        Committed
    }

    private sealed class RestoreJournal
    {
        public int Version { get; set; }
        public RestorePhase Phase { get; set; }
        public List<RestoreRootJournal> Roots { get; set; } = [];
    }

    private sealed class RestoreRootJournal
    {
        public string Name { get; set; } = string.Empty;
        public string TargetPath { get; set; } = string.Empty;
        public string StagePath { get; set; } = string.Empty;
        public string OldPath { get; set; } = string.Empty;
        public bool OriginalExisted { get; set; }
        public bool OldSaved { get; set; }
        public bool Installed { get; set; }
    }
}
