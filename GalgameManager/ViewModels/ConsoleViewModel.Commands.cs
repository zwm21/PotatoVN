using System.Collections.ObjectModel;
using System.Text;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using Serilog.Events;

namespace GalgameManager.ViewModels;

/// <summary>
/// 控制台 Mini CLI 的排障命令与异步命令实现。<br/>
/// 拆分到独立 partial 文件，避免主文件继续膨胀；所有异步命令统一由
/// <see cref="SubmitCommand"/> 的 try/catch/finally 兜底，回显只走增量同步。
/// </summary>
public partial class ConsoleViewModel
{
    private const int MaxStaffResults = 5;
    private const int DefaultErrorCount = 10;
    private const int MaxErrorCount = 50;

    private static bool IsAsyncCommand(ConsoleCommand command) => command is ConsoleCommand.Env
        or ConsoleCommand.CacheStats or ConsoleCommand.CacheClear or ConsoleCommand.PluginList;

    private async Task DispatchAsync(ConsoleCommandParseResult parsed)
    {
        switch (parsed.Command)
        {
            case ConsoleCommand.Env: await EnvAsync(); break;
            case ConsoleCommand.CacheStats: await CacheStatsAsync(); break;
            case ConsoleCommand.CacheClear: await CacheClearAsync(); break;
            case ConsoleCommand.PluginList: await PluginListAsync(); break;
            default: AppendError("ConsolePage_UnknownCommand".GetLocalized()); break;
        }
    }

    private async Task EnvAsync()
    {
        (ExternalCacheStats cover, ExternalCacheStats personWorks) = await Task.Run(() =>
            (ExternalCacheManager.GetCoverCacheStats(), ExternalCacheManager.GetPersonWorksCacheStats()));

        // 每个标签的本地化文案自带「： 」后缀，值直接拼在后面。
        StringBuilder sb = new();
        sb.Append("ConsolePage_Env_Version".GetLocalized()).AppendLine(AppVersion.DisplayVersion);
        sb.Append("ConsolePage_Env_Mode".GetLocalized()).AppendLine(ResolveRunMode());
        sb.Append("ConsolePage_Env_LogDir".GetLocalized()).AppendLine(ConsolePaths.GetLogDirectory());
        sb.Append("ConsolePage_Env_DataDb".GetLocalized()).AppendLine(DescribeFile(ConsolePaths.GetDataDatabasePath()));
        sb.Append("ConsolePage_Env_SettingsDb".GetLocalized()).AppendLine(DescribeFile(ConsolePaths.GetSettingsDatabasePath()));
        // Galgames 是 ObservableCollection，Count 实时反映当前库内游戏数（含刚扫描出来的），
        // 不需要额外缓存或事件订阅。
        sb.Append("ConsolePage_Env_Games".GetLocalized()).AppendLine(_galgameCollectionService.Galgames.Count.ToString());
        sb.Append("ConsolePage_Env_Memory".GetLocalized())
            .Append(GC.GetTotalMemory(false) / (1024 * 1024)).AppendLine(" MB");
        sb.Append("ConsolePage_Env_Plugins".GetLocalized()).AppendLine(_pluginService.PluginCount.ToString());
        sb.Append("ConsolePage_Cache_Stats_Cover".GetLocalized()).AppendLine(FormatCacheStatsValue(cover));
        sb.Append("ConsolePage_Cache_Stats_PersonWorks".GetLocalized()).AppendLine(FormatCacheStatsValue(personWorks));
        AppendOutput(sb.ToString().TrimEnd());
    }

    private async Task CacheStatsAsync()
    {
        (ExternalCacheStats cover, ExternalCacheStats personWorks) = await Task.Run(() =>
            (ExternalCacheManager.GetCoverCacheStats(), ExternalCacheManager.GetPersonWorksCacheStats()));

        ExternalCacheStats total = new(cover.FileCount + personWorks.FileCount,
            cover.TotalBytes + personWorks.TotalBytes);
        StringBuilder sb = new();
        sb.Append("ConsolePage_Cache_Stats_Cover".GetLocalized()).AppendLine(FormatCacheStatsValue(cover));
        sb.Append("ConsolePage_Cache_Stats_PersonWorks".GetLocalized()).AppendLine(FormatCacheStatsValue(personWorks));
        sb.Append("ConsolePage_Cache_Stats_Total".GetLocalized()).AppendLine(FormatCacheStatsValue(total));
        AppendOutput(sb.ToString().TrimEnd());
    }

    private async Task CacheClearAsync()
    {
        ExternalCacheStats cleared = await Task.Run(ExternalCacheManager.ClearAll);
        AppendOutput("ConsolePage_Cache_Clear_Done".GetLocalized() + FormatCacheStatsValue(cleared));
    }

    private static string FormatCacheStatsValue(ExternalCacheStats stats) =>
        stats.FileCount + " files, " + ConsoleFormatHelper.FormatFileSize(stats.TotalBytes);

    private void TaskList()
    {
        List<BgTaskBase> tasks = _bgTaskService.GetBgTasks().ToList();
        if (tasks.Count == 0)
        {
            AppendOutput("ConsolePage_Task_None".GetLocalized());
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < tasks.Count; i++)
        {
            BgTaskBase task = tasks[i];
            Progress progress = task.CurrentProgress;
            sb.Append("Type: ").AppendLine(task.GetType().Name);
            sb.Append("Title: ").AppendLine(task.Title);
            sb.Append("State: ").AppendLine(DescribeTaskState(task));
            sb.Append("Progress: ").Append(progress.Current).Append('/').Append(progress.Total);
            if (!string.IsNullOrWhiteSpace(progress.Message))
                sb.Append(" (").Append(progress.Message).Append(')');
            sb.AppendLine();
            if (task.IsCancelled) sb.AppendLine("Cancelled: True");
            if (i < tasks.Count - 1) sb.AppendLine();
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    private static string DescribeTaskState(BgTaskBase task)
    {
        Progress progress = task.CurrentProgress;
        if (progress.Current < 0) return "Failed";
        if (task.IsRunning) return "Running";
        if (progress.Total > 0 && progress.Current >= progress.Total) return "Completed";
        return "Idle";
    }

    private async Task PluginListAsync()
    {
        ObservableCollection<PluginX> plugins = await _pluginService.GetAllPluginsAsync();
        if (plugins.Count == 0)
        {
            AppendOutput("ConsolePage_Plugin_None".GetLocalized());
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < plugins.Count; i++)
        {
            PluginX plugin = plugins[i];
            sb.Append("Name: ").AppendLine(plugin.Info?.Name ?? "N/A");
            sb.Append("Id: ").AppendLine(plugin.Id.ToString("D"));
            sb.Append("Version: ").AppendLine(plugin.Version?.ToString() ?? "N/A");
            sb.Append("IsLoaded: ").AppendLine(plugin.IsLoaded.ToString());
            sb.Append("ToDelete: ").AppendLine(plugin.ToDelete.ToString());
            sb.Append("Enabled: ").AppendLine(plugin.Enable.ToString());
            sb.Append("DevMode: ").AppendLine(plugin.IsDevMode.ToString());
            if (i < plugins.Count - 1) sb.AppendLine();
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    private void Staff(IReadOnlyList<string> args)
    {
        string query = string.Join(' ', args).Trim();
        if (query.Length == 0)
        {
            AppendError("ConsolePage_Parse_Staff_MissingArg".GetLocalized());
            return;
        }

        List<Staff> all = _staffService.GetStaffs();
        List<Staff> matches = MatchStaff(all, query);
        if (matches.Count == 0)
        {
            AppendError("ConsolePage_Staff_NoMatch".GetLocalized() + query);
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < matches.Count; i++)
        {
            Staff staff = matches[i];
            sb.Append("Uuid: ").AppendLine(staff.Id.ToString("D"));
            sb.Append("Name: ").AppendLine(DescribeText(staff.Name));
            sb.Append("JapaneseName: ").AppendLine(DescribeText(staff.JapaneseName));
            sb.Append("ChineseName: ").AppendLine(DescribeText(staff.ChineseName));
            sb.Append("EnglishName: ").AppendLine(DescribeText(staff.EnglishName));
            sb.Append("BangumiId: ").AppendLine(DescribeText(GetStaffId(staff, RssType.Bangumi)));
            sb.Append("VndbId: ").AppendLine(DescribeText(GetStaffId(staff, RssType.Vndb)));
            sb.Append("Games: ").AppendLine((staff.Games?.Count ?? 0).ToString());
            sb.Append("Birthday: ").AppendLine(staff.BirthDate?.ToString("yyyy-MM-dd") ?? "N/A");
            sb.Append("Aliases: ").AppendLine((staff.Aliases?.Count ?? 0).ToString());
            if (i < matches.Count - 1) sb.AppendLine();
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    private static List<Staff> MatchStaff(IReadOnlyList<Staff> all, string query)
    {
        List<Staff> matches = [];
        for (var i = 0; i < all.Count && matches.Count < MaxStaffResults; i++)
            if (MatchesStaffExact(all[i], query))
                matches.Add(all[i]);
        if (matches.Count > 0) return matches;

        for (var i = 0; i < all.Count && matches.Count < MaxStaffResults; i++)
            if (MatchesStaffFuzzy(all[i], query))
                matches.Add(all[i]);
        return matches;
    }

    private static bool MatchesStaffExact(Staff staff, string query) =>
        TextEquals(staff.JapaneseName, query) || TextEquals(staff.ChineseName, query) ||
        TextEquals(staff.EnglishName, query) || AliasMatches(staff, query, exact: true) ||
        IdEquals(GetStaffId(staff, RssType.Bangumi), query, bangumi: true) ||
        IdEquals(GetStaffId(staff, RssType.Vndb), query, bangumi: false);

    private static bool MatchesStaffFuzzy(Staff staff, string query) =>
        TextContains(staff.JapaneseName, query) || TextContains(staff.ChineseName, query) ||
        TextContains(staff.EnglishName, query) || AliasMatches(staff, query, exact: false) ||
        IdContains(GetStaffId(staff, RssType.Bangumi), query) ||
        IdContains(GetStaffId(staff, RssType.Vndb), query);

    private static bool AliasMatches(Staff staff, string query, bool exact)
    {
        List<string>? aliases = staff.Aliases;
        if (aliases is null) return false;
        for (var i = 0; i < aliases.Count; i++)
            if (exact ? TextEquals(aliases[i], query) : TextContains(aliases[i], query))
                return true;
        return false;
    }

    private static string? GetStaffId(Staff staff, RssType type)
    {
        string?[]? ids = staff.Ids;
        int index = (int)type;
        if (ids is null || index < 0 || index >= ids.Length) return null;
        return ids[index];
    }

    private void Errors(IReadOnlyList<string> args)
    {
        var count = DefaultErrorCount;
        if (args.Count > 0 && int.TryParse(args[0], out int requested))
            count = Math.Clamp(requested, 1, MaxErrorCount);

        IReadOnlyList<ConsoleLogEntry> snapshot = _logSink.Snapshot();
        List<ConsoleLogEntry> matches = [];
        for (var i = snapshot.Count - 1; i >= 0 && matches.Count < count; i--)
        {
            ConsoleLogEntry entry = snapshot[i];
            if (entry.Level is not (LogEventLevel.Warning or LogEventLevel.Error or LogEventLevel.Fatal))
                continue;
            matches.Add(entry);
        }

        if (matches.Count == 0)
        {
            AppendOutput("ConsolePage_Errors_None".GetLocalized());
            return;
        }

        StringBuilder sb = new();
        for (var i = 0; i < matches.Count; i++)
        {
            ConsoleLogEntry entry = matches[i];
            sb.Append(i + 1).Append(". ")
                .Append(entry.Timestamp.ToString("yyyy-MM-dd HH:mm:ss")).Append(' ')
                .Append(entry.Level).Append(": ")
                .AppendLine(FirstLine(entry.Message));
        }
        AppendOutput(sb.ToString().TrimEnd());
    }

    private static string FirstLine(string? message)
    {
        if (string.IsNullOrEmpty(message)) return string.Empty;
        int newline = message.IndexOfAny(['\r', '\n']);
        string line = newline >= 0 ? message[..newline] : message;
        return line.Length > 160 ? line[..160] + "…" : line;
    }
}
