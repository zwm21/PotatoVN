using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.ComponentModel.DataAnnotations;
using Windows.System;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.WinApp.Base.Contracts;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.ViewModels;

public partial class GalgameCharacterViewModel (
    INavigationService navigationService,
    IGalgameCollectionService galgameService,
    IInfoService? infoService = null,
    IStaffService? staffService = null
): ObservableObject, INavigationAware
{
    private static readonly ConcurrentDictionary<string, byte> AutoBackfillTriedKeys = new(StringComparer.Ordinal);

    [ObservableProperty] private GalgameCharacter? _character;
    [ObservableProperty] private Visibility _isSummaryVisible = Visibility.Collapsed;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanRefreshCharacter))]
    [NotifyPropertyChangedFor(nameof(CanExecuteRefreshCharacter))]
    private bool _isEditing;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExecuteRefreshCharacter))]
    private bool _isRefreshing;
    [ObservableProperty] private DateTimeOffset? _selectedDate;
    [ObservableProperty] private string _editableBangumiId = string.Empty;
    [ObservableProperty] private string _editableVndbId = string.Empty;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExternalIdError))]
    private string _externalIdError = string.Empty;

    public ObservableCollection<CharacterVoiceActorItem> VoiceActors { get; } = [];
    public ObservableCollection<CharacterAppearanceItem> Appearances { get; } = [];
    public bool HasVoiceActors => VoiceActors.Count > 0;
    public bool HasAppearances => Appearances.Count > 0;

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
    public string BangumiId => ExternalWebsiteHelper.GetIdSafely(Character?.Ids, RssType.Bangumi) ?? "-";
    public string VndbId => ExternalWebsiteHelper.GetIdSafely(Character?.Ids, RssType.Vndb) ?? "-";
    public bool HasExternalIdError => !string.IsNullOrEmpty(ExternalIdError);
    public bool CanRefreshCharacter => !IsEditing && Character is not null &&
                                       (ExternalWebsiteHelper.TryGetCharacterBangumiUri(Character) is not null ||
                                        ExternalWebsiteHelper.TryGetCharacterVndbUri(Character) is not null);
    public bool CanExecuteRefreshCharacter => CanRefreshCharacter && !IsRefreshing;
    public IAsyncRelayCommand OpenInBgmCommand => ExternalWebsites.OpenInBgmCommand;
    public IAsyncRelayCommand OpenInVndbCommand => ExternalWebsites.OpenInVndbCommand;

    public readonly Gender[] Genders = { Gender.Female, Gender.Male, Gender.Unknown };

    public void OnNavigatedTo(object parameter)
    {
        GalgameCharacter? character = parameter switch
        {
            GalgameCharacterPageNavParameter p => p.GalgameCharacter,
            GalgameCharacterParameter p => p.GalgameCharacter, // 兼容旧的内部参数类型
            _ => null
        };

        if (character is null) //参数不正确，返回主菜单
        {
            navigationService.NavigateTo(typeof(HomeViewModel).FullName!);
            return;
        }

        ExternalIdError = string.Empty;
        Character = character;
        UpdateExternalWebsiteUris(character);

        // 初始化日期
        if (Character.BirthYear.HasValue && Character.BirthMon.HasValue && Character.BirthDay.HasValue)
        {
            SelectedDate = new DateTimeOffset(Character.BirthYear.Value, Character.BirthMon.Value, Character.BirthDay.Value, 0, 0, 0, TimeSpan.Zero);
        }
        else
        {
            SelectedDate = null;
        }

        UpdateVisibility();
        RebuildLinks();
        _ = TryAutoBackfillLinksAsync(character);
    }

    public void OnNavigatedFrom()
    {
    }

    partial void OnCharacterChanged(GalgameCharacter? value) => UpdateExternalWebsiteUris(value);

    private void UpdateExternalWebsiteUris(GalgameCharacter? character)
    {
        ExternalWebsites.SetUris(
            ExternalWebsiteHelper.TryGetCharacterBangumiUri(character),
            ExternalWebsiteHelper.TryGetCharacterVndbUri(character));
        OnPropertyChanged(nameof(BangumiId));
        OnPropertyChanged(nameof(VndbId));
        OnPropertyChanged(nameof(CanRefreshCharacter));
        OnPropertyChanged(nameof(CanExecuteRefreshCharacter));
    }

    private void UpdateVisibility()
    {
        IsSummaryVisible = !string.IsNullOrWhiteSpace(Character?.Summary) ? Visibility.Visible : Visibility.Collapsed;
    }

    private Galgame? FindOwningGame(GalgameCharacter? character) =>
        character is null ? null : galgameService.Galgames.FirstOrDefault(g => g.Characters.Contains(character));

    private void RebuildLinks()
    {
        VoiceActors.Clear();
        Appearances.Clear();
        if (Character is null)
        {
            OnPropertyChanged(nameof(HasVoiceActors));
            OnPropertyChanged(nameof(HasAppearances));
            return;
        }

        foreach (CharacterActorRef actor in Character.Actors)
        {
            if (MetadataLinkHelper.IsPlaceholderActor(actor)) continue;
            Staff? localStaff = staffService is null
                ? null
                : MetadataLinkHelper.FindLocalStaff(staffService, actor.BangumiId, actor.VndbId);
            VoiceActors.Add(new CharacterVoiceActorItem(actor, localStaff));
        }

        HashSet<Guid> addedLocalIds = [];
        foreach (Galgame game in galgameService.Galgames.Where(g => g.Characters.Contains(Character)))
        {
            addedLocalIds.Add(game.Uuid);
            Appearances.Add(new CharacterAppearanceItem(
                game.Name.Value ?? string.Empty,
                null,
                Character.Relation,
                game.ImagePath.Value ?? Galgame.DefaultImagePath,
                game,
                null,
                ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Bangumi),
                ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Vndb)));
        }

        foreach (CharacterAppearanceRef appearance in Character.Appearances)
        {
            Galgame? localGame = MetadataLinkHelper.FindLocalGame(
                galgameService.Galgames, appearance.BangumiId, appearance.VndbId);
            if (localGame is not null && !addedLocalIds.Add(localGame.Uuid))
                continue;

            string displayName = localGame?.Name.Value
                                 ?? (!string.IsNullOrWhiteSpace(appearance.NameCn) ? appearance.NameCn : appearance.Name);
            string cover = localGame?.ImagePath.Value
                           ?? appearance.ImageUrl
                           ?? Galgame.DefaultImagePath;
            Uri? externalUri = ExternalWebsiteHelper.TryCreateBangumiSubjectUri(appearance.BangumiId)
                               ?? ExternalWebsiteHelper.TryCreateVndbEntityUri(appearance.VndbId, 'v');
            Appearances.Add(new CharacterAppearanceItem(
                appearance.Name,
                appearance.NameCn,
                appearance.Staff,
                cover,
                localGame,
                externalUri,
                appearance.BangumiId,
                appearance.VndbId));
        }

        OnPropertyChanged(nameof(HasVoiceActors));
        OnPropertyChanged(nameof(HasAppearances));
    }

    private async Task TryAutoBackfillLinksAsync(GalgameCharacter character)
    {
        if (character.Actors.Count > 0 && character.Appearances.Count > 0) return;
        int? bgmCharId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(character.Ids, RssType.Bangumi));
        if (bgmCharId is null) return;
        if (!galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) ||
            raw is not BgmPhraser bgmPhraser) return;
        string triedKey = $"bgm:{bgmCharId.Value}";
        if (!AutoBackfillTriedKeys.TryAdd(triedKey, 0)) return;

        bool changed = false;
        bool allSucceeded = true;
        Galgame? owningGame = FindOwningGame(character);

        try
        {
            if (character.Appearances.Count == 0)
            {
                (List<CharacterAppearanceRef> appearances, bool succeeded) =
                    await bgmPhraser.GetCharacterAppearancesWithStatusAsync(bgmCharId.Value);
                if (!succeeded)
                    allSucceeded = false;
                else if (appearances.Count > 0)
                {
                    character.Appearances = appearances;
                    changed = true;
                }
            }

            if (character.Actors.Count == 0 && owningGame is not null)
            {
                int? gameBgmId = ExternalWebsiteHelper.TryParseBangumiId(
                    ExternalWebsiteHelper.GetIdSafely(owningGame.Ids, RssType.Bangumi));
                if (gameBgmId is not null)
                {
                    (List<RelatedCharacterDto> remoteChars, bool succeeded) =
                        await bgmPhraser.GetGameCharactersRawWithStatusAsync(gameBgmId.Value);
                    if (!succeeded)
                    {
                        allSucceeded = false;
                    }
                    else
                    {
                        RelatedCharacterDto? matched = remoteChars.FirstOrDefault(c => c.id == bgmCharId.Value);
                        if (matched is not null)
                        {
                            List<CharacterActorRef> actors = BgmPhraser.ExtractCharacterActors(matched);
                            if (actors.Count > 0)
                            {
                                character.Actors = actors;
                                changed = true;
                            }
                            if (string.IsNullOrWhiteSpace(character.Relation) && !string.IsNullOrWhiteSpace(matched.relation))
                            {
                                character.Relation = matched.relation;
                                changed = true;
                            }
                        }
                    }
                }
            }
        }
        catch
        {
            allSucceeded = false;
        }

        if (!allSucceeded)
            AutoBackfillTriedKeys.TryRemove(triedKey, out _);

        if (changed)
        {
            if (owningGame is not null)
            {
                await galgameService.SaveGalgameAsync(owningGame);
                WeakReferenceMessenger.Default.Send(new CharacterChangedMessage(character));
            }
            if (ReferenceEquals(Character, character))
                UiThreadInvokeHelper.Invoke(RebuildLinks);
        }
    }

    [RelayCommand]
    private async Task RefreshCharacterAsync()
    {
        if (IsRefreshing || Character is null) return;
        GalgameCharacter target = Character;
        RssType rss;
        if (ExternalWebsiteHelper.TryGetCharacterBangumiUri(target) is not null)
            rss = RssType.Bangumi;
        else if (ExternalWebsiteHelper.TryGetCharacterVndbUri(target) is not null)
            rss = RssType.Vndb;
        else
            return;

        IsRefreshing = true;
        try
        {
            Galgame? owningGame = FindOwningGame(target);
            Guid imageNamespace = owningGame?.Uuid ?? Guid.Empty;
            await galgameService.PhraseGalCharacterAsync(target, rss, imageNamespace);

            if (rss == RssType.Bangumi &&
                galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) &&
                raw is BgmPhraser bgmPhraser &&
                ExternalWebsiteHelper.TryParseBangumiId(
                    ExternalWebsiteHelper.GetIdSafely(target.Ids, RssType.Bangumi)) is { } bgmCharId)
            {
                List<CharacterAppearanceRef> appearances = await bgmPhraser.GetCharacterAppearancesAsync(bgmCharId);
                if (appearances.Count > 0)
                    target.Appearances = appearances;

                if (owningGame is not null &&
                    ExternalWebsiteHelper.TryParseBangumiId(
                        ExternalWebsiteHelper.GetIdSafely(owningGame.Ids, RssType.Bangumi)) is { } gameBgmId)
                {
                    List<RelatedCharacterDto> remoteChars = await bgmPhraser.GetGameCharactersRawAsync(gameBgmId);
                    RelatedCharacterDto? matched = remoteChars.FirstOrDefault(c => c.id == bgmCharId);
                    if (matched is not null)
                    {
                        List<CharacterActorRef> actors = BgmPhraser.ExtractCharacterActors(matched);
                        if (actors.Count > 0)
                            target.Actors = actors;
                        if (!string.IsNullOrWhiteSpace(matched.relation))
                            target.Relation = matched.relation;
                    }
                }
            }

            await ComplementCharacterFromSecondaryAsync(target, rss, owningGame);

            if (owningGame is not null)
            {
                await galgameService.SaveGalgameAsync(owningGame);
                WeakReferenceMessenger.Default.Send(new CharacterChangedMessage(target));
            }

            if (ReferenceEquals(Character, target))
            {
                UpdateExternalWebsiteUris(target);
                UpdateVisibility();
                RebuildLinks();
            }
            infoService?.Info(InfoBarSeverity.Success, msg: "GalgameCharacterPage_RefreshSuccess".GetLocalized());
        }
        catch (Exception e)
        {
            infoService?.Info(InfoBarSeverity.Warning, msg: "GalgameCharacterPage_RefreshFailed".GetLocalized());
            infoService?.DeveloperEvent(msg: "Failed to refresh character details", e: e);
        }
        finally
        {
            IsRefreshing = false;
        }
    }

    internal async Task ComplementCharacterFromSecondaryAsync(
        GalgameCharacter target,
        RssType primaryRss,
        Galgame? owningGame)
    {
        if (primaryRss is not (RssType.Bangumi or RssType.Vndb)) return;
        if (!MetadataComplementHelper.HasMissingCharacterFields(target)) return;

        RssType secondaryRss = primaryRss == RssType.Bangumi ? RssType.Vndb : RssType.Bangumi;
        if (!galgameService.PhraserList.TryGetValue((int)secondaryRss, out IGalInfoPhraser? secondaryPhraser)) return;

        try
        {
            GalgameCharacter? matched = null;
            string? secondaryCharId = ExternalWebsiteHelper.GetIdSafely(target.Ids, secondaryRss);
            if (!string.IsNullOrWhiteSpace(secondaryCharId) && secondaryPhraser is IGalCharacterPhraser charPhraser)
            {
                matched = await charPhraser.GetGalgameCharacter(target);
            }
            else if (owningGame is not null)
            {
                string? secondaryGameId = ExternalWebsiteHelper.GetIdSafely(owningGame.Ids, secondaryRss);
                if (string.IsNullOrWhiteSpace(secondaryGameId))
                {
                    PotatoDBMapper.Models.MapModel? map = await PhraseHelper.TryGetMapAsync(owningGame);
                    if (map is not null)
                    {
                        if (secondaryRss == RssType.Vndb && map.VndbId > 0)
                            secondaryGameId = map.VndbId.ToString();
                        else if (secondaryRss == RssType.Bangumi && map.BgmId > 0 &&
                                 map.BgmSimilarity >= PhraseHelper.MinSimilarity)
                            secondaryGameId = map.BgmId.ToString();
                        if (!string.IsNullOrWhiteSpace(secondaryGameId))
                            owningGame.Ids = ExternalWebsiteHelper.SetId(owningGame.Ids, secondaryRss, secondaryGameId);
                    }
                }

                if (!string.IsNullOrWhiteSpace(secondaryGameId))
                {
                    if (secondaryRss == RssType.Vndb && secondaryPhraser is VndbPhraser vndbPhraser)
                    {
                        List<GalgameCharacter> remoteChars = await vndbPhraser.GetVnCharactersByGameIdAsync(secondaryGameId);
                        matched = MetadataComplementHelper.MatchCharacters([target], remoteChars)
                            .FirstOrDefault().Secondary;
                    }
                    else if (secondaryRss == RssType.Bangumi && secondaryPhraser is BgmPhraser bgmPhraser &&
                             ExternalWebsiteHelper.TryParseBangumiId(secondaryGameId) is { } bgmGameId)
                    {
                        List<RelatedCharacterDto> rawChars = await bgmPhraser.GetGameCharactersRawAsync(bgmGameId);
                        List<GalgameCharacter> remoteChars = rawChars
                            .Where(c => c.id is > 0)
                            .Select(c => new GalgameCharacter
                            {
                                Name = c.name,
                                Relation = c.relation,
                                Actors = BgmPhraser.ExtractCharacterActors(c),
                                Ids = ExternalWebsiteHelper.SetId(null, RssType.Bangumi, c.id.ToString()),
                            })
                            .ToList();
                        GalgameCharacter? candidate = MetadataComplementHelper.MatchCharacters([target], remoteChars)
                            .FirstOrDefault().Secondary;
                        if (candidate is not null)
                        {
                            GalgameCharacter? details = await bgmPhraser.GetGalgameCharacter(candidate);
                            if (details is not null)
                            {
                                MetadataComplementHelper.MergeMissingCharacter(details, candidate);
                                matched = details;
                            }
                            else
                            {
                                matched = candidate;
                            }
                        }
                    }
                }
            }

            if (matched is null) return;
            var (_, needsImage) = MetadataComplementHelper.MergeMissingCharacter(target, matched);
            if (needsImage && !string.IsNullOrWhiteSpace(matched.ImageUrl))
            {
                Guid imageNamespace = owningGame?.Uuid ?? Guid.Empty;
                HttpClient? client = (secondaryPhraser as IHttpClientProvider)?.HttpClient;
                string? downloaded = await DownloadHelper.DownloadAndSaveImageWithDiffThread(
                    matched.ImageUrl,
                    fileNameWithoutExtension: DownloadHelper.GetCharacterImageFileName(imageNamespace, target.Name),
                    client: client);
                if (downloaded is not null)
                    target.ImagePath = downloaded;
                if ((string.IsNullOrWhiteSpace(target.PreviewImagePath) ||
                     target.PreviewImagePath == Galgame.DefaultCharacterImagePath) &&
                    !string.IsNullOrWhiteSpace(matched.PreviewImageUrl))
                {
                    string? preview = await DownloadHelper.DownloadAndSaveImageWithDiffThread(
                        matched.PreviewImageUrl,
                        fileNameWithoutExtension: DownloadHelper.GetCharacterImageFileName(imageNamespace, target.Name, preview: true),
                        client: client);
                    if (preview is not null)
                        target.PreviewImagePath = preview;
                }
            }
        }
        catch (Exception e)
        {
            infoService?.Log(InfoBarSeverity.Warning,
                $"Failed to complement character {target.Name} from {secondaryRss}: {PhraserDiagnostics.Describe(e)}");
        }
    }

    [RelayCommand]
    private async Task OpenVoiceActorAsync(CharacterVoiceActorItem? item)
    {
        if (item is null) return;
        if (item.LocalStaff is not null)
        {
            NavigationHelper.NavigateToStaffPage(navigationService,
                new StaffPageNavParameter { Staff = item.LocalStaff });
            return;
        }
        if (item.ExternalUri is not null)
            await Launcher.LaunchUriAsync(item.ExternalUri);
    }

    [RelayCommand]
    private async Task OpenAppearanceAsync(CharacterAppearanceItem? item)
    {
        if (item is null) return;
        if (item.LocalGame is not null)
        {
            NavigationHelper.NavigateToGalgamePage(navigationService,
                new GalgamePageParameter { Galgame = item.LocalGame });
            return;
        }
        if (item.ExternalUri is not null)
            await Launcher.LaunchUriAsync(item.ExternalUri);
    }

    [RelayCommand]
    private async Task AddAppearanceAsVirtualGameAsync(CharacterAppearanceItem? item)
    {
        if (item is null || !item.CanAddAsVirtualGame) return;
        await ExternalVirtualGameHelper.AddOrFindVirtualGameAsync(
            galgameService,
            infoService,
            new ExternalGameWorkRef(item.RawName, item.RawNameCn, item.BangumiId, item.VndbId),
            onGameAvailable: game => item.LocalGame = game,
            onMetadataUpdated: _ => item.RefreshLocalGameCover());
    }

    [RelayCommand]
    private void Edit()
    {
        if (Character is null) return;
        EditableBangumiId = ExternalWebsiteHelper.GetIdSafely(Character.Ids, RssType.Bangumi) ?? string.Empty;
        EditableVndbId = ExternalWebsiteHelper.GetIdSafely(Character.Ids, RssType.Vndb) ?? string.Empty;
        ExternalIdError = string.Empty;
        IsEditing = true;
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (Character is null) return;

        if (!ExternalWebsiteHelper.TryParseExternalId(EditableBangumiId, ExternalIdKind.BangumiCharacter,
                out string? bangumiId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidBangumiCharacter");
            return;
        }
        if (!ExternalWebsiteHelper.TryParseExternalId(EditableVndbId, ExternalIdKind.VndbCharacter,
                out string? vndbId, out _))
        {
            ShowExternalIdError("ExternalId_InvalidVndb");
            return;
        }

        string? previousBangumiId = ExternalWebsiteHelper.GetIdSafely(Character.Ids, RssType.Bangumi);
        Character.Ids = ExternalWebsiteHelper.SetId(Character.Ids, RssType.Bangumi, bangumiId);
        Character.Ids = ExternalWebsiteHelper.SetId(Character.Ids, RssType.Vndb, vndbId);

        // 遍历所有游戏找到包含该角色的游戏
        var galgame = galgameService.Galgames.FirstOrDefault(g =>
            g.Characters.Contains(Character));

        if (galgame is not null)
        {
            await galgameService.SaveGalgameAsync(galgame);
            WeakReferenceMessenger.Default.Send(new CharacterChangedMessage(Character));
        }

        UpdateExternalWebsiteUris(Character);
        ExternalIdError = string.Empty;
        IsEditing = false;

        if (!string.Equals(previousBangumiId, bangumiId, StringComparison.Ordinal))
        {
            if (ExternalWebsiteHelper.TryParseBangumiId(previousBangumiId) is { } oldId)
                AutoBackfillTriedKeys.TryRemove($"bgm:{oldId}", out _);
            if (ExternalWebsiteHelper.TryParseBangumiId(bangumiId) is { } newId)
                AutoBackfillTriedKeys.TryRemove($"bgm:{newId}", out _);
            RebuildLinks();
            _ = TryAutoBackfillLinksAsync(Character);
        }
    }

    private void ShowExternalIdError(string resourceKey)
    {
        ExternalIdError = resourceKey.GetLocalized();
        infoService?.Info(InfoBarSeverity.Warning, msg: ExternalIdError);
    }

    [RelayCommand]
    private async Task PickImageAsync()
    {
        if (Character is null) return;
        
        Galgame? game = galgameService.Galgames.FirstOrDefault(g => g.Characters.Contains(Character));
        if (game is null) return;
        var imagePath = await DownloadHelper.PickImageWithNameAsync(
            DownloadHelper.GetCharacterImageFileName(game.Uuid, Character.Name));
        if (imagePath is null) return;
        
        Character.ImagePath = imagePath;
        Character.PreviewImagePath = imagePath;
    }

    partial void OnSelectedDateChanged(DateTimeOffset? oldValue, DateTimeOffset? newValue)
    {
        if (Character is null || newValue is null) return;
        
        Character.BirthYear = newValue.Value.Year;
        Character.BirthMon = newValue.Value.Month;
        Character.BirthDay = newValue.Value.Day;
        Character.BirthDate = $"{newValue.Value.Month}月{newValue.Value.Day}日";
    }
}

public class GalgameCharacterParameter
{
    [Required] public GalgameCharacter GalgameCharacter = null!;
}

public sealed class CharacterVoiceActorItem(CharacterActorRef actor, Staff? localStaff)
{
    public CharacterActorRef Actor { get; } = actor;
    public Staff? LocalStaff { get; } = localStaff;
    public bool IsInLibrary => LocalStaff is not null;
    public double CardOpacity => IsInLibrary ? 1.0 : 0.62;
    public string DisplayName => LocalStaff?.Name ?? Actor.Name;
    public string ImageSource =>
        !string.IsNullOrWhiteSpace(LocalStaff?.ImagePath)
            ? LocalStaff.ImagePath
            : !string.IsNullOrWhiteSpace(Actor.ImageUrl)
                ? Actor.ImageUrl
                : "ms-appx:///Assets/Pictures/Akkarin.webp";
    public Uri? ExternalUri =>
        ExternalWebsiteHelper.TryCreateBangumiPersonUri(Actor.BangumiId)
        ?? ExternalWebsiteHelper.TryCreateVndbEntityUri(Actor.VndbId, 's');
}

public sealed partial class CharacterAppearanceItem : ObservableObject
{
    private readonly string _fallbackDisplayName;
    private readonly string _fallbackCoverSource;

    public string RawName { get; }
    public string? RawNameCn { get; }
    public string? BangumiId { get; }
    public string? VndbId { get; }
    public string RelationLabel { get; }
    public bool HasRelation => !string.IsNullOrWhiteSpace(RelationLabel);
    public Uri? ExternalUri { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInLibrary))]
    [NotifyPropertyChangedFor(nameof(CanAddAsVirtualGame))]
    [NotifyPropertyChangedFor(nameof(CardOpacity))]
    [NotifyPropertyChangedFor(nameof(DisplayName))]
    [NotifyPropertyChangedFor(nameof(CoverSource))]
    [NotifyPropertyChangedFor(nameof(TooltipText))]
    private Galgame? _localGame;

    public CharacterAppearanceItem(
        string name,
        string? nameCn,
        string? relation,
        string coverSource,
        Galgame? localGame,
        Uri? externalUri,
        string? bangumiId = null,
        string? vndbId = null)
    {
        RawName = name;
        RawNameCn = nameCn;
        _fallbackDisplayName = !string.IsNullOrWhiteSpace(nameCn) ? nameCn : name;
        RelationLabel = relation ?? string.Empty;
        _fallbackCoverSource = coverSource;
        _localGame = localGame;
        ExternalUri = externalUri;
        BangumiId = bangumiId;
        VndbId = vndbId;
    }

    public string DisplayName => LocalGame?.Name.Value ?? _fallbackDisplayName;
    public string CoverSource =>
        !string.IsNullOrWhiteSpace(LocalGame?.ImagePath.Value) &&
        !string.Equals(LocalGame.ImagePath.Value, Galgame.DefaultImagePath, StringComparison.OrdinalIgnoreCase)
            ? LocalGame.ImagePath.Value
            : _fallbackCoverSource;
    public bool IsInLibrary => LocalGame is not null;
    public bool CanAddAsVirtualGame =>
        !IsInLibrary && ExternalVirtualGameHelper.CanAddAsVirtualGame(BangumiId, VndbId);
    public double CardOpacity => IsInLibrary ? 1.0 : 0.58;
    public void RefreshLocalGameCover() => OnPropertyChanged(nameof(CoverSource));
    public string TooltipText => HasRelation ? $"{DisplayName} · {RelationLabel}" : DisplayName;
}
