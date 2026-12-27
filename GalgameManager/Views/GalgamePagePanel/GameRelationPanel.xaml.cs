using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Windows.System;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;

namespace GalgameManager.Views.GalgamePagePanel;

public partial class GameRelationPanel
{
    private static readonly ConcurrentDictionary<Guid, byte> RelationsAutoTriedGames = new();

    private readonly IGalgameCollectionService _galgameService = App.GetService<IGalgameCollectionService>();
    private readonly INavigationService _navigationService = App.GetService<INavigationService>();
    private readonly IInfoService _infoService = App.GetService<IInfoService>();

    public ObservableCollection<GameRelationCardItem> RelationItems { get; } = [];

    public GameRelationPanel()
    {
        InitializeComponent();
    }

    protected override void Update()
    {
        RebuildRelationItems();
        TryBackfillRelationsAsync(Game);
    }

    private void RebuildRelationItems()
    {
        RelationItems.Clear();
        if (Game is null || Game.RelatedGames.Count == 0)
        {
            Panel.Visibility = Visibility.Collapsed;
            return;
        }

        foreach (RelatedGameRef relation in Game.RelatedGames)
        {
            Galgame? localGame = MetadataLinkHelper.FindLocalGame(
                _galgameService.Galgames, relation.BangumiId, relation.VndbId);
            RelationItems.Add(new GameRelationCardItem(relation, localGame));
        }

        Panel.Visibility = RelationItems.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void TryBackfillRelationsAsync(Galgame? game)
    {
        if (game is null || game.RelatedGames.Count > 0) return;
        int? bgmId = ExternalWebsiteHelper.TryParseBangumiId(
            ExternalWebsiteHelper.GetIdSafely(game.Ids, RssType.Bangumi));
        if (bgmId is null) return;
        if (!_galgameService.PhraserList.TryGetValue((int)RssType.Bangumi, out IGalInfoPhraser? raw) ||
            raw is not BgmPhraser bgmPhraser) return;
        if (!RelationsAutoTriedGames.TryAdd(game.Uuid, 0)) return;

        try
        {
            (List<RelatedGameRef> related, bool succeeded) = await bgmPhraser.GetRelatedGamesWithStatusAsync(bgmId.Value);
            if (!succeeded)
            {
                RelationsAutoTriedGames.TryRemove(game.Uuid, out _);
                return;
            }
            if (related.Count == 0) return;

            game.RelatedGames = related;
            await UiThreadInvokeHelper.InvokeAsync(() =>
            {
                if (ReferenceEquals(Game, game))
                    RebuildRelationItems();
            });
            await _galgameService.SaveGalgameAsync(game);
        }
        catch (Exception e)
        {
            RelationsAutoTriedGames.TryRemove(game.Uuid, out _);
            _infoService.Log(InfoBarSeverity.Warning,
                $"Failed to backfill related games for {game.Name.Value}: {PhraserDiagnostics.Describe(e)}");
        }
    }

    private async void RelationButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: GameRelationCardItem item }) return;
        if (item.LocalGame is not null)
        {
            NavigationHelper.NavigateToGalgamePage(_navigationService,
                new GalgamePageParameter { Galgame = item.LocalGame });
            return;
        }
        if (item.ExternalUri is not null)
            await Launcher.LaunchUriAsync(item.ExternalUri);
    }

    private void CoverImage_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Image { Source: BitmapImage { PixelWidth: > 0 } })
            SetPlaceholderVisibility(sender, Visibility.Collapsed);
    }

    private void CoverImage_ImageOpened(object sender, RoutedEventArgs e) =>
        SetPlaceholderVisibility(sender, Visibility.Collapsed);

    private void CoverImage_ImageFailed(object sender, ExceptionRoutedEventArgs e) =>
        SetPlaceholderVisibility(sender, Visibility.Visible);

    private static void SetPlaceholderVisibility(object sender, Visibility visibility)
    {
        if (sender is not Image { Parent: Grid grid }) return;
        foreach (UIElement child in grid.Children)
        {
            if (child is Border { Tag: "Placeholder" } placeholder)
                placeholder.Visibility = visibility;
        }
    }
}

public sealed class GameRelationCardItem(RelatedGameRef relation, Galgame? localGame)
{
    public RelatedGameRef Relation { get; } = relation;
    public Galgame? LocalGame { get; } = localGame;
    public bool IsInLibrary => LocalGame is not null;
    public double CardOpacity => IsInLibrary ? 1.0 : 0.58;
    public string RelationLabel => Relation.Relation ?? string.Empty;
    public bool HasRelation => !string.IsNullOrWhiteSpace(RelationLabel);
    public string DisplayName =>
        LocalGame?.Name.Value
        ?? (!string.IsNullOrWhiteSpace(Relation.NameCn) ? Relation.NameCn : Relation.Name);
    public string CoverSource =>
        LocalGame?.ImagePath.Value
        ?? Relation.ImageUrl
        ?? Galgame.DefaultImagePath;
    public Uri? ExternalUri =>
        ExternalWebsiteHelper.TryCreateBangumiSubjectUri(Relation.BangumiId)
        ?? ExternalWebsiteHelper.TryCreateVndbEntityUri(Relation.VndbId, 'v');
    public string TooltipText =>
        HasRelation ? $"{RelationLabel} · {DisplayName}" : DisplayName;
}
