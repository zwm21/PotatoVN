using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Sources;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class AnnualReportSubViewModelsTest
{
    private static readonly DateOnly Today = new(2026, 6, 15);
    private static readonly ReportDataQuality EmptyQuality = new(0, 0, 0, 0, 0, 0, 0, 0);

    [Test]
    public void OverviewViewModel_ExpandsMonthCard_WhenTopGameHidden_AndBuildsFourMetrics()
    {
        AnnualReportSnapshot twoGamesSnapshot = new(
            DateTime.Now,
            Today,
            [
                NewGame("Game A", rating: 0, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 1, 5), 120)),
                NewGame("Game B", rating: 0, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 3, 8), 60))
            ],
            EmptyQuality);
        AnnualReportResult twoGamesResult = AnnualReportAggregator.Build(twoGamesSnapshot, 2026);
        AnnualReportOverviewViewModel vm = new();

        vm.OnNavigatedTo(NewContext(twoGamesResult));

        Assert.Multiple(() =>
        {
            Assert.That(vm.Metrics, Has.Count.EqualTo(4));
            Assert.That(vm.Metrics[0].HasDescription, Is.False);
            Assert.That(vm.Metrics[1].HasDescription, Is.True);
            Assert.That(vm.Metrics[2].HasDescription, Is.True);
            Assert.That(vm.Metrics[3].HasDescription, Is.False);
            Assert.That(vm.HasTopGame, Is.False);
            Assert.That(vm.MonthCardColumnSpan, Is.EqualTo(2));
            Assert.That(vm.MonthActivity, Has.Count.EqualTo(12));
            Assert.That(vm.MonthActivity[0].IsActive, Is.True);
            Assert.That(vm.MonthActivity[1].IsActive, Is.False);
            Assert.That(vm.MonthActivity[1].BarHeight, Is.EqualTo(4));
        });

        AnnualReportSnapshot threeGamesSnapshot = new(
            DateTime.Now,
            Today,
            [
                NewGame("Game A", rating: 8, developers: ["Dev"], engine: "Kirikiri", sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 1, 5), 120)),
                NewGame("Game B", rating: 7, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 2, 5), 60)),
                NewGame("Game C", rating: 0, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 3, 5), 30))
            ],
            EmptyQuality);
        vm.OnNavigatedTo(NewContext(AnnualReportAggregator.Build(threeGamesSnapshot, 2026)));

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasTopGame, Is.True);
            Assert.That(vm.MonthCardColumnSpan, Is.EqualTo(1));
        });
    }

    [Test]
    public void RhythmViewModel_HandlesZeroDurationBars_AndUpdatesSelectionIndicators()
    {
        AnnualReportResult emptyResult = AnnualReportAggregator.Build(new AnnualReportSnapshot(DateTime.Now, Today, [], EmptyQuality), 2026);
        AnnualReportRhythmViewModel vm = new();

        vm.OnNavigatedTo(NewContext(emptyResult));
        vm.UpdateChartMaxBarHeight(180);

        Assert.That(vm.Months, Has.Count.EqualTo(12));
        Assert.That(vm.Months.All(month => month.BarHeight >= 4), Is.True);

        AnnualReportSnapshot snapshot = new(
            DateTime.Now,
            Today,
            [
                NewGame("Game A", rating: 0, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 2, 10), 90)),
                NewGame("Game B", rating: 0, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 5, 10), 45))
            ],
            EmptyQuality);
        vm.OnNavigatedTo(NewContext(AnnualReportAggregator.Build(snapshot, 2026)));
        vm.Months[4].SelectCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(vm.SelectedMonth, Is.EqualTo(vm.Months[4]));
            Assert.That(vm.Months[1].IsSelected, Is.False);
            Assert.That(vm.Months[1].SelectedIndicatorOpacity, Is.Zero);
            Assert.That(vm.Months[1].SelectedBackgroundOpacity, Is.Zero);
            Assert.That(vm.Months[4].IsSelected, Is.True);
            Assert.That(vm.Months[4].SelectedIndicatorOpacity, Is.EqualTo(1));
            Assert.That(vm.Months[4].SelectedBackgroundOpacity, Is.EqualTo(1));
            Assert.That(vm.Months[4].LabelOpacity, Is.EqualTo(1));
        });
    }

    [Test]
    public void ProductionCollectionEvaluationViewModels_ExposeEmptyFlagsAndDescriptions()
    {
        AnnualReportSnapshot snapshot = new(
            DateTime.Now,
            Today,
            [
                NewGame("Unrated", rating: 0, developers: [], engine: null, sources: [], new ReportPlayDaySnapshot(new DateOnly(2026, 4, 1), 60))
            ],
            EmptyQuality);
        AnnualReportResult result = AnnualReportAggregator.Build(snapshot, 2026);
        AnnualReportPageContext context = NewContext(result);

        AnnualReportProductionViewModel production = new();
        production.OnNavigatedTo(context);
        AnnualReportCollectionViewModel collection = new();
        collection.OnNavigatedTo(context);
        AnnualReportEvaluationViewModel evaluation = new();
        evaluation.OnNavigatedTo(context);

        Assert.Multiple(() =>
        {
            Assert.That(production.HasDevelopers, Is.False);
            Assert.That(production.HasEngines, Is.False);
            Assert.That(collection.HasSourceTypes, Is.False);
            Assert.That(collection.Metrics, Has.Count.EqualTo(5));
            Assert.That(collection.Metrics.All(metric => metric.HasDescription), Is.True);
            Assert.That(evaluation.HasRatings, Is.False);
            Assert.That(evaluation.HasRatedGames, Is.False);
            Assert.That(evaluation.HasStatuses, Is.True);
            Assert.That(evaluation.Metrics, Has.Count.EqualTo(3));
            Assert.That(evaluation.Metrics[0].HasDescription, Is.True);
            Assert.That(evaluation.Metrics[1].HasDescription, Is.False);
            Assert.That(evaluation.Metrics[2].HasDescription, Is.False);
        });
    }

    [Test]
    public void HeatmapResolveTheme_UnloadedHostFallsBackToMainWindowTheme()
    {
        Assert.Multiple(() =>
        {
            // 未挂载时宿主 ActualTheme 可能误报系统深色，应回退主窗口 RequestedTheme
            Assert.That(AnnualReportSubPageHeatmapViewModel.ResolveTheme(
                isHostLoaded: false,
                hostActualTheme: ElementTheme.Dark,
                rootRequestedTheme: ElementTheme.Light,
                rootActualTheme: ElementTheme.Dark), Is.EqualTo(ElementTheme.Light));
            // RequestedTheme 为 Default 时回退主窗口 ActualTheme
            Assert.That(AnnualReportSubPageHeatmapViewModel.ResolveTheme(
                isHostLoaded: false,
                hostActualTheme: ElementTheme.Dark,
                rootRequestedTheme: ElementTheme.Default,
                rootActualTheme: ElementTheme.Light), Is.EqualTo(ElementTheme.Light));
            // 已挂载时直接信任宿主 ActualTheme
            Assert.That(AnnualReportSubPageHeatmapViewModel.ResolveTheme(
                isHostLoaded: true,
                hostActualTheme: ElementTheme.Dark,
                rootRequestedTheme: ElementTheme.Light,
                rootActualTheme: ElementTheme.Light), Is.EqualTo(ElementTheme.Dark));
            // 全部落空时兜底浅色
            Assert.That(AnnualReportSubPageHeatmapViewModel.ResolveTheme(
                isHostLoaded: false,
                hostActualTheme: ElementTheme.Dark,
                rootRequestedTheme: null,
                rootActualTheme: null), Is.EqualTo(ElementTheme.Light));
            Assert.That(AnnualReportSubPageHeatmapViewModel.ResolveTheme(
                isHostLoaded: false,
                hostActualTheme: ElementTheme.Dark,
                rootRequestedTheme: ElementTheme.Default,
                rootActualTheme: ElementTheme.Default), Is.EqualTo(ElementTheme.Light));
        });
    }

    [Test]
    public void TasteResolveWordCloudColors_UsesProbeWhenPresent_ElseThemeFallback()
    {
        Windows.UI.Color probeDefault = Windows.UI.Color.FromArgb(0xFF, 0x11, 0x22, 0x33);
        Windows.UI.Color probeAccent = Windows.UI.Color.FromArgb(0xFF, 0x44, 0x55, 0x66);

        (Windows.UI.Color fromProbeDefault, Windows.UI.Color fromProbeAccent) =
            AnnualReportTasteViewModel.ResolveWordCloudColors(false, probeDefault, probeAccent);
        (Windows.UI.Color lightDefault, Windows.UI.Color lightAccent) =
            AnnualReportTasteViewModel.ResolveWordCloudColors(false, null, null);
        (Windows.UI.Color darkDefault, Windows.UI.Color darkAccent) =
            AnnualReportTasteViewModel.ResolveWordCloudColors(true, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(fromProbeDefault, Is.EqualTo(probeDefault));
            Assert.That(fromProbeAccent, Is.EqualTo(probeAccent));
            Assert.That(lightDefault, Is.EqualTo(Windows.UI.Color.FromArgb(0xFF, 0x71, 0x71, 0x7A)));
            Assert.That(lightAccent, Is.EqualTo(Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x76, 0x6E)));
            Assert.That(darkDefault, Is.EqualTo(Windows.UI.Color.FromArgb(0xFF, 0xA1, 0xA1, 0xAA)));
            Assert.That(darkAccent, Is.EqualTo(Windows.UI.Color.FromArgb(0xFF, 0x2D, 0xD4, 0xBF)));
        });
    }

    private static AnnualReportPageContext NewContext(AnnualReportResult result)
    {
        return new AnnualReportPageContext(
            result,
            IsLoading: false,
            ErrorMessage: null,
            new AnnualReportSelection(),
            new Mock<IAnnualReportPageNavigator>().Object);
    }

    private static ReportGameSnapshot NewGame(
        string name,
        int rating,
        IReadOnlyList<string> developers,
        string? engine,
        IReadOnlyList<ReportSourceSnapshot> sources,
        params ReportPlayDaySnapshot[] playDays)
    {
        return new ReportGameSnapshot(
            Guid.NewGuid(),
            name,
            CoverPath: null,
            AddedDate: new DateOnly(2026, 1, 1),
            PlayType.Playing,
            rating,
            Tags: [],
            developers,
            engine,
            sources,
            playDays);
    }
}
