using System.Diagnostics;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class GameLaunchServiceTest : ServiceTestBase
{
    private GameLaunchService CreateService()
    {
        IJumpListService jumpListService = Mock.Of<IJumpListService>();
        IGalgameSourceCollectionService sourceService = Mock.Of<IGalgameSourceCollectionService>();
        IMessenger messenger = new WeakReferenceMessenger();
        GalgameCollectionService gameService = new(Settings, jumpListService, sourceService,
            InfoService.Object, BgTaskService.Object, messenger);
        return new GameLaunchService(gameService, sourceService, Settings, jumpListService,
            BgTaskService.Object, InfoService.Object, messenger);
    }

    private GalgameAndPath CreateInstallation(Galgame game) =>
        new(game, Path.Combine(TestDir, Guid.NewGuid().ToString("N")), new GalgameFolderSource());

    [Test]
    public async Task AddPlayTimeTask_ActiveLogicalGame_DoesNotAddDuplicate()
    {
        Galgame game = new();
        RecordPlayTimeTask active = new(Settings, GalgameCollectionService.Object) { Galgame = game };
        RecordPlayTimeTask duplicate = new(Settings, GalgameCollectionService.Object)
        {
            Galgame = new Galgame { Uuid = game.Uuid },
            InstallationId = Guid.NewGuid(),
        };
        BgTaskService.Setup(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D"))).Returns(active);

        await CreateService().AddPlayTimeTaskAsync(duplicate);

        BgTaskService.Verify(x => x.AddBgTask(It.IsAny<BgTaskBase>()), Times.Never);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void AddPlayTimeTask_NoActiveTask_ReturnsBackgroundTaskCompletion(bool missingGame)
    {
        RecordPlayTimeTask task = new(Settings, GalgameCollectionService.Object)
        {
            Galgame = missingGame ? null : new Galgame(),
        };
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BgTaskService.Setup(x => x.AddBgTask(task)).Returns(completion.Task);

        Task result = CreateService().AddPlayTimeTaskAsync(task);

        Assert.That(result, Is.SameAs(completion.Task));
        BgTaskService.Verify(x => x.AddBgTask(task), Times.Once);
        BgTaskService.Verify(x => x.GetBgTask<RecordPlayTimeTask>(It.IsAny<string>()),
            missingGame ? Times.Never() : Times.Once());
        completion.SetResult();
    }

    [Test]
    public async Task LaunchAsync_ActivePlayTimeTask_RejectsBeforeStartingProcess()
    {
        Galgame game = new();
        RecordPlayTimeTask active = new(Settings, GalgameCollectionService.Object) { Galgame = game };
        BgTaskService.Setup(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D"))).Returns(active);
        GameLaunchService service = CreateService();

        await service.LaunchAsync(game, CreateInstallation(game));

        InfoService.Verify(x => x.Log(It.IsAny<Microsoft.UI.Xaml.Controls.InfoBarSeverity>(),
            It.Is<string>(message => message.Contains("play-time task already active"))), Times.Once);
        BgTaskService.Verify(x => x.AddBgTask(It.IsAny<BgTaskBase>()), Times.Never);
    }

    [Test]
    public async Task LaunchAsync_ConcurrentInstallationsOfSameGame_OnlyOneEntersLaunch()
    {
        Galgame game = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BgTaskService.Setup(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D")))
            .Returns(() =>
            {
                entered.TrySetResult();
                release.Task.GetAwaiter().GetResult();
                return null;
            });
        GameLaunchService service = CreateService();
        GalgameAndPath first = CreateInstallation(game);
        GalgameAndPath second = CreateInstallation(game);
        Task launch = Task.Run(() => service.LaunchAsync(game, first));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.LaunchAsync(game, second);
            BgTaskService.Verify(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D")), Times.Once);
            InfoService.Verify(x => x.Log(It.IsAny<Microsoft.UI.Xaml.Controls.InfoBarSeverity>(),
                It.Is<string>(message => message.Contains("launch request already in progress"))), Times.Once);
        }
        finally
        {
            release.TrySetResult();
            await launch;
        }
    }

    [Test]
    public async Task LaunchAsync_DifferentGames_CanEnterIndependently()
    {
        Galgame firstGame = new();
        Galgame secondGame = new();
        TaskCompletionSource entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BgTaskService.Setup(x => x.GetBgTask<RecordPlayTimeTask>(firstGame.Uuid.ToString("D")))
            .Returns(() =>
            {
                entered.TrySetResult();
                release.Task.GetAwaiter().GetResult();
                return null;
            });
        GameLaunchService service = CreateService();
        GalgameAndPath first = CreateInstallation(firstGame);
        GalgameAndPath second = CreateInstallation(secondGame);
        Task launch = Task.Run(() => service.LaunchAsync(firstGame, first));
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await service.LaunchAsync(secondGame, second);
            BgTaskService.Verify(x => x.GetBgTask<RecordPlayTimeTask>(secondGame.Uuid.ToString("D")), Times.Once);
        }
        finally
        {
            release.TrySetResult();
            await launch;
        }
    }

    [Test]
    public async Task LaunchAsync_UnavailablePath_ReleasesLaunchState()
    {
        GameLaunchService service = CreateService();
        Galgame game = new();
        GalgameAndPath installation = CreateInstallation(game);

        await service.LaunchAsync(game, installation);
        await service.LaunchAsync(game, installation);

        BgTaskService.Verify(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D")), Times.Exactly(2));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LaunchAsync_ExceptionOrCancellation_ReleasesLaunchState(bool cancellation)
    {
        GameLaunchService service = CreateService();
        Galgame game = new();
        GalgameAndPath installation = CreateInstallation(game);
        Exception exception = cancellation ? new TaskCanceledException() : new InvalidOperationException();
        BgTaskService.Setup(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D"))).Throws(exception);
        Assert.That(async () => await service.LaunchAsync(game, installation), Throws.TypeOf(exception.GetType()));

        BgTaskService.Setup(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D"))).Returns((RecordPlayTimeTask?)null);
        await service.LaunchAsync(game, installation);
        BgTaskService.Verify(x => x.GetBgTask<RecordPlayTimeTask>(game.Uuid.ToString("D")), Times.Exactly(2));
    }

    [Test]
    public void RecordPlayTimeTask_WithPreExistingSnapshot_DoesNotBlacklistNewProcessId()
    {
        Galgame game = new("启动器游戏");
        string gameDirectory = CreateDir("snapshot-game");
        GalgameFolderSource source = new() { Path = TestDir, Name = "Test" };
        GalgameAndPath installation = source.AddGalgame(game, gameDirectory);
        int[] preExistingProcessIds = [111, 222];
        using Process process = StartExitedProcess();

        RecordPlayTimeTask task = new(Settings, GalgameCollectionService.Object, game, process,
            installation.EntryId, preExistingProcessIds);

        Assert.Multiple(() =>
        {
            Assert.That(task.KnownProcessIds, Is.EquivalentTo(preExistingProcessIds));
            Assert.That(task.KnownProcessIds, Does.Not.Contains(process.Id));
            Assert.That(task.DirectoryPrefix, Is.EqualTo(GameProcessDetector.GetDirectoryPrefix(gameDirectory)));
        });
    }

    [Test]
    public void RecordPlayTimeTask_WhenProcessAlreadyExited_StillInitializesTrackingState()
    {
        Galgame game = new("启动器游戏");
        string gameDirectory = CreateDir("exited-game");
        GalgameFolderSource source = new() { Path = TestDir, Name = "Test" };
        GalgameAndPath installation = source.AddGalgame(game, gameDirectory);
        using Process process = StartExitedProcess();

        RecordPlayTimeTask task = new(Settings, GalgameCollectionService.Object, game, process,
            installation.EntryId, null);

        Assert.Multiple(() =>
        {
            Assert.That(task.Galgame, Is.SameAs(game));
            Assert.That(task.InstallationId, Is.EqualTo(installation.EntryId));
            Assert.That(task.DirectoryPrefix, Is.EqualTo(GameProcessDetector.GetDirectoryPrefix(gameDirectory)));
            Assert.That(task.IsTracking, Is.True);
            Assert.That(task.GetTrackingSnapshot().ProcessId, Is.EqualTo(process.Id));
        });
    }

    [Test]
    public void KeyMappingTask_OnSearch_MatchesUuidCaseInsensitively()
    {
        Galgame game = new();
        KeyMappingTask task = new() { Galgame = game };

        Assert.Multiple(() =>
        {
            Assert.That(task.OnSearch(game.Uuid.ToString("D")), Is.True);
            Assert.That(task.OnSearch(game.Uuid.ToString("D").ToUpperInvariant()), Is.True);
            Assert.That(task.OnSearch(Guid.NewGuid().ToString("D")), Is.False);
        });
    }

    [Test]
    public async Task AddKeyMappingTask_ActiveLogicalGame_DoesNotAddDuplicate()
    {
        Galgame game = new();
        KeyMappingTask active = new() { Galgame = game };
        KeyMappingTask duplicate = new() { Galgame = new Galgame { Uuid = game.Uuid } };
        BgTaskService.Setup(x => x.GetBgTask<KeyMappingTask>(game.Uuid.ToString("D"))).Returns(active);

        await CreateService().AddKeyMappingTaskAsync(duplicate);

        BgTaskService.Verify(x => x.AddBgTask(It.IsAny<BgTaskBase>()), Times.Never);
        InfoService.Verify(x => x.Log(It.IsAny<Microsoft.UI.Xaml.Controls.InfoBarSeverity>(),
            It.Is<string>(message => message.Contains("key-mapping task already active"))), Times.Once);
    }

    [Test]
    public void AddKeyMappingTask_NoActiveTask_ReturnsBackgroundTaskCompletion()
    {
        Galgame game = new();
        KeyMappingTask task = new() { Galgame = game };
        TaskCompletionSource completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
        BgTaskService.Setup(x => x.AddBgTask(task)).Returns(completion.Task);

        Task result = CreateService().AddKeyMappingTaskAsync(task);

        Assert.That(result, Is.SameAs(completion.Task));
        BgTaskService.Verify(x => x.AddBgTask(task), Times.Once);
        BgTaskService.Verify(x => x.GetBgTask<KeyMappingTask>(game.Uuid.ToString("D")), Times.Once);
        completion.SetResult();
    }

    private static Process StartExitedProcess()
    {
        Process process = new()
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = Environment.GetEnvironmentVariable("ComSpec") ?? "cmd.exe",
                Arguments = "/c exit 0",
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        process.Start();
        process.WaitForExit();
        return process;
    }
}
