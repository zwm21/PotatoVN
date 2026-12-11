using System.IO.Compression;
using System.Text;
using GalgameManager.Helpers;
using GalgameManager.Services;
using LiteDB;
using Newtonsoft.Json;

namespace GalgameManager.Test.Services;

/// <summary>
/// 完整备份/恢复测试：UserData 与 Settings 两个文件夹的整包导出导入。<br/>
/// 服务通过构造函数注入路径，全部使用临时目录，不触碰真实用户数据。
/// </summary>
[TestFixture]
public class FullBackupServiceTest
{
    private const string UserDataEntry = "UserData";
    private const string SettingsEntry = "Settings";
    private const string GameCollection = "games";
    private const string SettingsCollection = "settings";

    private string _root = null!;
    private string _marker = null!;
    private DirectoryInfo _userData = null!;
    private DirectoryInfo _settings = null!;
    private DirectoryInfo _temp = null!;
    private DirectoryInfo _target = null!;
    private FullBackupService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "potatovn-fullbackup-" + Guid.NewGuid().ToString("N"));
        _userData = new DirectoryInfo(Path.Combine(_root, UserDataEntry));
        _settings = new DirectoryInfo(Path.Combine(_root, SettingsEntry));
        _temp = new DirectoryInfo(Path.Combine(_root, "Temp"));
        _target = new DirectoryInfo(Path.Combine(_root, "Target"));
        _marker = Path.Combine(_root, "marker.json");
        foreach (DirectoryInfo dir in new[] { _userData, _settings, _temp, _target }) dir.Create();
        SeedData();
        _service = new FullBackupService(_userData, _settings, _temp, _marker);
    }

    [TearDown]
    public void TearDown()
    {
        string startupTemp = FullBackupService.GetStartupTempPath(_userData.FullName);
        if (Directory.Exists(startupTemp)) DeleteDirectory(startupTemp);
        if (Directory.Exists(_root)) DeleteDirectory(_root);
    }

    private void SeedData()
    {
        CreateDatabase(_userData, LocalSettingsService.DatabaseFileName, GameCollection, "game-db");
        CreateDatabase(_settings, LocalSettingsService.SettingDatabaseFileName, SettingsCollection, "settings-db");
        Write(_userData, "data.txt", "game-data");
        Write(_settings, "settings.txt", "settings-data");
        // 非便携（且非 MSIX）时 Temp 位于 UserData 内部，不应进入备份
        Write(_userData, Path.Combine("Temp", "junk.bin"), "junk");
        Write(_userData, Path.Combine("Images", "cover.png"), "cover");
        Write(_userData, Path.Combine("Logs", "log.txt"), "log-content");
    }

    [Test]
    public async Task Backup_PacksBothFoldersAndSkipsTemp()
    {
        List<string> progress = [];
        _service.RequestBackup(_target.FullName);

        FullBackupResult? result = await _service.RunPendingAsync((key, arg) => progress.Add(key));

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Success, Is.True);
        Assert.That(progress, Is.Not.Empty, "应上报进度");
        Assert.That(File.Exists(_marker), Is.False, "完成后应清除待处理标记");

        string zip = Directory.GetFiles(_target.FullName, "*" + FullBackupService.BackupFileExtension).Single();
        using ZipArchive archive = ZipFile.OpenRead(zip);
        List<string> entries = archive.Entries.Select(e => e.FullName).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(entries, Contains.Item($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}"));
            Assert.That(entries, Contains.Item($"{UserDataEntry}/data.txt"));
            Assert.That(entries, Contains.Item($"{UserDataEntry}/Images/cover.png"));
            Assert.That(entries, Contains.Item($"{UserDataEntry}/Logs/log.txt"));
            Assert.That(entries, Contains.Item($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}"));
            Assert.That(entries, Contains.Item($"{SettingsEntry}/settings.txt"));
            Assert.That(entries.Any(e => e.StartsWith("Temp/")), Is.False, "Temp 不应进入备份");
        });
    }

    [Test]
    public async Task Restore_ReplacesCurrentDataWithBackup()
    {
        await RunBackupAsync();
        WriteDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection, "tampered");
        WriteDatabaseValue(_settings, LocalSettingsService.SettingDatabaseFileName, SettingsCollection, "tampered");
        Write(_userData, "data.txt", "tampered");
        Write(_userData, "new-game.txt", "should-be-gone");

        _service.RequestRestore(GetBackupFile());
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.True, $"{result.MessageKey} {result.MessageArg}");
        Assert.Multiple(() =>
        {
            Assert.That(ReadDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection),
                Is.EqualTo("game-db"));
            Assert.That(ReadDatabaseValue(_settings, LocalSettingsService.SettingDatabaseFileName, SettingsCollection),
                Is.EqualTo("settings-db"));
            Assert.That(Read(_userData, "data.txt"), Is.EqualTo("game-data"));
            Assert.That(Read(_settings, "settings.txt"), Is.EqualTo("settings-data"));
            Assert.That(File.Exists(Path.Combine(_userData.FullName, "new-game.txt")), Is.False,
                "备份中不存在的文件应被清除");
            Assert.That(File.Exists(Path.Combine(_userData.FullName, "Temp", "junk.bin")), Is.False);
            Assert.That(File.Exists(_marker), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public async Task Restore_IntoMissingFolders_CreatesBothFolders()
    {
        await RunBackupAsync();
        DeleteDirectory(_userData.FullName);
        DeleteDirectory(_settings.FullName);

        FullBackupResult? result = await _service.RestoreAsync(GetBackupFile());

        Assert.That(result!.Success, Is.True, $"{result.MessageKey} {result.MessageArg}");
        Assert.Multiple(() =>
        {
            Assert.That(ReadDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection),
                Is.EqualTo("game-db"));
            Assert.That(ReadDatabaseValue(_settings, LocalSettingsService.SettingDatabaseFileName, SettingsCollection),
                Is.EqualTo("settings-db"));
            Assert.That(File.Exists(_marker), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public async Task Restore_IntoMissingFolders_ExtractionFails_LeavesFoldersMissing()
    {
        string zipPath = Path.Combine(_target.FullName, "firstrun-midfail.pvnBackup.zip");
        CreateConflictZip(zipPath);
        DeleteDirectory(_userData.FullName);
        DeleteDirectory(_settings.FullName);

        FullBackupResult? result = await _service.RestoreAsync(zipPath);

        Assert.That(result!.Success, Is.False, $"{result.MessageKey} {result.MessageArg}");
        Assert.Multiple(() =>
        {
            Assert.That(Directory.Exists(_userData.FullName), Is.False);
            Assert.That(Directory.Exists(_settings.FullName), Is.False);
            Assert.That(File.Exists(_marker), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public async Task Restore_CorruptZip_DoesNotTouchCurrentData()
    {
        string badZip = Path.Combine(_target.FullName, "bad.pvnBackup.zip");
        await File.WriteAllTextAsync(badZip, "this is not a zip file");

        _service.RequestRestore(badZip);
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
    }

    [Test]
    public async Task Restore_ExtractionFailsMidWay_DoesNotTouchCurrentData()
    {
        string zipPath = Path.Combine(_target.FullName, "midfail.pvnBackup.zip");
        CreateConflictZip(zipPath);

        _service.RequestRestore(zipPath);
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
        Assert.Multiple(() =>
        {
            Assert.That(Directory.Exists(Path.Combine(_temp.FullName, "ImportBackup")), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public async Task Restore_InvalidDatabaseFiles_DoesNotTouchCurrentData()
    {
        string zipPath = Path.Combine(_target.FullName, "invalid-db.pvnBackup.zip");
        CreateZip(zipPath,
            ($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}", "not-a-database"),
            ($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}", "not-a-database"));

        FullBackupResult? result = await _service.RestoreAsync(zipPath);

        Assert.That(result!.Success, Is.False);
        Assert.That(result.IsFatal, Is.False, result.MessageArg);
        AssertCurrentDataIntact();
        Assert.That(HasTransactionArtifacts(), Is.False);
    }

    [Test]
    public async Task Restore_DuplicateEntries_IsRejected()
    {
        string zipPath = Path.Combine(_target.FullName, "duplicate.pvnBackup.zip");
        CreateZip(zipPath,
            ($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}", "one"),
            ($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}", "two"),
            ($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}", "three"));

        FullBackupResult? result = await _service.RestoreAsync(zipPath);

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
    }

    [Test]
    public async Task Restore_FileDirectoryConflict_IsRejected()
    {
        string zipPath = Path.Combine(_target.FullName, "conflict.pvnBackup.zip");
        CreateZip(zipPath,
            ($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}", "one"),
            ($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}/child", "two"),
            ($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}", "three"));

        FullBackupResult? result = await _service.RestoreAsync(zipPath);

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
    }

    [Test]
    public async Task Restore_ZipWithoutDataEntries_IsRejected()
    {
        string zipPath = Path.Combine(_target.FullName, "other.pvnBackup.zip");
        CreateZip(zipPath, ("readme.txt", "other"));

        _service.RequestRestore(zipPath);
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
    }

    [TestCase("UserData/pvn_data.db")]
    [TestCase("Settings/pvn_settings.db")]
    public async Task Restore_ZipWithOnlyOneDataRoot_IsRejected(string entryName)
    {
        string zipPath = Path.Combine(_target.FullName, "incomplete.pvnBackup.zip");
        CreateZip(zipPath, (entryName, "invalid"));

        FullBackupResult? result = await _service.RestoreAsync(zipPath);

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
    }

    [Test]
    public async Task Restore_EntryEscapingDataFolder_IsRejected()
    {
        string zipPath = Path.Combine(_target.FullName, "evil.pvnBackup.zip");
        CreateZip(zipPath,
            ($"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}", "invalid"),
            ($"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}", "invalid"),
            ($"{UserDataEntry}/../evil.txt", "evil"));

        _service.RequestRestore(zipPath);
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(File.Exists(Path.Combine(_root, "evil.txt")), Is.False, "不允许写出目标目录");
            Assert.That(Read(_userData, "data.txt"), Is.EqualTo("game-data"));
            Assert.That(Read(_settings, "settings.txt"), Is.EqualTo("settings-data"));
        });
    }

    [Test]
    public async Task Backup_MissingSettingsFolder_FailsWithoutCreatingArchive()
    {
        DeleteDirectory(_settings.FullName);
        _service.RequestBackup(_target.FullName);

        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        Assert.That(Directory.GetFiles(_target.FullName, "*" + FullBackupService.BackupFileExtension), Is.Empty);
    }

    [Test]
    public async Task Backup_MissingDatabaseFile_FailsWithoutCreatingArchive()
    {
        File.Delete(Path.Combine(_userData.FullName, LocalSettingsService.DatabaseFileName));
        _service.RequestBackup(_target.FullName);

        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        Assert.That(Directory.GetFiles(_target.FullName, "*" + FullBackupService.BackupFileExtension), Is.Empty);
    }

    [Test]
    public void RecoverInterruptedRestore_OriginalMovedBeforeJournalUpdate_RollsBack()
    {
        string operationId = Guid.NewGuid().ToString("N");
        string oldUserData = Path.Combine(_root, $".UserData.old-{operationId}");
        Directory.Move(_userData.FullName, oldUserData);
        WriteJournal(operationId, "Swapping", oldUserData, originalExisted: true, oldSaved: false, installed: false);

        FullBackupResult? result = _service.RecoverInterruptedRestore();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.IsFatal, Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(ReadDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection),
                Is.EqualTo("game-db"));
            Assert.That(Directory.Exists(oldUserData), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public void RecoverInterruptedRestore_NewRootInstalledBeforeJournalUpdate_RollsBack()
    {
        string operationId = Guid.NewGuid().ToString("N");
        string oldUserData = Path.Combine(_root, $".UserData.old-{operationId}");
        Directory.Move(_userData.FullName, oldUserData);
        _userData.Create();
        Write(_userData, "data.txt", "new-data");
        WriteJournal(operationId, "Swapping", oldUserData, originalExisted: true, oldSaved: false, installed: false);

        FullBackupResult? result = _service.RecoverInterruptedRestore();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.IsFatal, Is.False);
        Assert.Multiple(() =>
        {
            Assert.That(Read(_userData, "data.txt"), Is.EqualTo("game-data"));
            Assert.That(ReadDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection),
                Is.EqualTo("game-db"));
            Assert.That(Directory.Exists(oldUserData), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public void RecoverInterruptedRestore_RollbackCompletedBeforeJournalUpdate_IsIdempotent()
    {
        string operationId = Guid.NewGuid().ToString("N");
        string oldUserData = Path.Combine(_root, $".UserData.old-{operationId}");
        string stageUserData = Path.Combine(_root, $".UserData.stage-{operationId}");
        Directory.Move(_userData.FullName, oldUserData);
        Directory.Move(oldUserData, _userData.FullName);
        Directory.CreateDirectory(stageUserData);
        Write(new DirectoryInfo(stageUserData), "data.txt", "new-data");
        WriteJournal(operationId, "RollingBack", oldUserData, originalExisted: true, oldSaved: true, installed: true);

        FullBackupResult? result = _service.RecoverInterruptedRestore();

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.IsFatal, Is.False, result.MessageArg);
        Assert.Multiple(() =>
        {
            Assert.That(Read(_userData, "data.txt"), Is.EqualTo("game-data"));
            Assert.That(Directory.Exists(stageUserData), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public void RecoverInterruptedRestore_CommittedJournal_CleansOldAndKeepsNewData()
    {
        string operationId = Guid.NewGuid().ToString("N");
        string oldUserData = Path.Combine(_root, $".UserData.old-{operationId}");
        Directory.Move(_userData.FullName, oldUserData);
        _userData.Create();
        Write(_userData, "data.txt", "new-data");
        WriteJournal(operationId, "Committed", oldUserData, originalExisted: true, oldSaved: true, installed: true);

        FullBackupResult? result = _service.RecoverInterruptedRestore();

        Assert.That(result, Is.Null);
        Assert.Multiple(() =>
        {
            Assert.That(Read(_userData, "data.txt"), Is.EqualTo("new-data"));
            Assert.That(Directory.Exists(oldUserData), Is.False);
            Assert.That(HasTransactionArtifacts(), Is.False);
        });
    }

    [Test]
    public void GetStartupTempPath_IsStablePerDataDirectory()
    {
        string first = FullBackupService.GetStartupTempPath(_userData.FullName);
        string second = FullBackupService.GetStartupTempPath(_userData.FullName);
        string other = FullBackupService.GetStartupTempPath(Path.Combine(_root, "OtherUserData"));

        Assert.Multiple(() =>
        {
            Assert.That(second, Is.EqualTo(first));
            Assert.That(other, Is.Not.EqualTo(first));
        });
    }

    [Test]
    public async Task RunPending_WithoutRequest_DoesNothing()
    {
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result, Is.Null);
        AssertCurrentDataIntact();
    }

    [Test]
    public async Task Backup_MissingTargetDirectory_FailsAndClearsRequest()
    {
        _service.RequestBackup(Path.Combine(_root, "not-exist"));

        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        Assert.That(File.Exists(_marker), Is.False);
    }

    [Test]
    public async Task Restore_MissingBackupFile_FailsAndKeepsCurrentData()
    {
        _service.RequestRestore(Path.Combine(_target.FullName, "not-exist.pvnBackup.zip"));

        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result!.Success, Is.False);
        AssertCurrentDataIntact();
    }

    [Test]
    public async Task RunPending_StaleRequest_IsIgnored()
    {
        string backupPath = await CreateBackupZipAsync();
        await File.WriteAllTextAsync(_marker,
            $"{{\"Kind\":\"{FullBackupService.RestoreKind}\",\"Path\":\"{backupPath.Replace("\\", "\\\\")}\"," +
            "\"CreatedAt\":\"2000-01-01T00:00:00Z\"}", Encoding.UTF8);

        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result, Is.Null, "过期标记应被直接忽略");
        Assert.That(File.Exists(_marker), Is.False);
        AssertCurrentDataIntact();
    }

    [Test]
    public void HasValidPendingRequest_CorruptMarker_ReturnsFalse()
    {
        File.WriteAllText(_marker, "not-json");

        Assert.That(_service.HasValidPendingRequest(), Is.False);
    }

    [Test]
    public void HasValidPendingRequest_ValidRestore_ReturnsTrue()
    {
        string backupPath = Path.Combine(_target.FullName, "valid.pvnBackup.zip");
        File.WriteAllText(backupPath, "placeholder");
        _service.RequestRestore(backupPath);

        Assert.That(_service.HasValidPendingRequest(), Is.True);
    }

    [Test]
    public void Request_RoundTripsThroughMarkerFile()
    {
        _service.RequestBackup(_target.FullName);

        Assert.That(File.Exists(_marker), Is.True);
        Assert.That(_service.HasPendingRequest(), Is.True);

        _service.RequestRestore("dummy.pvnBackup.zip");

        Assert.That(File.Exists(_marker), Is.True);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task BackupAndRestore_PreservesLegacyDataTransferSettingsAndFiles(bool autoExportEnabled)
    {
        string legacySettings = $"{{\"autoExport\":{autoExportEnabled.ToString().ToLowerInvariant()}," +
                                "\"autoExportInterval\":1,\"maxBackupNumber\":3}";
        const string dataStatus = "{\"ImportGalgame\":false,\"ImportPageSettings\":false}";
        const string exportFileName = "PotatoVN_old.pvnExport.zip";
        Write(_settings, "legacy-settings.json", legacySettings);
        Write(_userData, "data.DataStatus.json", dataStatus);
        string exportPath = Path.Combine(_userData.FullName, exportFileName);
        using (ZipArchive exportArchive = ZipFile.Open(exportPath, ZipArchiveMode.Create))
        {
            using StreamWriter writer = new(exportArchive.CreateEntry("pvn_data.db").Open());
            writer.Write("legacy-export-db");
        }

        byte[] exportBytes = File.ReadAllBytes(exportPath);
        string backupPath = await CreateBackupZipAsync();
        WriteDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection, "changed-game-db");
        Write(_settings, "legacy-settings.json", "changed-settings");
        File.WriteAllText(exportPath, "changed-export");

        _service.RequestRestore(backupPath);
        FullBackupResult? result = await _service.RunPendingAsync();

        Assert.That(result, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(result!.Success, Is.True);
            Assert.That(ReadDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection),
                Is.EqualTo("game-db"));
            Assert.That(Read(_settings, "legacy-settings.json"), Is.EqualTo(legacySettings));
            Assert.That(Read(_userData, "data.DataStatus.json"), Is.EqualTo(dataStatus));
            Assert.That(File.ReadAllBytes(exportPath), Is.EqualTo(exportBytes));
            Assert.That(Read(_userData, Path.Combine("Images", "cover.png")), Is.EqualTo("cover"));
        });
    }

    private void AssertCurrentDataIntact()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ReadDatabaseValue(_userData, LocalSettingsService.DatabaseFileName, GameCollection),
                Is.EqualTo("game-db"));
            Assert.That(ReadDatabaseValue(_settings, LocalSettingsService.SettingDatabaseFileName, SettingsCollection),
                Is.EqualTo("settings-db"));
            Assert.That(Read(_userData, "data.txt"), Is.EqualTo("game-data"));
            Assert.That(Read(_settings, "settings.txt"), Is.EqualTo("settings-data"));
        });
    }

    private bool HasTransactionArtifacts() =>
        Directory.Exists(Path.Combine(_root, ".PotatoVN.Restore")) ||
        Directory.GetDirectories(_root, ".UserData.stage-*").Length > 0 ||
        Directory.GetDirectories(_root, ".UserData.old-*").Length > 0 ||
        Directory.GetDirectories(_root, ".Settings.stage-*").Length > 0 ||
        Directory.GetDirectories(_root, ".Settings.old-*").Length > 0;

    private void WriteJournal(string operationId, string phase, string oldUserData, bool originalExisted,
        bool oldSaved, bool installed)
    {
        string workspace = Path.Combine(_root, ".PotatoVN.Restore");
        Directory.CreateDirectory(workspace);
        object journal = new
        {
            Version = 1,
            Phase = phase,
            Roots = new[]
            {
                new
                {
                    Name = UserDataEntry,
                    TargetPath = _userData.FullName,
                    StagePath = Path.Combine(_root, $".UserData.stage-{operationId}"),
                    OldPath = oldUserData,
                    OriginalExisted = originalExisted,
                    OldSaved = oldSaved,
                    Installed = installed
                },
                new
                {
                    Name = SettingsEntry,
                    TargetPath = _settings.FullName,
                    StagePath = Path.Combine(_root, $".Settings.stage-{operationId}"),
                    OldPath = Path.Combine(_root, $".Settings.old-{operationId}"),
                    OriginalExisted = true,
                    OldSaved = false,
                    Installed = false
                }
            }
        };
        File.WriteAllText(Path.Combine(workspace, "journal.json"), JsonConvert.SerializeObject(journal));
    }

    private static void CreateDatabase(DirectoryInfo root, string fileName, string collectionName, string value)
    {
        using LiteDatabase database = new(Path.Combine(root.FullName, fileName));
        database.GetCollection<BsonDocument>(collectionName).Insert(new BsonDocument { ["value"] = value });
    }

    private static void WriteDatabaseValue(DirectoryInfo root, string fileName, string collectionName, string value)
    {
        using LiteDatabase database = new(Path.Combine(root.FullName, fileName));
        ILiteCollection<BsonDocument> collection = database.GetCollection<BsonDocument>(collectionName);
        collection.DeleteAll();
        collection.Insert(new BsonDocument { ["value"] = value });
    }

    private static string ReadDatabaseValue(DirectoryInfo root, string fileName, string collectionName)
    {
        using LiteDatabase database = new(new ConnectionString
        {
            Filename = Path.Combine(root.FullName, fileName),
            ReadOnly = true
        });
        return database.GetCollection<BsonDocument>(collectionName).FindAll().Single()["value"].AsString;
    }

    private static void Write(DirectoryInfo root, string relativePath, string content)
    {
        string path = Path.Combine(root.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    private static string Read(DirectoryInfo root, string relativePath) =>
        File.ReadAllText(Path.Combine(root.FullName, relativePath));

    private static void CreateZip(string zipPath, params (string Path, string Content)[] entries)
    {
        using ZipArchive archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach ((string path, string content) in entries)
        {
            using StreamWriter writer = new(archive.CreateEntry(path).Open());
            writer.Write(content);
        }
    }

    private void CreateConflictZip(string zipPath)
    {
        using ZipArchive archive = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        archive.CreateEntryFromFile(Path.Combine(_userData.FullName, LocalSettingsService.DatabaseFileName),
            $"{UserDataEntry}/{LocalSettingsService.DatabaseFileName}");
        archive.CreateEntryFromFile(Path.Combine(_settings.FullName, LocalSettingsService.SettingDatabaseFileName),
            $"{SettingsEntry}/{LocalSettingsService.SettingDatabaseFileName}");
        using (StreamWriter writer = new(archive.CreateEntry($"{UserDataEntry}/x").Open()))
            writer.Write("x");
        using (StreamWriter writer = new(archive.CreateEntry($"{UserDataEntry}/x/y").Open()))
            writer.Write("y");
    }

    private string GetBackupFile() =>
        Directory.GetFiles(_target.FullName, "*" + FullBackupService.BackupFileExtension).Single();

    private async Task<string> CreateBackupZipAsync()
    {
        _service.RequestBackup(_target.FullName);
        await _service.RunPendingAsync();
        return GetBackupFile();
    }

    private async Task RunBackupAsync()
    {
        _service.RequestBackup(_target.FullName);
        FullBackupResult? result = await _service.RunPendingAsync();
        Assert.That(result!.Success, Is.True);
    }

    private static void DeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        foreach (string file in Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(path, true);
    }
}
