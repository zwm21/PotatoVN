using GalgameManager.Core.Contracts.Services;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using Moq;
using Newtonsoft.Json;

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
}
