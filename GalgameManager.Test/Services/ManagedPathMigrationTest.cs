using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using LiteDB;
using Newtonsoft.Json;

namespace GalgameManager.Test.Services;

[TestFixture]
public class ManagedPathMigrationTest
{
    [Test]
    public async Task BackupRestore_MigratesManagedPathsToRelativeAndResolvesAgainstNewRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "potatovn-managed-path-", Guid.NewGuid().ToString("N"));
        DirectoryInfo userDataA = new(Path.Combine(root, "A", "UserData"));
        DirectoryInfo settingsA = new(Path.Combine(root, "A", "Settings"));
        DirectoryInfo tempA = new(Path.Combine(root, "A", "Temp"));
        DirectoryInfo target = new(Path.Combine(root, "Backup"));
        foreach (DirectoryInfo directory in new[] { userDataA, settingsA, tempA, target }) directory.Create();

        string legacyRoot = Path.Combine(root, "legacy", "PotatoVN-1.0.0-x64-portable", "UserData");
        string legacyImage = Path.Combine(legacyRoot, "Images", "cover.jpg");
        string legacyAvatar = Path.Combine(legacyRoot, "Images", "bgmAvatar.jpg");
        Guid gameId = Guid.NewGuid();

        try
        {
            BsonMapper.Global.EnumAsInteger = true;
            using (LiteDatabase database = new(Path.Combine(userDataA.FullName, LocalSettingsService.DatabaseFileName)))
            {
                Galgame game = new("测试游戏") { Uuid = gameId };
                game.ImagePath = new LockableProperty<string>(legacyImage);
                database.GetCollection<Galgame>("galgame").Insert(game);
            }

            using (LiteDatabase settingsDatabase = new(Path.Combine(settingsA.FullName,
                       LocalSettingsService.SettingDatabaseFileName)))
            {
                settingsDatabase.GetCollection<LocalSettingsService.SettingItem>("settings").Insert(
                    new LocalSettingsService.SettingItem
                    {
                        Key = KeyValues.BangumiAccount,
                        Value = JsonConvert.SerializeObject(new
                        {
                            BangumiAccessToken = "token",
                            Avatar = legacyAvatar
                        })
                    });
            }

            Directory.CreateDirectory(Path.Combine(userDataA.FullName, "Images"));
            File.WriteAllBytes(Path.Combine(userDataA.FullName, "Images", "cover.jpg"), [1]);
            File.WriteAllBytes(Path.Combine(userDataA.FullName, "Images", "bgmAvatar.jpg"), [1]);

            FullBackupService backupService = new(userDataA, settingsA, tempA,
                Path.Combine(root, "A-marker.json"));
            backupService.RequestBackup(target.FullName);
            FullBackupResult? backupResult = await backupService.RunPendingAsync();
            Assert.That(backupResult, Is.Not.Null);
            Assert.That(backupResult!.Success, Is.True);
            string backupFile = Directory.GetFiles(target.FullName, "*" + FullBackupService.BackupFileExtension).Single();

            DirectoryInfo userDataB = new(Path.Combine(root, "B", "UserData"));
            DirectoryInfo settingsB = new(Path.Combine(root, "B", "Settings"));
            DirectoryInfo tempB = new(Path.Combine(root, "B", "Temp"));
            foreach (DirectoryInfo directory in new[] { userDataB, settingsB, tempB }) directory.Create();
            FullBackupService restoreService = new(userDataB, settingsB, tempB,
                Path.Combine(root, "B-marker.json"));
            FullBackupResult? restoreResult = await restoreService.RestoreAsync(backupFile);
            Assert.That(restoreResult, Is.Not.Null);
            Assert.That(restoreResult!.Success, Is.True);

            using (LiteDatabase database = new(Path.Combine(userDataB.FullName, LocalSettingsService.DatabaseFileName)))
            {
                ImagePathRelocator.Relocate(database, userDataB.FullName);
                Galgame? game = database.GetCollection<Galgame>("galgame").FindById(gameId);
                Assert.That(game, Is.Not.Null);
                Assert.That(game!.ImagePath.Value, Is.EqualTo("Images/cover.jpg"));

                ManagedPathHelper.HydrateGalgame(game, userDataB.FullName);
                Assert.That(game.ImagePath.Value, Is.EqualTo(Path.Combine(userDataB.FullName, "Images", "cover.jpg")));
            }

            using (LiteDatabase settingsDatabase = new(Path.Combine(settingsB.FullName,
                       LocalSettingsService.SettingDatabaseFileName)))
            {
                ILiteCollection<LocalSettingsService.SettingItem> collection =
                    settingsDatabase.GetCollection<LocalSettingsService.SettingItem>("settings");
                LocalSettingsService.SettingItem item = collection.FindById(KeyValues.BangumiAccount)!;
                item.Value = ManagedPathHelper.NormalizeAccountJson(item.Value, userDataB.FullName);
                collection.Update(item);

                BgmAccount account = JsonConvert.DeserializeObject<BgmAccount>(item.Value)!;
                Assert.That(account.BangumiAccessToken, Is.EqualTo("token"));
                Assert.That(account.Avatar, Is.EqualTo("Images/bgmAvatar.jpg"));

                ManagedPathHelper.HydrateAccount(account, userDataB.FullName);
                Assert.That(account.Avatar, Is.EqualTo(Path.Combine(userDataB.FullName, "Images", "bgmAvatar.jpg")));
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }
}
