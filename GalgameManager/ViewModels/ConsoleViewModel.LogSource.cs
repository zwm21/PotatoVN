using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Helpers;
using Microsoft.UI.Xaml.Controls;
using Windows.Storage;
using Windows.Storage.Pickers;

namespace GalgameManager.ViewModels;

/// <summary>
/// 控制台的日志源切换（实时缓冲 / 历史滚动日志文件）与诊断导出。<br/>
/// 拆到独立 partial 文件，避免主 <c>ConsoleViewModel</c> 继续膨胀；历史文件解析与
/// 文件写入都放到 <see cref="Task.Run(Action)"/>，不阻塞 UI 线程。
/// </summary>
public partial class ConsoleViewModel
{
    private readonly ObservableCollection<ConsoleLogSourceOption> _logSourceOptions = [];
    public ObservableCollection<ConsoleLogSourceOption> LogSourceOptions => _logSourceOptions;

    [ObservableProperty] private ConsoleLogSourceOption _selectedLogSource = null!;

    private bool _updatingLogSourceOptions;
    private int _logSourceGeneration;
    private int _logFilesRefreshGeneration;
    private string? _currentLogSourcePath;
    private IReadOnlyList<ConsoleLogEntry> _historyEntries = [];

    /// <summary>当前是否正在查看历史日志文件（而非实时环形缓冲）。</summary>
    public bool IsHistorySource => _currentLogSourcePath is not null;

    private void InitializeLogSources()
    {
        _updatingLogSourceOptions = true;
        _logSourceOptions.Clear();
        ConsoleLogSourceOption live = CreateLiveOption();
        _logSourceOptions.Add(live);
        SelectedLogSource = live;
        _updatingLogSourceOptions = false;
    }

    private static ConsoleLogSourceOption CreateLiveOption() =>
        new(null, "ConsolePage_LogSource_Live".GetLocalized());

    /// <summary>重新枚举日志目录中的历史文件；保留当前选中的文件，文件消失时回落到实时缓冲。</summary>
    [RelayCommand]
    public void RefreshLogFiles()
    {
        _logFilesRefreshGeneration++;
        try
        {
            IReadOnlyList<ConsoleLogFileInfo> files = ConsoleLogFileParser.ListLogFiles();
            ApplyLogFiles(files);
        }
        catch (Exception e)
        {
            _updatingLogSourceOptions = false;
            _infoService.DeveloperEvent(e: e);
        }
    }

    /// <summary>导航进入时在后台枚举日志目录，结果回填 UI 线程；旧扫描结果由版本号丢弃。</summary>
    internal async Task RefreshLogFilesAsync()
    {
        int generation = ++_logFilesRefreshGeneration;
        try
        {
            IReadOnlyList<ConsoleLogFileInfo> files = await Task.Run(() => ConsoleLogFileParser.ListLogFiles());
            if (generation != _logFilesRefreshGeneration) return;
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
            {
                if (generation != _logFilesRefreshGeneration) return;
                ApplyLogFiles(files);
            });
        }
        catch (Exception e)
        {
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
            {
                if (generation != _logFilesRefreshGeneration) return;
                _updatingLogSourceOptions = false;
                _infoService.DeveloperEvent(e: e);
            });
        }
    }

    private void ApplyLogFiles(IReadOnlyList<ConsoleLogFileInfo> files)
    {
        string? selectedPath = _currentLogSourcePath ?? SelectedLogSource?.FilePath;
        _updatingLogSourceOptions = true;
        _logSourceOptions.Clear();
        ConsoleLogSourceOption live = CreateLiveOption();
        _logSourceOptions.Add(live);
        ConsoleLogSourceOption selected = live;
        for (var i = 0; i < files.Count; i++)
        {
            ConsoleLogFileInfo file = files[i];
            ConsoleLogSourceOption option = new(file.Path, file.Name);
            _logSourceOptions.Add(option);
            if (selectedPath is not null &&
                string.Equals(file.Path, selectedPath, StringComparison.OrdinalIgnoreCase))
                selected = option;
        }
        SelectedLogSource = selected;
        _updatingLogSourceOptions = false;

        if (selected.IsLive && _currentLogSourcePath is not null)
            _ = SwitchLogSourceAsync(null);
    }

    partial void OnSelectedLogSourceChanged(ConsoleLogSourceOption value)
    {
        if (_updatingLogSourceOptions || value is null) return;
        _ = SwitchLogSourceAsync(value.FilePath);
    }

    /// <summary>测试/显式切换用：选中对应日志源并等待读取完成。</summary>
    internal async Task SelectLogSourceAsync(string? filePath)
    {
        ConsoleLogSourceOption? option = null;
        for (var i = 0; i < _logSourceOptions.Count; i++)
        {
            if (string.Equals(_logSourceOptions[i].FilePath, filePath, StringComparison.OrdinalIgnoreCase))
            {
                option = _logSourceOptions[i];
                break;
            }
        }
        if (option is null) return;

        if (!ReferenceEquals(SelectedLogSource, option))
        {
            _updatingLogSourceOptions = true;
            SelectedLogSource = option;
            _updatingLogSourceOptions = false;
        }
        await SwitchLogSourceAsync(filePath);
    }

    internal async Task SwitchLogSourceAsync(string? filePath)
    {
        int generation = ++_logSourceGeneration;
        try
        {
            if (filePath is null)
            {
                _currentLogSourcePath = null;
                _historyEntries = [];
                RebuildAll();
                return;
            }

            // 先切到历史源，读取期间实时 sink 的新条目就不会混进当前列表。
            _currentLogSourcePath = filePath;
            IReadOnlyList<ConsoleLogEntry> entries = await Task.Run(() => ConsoleLogFileParser.ReadFile(filePath));
            if (generation != _logSourceGeneration) return;
            _historyEntries = entries;
            RebuildAll();
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
            if (generation != _logSourceGeneration) return;
            _currentLogSourcePath = null;
            _historyEntries = [];
            SelectLiveOption();
            RebuildAll();
        }
    }

    private void SwitchToLiveSource()
    {
        _logSourceGeneration++;
        _currentLogSourcePath = null;
        _historyEntries = [];
        SelectLiveOption();
        RebuildAll();
    }

    private void SelectLiveOption()
    {
        ConsoleLogSourceOption? live = null;
        for (var i = 0; i < _logSourceOptions.Count; i++)
        {
            if (!_logSourceOptions[i].IsLive) continue;
            live = _logSourceOptions[i];
            break;
        }
        if (live is null || ReferenceEquals(SelectedLogSource, live)) return;
        _updatingLogSourceOptions = true;
        SelectedLogSource = live;
        _updatingLogSourceOptions = false;
    }

    /// <summary>构造脱敏后的诊断/导出文本；CopyDiagnostics 与 ExportLog 共用这一条路径。</summary>
    internal async Task<string> BuildDiagnosticsTextAsync()
    {
        List<(ConsoleLogEntry Entry, int RepeatCount)> entries = new(Entries.Count);
        for (var i = 0; i < Entries.Count; i++)
            entries.Add((Entries[i].Entry, Entries[i].RepeatCount));

        string logSource = _currentLogSourcePath ?? "live";
        string minLevel = MinLevel?.ToString() ?? "(all)";
        string keyword = Keyword;
        bool useRegex = UseRegex;
        (ExternalCacheStats coverCache, ExternalCacheStats personWorksCache) = await Task.Run(() =>
            (ExternalCacheManager.GetCoverCacheStats(), ExternalCacheManager.GetPersonWorksCacheStats()));

        ConsoleDiagnosticsContext context = new(
            AppVersion.DisplayVersion,
            ResolveRunMode(),
            RuntimeInformation.OSDescription,
            RuntimeInformation.FrameworkDescription,
            ConsolePaths.GetLogDirectory(),
            logSource,
            minLevel,
            keyword,
            useRegex,
            entries.Count,
            coverCache,
            personWorksCache);
        string text = ConsoleDiagnosticsTextBuilder.Build(entries, context);
        return ConsoleFormatHelper.RedactUserPaths(text,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), Environment.UserName);
    }

    [RelayCommand]
    private async Task ExportLog()
    {
        try
        {
            FileSavePicker picker = new();
            picker.SuggestedStartLocation = PickerLocationId.DocumentsLibrary;
            picker.FileTypeChoices.Add("Log", new List<string> { ".log" });
            picker.SuggestedFileName = "PotatoVN-log-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            WinRT.Interop.InitializeWithWindow.Initialize(picker, App.MainWindow!.GetWindowHandle());
            StorageFile? file = await picker.PickSaveFileAsync();
            if (file is null) return;

            string text = await BuildDiagnosticsTextAsync();
            await Task.Run(() => File.WriteAllText(file.Path, text, new UTF8Encoding(false)));
            _infoService.Info(InfoBarSeverity.Success, msg: "ConsolePage_Export_Done".GetLocalized(),
                displayTimeMs: 3000);
        }
        catch (Exception e)
        {
            _infoService.Info(InfoBarSeverity.Error,
                msg: "ConsolePage_Export_Failed".GetLocalized() + e.Message, displayTimeMs: 5000);
            _infoService.DeveloperEvent(e: e);
        }
    }
}

/// <summary>日志源下拉中的一项；<see cref="FilePath"/> 为 <c>null</c> 表示实时缓冲。</summary>
public sealed class ConsoleLogSourceOption
{
    public string? FilePath { get; }
    public string DisplayText { get; }
    public bool IsLive => FilePath is null;

    public ConsoleLogSourceOption(string? filePath, string displayText)
    {
        FilePath = filePath;
        DisplayText = displayText;
    }
}
