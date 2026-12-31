using System.Collections.ObjectModel;
using System.Collections.Specialized;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Moq;
using Serilog.Events;
using Serilog.Parsing;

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

    private void EmitLog(LogEventLevel level, string message, Exception? exception = null) =>
        _sink.Emit(new LogEvent(DateTimeOffset.Now, level, exception,
            new MessageTemplateParser().Parse(message), []));

    [Test]
    public async Task Keyword_IsDebouncedAndBatchRebuilt()
    {
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "alpha-line");
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "beta-line");
        List<NotifyCollectionChangedAction> actions = [];
        _viewModel.Entries.CollectionChanged += (_, args) => actions.Add(args.Action);

        _viewModel.Keyword = "alpha";
        Assert.That(_viewModel.Entries, Is.Empty);

        await Task.Delay(350);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Entries.Select(e => e.Message), Is.EqualTo(new[] { "alpha-line" }));
            Assert.That(actions, Is.EqualTo(new[] { NotifyCollectionChangedAction.Reset }));
        });
    }

    [Test]
    public void Keyword_RapidChanges_OnlyFinalFilterAppliesAfterFlush()
    {
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "alpha-line");
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "beta-line");

        _viewModel.Keyword = "alpha";
        _viewModel.Keyword = "beta";
        _viewModel.FlushKeywordDebounce();

        Assert.That(_viewModel.Entries.Select(e => e.Message), Is.EqualTo(new[] { "beta-line" }));
    }

    [Test]
    public void TogglePause_HoldsNewEntriesAndResumesWithBacklog()
    {
        Submit("track");
        int baseline = _viewModel.Entries.Count;
        _viewModel.TogglePauseCommand.Execute(null);
        Assert.That(_viewModel.IsPaused, Is.True);

        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "paused-line");
        Submit("track");
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Entries.Count, Is.EqualTo(baseline));
            Assert.That(_viewModel.PausedBacklogCount, Is.GreaterThanOrEqualTo(1));
            Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Not.Contain("paused-line"));
        });

        _viewModel.TogglePauseCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsPaused, Is.False);
            Assert.That(_viewModel.PausedBacklogCount, Is.EqualTo(0));
            Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("paused-line"));
        });
    }

    [Test]
    public void LevelCounts_AndDuplicateCompaction_UpdateIncrementally()
    {
        EmitLog(LogEventLevel.Verbose, "repeat");
        EmitLog(LogEventLevel.Debug, "repeat");
        EmitLog(LogEventLevel.Information, "repeat");
        EmitLog(LogEventLevel.Information, "repeat");
        EmitLog(LogEventLevel.Warning, "warn");
        EmitLog(LogEventLevel.Error, "err");
        EmitLog(LogEventLevel.Fatal, "fatal");
        Submit("track");

        ConsoleLevelOption all = _viewModel.LevelOptions.First(o => o.Level is null);
        ConsoleLevelOption debug = _viewModel.LevelOptions.First(o => o.Level == LogEventLevel.Debug);
        ConsoleLevelOption info = _viewModel.LevelOptions.First(o => o.Level == LogEventLevel.Information);
        ConsoleLevelOption warning = _viewModel.LevelOptions.First(o => o.Level == LogEventLevel.Warning);
        ConsoleLevelOption error = _viewModel.LevelOptions.First(o => o.Level == LogEventLevel.Error);
        ConsoleListItem folded = _viewModel.Entries.Single(
            e => e.Message == "repeat" && e.Entry.Level == LogEventLevel.Information);

        Assert.Multiple(() =>
        {
            Assert.That(debug.Count, Is.EqualTo(2));
            Assert.That(info.Count, Is.EqualTo(2));
            Assert.That(warning.Count, Is.EqualTo(1));
            Assert.That(error.Count, Is.EqualTo(2));
            Assert.That(all.Count, Is.EqualTo(7));
            Assert.That(_viewModel.Entries.Count(e => e.Message == "repeat"), Is.EqualTo(3));
            Assert.That(folded.RepeatCount, Is.EqualTo(2));
            Assert.That(folded.CountBadge, Is.EqualTo("×2"));
        });

        _viewModel.CompactDuplicates = false;
        Assert.That(_viewModel.Entries.Count(e => e.Message == "repeat"), Is.EqualTo(4));
    }

    [Test]
    public async Task Keyword_AfterDebounceCompletes_CanChangeAndFlushWithoutDisposedException()
    {
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "alpha-line");
        _viewModel.Keyword = "alpha";
        await Task.Delay(350);
        Assert.That(_viewModel.Entries.Select(e => e.Message), Is.EqualTo(new[] { "alpha-line" }));

        _viewModel.FlushKeywordDebounce();
        _viewModel.Keyword = "beta";
        Assert.DoesNotThrow(() => _viewModel.FlushKeywordDebounce());
        Assert.That(_viewModel.Entries, Is.Empty);
    }

    [Test]
    public void Clear_ResetsUserScrolledAway()
    {
        Submit("help");
        _viewModel.NotifyUserScrolledAway();
        Assert.That(_viewModel.IsUserScrolledAway, Is.True);

        _viewModel.ClearCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsUserScrolledAway, Is.False);
            Assert.That(_viewModel.ScrollToBottomVisibility, Is.EqualTo(Visibility.Collapsed));
        });
    }

    [Test]
    public void ConsoleListItem_BuildFullText_IncludesRepeatCount()
    {
        ConsoleLogEntry entry = new(9, DateTime.Now, LogEventLevel.Information, ConsoleEntryKind.Log, "same", null);
        ConsoleListItem item = ConsoleListItem.Create(entry, 3);

        Assert.That(item.BuildFullText(), Does.Contain("same (×3)"));
    }
}
