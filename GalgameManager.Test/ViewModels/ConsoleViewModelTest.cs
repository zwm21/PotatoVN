using System.Collections.ObjectModel;
using System.Collections.Specialized;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts;
using GalgameManager.WinApp.Base.Models;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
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
    private Mock<IPluginService> _pluginService = null!;
    private Mock<IStaffService> _staffService = null!;

    [SetUp]
    public void SetUp()
    {
        _sink = new InMemoryLogSink();
        _games = [];
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns(_games);
        BgTaskService.Setup(x => x.GetBgTasks()).Returns([]);
        _pluginService = new Mock<IPluginService>();
        _pluginService.SetupGet(x => x.PluginCount).Returns(0);
        _pluginService.Setup(x => x.GetAllPluginsAsync())
            .ReturnsAsync(new ObservableCollection<PluginX>());
        _staffService = new Mock<IStaffService>();
        _staffService.Setup(x => x.GetStaffs()).Returns(new List<Staff>());
        _viewModel = new ConsoleViewModel(_sink, Settings, GalgameCollectionService.Object,
            BgTaskService.Object, InfoService.Object, _pluginService.Object, _staffService.Object);
        _viewModel.OnNavigatedTo(null!);
    }

    private void Submit(string command)
    {
        _viewModel.CommandInput = command;
        _viewModel.SubmitCommand();
    }

    private async Task SubmitAsync(string command)
    {
        _viewModel.CommandInput = command;
        await _viewModel.SubmitCommand();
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

    #region task list

    private sealed class TestBgTask : BgTaskBase
    {
        private readonly string _title;

        public TestBgTask(string title) => _title = title;

        public override string Title => _title;

        public void Report(long current, long total, string message = "") =>
            ChangeProgress(current, total, message, notifyWhenSuccess: false);

        protected override Task RecoverFromJsonInternal() => Task.CompletedTask;

        protected override Task RunInternal() => Task.CompletedTask;
    }

    [Test]
    public void TaskList_ListsAllTasksWithTypeTitleProgressAndState()
    {
        TestBgTask running = new("Running Task");
        running.Report(2, 5, "working");
        TestBgTask failed = new("Failed Task");
        failed.Report(-1, 1, "boom");
        TestBgTask completed = new("Done Task");
        completed.Report(5, 5, "done");
        TestBgTask idle = new("Idle Task");
        BgTaskService.Setup(x => x.GetBgTasks()).Returns([running, failed, completed, idle]);

        Submit("task list");

        Assert.Multiple(() =>
        {
            Assert.That(LastOutput, Does.Contain("Type: TestBgTask"));
            Assert.That(LastOutput, Does.Contain("Title: Running Task"));
            Assert.That(LastOutput, Does.Contain("State: Running"));
            Assert.That(LastOutput, Does.Contain("Progress: 2/5 (working)"));
            Assert.That(LastOutput, Does.Contain("Title: Failed Task"));
            Assert.That(LastOutput, Does.Contain("State: Failed"));
            Assert.That(LastOutput, Does.Contain("Title: Done Task"));
            Assert.That(LastOutput, Does.Contain("State: Completed"));
            Assert.That(LastOutput, Does.Contain("Title: Idle Task"));
            Assert.That(LastOutput, Does.Contain("State: Idle"));
        });
    }

    [Test]
    public void TaskList_Empty_ShowsLocalizedMessage()
    {
        Submit("task list");

        Assert.That(LastOutput, Is.EqualTo("ConsolePage_Task_None".GetLocalized()));
    }

    #endregion

    #region plugin list

    private static PluginX CreatePlugin(string name, Guid id)
    {
        Mock<IPlugin> plugin = new();
        plugin.SetupGet(x => x.Info).Returns(new PluginInfo
        {
            Id = id,
            Name = name,
            Description = "desc",
        });
        return new PluginX(plugin.Object, @"C:\plugins\sample", null!);
    }

    [Test]
    public async Task PluginList_ListsNameIdVersionAndFlags()
    {
        Guid id = Guid.NewGuid();
        PluginX plugin = CreatePlugin("Sample Plugin", id);
        plugin.Version = new Version(1, 2, 3);
        plugin.IsLoaded = true;
        plugin.ToDelete = false;
        plugin.Enable = true;
        _pluginService.Setup(x => x.GetAllPluginsAsync())
            .ReturnsAsync(new ObservableCollection<PluginX> { plugin });

        await SubmitAsync("plugin list");

        Assert.Multiple(() =>
        {
            Assert.That(LastOutput, Does.Contain("Name: Sample Plugin"));
            Assert.That(LastOutput, Does.Contain("Id: " + id.ToString("D")));
            Assert.That(LastOutput, Does.Contain("Version: 1.2.3"));
            Assert.That(LastOutput, Does.Contain("IsLoaded: True"));
            Assert.That(LastOutput, Does.Contain("ToDelete: False"));
            Assert.That(LastOutput, Does.Contain("Enabled: True"));
        });
    }

    [Test]
    public async Task PluginList_Empty_ShowsLocalizedMessage()
    {
        await SubmitAsync("plugin list");

        Assert.That(LastOutput, Is.EqualTo("ConsolePage_Plugin_None".GetLocalized()));
    }

    [Test]
    public async Task PluginList_Failure_IsEchoedAsCommandErrorAndReported()
    {
        _pluginService.Setup(x => x.GetAllPluginsAsync())
            .ThrowsAsync(new InvalidOperationException("plugin boom"));

        await SubmitAsync("plugin list");

        ConsoleListItem last = _viewModel.Entries[^1];
        Assert.Multiple(() =>
        {
            Assert.That(last.Entry.Kind, Is.EqualTo(ConsoleEntryKind.CommandError));
            Assert.That(last.Message, Does.Contain("ConsolePage_CommandFailed".GetLocalized())
                .And.Contain("InvalidOperationException").And.Contain("plugin boom"));
        });
        InfoService.Verify(x => x.DeveloperEvent(It.IsAny<InfoBarSeverity>(), It.IsAny<string?>(),
            It.IsAny<Exception?>()), Times.Once);
    }

    [Test]
    public async Task AsyncCommand_Reentry_IsRejectedWhilePreviousStillRunning()
    {
        TaskCompletionSource<ObservableCollection<PluginX>> tcs = new();
        _pluginService.Setup(x => x.GetAllPluginsAsync()).Returns(tcs.Task);

        _viewModel.CommandInput = "plugin list";
        Task first = _viewModel.SubmitCommand();
        _viewModel.CommandInput = "plugin list";
        await _viewModel.SubmitCommand();

        Assert.That(LastOutput, Is.EqualTo("ConsolePage_CommandBusy".GetLocalized()));

        tcs.SetResult(new ObservableCollection<PluginX>());
        await first;
        Assert.That(LastOutput, Is.EqualTo("ConsolePage_Plugin_None".GetLocalized()));
    }

    #endregion

    #region staff

    private static Staff CreateStaff(string japaneseName, string? englishName = null, string? chineseName = null,
        string? bangumiId = null, string? vndbId = null, List<string>? aliases = null, DateTime? birthDate = null,
        int games = 0)
    {
        Staff staff = new()
        {
            JapaneseName = japaneseName,
            EnglishName = englishName,
            ChineseName = chineseName,
            Aliases = aliases ?? [],
            BirthDate = birthDate,
        };
        staff.Ids[(int)RssType.Bangumi] = bangumiId;
        staff.Ids[(int)RssType.Vndb] = vndbId;
        for (var i = 0; i < games; i++) staff.Games.Add(new StaffGame());
        return staff;
    }

    [Test]
    public void Staff_MatchesNamesAliasAndExternalIds()
    {
        Staff staff = CreateStaff("ゆずソフト", "Yuzusoft", "柚子社", "12345", "v678", ["ゆず"],
            new DateTime(2000, 1, 2), 3);
        _staffService.Setup(x => x.GetStaffs()).Returns([staff]);

        string[] queries = ["柚子社", "Yuzusoft", "ゆずソフト", "ゆず", "12345", "v678"];
        foreach (string query in queries)
        {
            Submit("staff " + query);
            Assert.Multiple(() =>
            {
                Assert.That(LastOutput, Does.Contain("Uuid: " + staff.Id.ToString("D")), query);
                Assert.That(LastOutput, Does.Contain("BangumiId: 12345"), query);
                Assert.That(LastOutput, Does.Contain("VndbId: v678"), query);
                Assert.That(LastOutput, Does.Contain("Games: 3"), query);
                Assert.That(LastOutput, Does.Contain("Birthday: 2000-01-02"), query);
                Assert.That(LastOutput, Does.Contain("Aliases: 1"), query);
            });
        }
    }

    [Test]
    public void Staff_ExactMatchTakesPriorityOverFuzzy()
    {
        Staff fuzzy = CreateStaff("Exact Name Extra");
        Staff exact = CreateStaff("Exact Name");
        _staffService.Setup(x => x.GetStaffs()).Returns([fuzzy, exact]);

        Submit("staff \"Exact Name\"");

        Assert.Multiple(() =>
        {
            Assert.That(LastOutput, Does.Contain("Uuid: " + exact.Id.ToString("D")));
            Assert.That(LastOutput, Does.Not.Contain("Uuid: " + fuzzy.Id.ToString("D")));
        });
    }

    [Test]
    public void Staff_FuzzyMatch_IsLimitedToFiveResults()
    {
        List<Staff> staffs = [];
        for (var i = 0; i < 7; i++) staffs.Add(CreateStaff($"Match {i}"));
        _staffService.Setup(x => x.GetStaffs()).Returns(staffs);

        Submit("staff Match");

        Assert.Multiple(() =>
        {
            for (var i = 0; i < 5; i++)
                Assert.That(LastOutput, Does.Contain("Uuid: " + staffs[i].Id.ToString("D")));
            Assert.That(LastOutput, Does.Not.Contain("Uuid: " + staffs[5].Id.ToString("D")));
            Assert.That(LastOutput, Does.Not.Contain("Uuid: " + staffs[6].Id.ToString("D")));
        });
    }

    [Test]
    public void Staff_NoMatch_ShowsLocalizedErrorWithQuery()
    {
        Submit("staff nobody");

        ConsoleListItem last = _viewModel.Entries[^1];
        Assert.Multiple(() =>
        {
            Assert.That(last.Entry.Kind, Is.EqualTo(ConsoleEntryKind.CommandError));
            Assert.That(last.Message, Is.EqualTo("ConsolePage_Staff_NoMatch".GetLocalized() + "nobody"));
        });
    }

    #endregion

    #region errors

    [Test]
    public void Errors_ShowsLatestWarningsAndErrorsNewestFirst()
    {
        EmitLog(LogEventLevel.Information, "info-line");
        EmitLog(LogEventLevel.Warning, "warn-old");
        EmitLog(LogEventLevel.Error, "error-first-line\nsecond-line");
        EmitLog(LogEventLevel.Fatal, "fatal-newest");

        Submit("errors 2");

        Assert.Multiple(() =>
        {
            Assert.That(LastOutput, Does.Contain("fatal-newest"));
            Assert.That(LastOutput, Does.Contain("error-first-line"));
            Assert.That(LastOutput, Does.Not.Contain("second-line"));
            Assert.That(LastOutput, Does.Not.Contain("warn-old"));
            Assert.That(LastOutput.IndexOf("fatal-newest", StringComparison.Ordinal),
                Is.LessThan(LastOutput.IndexOf("error-first-line", StringComparison.Ordinal)));
            Assert.That(LastOutput, Does.Contain("Fatal:"));
            Assert.That(LastOutput, Does.Contain("Error:"));
        });
    }

    [Test]
    public void Errors_NoWarningsOrErrors_ShowsLocalizedMessage()
    {
        EmitLog(LogEventLevel.Information, "info-line");

        Submit("errors");

        Assert.That(LastOutput, Is.EqualTo("ConsolePage_Errors_None".GetLocalized()));
    }

    #endregion

    #region cache / env

    [Test]
    public async Task CacheStatsAndClear_ReuseExternalCacheManager()
    {
        string coverDir = ExternalCoverCache.GetDefaultCacheFolder();
        string worksDir = ExternalPersonWorksCache.GetDefaultCacheFolder();
        try
        {
            Directory.CreateDirectory(coverDir);
            Directory.CreateDirectory(worksDir);
            File.WriteAllBytes(Path.Combine(coverDir, "bgm_1.jpg"), new byte[5]);
            File.WriteAllBytes(Path.Combine(coverDir, "keep.txt"), new byte[9]);
            File.WriteAllBytes(Path.Combine(worksDir, "staff_1.json"), new byte[7]);

            await SubmitAsync("cache stats");
            Assert.Multiple(() =>
            {
                Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Stats_Cover".GetLocalized() + "1 files, 5 B"));
                Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Stats_PersonWorks".GetLocalized()
                    + "1 files, 7 B"));
                Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Stats_Total".GetLocalized()
                    + "2 files, 12 B"));
            });

            await SubmitAsync("cache clear");
            Assert.Multiple(() =>
            {
                Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Clear_Done".GetLocalized()
                    + "2 files, 12 B"));
                Assert.That(File.Exists(Path.Combine(coverDir, "bgm_1.jpg")), Is.False);
                Assert.That(File.Exists(Path.Combine(coverDir, "keep.txt")), Is.True);
                Assert.That(File.Exists(Path.Combine(worksDir, "staff_1.json")), Is.False);
            });

            await SubmitAsync("cache stats");
            Assert.That(LastOutput, Does.Contain("0 files, 0 B"));
        }
        finally
        {
            if (Directory.Exists(coverDir)) Directory.Delete(coverDir, recursive: true);
            if (Directory.Exists(worksDir)) Directory.Delete(worksDir, recursive: true);
        }
    }

    [Test]
    public async Task Env_IncludesPluginCountAndExternalCacheStats()
    {
        _pluginService.SetupGet(x => x.PluginCount).Returns(3);

        await SubmitAsync("env");

        Assert.Multiple(() =>
        {
            Assert.That(LastOutput, Does.Contain("ConsolePage_Env_Plugins".GetLocalized() + "3"));
            Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Stats_Cover".GetLocalized()));
            Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Stats_PersonWorks".GetLocalized()));
        });
    }

    [Test]
    public async Task AsyncCommand_WhenPaused_OnlyAppendsToBacklog()
    {
        Submit("track");
        _viewModel.TogglePauseCommand.Execute(null);
        int baseline = _viewModel.Entries.Count;

        await SubmitAsync("cache stats");

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Entries.Count, Is.EqualTo(baseline));
            Assert.That(_viewModel.PausedBacklogCount, Is.GreaterThan(0));
        });

        _viewModel.TogglePauseCommand.Execute(null);
        Assert.That(LastOutput, Does.Contain("ConsolePage_Cache_Stats_Total".GetLocalized() + "0 files, 0 B"));
    }

    [Test]
    public void ShowCompletionCandidates_AppendsOutputWithoutClearingEntries()
    {
        Submit("help");
        int baseline = _viewModel.Entries.Count;

        _viewModel.ShowCompletionCandidates(["config", "cache"]);

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.Entries.Count, Is.GreaterThan(baseline));
            Assert.That(LastOutput, Does.Contain("ConsolePage_Completion_Candidates".GetLocalized())
                .And.Contain("config").And.Contain("cache"));
        });
    }

    #endregion

    #region 第 3 期：历史日志源 / 高级过滤 / 导出

    private string CreateLogFile(string fileName, params string[] lines)
    {
        string logDir = ConsolePaths.GetLogDirectory();
        Directory.CreateDirectory(logDir);
        string path = Path.Combine(logDir, fileName);
        File.WriteAllLines(path, lines);
        return path;
    }

    [Test]
    public async Task LogSource_HistoryViewDoesNotMixLiveEntries_AndSwitchBackRestores()
    {
        string file = CreateLogFile("log20990101.txt",
            "2026-01-01 00:00:00.000 +00:00 [INF] history-one",
            "2026-01-01 00:00:01.000 +00:00 [ERR] history-two");
        try
        {
            _viewModel.RefreshLogFiles();
            Assert.That(_viewModel.LogSourceOptions.Any(o => o.FilePath == file), Is.True);

            await _viewModel.SelectLogSourceAsync(file);
            Assert.Multiple(() =>
            {
                Assert.That(_viewModel.IsHistorySource, Is.True);
                Assert.That(_viewModel.Entries.Select(e => e.Message),
                    Is.EqualTo(new[] { "history-one", "history-two" }));
            });

            _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "live-only-line");
            _viewModel.FlushKeywordDebounce();
            Assert.Multiple(() =>
            {
                Assert.That(_viewModel.Entries.Select(e => e.Message),
                    Is.EqualTo(new[] { "history-one", "history-two" }));
                Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Not.Contain("live-only-line"));
            });

            await _viewModel.SelectLogSourceAsync(null);
            Assert.Multiple(() =>
            {
                Assert.That(_viewModel.IsHistorySource, Is.False);
                Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("live-only-line"));
            });
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    [Test]
    public async Task Clear_InHistoryView_DoesNotClearLiveSink()
    {
        string file = CreateLogFile("log20990102.txt",
            "2026-01-01 00:00:00.000 +00:00 [INF] history-clear");
        try
        {
            _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "live-keep");
            _viewModel.RefreshLogFiles();
            await _viewModel.SelectLogSourceAsync(file);
            long liveCount = _sink.Count;

            _viewModel.ClearCommand.Execute(null);

            Assert.Multiple(() =>
            {
                Assert.That(_viewModel.Entries, Is.Empty);
                Assert.That(_sink.Count, Is.EqualTo(liveCount));
                Assert.That(_sink.Snapshot().Select(e => e.Message), Does.Contain("live-keep"));
            });

            await _viewModel.SelectLogSourceAsync(null);
            Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("live-keep"));
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    [Test]
    public async Task SubmitCommand_InHistoryView_SwitchesBackToLive()
    {
        string file = CreateLogFile("log20990103.txt",
            "2026-01-01 00:00:00.000 +00:00 [INF] history-only");
        try
        {
            _viewModel.RefreshLogFiles();
            await _viewModel.SelectLogSourceAsync(file);
            Assert.That(_viewModel.IsHistorySource, Is.True);

            Submit("help");

            Assert.Multiple(() =>
            {
                Assert.That(_viewModel.IsHistorySource, Is.False);
                Assert.That(_viewModel.SelectedLogSource.IsLive, Is.True);
                Assert.That(_viewModel.Entries.Select(e => e.Message), Does.Contain("> help"));
            });
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
        }
    }

    [Test]
    public void RegexFilter_InvalidPattern_ShowsErrorAndNoEntries()
    {
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "alpha");
        _viewModel.UseRegex = true;
        _viewModel.Keyword = "[";
        _viewModel.FlushKeywordDebounce();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsKeywordInvalid, Is.True);
            Assert.That(_viewModel.KeywordErrorVisibility, Is.EqualTo(Visibility.Visible));
            Assert.That(_viewModel.KeywordErrorText, Does.Contain("ConsolePage_Keyword_InvalidRegex".GetLocalized()));
            Assert.That(_viewModel.Entries, Is.Empty);
        });

        _viewModel.Keyword = "alpha";
        _viewModel.FlushKeywordDebounce();

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.IsKeywordInvalid, Is.False);
            Assert.That(_viewModel.KeywordErrorVisibility, Is.EqualTo(Visibility.Collapsed));
            Assert.That(_viewModel.KeywordErrorText, Is.Empty);
            Assert.That(_viewModel.Entries.Select(e => e.Message), Is.EqualTo(new[] { "alpha" }));
        });
    }

    [Test]
    public void RegexFilter_MatchesEntriesInViewModel()
    {
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "ERR-123");
        _sink.AppendCommand(ConsoleEntryKind.CommandOutput, "ok");
        _viewModel.UseRegex = true;
        _viewModel.Keyword = @"err-\d+";
        _viewModel.FlushKeywordDebounce();

        Assert.That(_viewModel.Entries.Select(e => e.Message), Is.EqualTo(new[] { "ERR-123" }));
    }

    [Test]
    public async Task BuildDiagnosticsText_IncludesFoldedCountExceptionRedactionAndHeader()
    {
        string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        InvalidOperationException exception = new("boom");
        EmitLog(LogEventLevel.Error, "repeat-line " + userProfile, exception);
        EmitLog(LogEventLevel.Error, "repeat-line " + userProfile, exception);
        _viewModel.FlushKeywordDebounce();

        string text = await _viewModel.BuildDiagnosticsTextAsync();

        Assert.Multiple(() =>
        {
            Assert.That(text, Does.Contain("LogSource: live"));
            Assert.That(text, Does.Contain("Regex: False"));
            Assert.That(text, Does.Contain("MinLevel: (all)"));
            Assert.That(text, Does.Contain("(×2)"));
            Assert.That(text, Does.Contain("System.InvalidOperationException: boom"));
            if (!string.IsNullOrWhiteSpace(userProfile))
                Assert.That(text, Does.Not.Contain(userProfile));
        });
    }

    #endregion
}
