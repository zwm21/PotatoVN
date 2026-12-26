using System.Collections.ObjectModel;
using GalgameManager.Core.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class LocalFolderSourceServiceTest : ServiceTestBase
{
    [Test]
    public async Task FolderBaseSaveMeta_ConcurrentCalls_AreSerializedAndFinalMetaIsLatest()
    {
        string pvnPath = CreateDir("meta/.PotatoVN");
        Galgame game = new("初始名称");
        int saveCount = 0;
        Mock<IFileService> fileService = new();
        fileService.Setup(service => service.Save(
                It.IsAny<string>(), "meta.json", It.IsAny<GameMetaBackup>(),
                It.IsAny<JsonSerializerSettings?>()))
            .Callback<string, string, GameMetaBackup, JsonSerializerSettings?>((folder, file, content, settings) =>
            {
                Interlocked.Increment(ref saveCount);
                if (!Directory.Exists(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder, file), JsonConvert.SerializeObject(content, settings));
            });

        List<Task> tasks = [];
        for (var i = 1; i <= 12; i++)
        {
            game.Name.Value = $"状态{i}";
            tasks.Add(LocalFolderSourceService.FolderBaseSaveMeta(game, pvnPath, null, fileService.Object));
        }
        await Task.WhenAll(tasks);

        string metaFile = Path.Combine(pvnPath, "meta.json");
        Assert.That(File.Exists(metaFile), Is.True);
        GameMetaBackup? backup = JsonConvert.DeserializeObject<GameMetaBackup>(File.ReadAllText(metaFile));
        Assert.Multiple(() =>
        {
            Assert.That(saveCount, Is.EqualTo(12));
            Assert.That(backup, Is.Not.Null);
            Assert.That(backup!.Version, Is.EqualTo(GameMetaBackup.CurrentVersion));
            Assert.That(backup.Game?.Name.Value, Is.EqualTo("状态12"));
        });
    }

    [Test]
    public void CreateMetaSnapshot_MatchesDeepCloneJsonAndIsIndependentFromSource()
    {
        Galgame game = CreateFullyPopulatedGame();
        string expectedJson = JsonConvert.SerializeObject(game);

        Galgame snapshot = LocalFolderSourceService.CreateMetaSnapshot(game);
        string snapshotJson = JsonConvert.SerializeObject(snapshot);
        JToken expectedToken = JToken.Parse(expectedJson);
        JToken actualToken = JToken.Parse(snapshotJson);

        Assert.That(JToken.DeepEquals(actualToken, expectedToken), Is.True,
            $"snapshot JSON mismatch\nexpected: {expectedJson}\nactual:   {snapshotJson}");

        Assert.Multiple(() =>
        {
            Assert.That(snapshot, Is.Not.SameAs(game));
            Assert.That(snapshot.ImagePath, Is.Not.SameAs(game.ImagePath));
            Assert.That(snapshot.Name.IsLock, Is.True);
            Assert.That(snapshot.Characters, Is.Not.SameAs(game.Characters));
            Assert.That(snapshot.Characters[0], Is.Not.SameAs(game.Characters[0]));
            Assert.That(snapshot.Characters[0].Ids, Is.Not.SameAs(game.Characters[0].Ids));
            Assert.That(snapshot.Tags.Value, Is.Not.SameAs(game.Tags.Value));
            Assert.That(snapshot.PlayedTime, Is.Not.SameAs(game.PlayedTime));
            Assert.That(snapshot.KeyMappings, Is.Not.SameAs(game.KeyMappings));
            Assert.That(snapshot.KeyMappings[0], Is.Not.SameAs(game.KeyMappings[0]));
            Assert.That(snapshot.KeyMappings[0].From, Is.Not.SameAs(game.KeyMappings[0].From));
            Assert.That(snapshot.Ids, Is.Not.SameAs(game.Ids));
            Assert.That(snapshot.IdForPlugins, Is.Not.SameAs(game.IdForPlugins));
            Assert.That(snapshot.AutoFetchStatus, Is.Not.SameAs(game.AutoFetchStatus));
        });

        // 修改原游戏的所有可变状态不应影响快照
        game.Name.ForceSet("修改后的名称");
        game.Characters[0].Name = "修改后的角色";
        game.Characters[0].Ids[0] = "changed";
        game.Characters.Add(new GalgameCharacter { Name = "新增角色" });
        game.Tags.Value!.Add("new-tag");
        game.PlayedTime["2026-01-01"] = 999;
        game.PlayedTime["2026-01-03"] = 10;
        game.KeyMappings[0].From.Add(99);
        game.KeyMappings[0].Remark = "changed";
        game.KeyMappings.Add(new KeyMapping { From = [7], To = [8] });
        game.Ids[0] = "changed";
        game.IdForPlugins[100] = "changed";
        game.AutoFetchStatus.HeaderImage = false;
#pragma warning disable CS0618
        game.DetectedSavePath = GamePortablePath.Create("changed", @"C:\Games\Changed");
#pragma warning restore CS0618

        string snapshotAfterMutationJson = JsonConvert.SerializeObject(snapshot);
        Assert.Multiple(() =>
        {
            Assert.That(JToken.DeepEquals(JToken.Parse(snapshotAfterMutationJson), expectedToken), Is.True,
                $"snapshot mutated after source change\nexpected: {expectedJson}\nactual:   {snapshotAfterMutationJson}");
            Assert.That(snapshot.Name.Value, Is.EqualTo("完整游戏"));
            Assert.That(snapshot.Characters, Has.Count.EqualTo(2));
            Assert.That(snapshot.Characters[0].Name, Is.EqualTo("角色1"));
            Assert.That(snapshot.Characters[0].Ids[0], Is.EqualTo("c1"));
            Assert.That(snapshot.Tags.Value, Is.EqualTo(new[] { "tag1", "tag2" }));
            Assert.That(snapshot.PlayedTime["2026-01-01"], Is.EqualTo(30));
            Assert.That(snapshot.PlayedTime.ContainsKey("2026-01-03"), Is.False);
            Assert.That(snapshot.KeyMappings, Has.Count.EqualTo(1));
            Assert.That(snapshot.KeyMappings[0].From, Is.EqualTo(new[] { 1, 2 }));
            Assert.That(snapshot.Ids[0], Is.EqualTo("bgm1"));
            Assert.That(snapshot.IdForPlugins[100], Is.EqualTo("plugin-id"));
            Assert.That(snapshot.AutoFetchStatus.HeaderImage, Is.True);
        });
    }

    private static Galgame CreateFullyPopulatedGame()
    {
        Galgame game = new("完整游戏")
        {
            Uuid = Guid.NewGuid(),
            ImagePath = new LockableProperty<string>("Images/cover.png") { IsLock = true },
            HeaderImagePath = new LockableProperty<string?>("Images/header.png") { IsLock = true },
            HeaderImageUrl = "https://example.com/header.png",
            PlayedTime = new Dictionary<string, int> { ["2026-01-01"] = 30, ["2026-01-02"] = 45 },
            Name = new LockableProperty<string>("完整游戏") { IsLock = true },
            CnName = "中文名",
            OriginalName = new LockableProperty<string>("オリジナル") { IsLock = true },
            ChineseName = new LockableProperty<string>("中文译名") { IsLock = true },
            Description = new LockableProperty<string>("简介") { IsLock = true },
            Developer = new LockableProperty<string>("开发商") { IsLock = true },
            Engine = new LockableProperty<string>("引擎") { IsLock = true },
            LastPlayTime = new DateTime(2026, 2, 3, 4, 5, 6, DateTimeKind.Utc),
            ExpectedPlayTime = new LockableProperty<string>("10h") { IsLock = true },
            Rating = new LockableProperty<float>(8.5f) { IsLock = true },
            ReleaseDate = new LockableProperty<DateTime>(new DateTime(2025, 5, 6)) { IsLock = true },
            LastFetchInfoTime = new DateTime(2026, 3, 4),
            AddTime = new DateTime(2025, 1, 2),
            PlayCount = 3,
            Tags = new LockableProperty<ObservableCollection<string>>(
                new ObservableCollection<string> { "tag1", "tag2" }) { IsLock = true },
            TotalPlayTime = 75,
            EnableMagpie = true,
            MuteInBackground = true,
            KeyReMap = true,
            KeyMappings =
            [
                new KeyMapping
                {
                    From = [1, 2],
                    To = [3, 4],
                    Remark = "映射",
                    IsEnabled = true,
                    IsGlobal = true,
                },
            ],
            RssType = RssType.Vndb,
            PlayType = PlayType.Playing,
            Ids = ["bgm1", "vndb1", "ymgal1", "pvn1", "steam1", null, null, null, "mixed"],
            IdForPlugins = new Dictionary<int, string?> { [100] = "plugin-id", [101] = null },
            PreferredInstallationId = Guid.NewGuid(),
            Comment = "评论",
            MyRate = 9,
            PrivateComment = true,
            PvnUpdate = true,
            PvnUploadProperties = PvnUploadProperties.All,
            AutoFetchStatus = new Galgame.GalgameAutoFetchStatus { HeaderImage = true, Staff = true },
        };
        game.Characters.Add(new GalgameCharacter
        {
            Ids = ["c1", null, null, null, null, null, null, null, null],
            Name = "角色1",
            Relation = "主角",
            PreviewImagePath = "Images/c1_preview.png",
            ImagePath = "Images/c1.png",
            Summary = "角色简介",
            Gender = Gender.Female,
            BirthYear = 2000,
            BirthMon = 12,
            BirthDay = 31,
            BirthDate = "2000-12-31",
            BloodType = "A",
            Height = "160",
            Weight = "50",
            BWH = "80/60/85",
        });
        game.Characters.Add(new GalgameCharacter
        {
            Ids = ["c2", null, null, null, null, null, null, null, null],
            Name = "角色2",
            Relation = "配角",
            PreviewImagePath = "Images/c2_preview.png",
            ImagePath = "Images/c2.png",
            Summary = "配角简介",
            Gender = Gender.Male,
            BirthYear = 1999,
            BirthMon = 1,
            BirthDay = 2,
            BirthDate = "1999-01-02",
            BloodType = "B",
            Height = "175",
            Weight = "65",
            BWH = "90/70/90",
        });
#pragma warning disable CS0618
        game.Path = "legacy/path";
        game.DetectedSavePosition = "legacy/save";
        game.ExePath = "legacy/game.exe";
        game.ExeArguments = "-arg";
        game.ProcessName = "game";
        game.TextPath = "legacy/text.txt";
        game.RunAsAdmin = true;
        game.RunInLocaleEmulator = true;
        game.DetectedSavePath = GamePortablePath.Create("%GameRoot%/save", @"C:\Games\Test");
        game.SavePath = "legacy/cloud/save";
        game.HighDpi = true;
#pragma warning restore CS0618
        return game;
    }
}
