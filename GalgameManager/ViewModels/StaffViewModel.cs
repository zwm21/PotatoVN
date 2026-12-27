using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using Windows.System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Converter;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Services;
using GalgameManager.Views.Dialog;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class StaffViewModel(
    INavigationService navigationService, IFilterService filterService,
    IStaffService staffService, IInfoService? infoService = null,
    IGalgameCollectionService? galgameService = null
) : ObservableRecipient, INavigationAware
{
    private const int InitialAliasCount = 6;
    private const int InitialOtherWorkCount = 12;
    private const int OtherWorkPageSize = 24;

    private static readonly ConcurrentDictionary<int, (List<PersonCharacterDto> Characters, List<PersonSubjectDto> Subjects)>
        PersonWorksCache = new();
    private static readonly ConcurrentDictionary<int, string> SubjectCoverCache = new();
    private static readonly ConcurrentDictionary<int, byte> ActiveCoverDownloads = new();
    private static readonly SemaphoreSlim CoverFetchLimiter = new(4, 4);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CareerString))]
    private Staff? _staff;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshStaff))]
    [NotifyPropertyChangedFor(nameof(CanExecuteRefreshStaff))]
    private bool _isEditing;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteRefreshStaff))]
    private bool _isRefreshing;

    [ObservableProperty]
    private bool _isLoadingOtherWorks;

    [ObservableProperty]
    private string _editableName = string.Empty;

    [ObservableProperty] private string _editableBangumiId = string.Empty;
    [ObservableProperty] private string _editableVndbId = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalIdError))]
    private string _externalIdError = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNameSubtitle))]
    private string? _nameSubtitle;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AliasToggleLabel))]
    private bool _areAliasesExpanded;

    private List<string> _allAliases = [];
    private List<StaffExternalGameWork> _allOtherWorks = [];
    private (List<PersonCharacterDto> Characters, List<PersonSubjectDto> Subjects)? _lastRawWorks;
    private Staff? _lastRawWorksStaff;
    private int _shownOtherWorkCount = InitialOtherWorkCount;

    public ObservableCollection<string> VisibleAliases { get; } = [];
    public ObservableCollection<StaffLocalWorkItem> LocalWorkItems { get; } = [];
    public ObservableCollection<StaffExternalGameWork> VisibleOtherWorks { get; } = [];
    public bool HasNameSubtitle => !string.IsNullOrWhiteSpace(NameSubtitle);
    public bool HasAliases => _allAliases.Count > 0;
    public bool HasMoreAliases => _allAliases.Count > InitialAliasCount;
    public string AliasToggleLabel => AreAliasesExpanded
        ? "StaffPage_CollapseAliases".GetLocalized()
        : string.Format("StaffPage_ExpandAliases".GetLocalized(), _allAliases.Count);
    public bool HasLocalWorks => LocalWorkItems.Count > 0;
    public bool HasOtherWorks => VisibleOtherWorks.Count > 0;
    public bool HasMoreOtherWorks => _allOtherWorks.Count > VisibleOtherWorks.Count;
    public bool CanShowAllOtherWorks => _allOtherWorks.Count - VisibleOtherWorks.Count > OtherWorkPageSize;
    public string ShowMoreWorksLabel =>
        string.Format("StaffPage_ShowMoreWorks".GetLocalized(), _allOtherWorks.Count - VisibleOtherWorks.Count);

    public ExternalWebsiteState ExternalWebsites { get; } = new();

    public Uri? BgmUri
    {
        get => ExternalWebsites.BgmUri;
        set => ExternalWebsites.BgmUri = value;
    }

    public Uri? VndbUri
    {
        get => ExternalWebsites.VndbUri;
        set => ExternalWebsites.VndbUri = value;
    }

    public bool CanOpenInBgm => ExternalWebsites.CanOpenInBgm;
    public bool CanOpenInVndb => ExternalWebsites.CanOpenInVndb;
    public bool CanOpenInExternalWebsite => ExternalWebsites.CanOpenInExternalWebsite;
    public bool CanOpenInMultipleWebsites => ExternalWebsites.CanOpenInMultipleWebsites;
    public bool ShowSingleBgmButton => ExternalWebsites.ShowSingleBgmButton;
    public bool ShowSingleVndbButton => ExternalWebsites.ShowSingleVndbButton;
    public string OpenInBgmLabel => ExternalWebsites.OpenInBgmLabel;
    public string OpenInVndbLabel => ExternalWebsites.OpenInVndbLabel;
    public string BangumiId => ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Bangumi) ?? "-";
    public string VndbId => ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Vndb) ?? "-";
    public bool HasExternalIdError => !string.IsNullOrEmpty(ExternalIdError);
    public bool CanRefreshStaff => !IsEditing && Staff is not null &&
                                   (ExternalWebsiteHelper.TryGetStaffBangumiUri(Staff) is not null ||
                                    ExternalWebsiteHelper.TryGetStaffVndbUri(Staff) is not null);
    public bool CanExecuteRefreshStaff => CanRefreshStaff && !IsRefreshing;
    public IAsyncRelayCommand OpenInBgmCommand => ExternalWebsites.OpenInBgmCommand;
    public IAsyncRelayCommand OpenInVndbCommand => ExternalWebsites.OpenInVndbCommand;


    public string CareerString
    {
        get
        {
            if (Staff is null || Staff.Career.Count == 0) return "-";
            List<Career> known = Staff.Career.Where(c => c != Career.Unknown).Distinct().ToList();
            return known.Count > 0 ? string.Join(", ", known.Select(c => c.GetLocalized())) : "-";
        }
    }


    public readonly Gender[] Genders = { Gender.Female, Gender.Male, Gender.Unknown };

    public ObservableCollection<StaffViewModelCareerCheckBox> Careers { get; } = [];

    public void OnNavigatedTo(object parameter)
    {
        if (parameter is not StaffPageNavParameter staffPageNavigationParameter)
        {
            Debug.Assert(false, "Invalid navigation parameter");
            return;
        }
        ExternalIdError = string.Empty;
        Staff = staffPageNavigationParameter.Staff;
        UpdateExternalWebsiteUris(Staff);
        
        Careers.Clear();
        var validCareers = Enum.GetValues<Career>().Where(c => c != Career.Unknown);
        foreach (var career in validCareers)
        {
            Careers.Add(new(career, Staff.Career.Contains(career)));
        }
        EditableName = Staff?.Name ?? string.Empty;
        AreAliasesExpanded = false;
        _shownOtherWorkCount = InitialOtherWorkCount;
        RebuildAliasDisplay();
        RebuildLocalWorkItems();
        _allOtherWorks = [];
        _lastRawWorks = null;
        _lastRawWorksStaff = null;
        VisibleOtherWorks.Clear();
        NotifyOtherWorkProperties();
        _ = LoadOtherWorksAsync(Staff, forceRefresh: false);
    }

    public void OnNavigatedFrom()
    {
    }

    partial void OnStaffChanged(Staff? value) => UpdateExternalWebsiteUris(value);

    private void UpdateExternalWebsiteUris(Staff? staff)
    {
        ExternalWebsites.SetUris(
            ExternalWebsiteHelper.TryGetStaffBangumiUri(staff),
            ExternalWebsiteHelper.TryGetStaffVndbUri(staff));
        OnPropertyChanged(nameof(BangumiId));
        OnPropertyChanged(nameof(VndbId));
        OnPropertyChanged(nameof(CanRefreshStaff));
        OnPropertyChanged(nameof(CanExecuteRefreshStaff));
    }

    [RelayCommand]
    private void NaviToGame(StaffGame? game)
    {
        if (game is null) return;
        NavigationHelper.NavigateToGalgamePage(navigationService, new GalgamePageParameter{Galgame = game.Game});
    }

    [RelayCommand]
    private void NaviToCharacter(GalgameCharacter? character)
    {
        if (character is null) return;
        navigationService.NavigateTo(typeof(GalgameCharacterViewModel).FullName!,
            new GalgameCharacterPageNavParameter { GalgameCharacter = character });
    }

    [RelayCommand]
    private async Task OpenOtherWorkAsync(StaffExternalGameWork? work)
    {
        if (work is null) return;
        if (work.LocalGame is not null)
        {
            NavigationHelper.NavigateToGalgamePage(navigationService,
                new GalgamePageParameter { Galgame = work.LocalGame });
            return;
        }
        if (work.ExternalUri is not null)
            await Launcher.LaunchUriAsync(work.ExternalUri);
    }

    [RelayCommand]
    private void ToggleAliases()
    {
        AreAliasesExpanded = !AreAliasesExpanded;
        ApplyVisibleAliases();
    }

    [RelayCommand]
    private void ShowMoreWorks()
    {
        _shownOtherWorkCount += OtherWorkPageSize;
        ApplyVisibleOtherWorks();
    }

    [RelayCommand]
    private void ShowAllWorks()
    {
        _shownOtherWorkCount = _allOtherWorks.Count;
        ApplyVisibleOtherWorks();
    }

    private void RebuildAliasDisplay()
    {
        (string? subtitle, List<string> aliases) = MetadataLinkHelper.BuildStaffDisplayAliases(Staff);
        NameSubtitle = subtitle;
        _allAliases = aliases;
        ApplyVisibleAliases();
        OnPropertyChanged(nameof(HasAliases));
        OnPropertyChanged(nameof(HasMoreAliases));
        OnPropertyChanged(nameof(AliasToggleLabel));
    }

    private void ApplyVisibleAliases()
    {
        VisibleAliases.Clear();
        IEnumerable<string> items = AreAliasesExpanded ? _allAliases : _allAliases.Take(InitialAliasCount);
        foreach (string alias in items)
            VisibleAliases.Add(alias);
    }

    private void RebuildLocalWorkItems()
    {
        LocalWorkItems.Clear();
        if (Staff is not null)
        {
            foreach (StaffGame sg in Staff.Games)
                LocalWorkItems.Add(new StaffLocalWorkItem(sg, Staff));
        }
        OnPropertyChanged(nameof(HasLocalWorks));
    }

    private void ApplyVisibleOtherWorks()
    {
        int targetCount = Math.Min(_shownOtherWorkCount, _allOtherWorks.Count);
        // Append incrementally when expanding ("显示更多") so existing card containers and
        // already-opened cover Images are preserved instead of resetting placeholders.
        bool isPrefix = VisibleOtherWorks.Count <= targetCount;
        if (isPrefix)
        {
            for (int i = 0; i < VisibleOtherWorks.Count; i++)
            {
                if (!ReferenceEquals(VisibleOtherWorks[i], _allOtherWorks[i]))
                {
                    isPrefix = false;
                    break;
                }
            }
        }

        if (!isPrefix)
            VisibleOtherWorks.Clear();

        string cacheFolder = ExternalCoverCache.GetDefaultCacheFolder();
        for (int i = VisibleOtherWorks.Count; i < targetCount; i++)
        {
            StaffExternalGameWork work = _allOtherWorks[i];
            if (!work.IsInLibrary &&
                string.IsNullOrWhiteSpace(work.ResolvedImageUrl) &&
                ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId) is { } subjectId &&
                ExternalCoverCache.TryGetCachedPath(cacheFolder, subjectId) is { } cachedPath)
            {
                work.ResolvedImageUrl = cachedPath;
            }
            VisibleOtherWorks.Add(work);
        }
        NotifyOtherWorkProperties();
        _ = ResolveVisibleOtherWorkCoversAsync(Staff);
    }

    private void RebuildOtherWorksFromLastRaw()
    {
        if (Staff is null || galgameService is null ||
            !ReferenceEquals(_lastRawWorksStaff, Staff) ||
            _lastRawWorks is not { } rawWorks)
            return;

        HashSet<Guid> linkedIds = Staff.Games.Select(g => g.GameId).ToHashSet();
        _allOtherWorks = MetadataLinkHelper.BuildExternalGameWorks(
            rawWorks.Characters,
            rawWorks.Subjects,
            galgameService.Galgames,
            linkedIds,
            count => string.Format("StaffPage_MoreRolesFormat".GetLocalized(), count));
        ApplyVisibleOtherWorks();
    }

    private async Task ResolveVisibleOtherWorkCoversAsync(Staff? targetStaff)
    {
        if (targetStaff is null || galgameService is null) return;
        if (!galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) ||
            raw is not BgmPhraser bgmPhraser) return;

        string cacheFolder = ExternalCoverCache.GetDefaultCacheFolder();
        List<(StaffExternalGameWork Work, int SubjectId)> pending = [];
        foreach (StaffExternalGameWork work in VisibleOtherWorks.ToList())
        {
            if (work.IsInLibrary) continue;
            if (ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId) is not { } subjectId) continue;
            if (!string.IsNullOrWhiteSpace(work.ResolvedImageUrl) && File.Exists(work.ResolvedImageUrl)) continue;
            if (ExternalCoverCache.TryGetCachedPath(cacheFolder, subjectId) is { } cachedPath)
                work.ResolvedImageUrl = cachedPath;
            else
                pending.Add((work, subjectId));
        }

        if (pending.Count == 0) return;

        await Task.WhenAll(pending.Select(item =>
            DownloadAndApplyOtherWorkCoverAsync(targetStaff, bgmPhraser, item.Work, item.SubjectId, cacheFolder,
                forceRefresh: false)));
    }

    private async Task<bool> DownloadAndApplyOtherWorkCoverAsync(
        Staff targetStaff,
        BgmPhraser bgmPhraser,
        StaffExternalGameWork work,
        int subjectId,
        string cacheFolder,
        bool forceRefresh)
    {
        bool acquiredInFlight = false;
        if (!forceRefresh)
        {
            if (!ActiveCoverDownloads.TryAdd(subjectId, 0)) return false;
            acquiredInFlight = true;
        }

        await CoverFetchLimiter.WaitAsync();
        try
        {
            if (!ReferenceEquals(Staff, targetStaff)) return false;
            if (!forceRefresh && ExternalCoverCache.TryGetCachedPath(cacheFolder, subjectId) is { } existingPath)
            {
                UiThreadInvokeHelper.Invoke(() =>
                {
                    if (ReferenceEquals(Staff, targetStaff))
                        work.ResolvedImageUrl = existingPath;
                });
                return true;
            }

            List<string> candidates = [];
            void AddCandidates(string? url)
            {
                foreach (string candidate in ExternalCoverCache.BuildCoverUrlCandidates(url))
                {
                    if (!candidates.Contains(candidate, StringComparer.OrdinalIgnoreCase))
                        candidates.Add(candidate);
                }
            }

            if (!forceRefresh && !string.IsNullOrWhiteSpace(work.ImageUrl))
            {
                AddCandidates(work.ImageUrl);
            }
            else if (!forceRefresh && SubjectCoverCache.TryGetValue(subjectId, out string? cachedUrl))
            {
                AddCandidates(cachedUrl);
            }
            else
            {
                string? remoteUrl = await bgmPhraser.GetSubjectCoverUrlAsync(subjectId);
                if (!string.IsNullOrWhiteSpace(remoteUrl))
                {
                    SubjectCoverCache[subjectId] = remoteUrl;
                    AddCandidates(remoteUrl);
                }
                AddCandidates(work.ImageUrl);
            }

            if (candidates.Count == 0) return false;

            string? localPath = await ExternalCoverCache.DownloadAndCacheAsync(
                subjectId,
                candidates,
                bgmPhraser.HttpClient,
                cacheFolder,
                forceOverwrite: forceRefresh);
            if (string.IsNullOrWhiteSpace(localPath)) return false;

            ImagePathBitmapCache.Instance.InvalidatePath(localPath);
            UiThreadInvokeHelper.Invoke(() =>
            {
                if (ReferenceEquals(Staff, targetStaff))
                    work.ResolvedImageUrl = localPath;
            });
            return true;
        }
        finally
        {
            CoverFetchLimiter.Release();
            if (acquiredInFlight)
                ActiveCoverDownloads.TryRemove(subjectId, out _);
        }
    }

    [RelayCommand]
    private async Task ReloadOtherWorkCoverAsync(StaffExternalGameWork? work)
    {
        if (Staff is null || galgameService is null || work is null || work.IsInLibrary) return;
        if (ExternalWebsiteHelper.TryParseBangumiId(work.BangumiId) is not { } subjectId) return;
        if (!galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) ||
            raw is not BgmPhraser bgmPhraser) return;

        Staff targetStaff = Staff;
        string? previousPath = work.ResolvedImageUrl;
        work.ResolvedImageUrl = null;
        string cacheFolder = ExternalCoverCache.GetDefaultCacheFolder();

        bool succeeded = await DownloadAndApplyOtherWorkCoverAsync(
            targetStaff, bgmPhraser, work, subjectId, cacheFolder, forceRefresh: true);
        if (!succeeded && ReferenceEquals(Staff, targetStaff))
        {
            work.ResolvedImageUrl = previousPath;
            infoService?.Info(InfoBarSeverity.Warning, msg: "StaffPage_ReloadCoverFailed".GetLocalized());
        }
    }

    private void NotifyOtherWorkProperties()
    {
        OnPropertyChanged(nameof(HasOtherWorks));
        OnPropertyChanged(nameof(HasMoreOtherWorks));
        OnPropertyChanged(nameof(CanShowAllOtherWorks));
        OnPropertyChanged(nameof(ShowMoreWorksLabel));
    }

    private async Task LoadOtherWorksAsync(Staff? targetStaff, bool forceRefresh)
    {
        if (targetStaff is null || galgameService is null) return;
        int? bgmPersonId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(targetStaff.Ids, RssType.Bangumi));
        if (bgmPersonId is null) return;
        if (!galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) ||
            raw is not BgmPhraser bgmPhraser) return;

        IsLoadingOtherWorks = true;
        try
        {
            (List<PersonCharacterDto> Characters, List<PersonSubjectDto> Subjects) rawWorks;
            if (forceRefresh || !PersonWorksCache.TryGetValue(bgmPersonId.Value, out rawWorks))
            {
                var fetched = await bgmPhraser.GetPersonGameWorksWithStatusAsync(bgmPersonId.Value);
                rawWorks = (fetched.Characters, fetched.Subjects);
                if (fetched.Succeeded)
                    PersonWorksCache[bgmPersonId.Value] = rawWorks;
            }
            if (!ReferenceEquals(Staff, targetStaff)) return;

            _lastRawWorks = rawWorks;
            _lastRawWorksStaff = targetStaff;
            RebuildOtherWorksFromLastRaw();
        }
        catch (Exception e)
        {
            infoService?.Log(InfoBarSeverity.Warning,
                $"Failed to load external works for staff {targetStaff.Name}: {PhraserDiagnostics.Describe(e)}");
        }
        finally
        {
            if (ReferenceEquals(Staff, targetStaff))
                IsLoadingOtherWorks = false;
        }
    }

    [RelayCommand]
    private void NaviToHome()
    {
        if (Staff is null) return;
        NavigationHelper.NavigateToHomePage(navigationService, filterService, [new StaffFilter(Staff)]);
    }
    
    [RelayCommand]
    private void EditStaff()
    {
        EditableBangumiId = ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Bangumi) ?? string.Empty;
        EditableVndbId = ExternalWebsiteHelper.GetIdSafely(Staff?.Ids, RssType.Vndb) ?? string.Empty;
        ExternalIdError = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private void SaveStaff()
    {
        if (Staff is null) return;

        if (!ExternalWebsiteHelper.TryParseExternalId(EditableBangumiId, ExternalIdKind.BangumiPerson,
                out string? bangumiId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidBangumi");
            return;
        }
        if (!ExternalWebsiteHelper.TryParseExternalId(EditableVndbId, ExternalIdKind.VndbStaff,
                out string? vndbId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidVndb");
            return;
        }

        string? previousBangumiId = ExternalWebsiteHelper.GetIdSafely(Staff.Ids, RssType.Bangumi);
        Staff.Ids = ExternalWebsiteHelper.SetId(Staff.Ids, RssType.Bangumi, bangumiId);
        Staff.Ids = ExternalWebsiteHelper.SetId(Staff.Ids, RssType.Vndb, vndbId);

        // 清空原有的Career列表
        Staff.Career.Clear();

        // 将选中的Career添加到Staff.Career中
        foreach (StaffViewModelCareerCheckBox careerCheckBox in Careers)
        {
            if (careerCheckBox.IsChecked)
            {
                Staff.Career.Add(careerCheckBox.Career);
            }
        }

        // 更新姓名
        var name = EditableName.Trim();
        if (!string.IsNullOrEmpty(name) && name != Staff.Name)
        {
            if (name.IsJapanese())
            {
                Staff.JapaneseName = name;
            }
            else if (name.IsChinese())
            {
                Staff.ChineseName = name;
                Staff.JapaneseName = null;
            }
            else
            {
                Staff.EnglishName = name;
                Staff.JapaneseName = null;
                Staff.ChineseName = null;
            }
        }

        staffService.Save(Staff);
        UpdateExternalWebsiteUris(Staff);
        ExternalIdError = string.Empty;
        IsEditing = false;

        // 刷新CareerString
        OnPropertyChanged(nameof(CareerString));
        RebuildAliasDisplay();

        if (!string.Equals(previousBangumiId, bangumiId, StringComparison.Ordinal))
        {
            _allOtherWorks = [];
            _lastRawWorks = null;
            _lastRawWorksStaff = null;
            _shownOtherWorkCount = InitialOtherWorkCount;
            VisibleOtherWorks.Clear();
            NotifyOtherWorkProperties();
            _ = LoadOtherWorksAsync(Staff, forceRefresh: false);
        }
    }

    private void ShowExternalIdError(string resourceKey)
    {
        ExternalIdError = resourceKey.GetLocalized();
        infoService?.Info(InfoBarSeverity.Warning, msg: ExternalIdError);
    }

    [RelayCommand]
    private void DeleteGame(StaffGame? game)
    {
        if (game is null || Staff is null) return;
        Staff.RemoveGame(game.Game);
        staffService.Save(Staff);
        RebuildLocalWorkItems();
        RebuildOtherWorksFromLastRaw();
    }

    [RelayCommand]
    private async Task AddGame()
    {
        if (Staff is null) return;

        var dialog = new SelectGameDialog();
        var (selectedGame, selectedCareers) = await dialog.ShowAndGetResultAsync();
        if (selectedGame != null && selectedCareers.Count > 0)
        {
            Staff.AddGame(selectedGame, selectedCareers);
            staffService.Save(Staff);
            RebuildLocalWorkItems();
            RebuildOtherWorksFromLastRaw();
        }
    }

    [RelayCommand]
    private async Task PickImageAsync()
    {
        if (Staff is null) return;
        var imagePath = await DownloadHelper.PickImageAsync();
        if (imagePath is null) return;
        Staff.ImagePath = string.Empty;
        Staff.ImagePath = imagePath;
        Staff.ImageUrl = null;
    }

    [RelayCommand]
    private async Task RefreshStaffAsync()
    {
        if (IsRefreshing || Staff is null) return;
        Staff targetStaff = Staff;

        RssType rss;
        if (ExternalWebsiteHelper.TryGetStaffBangumiUri(targetStaff) is not null)
            rss = RssType.Bangumi;
        else if (ExternalWebsiteHelper.TryGetStaffVndbUri(targetStaff) is not null)
            rss = RssType.Vndb;
        else
            return;

        IsRefreshing = true;
        try
        {
            StaffParseStatus status;
            if (staffService is StaffService concreteStaffService)
            {
                status = await concreteStaffService.ParseStaffWithResultAsync(targetStaff, rss);
            }
            else
            {
                await staffService.ParseStaffAsync(targetStaff, rss);
                status = StaffParseStatus.Success;
            }

            if (ReferenceEquals(Staff, targetStaff))
            {
                RefreshStaffDisplay();
                if (status == StaffParseStatus.Success)
                    _ = LoadOtherWorksAsync(targetStaff, forceRefresh: true);
            }

            if (status == StaffParseStatus.Success)
                infoService?.Info(InfoBarSeverity.Success, msg: "StaffPage_RefreshSuccess".GetLocalized());
            else
                infoService?.Info(InfoBarSeverity.Warning, msg: "StaffPage_RefreshFailed".GetLocalized());
        }
        catch (Exception e)
        {
            infoService?.Info(InfoBarSeverity.Warning, msg: "StaffPage_RefreshFailed".GetLocalized());
            infoService?.DeveloperEvent(msg: "Failed to refresh staff details", e: e);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    private void RefreshStaffDisplay()
    {
        if (Staff is null) return;
        UpdateExternalWebsiteUris(Staff);
        OnPropertyChanged(nameof(CareerString));
        foreach (StaffViewModelCareerCheckBox career in Careers)
            career.IsChecked = Staff.Career.Contains(career.Career);
        RebuildAliasDisplay();
        RebuildLocalWorkItems();
    }
}

public sealed class StaffLocalWorkItem
{
    public StaffGame StaffGame { get; }
    public Galgame Game => StaffGame.Game;
    public List<string> RoleLabels { get; }
    public List<GalgameCharacter> VoicedCharacters { get; }
    public bool HasRoleLabels => RoleLabels.Count > 0;
    public bool HasVoicedCharacters => VoicedCharacters.Count > 0;

    public StaffLocalWorkItem(StaffGame staffGame, Staff staff)
    {
        StaffGame = staffGame;
        RoleLabels = staffGame.Relation
            .Where(c => c != Career.Unknown)
            .Distinct()
            .Select(c => $"Career_Relation_{c}".GetLocalized())
            .ToList();
        VoicedCharacters = MetadataLinkHelper.GetVoicedCharactersInGame(staffGame.Game, staff);
    }
}


public partial class StaffViewModelCareerCheckBox : ObservableRecipient
{
    public Career Career { get; set; }
    [ObservableProperty] private bool _isChecked;

    public StaffViewModelCareerCheckBox() { }

    public StaffViewModelCareerCheckBox(Career career, bool isChecked)
    {
        Career = career;
        IsChecked = isChecked;
    }
}