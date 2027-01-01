using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Core.Helpers;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.EnumHelpers;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using GalgameManager.Views;
using GalgameManager.Views.Dialog;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.ApplicationModel.Resources;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Store.Preview;
using Windows.Globalization;
using Windows.Security.Credentials;
using Windows.Security.Credentials.UI;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.System;
using static System.String;
using AppInstance = Microsoft.Windows.AppLifecycle.AppInstance;

namespace GalgameManager.ViewModels;


public partial class SettingsViewModel : ObservableObject, INavigationAware
{
    private readonly ILocalSettingsService _localSettingsService;
    private readonly GalgameCollectionService _galgameCollectionService;
    private readonly IThemeSelectorService _themeSelectorService;
    private readonly ICategoryService _categoryService;
    private readonly IInfoService _infoService;
    private readonly IBgTaskService _bgTaskService;
    private readonly ISidebarService _sidebarService;
    private readonly IPluginService _pluginService;
    private readonly INavigationService _navigationService;
    private string _versionDescription;
    private bool _suppressThemeSave;
    private bool _suppressPaletteSave;
    private bool _settingsEventsSubscribed;

    #region UI_STRINGS //历史遗留，不要继续使用这种方式获取字符串

    private static readonly Lazy<ResourceLoader?> UiResourceLoader = new(CreateUiResourceLoader);
    public readonly string UiThemeTitle = GetUiString("SettingsPage_ThemeTitle");
    public readonly string UiThemeDescription = GetUiString("SettingsPage_ThemeDescription");
    public readonly string UiRssTitle = GetUiString("SettingsPage_RssTitle");
    public readonly string UiRssDescription = GetUiString("SettingsPage_RssDescription");
    public readonly string UiDownloadTitle = GetUiString("SettingsPage_DownloadTitle");
    public readonly string UiDownloadDescription = GetUiString("SettingsPage_DownloadDescription");

    private static ResourceLoader? CreateUiResourceLoader()
    {
        try
        {
            return new ResourceLoader();
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static string GetUiString(string key)
    {
        try
        {
            return UiResourceLoader.Value?.GetString(key) ?? key;
        }
        catch (Exception)
        {
            return key;
        }
    }
    public readonly string UiLibraryTitle = "SettingsPage_LibraryTitle".GetLocalized();
    public readonly string UiLibraryDescription = "SettingsPage_LibraryDescription".GetLocalized();
    public readonly string UiLibraryMetaBackup = "SettingsPage_Library_MetaBackup".GetLocalized();
    public readonly string UiLibraryMetaBackupDescription = "SettingsPage_Library_MetaBackupDescription".GetLocalized();
    public readonly string UiLibrarySearchSubPath = "SettingsPage_Library_SearchSubPath".GetLocalized();
    public readonly string UiLibrarySearchSubPathDescription = "SettingsPage_Library_SearchSubPathDescription".GetLocalized();
    public readonly string UiLibraryNameDescription = "SettingsPage_Library_NameDescription".GetLocalized();
    public readonly string UiLibrarySearchRegex = "SettingsPage_Library_SearchRegex".GetLocalized();
    public readonly string UiLibrarySearchRegexDescription = "SettingsPage_Library_SearchRegexDescription".GetLocalized();
    public readonly string UiLibrarySearchRegexIndex = "SettingsPage_Library_SearchRegexIndex".GetLocalized();
    public readonly string UiLibrarySearchRegexIndexDescription = "SettingsPage_Library_SearchRegexIndexDescription".GetLocalized();
    public readonly string UiLibrarySearchRegexRemoveBorder = "SettingsPage_Library_SearchRegexRemoveBorder".GetLocalized();
    public readonly string UiLibrarySearchRegexRemoveBorderDescription = "SettingsPage_Library_SearchRegexRemoveBorderDescription".GetLocalized();
    public readonly string UiLibrarySearchRegexTryItOut = "SettingsPage_Library_SearchRegexTryItOut".GetLocalized();
    public readonly string UiLibraryGameSearchRule = "SettingsPage_Library_GameSearchRule".GetLocalized();
    public readonly string UiLibraryGameSearchRuleDescription = "SettingsPage_Library_GameSearchRuleDescription".GetLocalized();
    public readonly string UiLibraryGameSearchRuleMustContain = "SettingsPage_Library_GameSearchRuleMustContain".GetLocalized();
    public readonly string UiLibraryGameSearchRuleShouldContain = "SettingsPage_Library_GameSearchRuleShouldContain".GetLocalized();
    public readonly string UiGameTitle = "SettingsPage_Game/SettingTitle".GetLocalized();
    public readonly string UiGameDescription = "SettingsPage_Game/SettingDescription".GetLocalized();
    public readonly string UiStartTitle = "SettingsPage_Start/SettingTitle".GetLocalized();
    public readonly string UiStartDescription = "SettingsPage_Start/SettingDescription".GetLocalized();
    public readonly string UiNotificationTitle = "SettingsPage_Notification/SettingTitle".GetLocalized();
    public readonly string UiNotificationDescription = "SettingsPage_Notification/SettingDescription".GetLocalized();
    public readonly string UiOtherTitle = "SettingsPage_Other/SettingTitle".GetLocalized();
    public readonly string UiOtherDescription = "SettingsPage_Other/SettingDescription".GetLocalized();
    public readonly string UiAboutTitle = "Settings_About/Text".GetLocalized();
    public readonly string UiAboutDescription = "Settings_AboutDescription".GetLocalized();
    public readonly string UiSearchPlaceholder = "SettingsPage_Search_Placeholder".GetLocalized();
    public readonly string UiNoSearchResults = "SettingsPage_Search_Empty".GetLocalized();
    public readonly string UiThemeLight = "ElementTheme_Light".GetLocalized();
    public readonly string UiThemeDark = "ElementTheme_Dark".GetLocalized();
    public readonly string UiThemeSystem = "ElementTheme_Default".GetLocalized();
    public readonly string UiInsightsDailyAverageTitle = "SettingsPage_Insights_DailyAverage_Title".GetLocalized();
    public readonly string UiInsightsTotal30Title = "SettingsPage_Insights_Total30_Title".GetLocalized();
    public readonly string UiInsightsWeekdayTitle = "SettingsPage_Insights_Weekday_Title".GetLocalized();
    public readonly string UiInsightsWeekdayDescription = "SettingsPage_Insights_Weekday_Description".GetLocalized();
    public readonly string InsightsEmptyText = "SettingsPage_Insights_Empty".GetLocalized();
    public readonly string UiStatusTitle = "SettingsPage_Status_Title".GetLocalized();
    public readonly string UiStatusGames = "SettingsPage_Status_Games".GetLocalized();
    public readonly string UiStatusTotalPlayTime = "SettingsPage_Status_TotalPlayTime".GetLocalized();
    public readonly string UiStatusExternalCache = "SettingsPage_Status_ExternalCache".GetLocalized();
    public readonly string UiStatusTheme = "SettingsPage_Status_Theme".GetLocalized();
    public readonly string UiStatusPalette = "SettingsPage_Status_Palette".GetLocalized();
    public readonly string UiStatusBackgroundTasks = "SettingsPage_Status_BackgroundTasks".GetLocalized();
    public readonly string UiStatusVersion = "SettingsPage_Status_Version".GetLocalized();
    public readonly string UiOverviewTitle = "SettingsPage_Overview_Title".GetLocalized();
    public readonly string AppDisplayNameText = "AppDisplayName".GetLocalized();
    public string VersionNumber => AppVersion.DisplayVersion;
    public IReadOnlyList<string> WeekdayLabels { get; } =
    [
        "SettingsPage_Weekday_Monday".GetLocalized(),
        "SettingsPage_Weekday_Tuesday".GetLocalized(),
        "SettingsPage_Weekday_Wednesday".GetLocalized(),
        "SettingsPage_Weekday_Thursday".GetLocalized(),
        "SettingsPage_Weekday_Friday".GetLocalized(),
        "SettingsPage_Weekday_Saturday".GetLocalized(),
        "SettingsPage_Weekday_Sunday".GetLocalized(),
    ];

    #endregion

    #region INSIGHTS_AND_SUMMARIES

    public ObservableCollection<PaletteOption> PaletteOptions { get; }

    [ObservableProperty] private string _gameCountText = "0";
    [ObservableProperty] private string _gameCountSummary = Empty;
    [ObservableProperty] private string _backgroundTaskCountText = "0";
    [ObservableProperty] private string _externalCacheTotalText = Empty;
    [ObservableProperty] private string _totalPlayTimeText = Empty;
    [ObservableProperty] private string _recent30DayAverageText = Empty;
    [ObservableProperty] private string _recent30DayTotalText = Empty;
    [ObservableProperty] private string _recent30DayChangeText = "—";
    [ObservableProperty] private string _recent30DayChangeDetailText = Empty;
    [ObservableProperty] private string _totalPlayTimeDetailText = Empty;
    [ObservableProperty] private string _weekdayRhythmSummaryText = Empty;
    [ObservableProperty] private IReadOnlyList<double> _insightsDailySeries = [];
    [ObservableProperty] private IReadOnlyList<double> _insightsCumulativeSeries = [];
    [ObservableProperty] private IReadOnlyList<double> _weekdayAverages = [];
    [ObservableProperty] private bool _hasInsightsData;

    public Visibility InsightsContentVisibility => HasInsightsData ? Visibility.Visible : Visibility.Collapsed;
    public Visibility InsightsEmptyVisibility => HasInsightsData ? Visibility.Collapsed : Visibility.Visible;

    partial void OnHasInsightsDataChanged(bool value)
    {
        OnPropertyChanged(nameof(InsightsContentVisibility));
        OnPropertyChanged(nameof(InsightsEmptyVisibility));
    }

    public string ThemeSummaryText => ElementTheme.GetLocalized();
    public string PaletteSummaryText => SelectedColorPalette?.DisplayName ?? ThemePaletteCatalog.Get(null).DisplayName;
    public string AppearanceSummary => $"{ThemeSummaryText} · {PaletteSummaryText}";
    public string DownloadSummaryText => $"{RssType.GetLocalized()} · {FormatOnOff(AutoCategory)}";
    public string GameSummaryText => FormatOnOff(RecordOnlyForeground);
    public string LibrarySummaryText => FormatOnOff(SearchSubFolder);
    public string StartSummaryText => StartPage.GetLocalized();
    public string NotificationSummaryText => $"{CountEnabledNotifications()}/{NotificationToggleCount}";
    public string OtherSummaryText => CloseMode.GetLocalized();
    public string AboutSummaryText => VersionNumber;

    public bool IsLightThemeSelected => ElementTheme == ElementTheme.Light;
    public bool IsDarkThemeSelected => ElementTheme == ElementTheme.Dark;
    public bool IsSystemThemeSelected => ElementTheme == ElementTheme.Default;

    private const int NotificationToggleCount = 4;

    private int CountEnabledNotifications()
    {
        int count = 0;
        if (NotifyPlayTimeSummary) count++;
        if (NotifyWhenGetGalgameInFolder) count++;
        if (EventWhenGetGalgameInFolderEmpty) count++;
        if (NotifyWhenUnpackGame) count++;
        return count;
    }

    private static string FormatOnOff(bool value) =>
        (value ? "SettingsPage_Status_On" : "SettingsPage_Status_Off").GetLocalized();

    private static string FormatMinutes(double minutes)
    {
        int total = (int)Math.Round(Math.Max(0, minutes), MidpointRounding.AwayFromZero);
        if (total <= 0) return "AnnualReportPage_Heatmap_ZeroMinutes".GetLocalized();
        if (total >= 60)
            return "AnnualReportPage_Heatmap_HoursMinutes".GetLocalized(total / 60, total % 60);
        return "AnnualReportPage_Heatmap_MinutesOnly".GetLocalized(total);
    }

    private void UpdatePaletteSelection()
    {
        string? selectedId = SelectedColorPalette?.Id;
        foreach (PaletteOption option in PaletteOptions)
            option.IsSelected = string.Equals(option.Id, selectedId, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshHeaderSummaries()
    {
        int gameCount = _galgameCollectionService.Galgames.Count;
        GameCountText = gameCount.ToString();
        GameCountSummary = "SettingsPage_Status_GameCount".GetLocalized(gameCount);
        BackgroundTaskCountText = _bgTaskService.GetBgTasks().Count().ToString();
    }

    private async Task RefreshInsightsAsync()
    {
        try
        {
            List<KeyValuePair<string, int>> records = [];
            foreach (Galgame game in _galgameCollectionService.Galgames)
            {
                if (game?.PlayedTime is { } playedTime)
                    records.AddRange(playedTime);
            }
            DateTime today = DateTime.Today;
            SettingsInsightsResult result = await Task.Run(() => SettingsInsightsHelper.Compute(records, today));
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() => ApplyInsights(result));
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    private void ApplyInsights(SettingsInsightsResult result)
    {
        InsightsDailySeries = result.DailySeries;
        InsightsCumulativeSeries = result.CumulativeDailySeries;
        WeekdayAverages = result.WeekdayAverageMinutes;
        HasInsightsData = result.HasData;
        Recent30DayAverageText = FormatMinutes(result.Recent30DayAverageMinutes);
        Recent30DayTotalText = FormatMinutes(result.Recent30DayTotalMinutes);
        TotalPlayTimeText = FormatMinutes(result.TotalMinutes);
        TotalPlayTimeDetailText = "SettingsPage_Insights_TotalAll".GetLocalized(TotalPlayTimeText);
        if (result.ChangePercent is double percent)
        {
            string sign = percent >= 0 ? "+" : Empty;
            Recent30DayChangeText = $"{sign}{percent.ToString("0.#", CultureInfo.InvariantCulture)}%";
            Recent30DayChangeDetailText = "SettingsPage_Insights_ChangeDetail".GetLocalized(Recent30DayChangeText);
        }
        else
        {
            Recent30DayChangeText = "—";
            Recent30DayChangeDetailText = "SettingsPage_Insights_NoPrevious".GetLocalized();
        }
        WeekdayRhythmSummaryText = result.HasData && result.BusiestWeekdayIndex >= 0
            ? "SettingsPage_Insights_Weekday_Summary".GetLocalized(
                WeekdayLabels[result.BusiestWeekdayIndex], FormatMinutes(result.BusiestWeekdayAverageMinutes))
            : "SettingsPage_Insights_Empty".GetLocalized();
    }

    [RelayCommand]
    private void SetLightTheme() => ApplyThemeSelection(ElementTheme.Light);

    [RelayCommand]
    private void SetDarkTheme() => ApplyThemeSelection(ElementTheme.Dark);

    [RelayCommand]
    private void SetSystemTheme() => ApplyThemeSelection(ElementTheme.Default);

    private void ApplyThemeSelection(ElementTheme theme)
    {
        if (ElementTheme == theme)
        {
            // 再次点击已选中的分段按钮时，ToggleButton 已自行取消勾选；重新通知一次把它勾回来。
            NotifyThemeSelectionChanged();
            return;
        }
        ElementTheme = theme;
    }

    private void NotifyThemeSelectionChanged()
    {
        OnPropertyChanged(nameof(IsLightThemeSelected));
        OnPropertyChanged(nameof(IsDarkThemeSelected));
        OnPropertyChanged(nameof(IsSystemThemeSelected));
        OnPropertyChanged(nameof(ThemeSummaryText));
        OnPropertyChanged(nameof(AppearanceSummary));
    }

    private void SyncThemeFromService()
    {
        ElementTheme theme = _themeSelectorService.Theme;
        if (ElementTheme == theme)
        {
            NotifyThemeSelectionChanged();
            return;
        }
        _suppressThemeSave = true;
        try
        {
            ElementTheme = theme;
        }
        finally
        {
            _suppressThemeSave = false;
        }
        NotifyThemeSelectionChanged();
    }

    private async void OnLocalSettingsChanged(string key, object? value)
    {
        if (key == ThemeSelectorService.SettingsKey)
        {
            if (!TryParseElementTheme(value, out ElementTheme theme)) return;
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
            {
                if (ElementTheme == theme)
                {
                    NotifyThemeSelectionChanged();
                    return;
                }
                _suppressThemeSave = true;
                try
                {
                    ElementTheme = theme;
                }
                finally
                {
                    _suppressThemeSave = false;
                }
                NotifyThemeSelectionChanged();
            });
            return;
        }

        if (key != KeyValues.ColorPalette) return;
        string? paletteId = value as string ?? value?.ToString();
        ThemePaletteDefinition palette = ThemePaletteCatalog.Get(paletteId);
        await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
        {
            if (!string.Equals(SelectedColorPalette?.Id, palette.Id, StringComparison.OrdinalIgnoreCase))
            {
                _suppressPaletteSave = true;
                try
                {
                    SelectedColorPalette = palette;
                }
                finally
                {
                    _suppressPaletteSave = false;
                }
            }
            UpdatePaletteSelection();
            OnPropertyChanged(nameof(PaletteSummaryText));
            OnPropertyChanged(nameof(AppearanceSummary));
        });
    }

    private static bool TryParseElementTheme(object? value, out ElementTheme theme)
    {
        if (value is ElementTheme direct)
        {
            theme = direct;
            return true;
        }
        if (value is string text && Enum.TryParse(text, out ElementTheme parsed))
        {
            theme = parsed;
            return true;
        }
        theme = ElementTheme.Default;
        return false;
    }

    [RelayCommand]
    private void OpenInfoPage() => _navigationService.NavigateTo(typeof(InfoViewModel).FullName!);

    #endregion

    public string VersionDescription
    {
        get => _versionDescription;
        set => SetProperty(ref _versionDescription, value);
    }

    public async void OnNavigatedTo(object parameter)
    {
        if (!_settingsEventsSubscribed)
        {
            _localSettingsService.OnSettingChanged += OnLocalSettingsChanged;
            _galgameCollectionService.MetaSavedEvent += SetSaveMetaPopUp;
            _settingsEventsSubscribed = true;
        }
        // 外部入口（例如单游戏按键映射对话框）修改总开关后，每次进入设置页都重新读取。
        GameReMapEnabled = await _localSettingsService.ReadSettingAsync<bool>(KeyValues.GameReMapEnabled);
        SyncThemeFromService();
        RefreshHeaderSummaries();
        _ = RefreshExternalCacheStatsAsync();
        _ = RefreshInsightsAsync();
    }

    public void OnNavigatedFrom()
    {
        if (_settingsEventsSubscribed)
        {
            _localSettingsService.OnSettingChanged -= OnLocalSettingsChanged;
            _galgameCollectionService.MetaSavedEvent -= SetSaveMetaPopUp;
            _settingsEventsSubscribed = false;
        }
    }

    public SettingsViewModel(IThemeSelectorService themeSelectorService, ILocalSettingsService localSettingsService,
        IGalgameCollectionService galgameService,
        ICategoryService categoryService, IInfoService infoService, IBgTaskService bgTaskService,
        ISidebarService sidebarService, IPluginService pluginService, INavigationService navigationService)
    {
        _categoryService = categoryService;
        _themeSelectorService = themeSelectorService;
        _versionDescription = GetVersionDescription();
        _localSettingsService = localSettingsService;
        _infoService = infoService;
        _bgTaskService = bgTaskService;
        _sidebarService = sidebarService;
        _pluginService = pluginService;
        _navigationService = navigationService;
        RssTypes = RssHelperX.GetAvailableTypes(galgameService);

        //THEME
        _elementTheme = themeSelectorService.Theme;
        PaletteOptions = new ObservableCollection<PaletteOption>(
            ThemePaletteCatalog.All.Select(palette => new PaletteOption(palette)));
        _selectedColorPalette = ThemePaletteCatalog.Get(
            _localSettingsService.ReadSettingAsync<string>(KeyValues.ColorPalette).Result);
        UpdatePaletteSelection();
        _language = _localSettingsService.ReadSettingAsync<LanguageEnum>(KeyValues.Language).Result;
        _backgroundMaterial = _localSettingsService.ReadSettingAsync<BackgroundMaterialEnum>(KeyValues.BackgroundMaterial).Result;
        _fixHorizontalPicture = _localSettingsService.ReadSettingAsync<bool>(KeyValues.FixHorizontalPicture).Result;
        _timeAsHour = _localSettingsService.ReadSettingAsync<bool>(KeyValues.TimeAsHour).Result;
        _transparentNavigationView = _localSettingsService.ReadSettingAsync<bool>(KeyValues.TransparentNavigationView).Result;
        _showGameNameInControl = _localSettingsService.ReadSettingAsync<bool>(KeyValues.ShowGameNameInControl).Result;
        _defaultGameName = _localSettingsService.ReadSettingAsync<DisplayName>(KeyValues.DefaultGameName).Result;
        _glassColor = TransparentGlassHelper.ParseHexColor(_localSettingsService.ReadSettingAsync<string>(KeyValues.GlassColor).Result);
        _glassAlpha = _localSettingsService.ReadSettingAsync<int>(KeyValues.GlassAlpha).Result;
        _CustomBackgroundEnabled = _localSettingsService.ReadSettingAsync<bool>(KeyValues.CustomBackgroundEnabled).Result;
        _useBannerAsBackground = _localSettingsService.ReadSettingAsync<bool>(KeyValues.UseBannerAsBackground).Result;
        _backgroundStretchMode = _localSettingsService.ReadSettingAsync<BackgroundStretchMode>(KeyValues.BackgroundStretchMode).Result;

        //GAME
        _recordOnlyForeground = _localSettingsService.ReadSettingAsync<bool>(KeyValues.RecordOnlyWhenForeground).Result;
        _playingWindowMode = _localSettingsService.ReadSettingAsync<WindowMode>(KeyValues.PlayingWindowMode).Result;
        _minPlayTimeRecordThreshold = _localSettingsService.ReadSettingAsync<int>(KeyValues.MinPlayTimeRecordThreshold).Result;
        _localEmulatorPath = _localSettingsService.ReadSettingAsync<string>(KeyValues.LocaleEmulatorPath).Result;
        _magpieTotalSwitch = _localSettingsService.ReadSettingAsync<bool>(KeyValues.MagpieTotalSwitch).Result;
        _magpiePath = _localSettingsService.ReadSettingAsync<string>(KeyValues.MagpiePath).Result;
        _alwaysEnableMagpie = _localSettingsService.ReadSettingAsync<bool>(KeyValues.AlwaysEnableMagpie).Result;
        _alwaysMuteInBackground = _localSettingsService.ReadSettingAsync<bool>(KeyValues.AlwaysMuteInBackground).Result;
        _gameReMapEnabled = _localSettingsService.ReadSettingAsync<bool>(KeyValues.GameReMapEnabled).Result;
        _magpieHotkeys = _localSettingsService.ReadSettingAsync<List<int>>(KeyValues.MagpieHotkeys).Result ?? [];
        _magpieHotkeysString = BuildMagpieHotkeysString(_magpieHotkeys);
        _magpieHotkeyKeys = new List<int>(_magpieHotkeys);
        PlayingWindowModes = new[] { WindowMode.Minimize, WindowMode.SystemTray, WindowMode.None };
        //RSS
        RssType savedRssType = _localSettingsService.ReadSettingAsync<RssType>(KeyValues.RssType).Result;
        _rssType = RssTypes.Contains(savedRssType) ? savedRssType : RssType.Bangumi;
        _vndbTranslateTags = _localSettingsService.ReadSettingAsync<bool>(KeyValues.VndbTranslateTags).Result;
        _vndbCensorTags = _localSettingsService.ReadSettingAsync<bool>(KeyValues.VndbCensorTags).Result;
        _vndbRemoveSpoilerTags = _localSettingsService.ReadSettingAsync<bool>(KeyValues.VndbRemoveSpoilerTags).Result;
        //DOWNLOAD_BEHAVIOR
        _autoCategory = _localSettingsService.ReadSettingAsync<bool>(KeyValues.AutoCategory).Result;
        _downloadPlayStatusWhenPhrasing = _localSettingsService.ReadSettingAsync<bool>(KeyValues.SyncPlayStatusWhenPhrasing).Result;
        _usePvnBanner = _localSettingsService.ReadSettingAsync<bool>(KeyValues.UsePvnBanner).Result;
        //LIBRARY
        _galgameCollectionService = ((GalgameCollectionService?)galgameService)!;
        _searchSubFolder = _localSettingsService.ReadSettingAsync<bool>(KeyValues.SearchChildFolder).Result;
        _addGameToTop = _localSettingsService.ReadSettingAsync<bool>(KeyValues.AddGameToTop).Result;
        _metaBackup = false;
        _ignoreFetchResult = _localSettingsService.ReadSettingAsync<bool>(KeyValues.IgnoreFetchResult).Result;
        _regex = _localSettingsService.ReadSettingAsync<string>(KeyValues.RegexPattern).Result ?? ".+";
        _regexIndex = _localSettingsService.ReadSettingAsync<int>(KeyValues.RegexIndex).Result;
        _regexRemoveBorder = _localSettingsService.ReadSettingAsync<bool>(KeyValues.RegexRemoveBorder).Result;
        _gameFolderMustContain = _localSettingsService.ReadSettingAsync<string>(KeyValues.GameFolderMustContain).Result ?? "";
        _gameFolderShouldContain = _localSettingsService.ReadSettingAsync<string>(KeyValues.GameFolderShouldContain).Result ?? "";
        //QUICK_START
        _startPage = _localSettingsService.ReadSettingAsync<PageEnum>(KeyValues.StartPage).Result;
        _quitStart = _localSettingsService.ReadSettingAsync<bool>(KeyValues.QuitStart).Result;
        _authenticationType = _localSettingsService.ReadSettingAsync<AuthenticationType>(KeyValues.AuthenticationType).Result;
        _autoStartWhenLogin = _localSettingsService.ReadSettingAsync<bool>(KeyValues.AutoStartWhenLogin).Result;
        _minToTrayWhenAutoStart = _localSettingsService.ReadSettingAsync<bool>(KeyValues.MinToTrayWhenAutoStart).Result;
        //Notification
        _notifyWhenGetGalgameInFolder = _localSettingsService.ReadSettingAsync<bool>(KeyValues.NotifyWhenGetGalgameInFolder).Result;
        _eventWhenGetGalgameInFolderEmpty = _localSettingsService.ReadSettingAsync<bool>(KeyValues.EventGetGalgameInFolderEmpty).Result;
        _notifyWhenUnpackGame = _localSettingsService.ReadSettingAsync<bool>(KeyValues.NotifyWhenUnpackGame).Result;
        _notifyPlayTimeSummary = _localSettingsService.ReadSettingAsync<bool>(KeyValues.NotifyPlayTimeSummary).Result;
        _breakReminderInterval = Math.Clamp(
            _localSettingsService.ReadSettingAsync<int>(KeyValues.BreakReminderInterval).Result, 0, 1440);
        //Other
        _memoryImprove = _localSettingsService.ReadSettingAsync<bool>(KeyValues.MemoryImprove).Result;
        _fingerprintPlanEnabled = _localSettingsService.ReadSettingAsync<bool>(KeyValues.FingerprintPlanEnabled).Result;
        WindowModes = new[] { WindowMode.Normal, WindowMode.Close, WindowMode.SystemTray };
        _closeMode = _localSettingsService.ReadSettingAsync<WindowMode>(KeyValues.CloseMode).Result;
        _developmentMode = _localSettingsService.ReadSettingAsync<bool>(KeyValues.DevelopmentMode).Result;
        // 插件页签的「始终显示」不是独立设置项，而是 KeyValues.SidebarButtonVisibility 里
        // builtin:plugin 的覆盖位；这里只回显它是否被强制显示
        _pluginTabAlwaysVisible = _sidebarService.IsForceShown(SidebarButtonIds.Plugin);
        // 控制台页签同理：AutoVisible = false，默认隐藏，只能由这个开关强制显示
        _consoleTabVisible = _sidebarService.IsForceShown(SidebarButtonIds.Console);
        List<string> extensionsList = _localSettingsService.ReadSettingAsync<List<string>>(KeyValues.CustomTextFileExtensions).Result ?? [];
        _customTextFileExtensionsString = Join(", ", extensionsList);

        _ = UpdateAuthenticationTypesAsync();
    }

    private async Task UpdateAuthenticationTypesAsync()
    {
        try
        {
            UserConsentVerifierAvailability verifierAvailability = await UserConsentVerifier.CheckAvailabilityAsync();
            if (verifierAvailability != UserConsentVerifierAvailability.Available) return;
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
            {
                if (!AuthenticationTypes.Contains(AuthenticationType.WindowsHello))
                    AuthenticationTypes.Insert(1, AuthenticationType.WindowsHello);
                if (AuthenticationType == AuthenticationType.WindowsHello)
                    OnPropertyChanged(nameof(AuthenticationType));
            });
        }
        catch (Exception e)
        {
            Debug.WriteLine($"SettingsViewModel: Windows Hello availability check failed: {e}");
        }
    }

    #region INFOBAR_CONTROL

    [ObservableProperty] private string _infoBarMsg = Empty;
    [ObservableProperty] private InfoBarSeverity _infoBarSeverity = InfoBarSeverity.Informational;
    [ObservableProperty] private bool _isInfoBarOpen;
    private int _displayIndex;

    /// <summary>
    /// 使用InfoBar显示消息
    /// </summary>
    /// <param name="severity">严重程度</param>
    /// <param name="msg">消息本体</param>
    /// <param name="time">显示时间(ms)</param>
    private async Task DisplayMsgAsync(InfoBarSeverity severity, string msg, int time = 3000)
    {
        var index = ++_displayIndex;
        InfoBarSeverity = severity;
        InfoBarMsg = msg;
        IsInfoBarOpen = true;
        await Task.Delay(time);
        if (index == _displayIndex)
            IsInfoBarOpen = false;
    }

    #endregion

    #region THEME
    public readonly ElementTheme[] Themes = { ElementTheme.Default, ElementTheme.Light, ElementTheme.Dark };
    [ObservableProperty] private ElementTheme _elementTheme;
    public IReadOnlyList<ThemePaletteDefinition> ColorPalettes => ThemePaletteCatalog.All;
    [ObservableProperty] private ThemePaletteDefinition _selectedColorPalette;
    [ObservableProperty] private bool _transparentNavigationView;

    public readonly LanguageEnum[] Languages =
    [
        LanguageEnum.Auto, LanguageEnum.ChineseSimplified, LanguageEnum.English, LanguageEnum.Japanese,
    ];
    [ObservableProperty] private LanguageEnum _language;

    /// <summary>
    /// 当前视图模型是否为中文环境（用于控制仅中文可见的设置）
    /// </summary>
    public bool IsChineseCulture =>
        Language == LanguageEnum.ChineseSimplified ||
        (Language == LanguageEnum.Auto &&
         System.Globalization.CultureInfo.CurrentUICulture.Name.StartsWith("zh", StringComparison.OrdinalIgnoreCase));

    public readonly BackgroundStretchMode[] BackgroundStretchModes = { BackgroundStretchMode.Uniform, BackgroundStretchMode.Fill, BackgroundStretchMode.UniformToFill, BackgroundStretchMode.None };
    [ObservableProperty] private BackgroundStretchMode _backgroundStretchMode = BackgroundStretchMode.Uniform;

    public readonly BackgroundMaterialEnum[] BackgroundMaterials = { BackgroundMaterialEnum.Mica, BackgroundMaterialEnum.MicaAlt, BackgroundMaterialEnum.DesktopAcrylic, BackgroundMaterialEnum.Glass };
    [ObservableProperty] private BackgroundMaterialEnum _backgroundMaterial = BackgroundMaterialEnum.Mica;

    [ObservableProperty] private bool _CustomBackgroundEnabled;
    [ObservableProperty] private bool _useBannerAsBackground;
    [ObservableProperty] private int _glassAlpha = 5;
    [ObservableProperty] private Windows.UI.Color _glassColor = Windows.UI.Color.FromArgb(255, 255, 255, 255);

    public bool IsGlassMaterial => BackgroundMaterial == BackgroundMaterialEnum.Glass;
    partial void OnBackgroundMaterialChanged(BackgroundMaterialEnum value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.BackgroundMaterial, value);
        _themeSelectorService.SetBackgroundMaterialAsync();
        OnPropertyChanged(nameof(IsGlassMaterial));
    }

    partial void OnGlassAlphaChanged(int value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.GlassAlpha, value);
        _themeSelectorService.SetBackgroundMaterialAsync();
    }

    partial void OnGlassColorChanged(Windows.UI.Color value)
    {
        var hex = $"{value.R:X2}{value.G:X2}{value.B:X2}";
        _localSettingsService.SaveSettingAsync(KeyValues.GlassColor, hex);
        _themeSelectorService.SetBackgroundMaterialAsync();
    }

    async partial void OnUseBannerAsBackgroundChanged(bool value)
    {
        await _localSettingsService.SaveSettingAsync(KeyValues.UseBannerAsBackground, value);
    }

    async partial void OnBackgroundStretchModeChanged(BackgroundStretchMode value)
    {
        await _localSettingsService.SaveSettingAsync(KeyValues.BackgroundStretchMode, value);
    }

    partial void OnTransparentNavigationViewChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.TransparentNavigationView, value);
        _infoService.Info(InfoBarSeverity.Informational,
            "SettingsPage_Theme_RestartRequired".GetLocalized(),
            displayTimeMs: 5000);

    }

    partial void OnElementThemeChanged(ElementTheme value)
    {
        if (_suppressThemeSave)
        {
            NotifyThemeSelectionChanged();
            return;
        }
        _themeSelectorService.SetThemeAsync(value);
        NotifyThemeSelectionChanged();
    }

    partial void OnSelectedColorPaletteChanged(ThemePaletteDefinition value)
    {
        if (value is null) return;
        if (_suppressPaletteSave)
        {
            UpdatePaletteSelection();
            OnPropertyChanged(nameof(PaletteSummaryText));
            OnPropertyChanged(nameof(AppearanceSummary));
            return;
        }
        _localSettingsService.SaveSettingAsync(KeyValues.ColorPalette, value.Id);
        ThemePaletteHelper.Apply(_themeSelectorService.Theme, value.Id);
        UpdatePaletteSelection();
        OnPropertyChanged(nameof(PaletteSummaryText));
        OnPropertyChanged(nameof(AppearanceSummary));
    }

    partial void OnLanguageChanged(LanguageEnum value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.Language, value);

        try
        {
            string languageTag = GetLanguageTag(value);
            // 必须用 Windows App SDK 的 ApplicationLanguages：WinRT 版
            // Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride 的 setter
            // 依赖包身份，免安装/便携版下直接抛 InvalidOperationException。
            // WinAppSDK 版把覆盖值写到本地应用数据，免安装版同样生效。
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = languageTag;

            // 提醒用户完全应用新语言还需要重启应用
            _infoService.Info(InfoBarSeverity.Informational,
                "SettingsPage_Language_RestartRequired".GetLocalized(),
                displayTimeMs: 5000);
        }
        catch (Exception ex)
        {
            _infoService.Info(InfoBarSeverity.Error,
                "SettingsPage_Language_ChangeError".GetLocalized(),
                ex.Message);
        }
        // 通知依赖语言环境的绑定项更新（例如仅在中文环境显示的选项）
        OnPropertyChanged(nameof(IsChineseCulture));
    }

    // 根据语言枚举获取对应的语言标记
    /// <summary>
    /// 把语言枚举映射为 BCP-47 语言标签；<see cref="LanguageEnum.Auto"/> 映射为空字符串，
    /// 表示清除覆盖、跟随系统默认语言。<br/>
    /// 启动期 <see cref="App.OnLaunched"/> 也用它恢复用户保存的语言，故为 public static。
    /// </summary>
    public static string GetLanguageTag(LanguageEnum language)
    {
        return language switch
        {
            LanguageEnum.ChineseSimplified => "zh-CN",
            LanguageEnum.English => "en-US",
            LanguageEnum.Japanese => "ja-JP",
            LanguageEnum.Auto => "", // 空字符串表示使用系统默认语言
            _ => ""
        };
    }

    [ObservableProperty] private bool _fixHorizontalPicture;
    partial void OnFixHorizontalPictureChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.FixHorizontalPicture, value);

    // 时间显示单位改为小时
    [ObservableProperty] private bool _timeAsHour;
    partial void OnTimeAsHourChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.TimeAsHour, value);

    // 游戏控件是否显示游戏名称
    [ObservableProperty] private bool _showGameNameInControl;
    partial void OnShowGameNameInControlChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.ShowGameNameInControl, value);

    // 软件默认使用的游戏名
    public DisplayName[] DefaultGameNames { get; } = { DisplayName.ChineseName, DisplayName.OriginalName, DisplayName.Name };
    [ObservableProperty] private DisplayName _defaultGameName;

    /// <summary>
    /// 默认显示名称变更时批量更新游戏名字
    /// </summary>
    async partial void OnDefaultGameNameChanged(DisplayName value)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(KeyValues.DefaultGameName, value);
            // 根据枚举返回目标名字的局部函数
            async Task<string?> SelectNameAsync(Galgame g)
            {
                switch (value)
                {
                    case DisplayName.ChineseName:
                        if (!IsNullOrWhiteSpace(g.ChineseName.Value)) return g.ChineseName.Value;
                        goto case DisplayName.OriginalName;
                    case DisplayName.OriginalName:
                        if (!IsNullOrWhiteSpace(g.OriginalName.Value)) return g.OriginalName.Value;
                        goto case DisplayName.Name;
                    case DisplayName.Name:
                        return g.LocalPath is null
                            ? null
                            : await _galgameCollectionService.GetNameFromPath(GalgameSourceType.LocalZip, g.LocalPath);
                    default:
                        return null;
                }
            }

            IEnumerable<Task> saveTasks = _galgameCollectionService.Galgames.Select(async g =>
            {
                var newName = await SelectNameAsync(g);
                if (!IsNullOrEmpty(newName) && g.Name.Value != newName)
                {
                    g.Name.Value = newName;
                    await _galgameCollectionService.SaveGalgameAsync(g);
                }
            });

            await Task.WhenAll(saveTasks);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    #endregion

    #region GAME

    [ObservableProperty] private bool _recordOnlyForeground;
    [ObservableProperty] private WindowMode _playingWindowMode;
    [ObservableProperty] private int _minPlayTimeRecordThreshold;
    [ObservableProperty] private string? _localEmulatorPath;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MagpieSettingVisible))] private bool _magpieTotalSwitch;
    [ObservableProperty][NotifyPropertyChangedFor(nameof(MagpieSettingVisible))] private string? _magpiePath; // Magpie executable path
    public bool MagpieSettingVisible => MagpieTotalSwitch && !IsNullOrEmpty(MagpiePath);
    [ObservableProperty] private bool _alwaysEnableMagpie;
    [ObservableProperty] private bool _alwaysMuteInBackground;
    [ObservableProperty] private bool _gameReMapEnabled;
    [ObservableProperty] private string _magpieHotkeysString = Empty;
    [ObservableProperty] private List<int> _magpieHotkeyKeys = new();
    private List<int> _magpieHotkeys;
    public WindowMode[] PlayingWindowModes;

    partial void OnRecordOnlyForegroundChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.RecordOnlyWhenForeground, value);
        OnPropertyChanged(nameof(GameSummaryText));
    }

    partial void OnPlayingWindowModeChanged(WindowMode value) => _localSettingsService.SaveSettingAsync(KeyValues.PlayingWindowMode, value);

    partial void OnMinPlayTimeRecordThresholdChanged(int value) => _localSettingsService.SaveSettingAsync(KeyValues.MinPlayTimeRecordThreshold, value);

    partial void OnLocalEmulatorPathChanged(string? value) => _localSettingsService.SaveSettingAsync(KeyValues.LocaleEmulatorPath, value);

    partial void OnMagpieTotalSwitchChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.MagpieTotalSwitch, value);

    partial void OnMagpiePathChanged(string? value) => _localSettingsService.SaveSettingAsync(KeyValues.MagpiePath, value); // Save MagpiePath

    partial void OnAlwaysEnableMagpieChanged(bool value)
    {
        if (value && IsNullOrEmpty(MagpiePath))
        {
            _infoService.Info(InfoBarSeverity.Error, msg: "CallMagpieTask_NoMagpiePath".GetLocalized());
            AlwaysEnableMagpie = false;
            return;
        }
        _localSettingsService.SaveSettingAsync(KeyValues.AlwaysEnableMagpie, value);
    }

    partial void OnAlwaysMuteInBackgroundChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.AlwaysMuteInBackground, value);

    partial void OnGameReMapEnabledChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.GameReMapEnabled, value);

    async partial void OnMagpieHotkeyKeysChanged(List<int> value)
    {
        try
        {
            if (value == null || value.Count == 0)
            {
                _magpieHotkeys = [(int)VirtualKey.LeftWindows, (int)VirtualKey.Shift, (int)VirtualKey.A];
                MagpieHotkeyKeys = new List<int>(_magpieHotkeys);
            }
            else
            {
                _magpieHotkeys = new List<int>(value);
            }

            await _localSettingsService.SaveSettingAsync(KeyValues.MagpieHotkeys, _magpieHotkeys);
            UpdateMagpieHotkeysString();
            _infoService.Info(InfoBarSeverity.Success, msg: "SettingSuccess".GetLocalized(), displayTimeMs: 2000);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
            // 恢复到上次有效的值
            if (_magpieHotkeys != null)
            {
                MagpieHotkeyKeys = new List<int>(_magpieHotkeys);
            }
        }
    }

    async partial void OnMagpieHotkeysStringChanged(string value)
    {
        try
        {
            if (IsNullOrWhiteSpace(value))
            {
                _magpieHotkeys = [(int)VirtualKey.LeftWindows, (int)VirtualKey.Shift, (int)VirtualKey.A];
                UpdateMagpieHotkeysString(); // Reset to default string
                MagpieHotkeyKeys = new List<int>(_magpieHotkeys);
            }
            else
            {
                IEnumerable<string> keyStrings = value.Split('+').Select(s => s.Trim().ToLowerInvariant());
                List<int> newHotkeys = [];
                foreach (var keyString in keyStrings)
                {
                    if (IsNullOrEmpty(keyString)) continue;
                    if (Enum.TryParse(typeof(VirtualKey), keyString, true, out var virtualKey))
                    {
                        newHotkeys.Add((int)virtualKey);
                    }
                    else
                    {
                        // Try to parse modifier keys like "Win", "Shift", "Ctrl", "Alt"
                        switch (keyString)
                        {
                            case "win":
                            case "windows":
                            case "leftwindows":
                                newHotkeys.Add((int)VirtualKey.LeftWindows);
                                break;
                            case "shift":
                                newHotkeys.Add((int)VirtualKey.Shift);
                                break;
                            case "ctrl":
                            case "control":
                                newHotkeys.Add((int)VirtualKey.Control);
                                break;
                            case "alt":
                                newHotkeys.Add((int)VirtualKey.Menu); // Menu often represents alt
                                break;
                            default:
                                _infoService.Info(InfoBarSeverity.Error,
                                    msg: "SettingsPage_Game_MagpieHotkeysError".GetLocalized(keyString),
                                    displayTimeMs: 5000);
                                return;
                        }
                    }
                }
                _magpieHotkeys = newHotkeys;
                MagpieHotkeyKeys = new List<int>(_magpieHotkeys);
            }
            await _localSettingsService.SaveSettingAsync(KeyValues.MagpieHotkeys, _magpieHotkeys);
            _infoService.Info(InfoBarSeverity.Success, msg: "SettingSuccess".GetLocalized(), displayTimeMs: 2000);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
            UpdateMagpieHotkeysString(); // Revert to current valid string on error
        }
    }

    private static string BuildMagpieHotkeysString(List<int> hotkeys) =>
        Join(" + ", hotkeys.Select(vk => ((VirtualKey)vk).ToString()));

    private void UpdateMagpieHotkeysString() => MagpieHotkeysString = BuildMagpieHotkeysString(_magpieHotkeys);

    [RelayCommand]
    private async Task ManageSidebarButtons()
    {
        SidebarButtonVisibilityDialog dialog = new(_sidebarService.GetButtons());
        ContentDialogResult result = await dialog.ShowAsync();
        if (result != ContentDialogResult.Primary) return;
        _infoService.Info(InfoBarSeverity.Success, msg: "SettingSuccess".GetLocalized());
    }

    [RelayCommand]
    private async Task OpenGlobalKeyMappingDialog()
    {
        List<KeyMapping> globalKeyMappings;
        try
        {
            globalKeyMappings = await _localSettingsService.ReadSettingAsync<List<KeyMapping>>(KeyValues.GlobalKeyMappings) ?? new();
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
            globalKeyMappings = new List<KeyMapping>();
        }

        GlobalKeyMappingDialog keyMappingDialog = new(globalKeyMappings)
        {
            XamlRoot = App.MainWindow!.Content.XamlRoot
        };
        ContentDialogResult result = await keyMappingDialog.ShowAsync();

        // 只有在用户点击保存或确认清空时才保存设置
        if (result == ContentDialogResult.Primary || result == ContentDialogResult.Secondary)
        {
            await _localSettingsService.SaveSettingAsync(KeyValues.GlobalKeyMappings, keyMappingDialog.ResultMappings);
            IEnumerable<KeyMappingTask> runningTasks = _bgTaskService.GetBgTasks().OfType<KeyMappingTask>();
            bool globalEnabled =
                await _localSettingsService.ReadSettingAsync<bool>(KeyValues.GameReMapEnabled);
            string messageKey = KeyMappingMergeHelper.GetGlobalSaveMessageKey(runningTasks, globalEnabled);
            _infoService.Info(InfoBarSeverity.Success,
                msg: messageKey.GetLocalized(),
                displayTimeMs: 3000);
        }
    }

    [RelayCommand]
    private async Task SelectLocalEmulatorPath()
    {
        FileOpenPicker openPicker = new()
        {
            SuggestedStartLocation = PickerLocationId.Desktop,
            FileTypeFilter = { ".exe" }
        };
        WinRT.Interop.InitializeWithWindow.Initialize(openPicker, App.MainWindow!.GetWindowHandle());
        StorageFile? file = await openPicker.PickSingleFileAsync();
        if (file?.Path != null)
        {
            LocalEmulatorPath = file.Path;
            _infoService.Info(InfoBarSeverity.Informational); //清除之前的消息
            if (file.Name != "LEProc.exe")
                _infoService.Info(InfoBarSeverity.Warning,
                    msg: "SettingsPage_Game_LocalEmulatorPathWarning".GetLocalized(), displayTimeMs: 5000);
        }
    }

    [RelayCommand]
    private async Task SelectMagpiePath()
    {
        FileOpenPicker openPicker = new()
        {
            SuggestedStartLocation = PickerLocationId.Desktop,
            FileTypeFilter = { ".exe" }
        };
        WinRT.Interop.InitializeWithWindow.Initialize(openPicker, App.MainWindow!.GetWindowHandle());
        StorageFile? file = await openPicker.PickSingleFileAsync();
        if (file?.Path != null)
        {
            MagpiePath = file.Path;
            _infoService.Info(InfoBarSeverity.Informational); // Clear previous messages
            if (file.Name != "Magpie.exe")
                _infoService.Info(InfoBarSeverity.Warning,
                    msg: "SettingsPage_Game_MagpiePathWarning".GetLocalized(), displayTimeMs: 5000);
            _infoService.Info(InfoBarSeverity.Success, msg: "SettingsPage_Game_MagpiePath_Success".GetLocalized());
        }
    }

    [ObservableProperty]
    private string _customTextFileExtensionsString;

    async partial void OnCustomTextFileExtensionsStringChanged(string value)
    {
        try
        {
            List<string> extensionsList = value.Split([','], StringSplitOptions.RemoveEmptyEntries)
                .Select(ext => ext.Trim())
                .Where(ext => !IsNullOrWhiteSpace(ext))
                .ToList();
            for (var i = 0; i < extensionsList.Count; i++)
                if (!extensionsList[i].StartsWith("."))
                    extensionsList[i] = "." + extensionsList[i];
            await _localSettingsService.SaveSettingAsync(KeyValues.CustomTextFileExtensions, extensionsList);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    #endregion

    #region RSS

    [ObservableProperty] private RssType _rssType;
    // ReSharper disable once CollectionNeverQueried.Global
    public readonly List<RssType> RssTypes;
    [ObservableProperty] private bool _vndbTranslateTags;
    [ObservableProperty] private bool _vndbCensorTags;
    [ObservableProperty] private bool _vndbRemoveSpoilerTags;

    partial void OnRssTypeChanged(RssType value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.RssType, value);
        OnPropertyChanged(nameof(DownloadSummaryText));
    }


    #endregion

    #region DOWNLOAD_BEHAVIOR

    [ObservableProperty] private bool _autoCategory;
    [ObservableProperty] private bool _downloadPlayStatusWhenPhrasing;
    [ObservableProperty] private bool _usePvnBanner;

    partial void OnAutoCategoryChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.AutoCategory, value);
        OnPropertyChanged(nameof(DownloadSummaryText));
    }

    partial void OnDownloadPlayStatusWhenPhrasingChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.SyncPlayStatusWhenPhrasing, value);

    [RelayCommand]
    private async Task SetDownloadScopeAsync()
    {
        DownloadScopeDialog dialog = new(
            await _localSettingsService.ReadSettingAsync<bool>(KeyValues.DownloadStaffs),
            await _localSettingsService.ReadSettingAsync<bool>(KeyValues.DownloadCharacters));
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        await _localSettingsService.SaveSettingAsync(KeyValues.DownloadStaffs, dialog.DownloadStaffs);
        await _localSettingsService.SaveSettingAsync(KeyValues.DownloadCharacters, dialog.DownloadCharacters);
    }

    partial void OnUsePvnBannerChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.UsePvnBanner, value);

    partial void OnVndbTranslateTagsChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.VndbTranslateTags, value);

    partial void OnVndbCensorTagsChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.VndbCensorTags, value);

    partial void OnVndbRemoveSpoilerTagsChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.VndbRemoveSpoilerTags, value);

    [RelayCommand]
    private async Task CategoryNow()
    {
        await _categoryService.UpdateAllGames();
    }

    [RelayCommand]
    private async Task DownloadPlayStatusFormBgmNow()
    {
        _ = DisplayMsgAsync(InfoBarSeverity.Informational, "HomePage_Downloading".GetLocalized(), 1000 * 120);
        (GalStatusSyncResult, string) result = await _galgameCollectionService.DownloadAllPlayStatus(RssType.Bangumi);
        await DisplayMsgAsync(result.Item1.ToInfoBarSeverity(), result.Item2);
    }

    [RelayCommand]
    private async Task DownloadPlayStatusFormVndbNow()
    {
        _ = DisplayMsgAsync(InfoBarSeverity.Informational, "HomePage_Downloading".GetLocalized(), 1000 * 120);
        (GalStatusSyncResult, string) result = await _galgameCollectionService.DownloadAllPlayStatus(RssType.Vndb);
        await DisplayMsgAsync(result.Item1.ToInfoBarSeverity(), result.Item2);
    }

    [RelayCommand]
    private async Task UploadAllPlayStatus()
    {
        try
        {
            UploadAllPlayStatusDialog dialog = new();
            ContentDialogResult dlgResult = await dialog.ShowAsync();
            if (dlgResult != ContentDialogResult.Primary || dialog.Canceled) return;

            bool uploadBangumi = dialog.SelectedBangumi;
            bool uploadVndb = dialog.SelectedVndb;

            if (!uploadBangumi && !uploadVndb)
            {
                _infoService.Info(InfoBarSeverity.Warning, msg: "UploadAllPlayStatusDialog_NoTargetSelected".GetLocalized());
                return;
            }

            if (_bgTaskService.GetBgTask<UploadAllPlayStatusTask>(Empty) is not null)
            {
                _infoService.Info(InfoBarSeverity.Warning, msg: "UploadAllPlayStatusTask_AlreadyRunning".GetLocalized());
                return;
            }

            UploadAllPlayStatusTask task = _bgTaskService.CreateBgTask<UploadAllPlayStatusTask>(uploadBangumi, uploadVndb);
            await _bgTaskService.AddBgTask(task);
            _infoService.Info(InfoBarSeverity.Success, msg: "UploadAllPlayStatusTask_Started".GetLocalized());
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    #endregion

    #region LIBRARY

    [ObservableProperty] private bool _metaBackup;
    [ObservableProperty] private string _metaBackupProgress = "";
    [ObservableProperty] private string _removeMetaBackupProgress = Empty;
    [ObservableProperty] private bool _searchSubFolder;
    [ObservableProperty] private bool _addGameToTop;
    [ObservableProperty] private bool _ignoreFetchResult;
    [ObservableProperty] private string _regex;
    [ObservableProperty] private int _regexIndex;
    [ObservableProperty] private bool _regexRemoveBorder;
    [ObservableProperty] private string _gameFolderMustContain;
    [ObservableProperty] private string _gameFolderShouldContain;
    [ObservableProperty] private string _regexTryItOut = "";

    partial void OnMetaBackupChanged(bool value)
    {
        IGalgameSourceCollectionService sourceCollectionService = App.GetService<IGalgameSourceCollectionService>();
        foreach (GalgameSourceBase source in sourceCollectionService.GetGalgameSources())
        {
            source.SaveMetaBackup = value;
            sourceCollectionService.Save(source);
        }
    }
    partial void OnSearchSubFolderChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.SearchChildFolder, value);
        OnPropertyChanged(nameof(LibrarySummaryText));
    }
    partial void OnAddGameToTopChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.AddGameToTop, value);
    partial void OnIgnoreFetchResultChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.IgnoreFetchResult, value);

    partial void OnRegexChanged(string value) => _localSettingsService.SaveSettingAsync(KeyValues.RegexPattern, value);

    partial void OnRegexIndexChanged(int value) => _localSettingsService.SaveSettingAsync(KeyValues.RegexIndex, value);

    partial void OnRegexRemoveBorderChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.RegexRemoveBorder, value);

    partial void OnGameFolderShouldContainChanged(string value) => _localSettingsService.SaveSettingAsync(KeyValues.GameFolderShouldContain, value);

    partial void OnGameFolderMustContainChanged(string value) => _localSettingsService.SaveSettingAsync(KeyValues.GameFolderMustContain, value);

    [RelayCommand]
    private void OnRegexTryItOut() => RegexTryItOut = NameRegex.GetName(RegexTryItOut, Regex, RegexRemoveBorder, RegexIndex);

    private void SetSaveMetaPopUp(Galgame galgame)
    {
        MetaBackupProgress = "SettingsPage_Library_MetaBackupProgress".GetLocalized() + galgame.Name.Value;
    }

    [RelayCommand]
    private async Task SaveMetaBackUp()
    {
        await _galgameCollectionService.SaveAllMetaAsync();
        MetaBackupProgress = "Done!";
    }

    [RelayCommand]
    private async Task RemoveMetaBackUp()
    {
        foreach (Galgame game in _galgameCollectionService.Galgames)
            foreach (GalgameSourceBase source in game.Sources)
            {
                RemoveMetaBackupProgress = "SettingsPage_Library_RemoveMetaBackupProgress".GetLocalized(game.Name.Value ?? Empty);
                await SourceServiceFactory.GetSourceService(source.SourceType).RemoveMetaAsync(game);
            }
        RemoveMetaBackupProgress = "Done!";
    }

    #endregion

    #region QUIT_START

    [ObservableProperty] private bool _quitStart;
    public readonly PageEnum[] StartPages = { PageEnum.Home, PageEnum.Category, PageEnum.MultiStream };
    [ObservableProperty] private PageEnum _startPage;
    public ObservableCollection<AuthenticationType> AuthenticationTypes { get; } =
        [AuthenticationType.NoAuthentication, AuthenticationType.CustomPassword];
    [ObservableProperty] private AuthenticationType _authenticationType;
    [ObservableProperty] private bool _autoStartWhenLogin;
    [ObservableProperty] private bool _minToTrayWhenAutoStart;
    public bool IsMSIXPackaged => RuntimeHelper.IsMSIX;

    partial void OnQuitStartChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.QuitStart, value);

    partial void OnStartPageChanged(PageEnum value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.StartPage, value);
        OnPropertyChanged(nameof(StartSummaryText));
    }

    async partial void OnAuthenticationTypeChanged(AuthenticationType value)
    {
        switch (value)
        {
            case AuthenticationType.NoAuthentication:
            case AuthenticationType.WindowsHello:
                break;
            case AuthenticationType.CustomPassword:
                var result = await TrySetCustomPassword();
                if (!result)
                {
                    AuthenticationType = AuthenticationType.NoAuthentication;
                    return;
                }
                break;
        }

        await _localSettingsService.SaveSettingAsync(KeyValues.AuthenticationType, value);
    }

    private async Task<bool> TrySetCustomPassword()
    {
        PasswordDialog passwordDialog = new()
        {
            Title = "SetYourPasswordLiteral".GetLocalized(),
            Message = "SaveYourPasswordCarefullyLiteral".GetLocalized(),
            PrimaryButtonText = "ConfirmLiteral".GetLocalized(),
            CloseButtonText = "Cancel".GetLocalized(),
            PasswordBoxPlaceholderText = "PasswordLiteral".GetLocalized(),
        };
        await passwordDialog.ShowAsync();

        var password = passwordDialog.Password;
        if (IsNullOrEmpty(password) is not true)
        {
            PasswordCredential credential = new(KeyValues.CustomPasswordSaverName, KeyValues.CustomPasswordDisplayName, password);
            new PasswordVault().Add(credential);
            return true;
        }
        else
        {
            return false;
        }
    }

    partial void OnAutoStartWhenLoginChanged(bool value)
    {
        Task.Run(async () =>
        {
            try
            {
                StartupTask startupTask = await StartupTask.GetAsync("PotatoVNStartup");
                if (value && (startupTask.State is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy))
                {
                    if (startupTask.State == StartupTaskState.DisabledByUser)
                        _infoService.Info(InfoBarSeverity.Warning, "SettingsPage_Start_AutoStartDisabledByUser".GetLocalized());
                    else if (startupTask.State == StartupTaskState.DisabledByPolicy)
                        _infoService.Info(InfoBarSeverity.Warning, "SettingsPage_Start_AutoStartDisabledByPolicy".GetLocalized());
                    await UiThreadInvokeHelper.InvokeAsync(() => { AutoStartWhenLogin = false; });
                    return;
                }

                if (value) await startupTask.RequestEnableAsync();
                else startupTask.Disable();
                await _localSettingsService.SaveSettingAsync(KeyValues.AutoStartWhenLogin, value);
            }
            catch (Exception e)
            {
                _infoService.Info(InfoBarSeverity.Error, "SettingsPage_Start_AutoStartFail".GetLocalized(), e.Message);
            }
        });
    }

    partial void OnMinToTrayWhenAutoStartChanged(bool value) =>
        _localSettingsService.SaveSettingAsync(KeyValues.MinToTrayWhenAutoStart, value);

    [RelayCommand]
    private async Task CreateDesktopShortcut()
    {
        bool isPinnedSuccessfully = false;
        string shortcutPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            "PotatoVN.lnk");

        if (File.Exists(shortcutPath))
        {
            await DisplayMsgAsync(InfoBarSeverity.Informational, "SettingsPage_Start_DesktopShortcut_AlreadyExists".GetLocalized());
            return;
        }

        await Task.Run(() =>
        {
            try
            {
                // 有包身份时优先走 StoreConfiguration
                if (RuntimeHelper.IsMSIX)
                {
                    var pkgFamilyName = Package.Current.Id.FamilyName;

                    if (StoreConfiguration.IsPinToDesktopSupported())
                    {
                        StoreConfiguration.PinToDesktop(pkgFamilyName);
                        isPinnedSuccessfully = true;
                        return;
                    }
                }

                // 无包身份/不支持 PinToDesktop：直接创建 .lnk
                var exePath = Environment.ProcessPath ?? Path.Combine(AppContext.BaseDirectory, "GalgameManager.exe");
                var workDir = AppContext.BaseDirectory;
                var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WindowIcon.ico");

                // 用显式 ComImport 的 IShellLinkW 创建，不用 dynamic 调 WScript.Shell：
                // 后者需要 DLR 运行期生成 IL 并做 IDispatch 后期绑定，在 PublishTrimmed 下会直接崩
                DesktopShortcutHelper.Create(
                    shortcutPath,
                    exePath,
                    iconLocation: File.Exists(iconPath) ? iconPath : null,
                    workingDirectory: workDir,
                    description: "PotatoVN");
                isPinnedSuccessfully = true;
            }
            catch (Exception e)
            {
                _infoService.Info(InfoBarSeverity.Error, "SettingsPage_Start_DesktopShortcut_Fail".GetLocalized(), e.Message);
            }
        });

        if (isPinnedSuccessfully)
        {
            await DisplayMsgAsync(InfoBarSeverity.Success, "SettingsPage_Start_DesktopShortcut_Success".GetLocalized());
        }
    }

    #endregion

    #region Other

    [ObservableProperty] private bool _fingerprintPlanEnabled;
    [ObservableProperty] private bool _memoryImprove;
    [ObservableProperty] private WindowMode _closeMode;
    [ObservableProperty] private bool _developmentMode;
    [ObservableProperty] private bool _pluginTabAlwaysVisible;
    [ObservableProperty] private bool _consoleTabVisible;
    public readonly WindowMode[] WindowModes;

    async partial void OnFingerprintPlanEnabledChanged(bool value)
    {
        try
        {
            await _localSettingsService.SaveSettingAsync(KeyValues.FingerprintPlanEnabled, value);
            if (!value) return;
            if (_bgTaskService.GetBgTask<FingerprintUploadTask>(Empty) is not null) return;
            await _bgTaskService.AddBgTask(new FingerprintUploadTask());
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    partial void OnMemoryImproveChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.MemoryImprove, value);

    partial void OnCloseModeChanged(WindowMode value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.CloseMode, value);
        OnPropertyChanged(nameof(OtherSummaryText));
    }

    partial void OnDevelopmentModeChanged(bool value) => _localSettingsService.SaveSettingAsync(KeyValues.DevelopmentMode, value);

    /// <summary>
    /// 插件页签是否始终显示。<br/>
    /// 存储上不新增 <c>KeyValues</c> 键，而是复用 <c>KeyValues.SidebarButtonVisibility</c> 里
    /// <c>builtin:plugin</c> 的覆盖位——与 <c>SidebarButtonVisibilityDialog</c> 共用同一份数据，
    /// 不会出现「设置里开着、对话框里却另一套」的双头状态。<br/>
    /// 开：写强制显示覆盖位；关：删掉覆盖位回到自动规则（有插件才显示）。
    /// </summary>
    async partial void OnPluginTabAlwaysVisibleChanged(bool value)
    {
        try
        {
            if (value)
                await _sidebarService.SetVisibilityAsync(SidebarButtonIds.Plugin, true);
            else
                await _sidebarService.ClearOverrideAsync(SidebarButtonIds.Plugin);
        }
        catch (Exception e)
        {
            // 侧边栏服务抛错（如按钮 id 不存在）时不能静默崩溃，也不能让开关状态与存储不一致
            _infoService.DeveloperEvent(e: e);
            _pluginTabAlwaysVisible = _sidebarService.IsForceShown(SidebarButtonIds.Plugin);
        }
    }

    /// <summary>
    /// 控制台页签是否显示。<br/>
    /// 与插件页签同一套存储：不新增 <c>KeyValues</c> 键，复用
    /// <c>KeyValues.SidebarButtonVisibility</c> 里 <c>builtin:console</c> 的覆盖位。
    /// 开：写强制显示覆盖位；关：删掉覆盖位，回到 <c>AutoVisible = false</c> 的默认隐藏。<br/>
    /// 异常回滚后必须补一次 <see cref="ObservableObject.OnPropertyChanged(string)"/>：
    /// 用户把开关拨到「开」时 setter 已经把界面刷成开了，随后写盘失败、字段被直接改回
    /// 「关」——这一步绕过了 setter，界面还停在「开」，与真实存储不一致。
    /// </summary>
    async partial void OnConsoleTabVisibleChanged(bool value)
    {
        try
        {
            if (value)
                await _sidebarService.SetVisibilityAsync(SidebarButtonIds.Console, true);
            else
                await _sidebarService.ClearOverrideAsync(SidebarButtonIds.Console);
        }
        catch (Exception e)
        {
            // 侧边栏服务抛错（如按钮 id 不存在）时不能静默崩溃，也不能让开关状态与存储不一致
            _infoService.DeveloperEvent(e: e);
            _consoleTabVisible = _sidebarService.IsForceShown(SidebarButtonIds.Console);
            OnPropertyChanged(nameof(ConsoleTabVisible));
        }
    }

    /// <summary>
    /// 跳转到插件商店。无插件时侧边栏插件页签是隐藏的，用户走不到插件页的商店入口，
    /// 这里是始终可达的一条路。
    /// </summary>
    [RelayCommand]
    private void AddPluginFromStore()
    {
        _navigationService.NavigateTo(typeof(PluginStoreViewModel).FullName!);
    }

    /// <summary>
    /// 从本地 .zip 安装插件。安装链路（解压、目录去重、失败回滚、错误提示）全部在
    /// <c>PluginService.InstallPluginFromZipAsync</c> 里，与插件页共用，这里不重复实现。<br/>
    /// 该方法内部已弹错误提示且不向调用方抛异常，因此这里不做二次 catch——
    /// 否则同一次失败会弹两条相同的提示。
    /// </summary>
    [RelayCommand]
    private async Task AddPluginFromLocalZip()
    {
        if (PvnFilePicker.PickPluginZip(App.MainWindow!.GetWindowHandle()) is not { } zipPath) return;
        await _pluginService.InstallPluginFromZipAsync(zipPath);
    }

    /// <summary>
    /// 完整备份：把 UserData 与 Settings 两个文件夹整体打包。<br/>
    /// 运行中的实例独占两个 LiteDB 数据库，无法边跑边拷，因此只记录请求后重启，
    /// 由 <see cref="App.OnLaunched"/> 在打开数据库之前完成打包。
    /// </summary>
    [RelayCommand]
    private async Task FullBackup()
    {
        try
        {
            PvnFolderPicker openPicker = new();
            if (openPicker.ShowDialog(App.MainWindow!.GetWindowHandle()) != PickerResult.OK
                || string.IsNullOrEmpty(openPicker.SelectedPath)) return;
            if (!Utils.IsPathWritable(openPicker.SelectedPath))
            {
                _infoService.Info(InfoBarSeverity.Error,
                    msg: "ExportTask_PathNotWritable".GetLocalized(openPicker.SelectedPath));
                return;
            }

            FullBackupService.CreateDefault().RequestBackup(openPicker.SelectedPath);
            _infoService.Info(InfoBarSeverity.Success, msg: "SettingsPage_Other_FullBackup_Restarting".GetLocalized(),
                displayTimeMs: 1000 * 5);
            await Task.Delay(5 * 1000);
            AppInstance.Restart("/fullbackup"); // 并没有实现这个参数，只是为了和正常启动区分
        }
        catch (Exception e)
        {
            _infoService.Info(InfoBarSeverity.Error, "SettingsPage_Other_FullBackup_Fail".GetLocalized(),
                $"{e.Message}\n{e.StackTrace}");
        }
    }

    /// <summary>
    /// 恢复完整备份：用备份包替换当前的 UserData 与 Settings 文件夹。<br/>
    /// 需要重启后执行；恢复前会自动备份当前数据，失败可回滚。
    /// </summary>
    [RelayCommand]
    private async Task FullRestore()
    {
        try
        {
            FileOpenPicker openPicker = new();
            WinRT.Interop.InitializeWithWindow.Initialize(openPicker, App.MainWindow!.GetWindowHandle());
            openPicker.SuggestedStartLocation = PickerLocationId.HomeGroup;
            openPicker.FileTypeFilter.Add(".zip");
            StorageFile file = await openPicker.PickSingleFileAsync();
            var path = file?.Path;
            if (path is null) return;
            if (file?.Name.EndsWith(FullBackupService.BackupFileExtension, StringComparison.OrdinalIgnoreCase)
                is not true)
                throw new PvnException("SettingsPage_Other_FullRestore_WrongFile".GetLocalized());

            FullBackupService.CreateDefault().RequestRestore(path);
            _infoService.Info(InfoBarSeverity.Success, msg: "SettingsPage_Other_FullRestore_Restarting".GetLocalized(),
                displayTimeMs: 1000 * 10);
            await Task.Delay(10 * 1000);
            AppInstance.Restart("/fullbackup");
        }
        catch (Exception e)
        {
            _infoService.Info(InfoBarSeverity.Error, "SettingsPage_Other_FullRestore_Fail".GetLocalized(),
                $"{e.Message}\n{e.StackTrace}");
        }
    }

    #endregion

    #region EXTERNAL_CACHE

    [ObservableProperty] private string _externalCoverCacheSummary = Empty;
    [ObservableProperty] private string _externalPersonWorksCacheSummary = Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ClearExternalCacheCommand))]
    private bool _isExternalCacheBusy;

    private async Task RefreshExternalCacheStatsAsync()
    {
        try
        {
            (ExternalCacheStats cover, ExternalCacheStats personWorks) = await Task.Run(() =>
                (ExternalCacheManager.GetCoverCacheStats(), ExternalCacheManager.GetPersonWorksCacheStats()));
            await UiThreadInvokeHelper.RunOnUiThreadAsync(() =>
            {
                ExternalCoverCacheSummary = FormatExternalCacheStats(cover);
                ExternalPersonWorksCacheSummary = FormatExternalCacheStats(personWorks);
                ExternalCacheTotalText = ConsoleFormatHelper.FormatFileSize(cover.TotalBytes + personWorks.TotalBytes);
            });
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
        }
    }

    private static string FormatExternalCacheStats(ExternalCacheStats stats) =>
        "SettingsPage_Other_ExternalCache_StatsFormat".GetLocalized(stats.FileCount,
            ConsoleFormatHelper.FormatFileSize(stats.TotalBytes));

    private bool CanClearExternalCache() => !IsExternalCacheBusy;

    [RelayCommand(CanExecute = nameof(CanClearExternalCache))]
    private async Task ClearExternalCache()
    {
        BasicDialog dialog = new(
            "SettingsPage_Other_ExternalCache_ClearConfirm_Title".GetLocalized(),
            "SettingsPage_Other_ExternalCache_ClearConfirm_Message".GetLocalized(),
            "SettingsPage_Other_ExternalCache_ClearConfirm_Confirm".GetLocalized(),
            "Cancel".GetLocalized());
        dialog.DefaultButton = ContentDialogButton.Close;
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        IsExternalCacheBusy = true;
        try
        {
            ExternalCacheStats cleared = await Task.Run(ExternalCacheManager.ClearAll);
            await RefreshExternalCacheStatsAsync();
            _infoService.Info(InfoBarSeverity.Success,
                msg: "SettingsPage_Other_ExternalCache_Cleared".GetLocalized(
                    cleared.FileCount, ConsoleFormatHelper.FormatFileSize(cleared.TotalBytes)),
                displayTimeMs: 4000);
        }
        catch (Exception e)
        {
            _infoService.DeveloperEvent(e: e);
            _infoService.Info(InfoBarSeverity.Error,
                msg: "SettingsPage_Other_ExternalCache_ClearFail".GetLocalized(e.Message));
        }
        finally
        {
            IsExternalCacheBusy = false;
        }
    }

    #endregion

    #region Notification

    [ObservableProperty] private bool _notifyWhenGetGalgameInFolder;
    [ObservableProperty] private bool _eventWhenGetGalgameInFolderEmpty;
    [ObservableProperty] private bool _notifyWhenUnpackGame;
    [ObservableProperty] private bool _notifyPlayTimeSummary;
    [ObservableProperty] private int _breakReminderInterval;

    partial void OnNotifyWhenGetGalgameInFolderChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.NotifyWhenGetGalgameInFolder, value);
        OnPropertyChanged(nameof(NotificationSummaryText));
    }

    partial void OnNotifyWhenUnpackGameChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.NotifyWhenUnpackGame, value);
        OnPropertyChanged(nameof(NotificationSummaryText));
    }

    partial void OnNotifyPlayTimeSummaryChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.NotifyPlayTimeSummary, value);
        OnPropertyChanged(nameof(NotificationSummaryText));
    }

    /// <summary>
    /// 定时休息提醒间隔（分钟）。NumberBox 清空或输入越界时会先把值钳回 [0, 1440] 再落盘，
    /// 避免异常值写进设置库；回写 UI 让输入框与存档保持一致（clamped == value 时不再赋值，
    /// 不会递归触发本方法）。
    /// </summary>
    partial void OnBreakReminderIntervalChanged(int value)
    {
        int clamped = Math.Clamp(value, 0, 1440);
        _localSettingsService.SaveSettingAsync(KeyValues.BreakReminderInterval, clamped);
        if (clamped != value) BreakReminderInterval = clamped;
    }

    partial void OnEventWhenGetGalgameInFolderEmptyChanged(bool value)
    {
        _localSettingsService.SaveSettingAsync(KeyValues.EventGetGalgameInFolderEmpty, value);
        OnPropertyChanged(nameof(NotificationSummaryText));
    }

    #endregion

    #region ABOUT

    private static string GetVersionDescription()
    {
        return $"{"AppDisplayName".GetLocalized()} - {AppVersion.DisplayVersion}";
    }

    #endregion
    //选择，清理自定义图片
    [RelayCommand]
    private async Task PickCustomBackground()
    {
        var picker = new FileOpenPicker();
        var hwnd = App.MainWindow!.GetWindowHandle();
        WinRT.Interop.InitializeWithWindow.Initialize(picker, hwnd);
        picker.FileTypeFilter.Add(".jpg");
        picker.FileTypeFilter.Add(".jpeg");
        picker.FileTypeFilter.Add(".png");
        picker.FileTypeFilter.Add(".bmp");
        var file = await picker.PickSingleFileAsync();
        if (file != null)
        {
            await ShellPage.SetCustomBackgroundAsync(file.Path);
        }
    }

    [RelayCommand]
    private async Task ClearCustomBackground()
    {
        await ShellPage.ClearCustomBackgroundAsync();
    }
}
