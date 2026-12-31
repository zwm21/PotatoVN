using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using Windows.System;
using CommunityToolkit.Mvvm.Input;
using DependencyPropertyGenerator;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace GalgameManager.Views.GalgamePagePanel;

[DependencyProperty("AddCharacterCommand", typeof(IRelayCommand<GalgameCharacter?>))]
[DependencyProperty("DeleteCharacterCommand", typeof(IRelayCommand<GalgameCharacter?>))]
public partial class GameCharacterPanel
{
    private static readonly ConcurrentDictionary<Guid, byte> ActorsAutoTriedGames = new();

    private readonly INavigationService _navigationService = App.GetService<INavigationService>();
    private readonly IGalgameCollectionService _galgameService = App.GetService<IGalgameCollectionService>();
    private readonly IStaffService _staffService = App.GetService<IStaffService>();
    private readonly IInfoService _infoService = App.GetService<IInfoService>();
    private GalgameCharacter? _currentContextCharacter;
    private Galgame? _subscribedGame;

    public ObservableCollection<GameCharacterCardItem> CharacterItems { get; } = [];

    public GameCharacterPanel()
    {
        InitializeComponent();
        ActualThemeChanged += (_, _) =>
        {
            if (IsLoaded) RebuildCharacterItems();
        };
        Unloaded += (_, _) => UnsubscribeGame();
    }

    protected override void Update()
    {
        UnsubscribeGame();
        if (Game is not null)
        {
            _subscribedGame = Game;
            _subscribedGame.Characters.CollectionChanged += OnCharactersCollectionChanged;
        }

        RebuildCharacterItems();
        TryBackfillActorsAsync(Game);
    }

    private void UnsubscribeGame()
    {
        if (_subscribedGame is null) return;
        _subscribedGame.Characters.CollectionChanged -= OnCharactersCollectionChanged;
        _subscribedGame = null;
    }

    private void OnCharactersCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        UiThreadInvokeHelper.Invoke(RebuildCharacterItems);

    private void RebuildCharacterItems()
    {
        CharacterItems.Clear();
        if (Game is null || Game.Characters.Count == 0)
        {
            Panel.Visibility = Visibility.Collapsed;
            return;
        }

        Brush primaryBg = PrimarySoftBrushProbe.Fill;
        Brush primaryBorder = PrimaryBrushProbe.Fill;
        Brush primaryFg = PrimaryTextBrushProbe.Fill;
        Brush secondaryBg = MutedBrushProbe.Fill;
        Brush secondaryBorder = SubtleBorderBrushProbe.Fill;
        Brush secondaryFg = TextBrushProbe.Fill;

        foreach (GalgameCharacter character in MetadataLinkHelper.SortCharacters(Game.Characters))
        {
            bool isPrimary = MetadataLinkHelper.IsPrimaryCharacterRelation(character.Relation);
            CharacterItems.Add(new GameCharacterCardItem(
                character,
                isPrimary ? primaryBg : secondaryBg,
                isPrimary ? primaryBorder : secondaryBorder,
                isPrimary ? primaryFg : secondaryFg));
        }

        Panel.Visibility = Visibility.Visible;
    }

    private async void TryBackfillActorsAsync(Galgame? game)
    {
        if (game is null || game.Characters.Count == 0) return;
        if (game.Characters.Any(c => c.Actors.Count > 0)) return;
        int? bgmId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Bangumi));
        if (bgmId is null) return;
        if (!_galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) ||
            raw is not BgmPhraser bgmPhraser) return;
        if (!ActorsAutoTriedGames.TryAdd(game.Uuid, 0)) return;

        try
        {
            (List<RelatedCharacterDto> remoteChars, bool succeeded) =
                await bgmPhraser.GetGameCharactersRawWithStatusAsync(bgmId.Value);
            if (!succeeded)
            {
                ActorsAutoTriedGames.TryRemove(game.Uuid, out _);
                return;
            }
            if (remoteChars.Count == 0) return;

            bool changed = false;
            Dictionary<string, RelatedCharacterDto> byId = remoteChars
                .Where(c => c.id is > 0)
                .GroupBy(c => c.id!.Value.ToString())
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);

            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                foreach (GalgameCharacter character in game.Characters)
                {
                    string? cid = ExternalWebsiteHelper.GetIdSafely(character.Ids, RssType.Bangumi);
                    if (cid is null || !byId.TryGetValue(cid, out RelatedCharacterDto? dto)) continue;
                    List<CharacterActorRef> actors = BgmPhraser.ExtractCharacterActors(dto);
                    if (actors.Count > 0 && character.Actors.Count == 0)
                    {
                        character.Actors = actors;
                        changed = true;
                    }
                    if (string.IsNullOrWhiteSpace(character.Relation) && !string.IsNullOrWhiteSpace(dto.relation))
                    {
                        character.Relation = dto.relation;
                        changed = true;
                    }
                }
                if (changed && ReferenceEquals(Game, game))
                    RebuildCharacterItems();
            });

            if (changed)
                await _galgameService.SaveGalgameAsync(game);
        }
        catch (Exception e)
        {
            ActorsAutoTriedGames.TryRemove(game.Uuid, out _);
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to backfill character actors for {game.Name.Value}: {PhraserDiagnostics.Describe(e)}");
        }
    }

    private void CharacterButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameCharacterCardItem item }) return;
        _navigationService.NavigateTo(typeof(GalgameCharacterViewModel).FullName!,
            new GalgameCharacterPageNavParameter { GalgameCharacter = item.Character });
    }

    private async void ActorButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not HyperlinkButton { DataContext: GameCharacterCardItem { PrimaryActor: { } actor } }) return;
        Staff? localStaff = MetadataLinkHelper.FindLocalStaff(_staffService, actor.BangumiId, actor.VndbId);
        if (localStaff is not null)
        {
            NavigationHelper.NavigateToStaffPage(_navigationService,
                new StaffPageNavParameter { Staff = localStaff });
            return;
        }
        Uri? uri = ExternalWebsiteHelper.TryCreateBangumiPersonUri(actor.BangumiId)
                   ?? ExternalWebsiteHelper.TryCreateVndbEntityUri(actor.VndbId, 's');
        if (uri is not null)
            await Launcher.LaunchUriAsync(uri);
    }

    private void ButtonBase_OnRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is Button { DataContext: GameCharacterCardItem item })
        {
            _currentContextCharacter = item.Character;
            CharacterFlyout.ShowAt(sender as FrameworkElement, e.GetPosition(sender as UIElement));
        }
    }

    private void AddCharacter_Click(object sender, RoutedEventArgs e) =>
        AddCharacterCommand?.Execute(_currentContextCharacter);

    private void DeleteCharacter_Click(object sender, RoutedEventArgs e) =>
        DeleteCharacterCommand?.Execute(_currentContextCharacter);
}

public sealed class GameCharacterCardItem(
    GalgameCharacter character,
    Brush? relationBackground,
    Brush? relationBorder,
    Brush? relationForeground)
{
    public GalgameCharacter Character { get; } = character;
    public Brush? RelationBackground { get; } = relationBackground;
    public Brush? RelationBorder { get; } = relationBorder;
    public Brush? RelationForeground { get; } = relationForeground;
    public bool HasRelation => !string.IsNullOrWhiteSpace(Character.Relation);
    private List<CharacterActorRef> ValidActors =>
        Character.Actors.Where(a => !MetadataLinkHelper.IsPlaceholderActor(a)).ToList();
    public CharacterActorRef? PrimaryActor =>
        Character.Actors.FirstOrDefault(a => !MetadataLinkHelper.IsPlaceholderActor(a));
    public bool HasPrimaryActor => PrimaryActor is not null;
    public string PrimaryActorDisplay => PrimaryActor is null ? string.Empty : $"CV {PrimaryActor.Name}";
    public string PrimaryActorTooltip
    {
        get
        {
            List<CharacterActorRef> actors = ValidActors;
            return actors.Count switch
            {
                0 => string.Empty,
                1 => $"CV: {actors[0].Name}",
                _ => $"CV: {string.Join(" / ", actors.Select(a => a.Name))}",
            };
        }
    }
}