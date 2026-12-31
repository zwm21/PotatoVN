using System.Collections.ObjectModel;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Moq;
using Serilog.Events;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class ConsoleViewModelTest : ServiceTestBase
{
    private InMemoryLogSink _sink = null!;
    private ObservableCollection<Galgame> _games = null!;
    private ConsoleViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new InMemoryLogSink();
        _games = [];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(_games);
        BgTaskService.Setup(x => x.GetBgTasks()).Returns([]);
        _viewModel = new ConsoleViewModel(_sink, Settings, GalgameCollectionService.Object,
            BgTaskService.Object, InfoService.Object);
        _viewModel.OnNavigatedTo(null!);
    }

    private void Submit(string command)
    {
        _viewModel.CommandInput = command;
        _viewModel.SubmitCommand();
    }

    private string LastOutput => _viewModel.Entries[^1].Message;

    [Test]
    public void NavigateHistory_EmptyHistory_KeepsInput()
    {
        _viewModel.CommandInput = "draft";
        _viewModel.NavigateHistory(-1);
        _viewModel.NavigateHistory(1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("draft"));
    }

    [Test]
    public void NavigateHistory_SingleEntry_UpAndDownRestoreDraft()
    {
        Submit("help");
        _viewModel.CommandInput = "draft";

        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("help"));
        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("help"));
        _viewModel.NavigateHistory(1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("draft"));
        _viewModel.NavigateHistory(1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("draft"));
    }

    [Test]
    public void NavigateHistory_MultipleEntries_WalksNewestToOldestAndBack()
    {
        Submit("help");
        Submit("track");
        _viewModel.CommandInput = "draft";

        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("track"));
        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("help"));
        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("help"));
        _viewModel.NavigateHistory(1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("track"));
        _viewModel.NavigateHistory(1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("draft"));
    }

    [Test]
    public void SubmitCommand_DuplicateMovesToNewest()
    {
        Submit("help");
        Submit("track");
        Submit("help");
        _viewModel.CommandInput = "draft";

        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("help"));
        _viewModel.NavigateHistory(-1);
        Assert.That(_viewModel.CommandInput, Is.EqualTo("track"));
    }

    [Test]
    public void GameCommand_MatchesChineseOriginalAndExternalIds()
    {
        Galgame game = new("Original Title")
        {
            Ids = new string?[Galgame.PhraserNumber],
        };
        game.ChineseName.Value = "千恋万花";
        game.OriginalName.Value = "Senren Banka";
        game.Ids[(int)RssType.Bangumi] = "12345";
        game.Ids[(int)RssType.Vndb] = "678";
        _games.Add(game);

        Submit("game 千恋万花");
        Assert.That(LastOutput, Does.Contain("Uuid: " + game.Uuid.ToString("D")).And.Contain("BangumiId: 12345"));
        Submit("game Senren Banka");
        Assert.That(LastOutput, Does.Contain("Uuid: " + game.Uuid.ToString("D")));
        Submit("game 12345");
        Assert.That(LastOutput, Does.Contain("Uuid: " + game.Uuid.ToString("D")).And.Contain("BangumiId: 12345"));
        Submit("game v678");
        Assert.That(LastOutput, Does.Contain("Uuid: " + game.Uuid.ToString("D")).And.Contain("VndbId: 678"));
        Submit("game 千恋");
        Assert.That(LastOutput, Does.Contain("Uuid: " + game.Uuid.ToString("D")));
    }

    [Test]
    public void IncrementalSync_AppendsNewEntriesAndClearResetsEntries()
    {
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "before-command");
        Submit("help");
        Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("before-command"));
        Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("> help"));
        long latestBeforeClear = _sink.LatestSequenceId;

        Submit("clear");
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Entries, Is.Empty);
            Assert.That(_sink.Count, Is.EqualTo(0));
            Assert.That(_sink.LatestSequenceId, Is.GreaterThanOrEqualTo(latestBeforeClear));
        });

        Submit("help");
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Entries, Is.Not.Empty);
            Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("> help"));
            Assert.That(_sink.LatestSequenceId, Is.GreaterThan(latestBeforeClear));
        });
    }

    [Test]
    public void ConsoleListItem_ExceptionProperties_ExposeSummaryAndFullText()
    {
        ConsoleLogEntry entry = new(7, DateTime.Now, LogEventLevel.Error, ConsoleEntryKind.Log, "boom",
            "System.InvalidOperationException: bad\r\n   at Foo.Bar()");
        ConsoleListItem item = ConsoleListItem.Create(entry);
        Assert.Multiple(() =>
        {
            Assert.That(item.HasException, Is.True);
            Assert.That(item.ExceptionSummary, Is.EqualTo("System.InvalidOperationException: bad"));
            Assert.That(item.ExceptionDetail, Is.EqualTo(entry.Exception));
            Assert.That(item.IsExceptionExpanded, Is.False);
            Assert.That(item.ExceptionDetailVisibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(item.ExceptionSummaryVisibility, Is.EqualTo(Visibility.Visible));
        });

        item.ToggleExceptionCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(item.IsExceptionExpanded, Is.True);
            Assert.That(item.ExceptionDetailVisibility, Is.EqualTo(Visibility.Visible));
            Assert.That(item.ExceptionSummaryVisibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(item.BuildFullText(), Does.Contain("boom").And.Contain("System.InvalidOperationException"));
        });

        ConsoleListItem plain = ConsoleListItem.Create(
            new ConsoleLogEntry(8, DateTime.Now, LogEventLevel.Information, ConsoleEntryKind.Log, "ok", null));
        Assert.Multiple(() =>
        {
            Assert.That(plain.HasException, Is.False);
            Assert.That(plain.ExceptionAreaVisibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(plain.BuildFullText(), Is.EqualTo("[8] Information Log ok"));
        });
    }
}
