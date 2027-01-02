using GalgameManager.Contracts.Services;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class PlayedTimeViewModelTest
{
    [Test]
    public void ComputeSummary_EmptyOrZeroEntries_ReturnsZeros()
    {
        PlayedTimeSummary summary = PlayedTimeViewModel.ComputeSummary(new Dictionary<string, int>
        {
            ["2026/12/31"] = 0,
            ["2027/1/1"] = -5,
        });

        Assert.Multiple(() =>
        {
            Assert.That(summary.TotalMinutes, Is.EqualTo(0));
            Assert.That(summary.ActiveDays, Is.EqualTo(0));
            Assert.That(summary.AverageMinutesPerDay, Is.EqualTo(0));
            Assert.That(summary.PeakMinutes, Is.EqualTo(0));
            Assert.That(summary.PeakDateDisplay, Is.Empty);
        });
    }

    [Test]
    public void ComputeSummary_MultipleDays_ComputesTotalAverageAndLatestPeak()
    {
        PlayedTimeSummary summary = PlayedTimeViewModel.ComputeSummary(new Dictionary<string, int>
        {
            ["2026/12/28"] = 120,
            ["2026/12/30"] = 60,
            ["2027/1/1"] = 120,
            ["2027/1/2"] = 0,
        });

        Assert.Multiple(() =>
        {
            Assert.That(summary.TotalMinutes, Is.EqualTo(300));
            Assert.That(summary.ActiveDays, Is.EqualTo(3));
            Assert.That(summary.AverageMinutesPerDay, Is.EqualTo(100));
            Assert.That(summary.PeakMinutes, Is.EqualTo(120));
            Assert.That(summary.PeakDateDisplay, Is.EqualTo("2027-01-01"));
        });
    }

    [Test]
    public void BuildDailyItems_RespectsSortModeAndComputesShareAndPeak()
    {
        Dictionary<string, int> data = new()
        {
            ["2026/12/20"] = 1,
            ["2026/12/25"] = 200,
            ["2027/1/1"] = 100,
        };

        IReadOnlyList<PlayTimeViewModelItem> byDate = PlayedTimeViewModel.BuildDailyItems(
            data, sortByDuration: false, m => $"{m}m");
        IReadOnlyList<PlayTimeViewModelItem> byDuration = PlayedTimeViewModel.BuildDailyItems(
            data, sortByDuration: true, m => $"{m}m");

        Assert.Multiple(() =>
        {
            Assert.That(byDate.Select(x => x.Date), Is.EqualTo(new[] { "2027-01-01", "2026-12-25", "2026-12-20" }));
            Assert.That(byDuration.Select(x => x.Date), Is.EqualTo(new[] { "2026-12-25", "2027-01-01", "2026-12-20" }));
            Assert.That(byDuration[0].IsPeakDay, Is.True);
            Assert.That(byDuration[1].IsPeakDay, Is.False);
            Assert.That(byDuration[2].ShareText, Is.EqualTo("<1%"));
        });
    }

    [Test]
    public void ViewModel_OnNavigatedToAndSortAndResize_UpdatesSummaryAndBars()
    {
        PlayedTimeViewModel vm = new(
            Mock.Of<INavigationService>(),
            Mock.Of<IGalgameCollectionService>(),
            m => $"{m}m",
            key => key switch
            {
                "PlayedTimePage_DaysFormat" => "{0} days",
                "PlayedTimePage_PlayCountFormat" => "{0} sessions",
                _ => key,
            });
        Galgame game = new("ナツメグ")
        {
            PlayCount = 6,
            PlayedTime = new Dictionary<string, int>
            {
                ["2026/12/30"] = 120,
                ["2027/1/1"] = 60,
            },
        };

        vm.OnNavigatedTo(game);
        vm.UpdateBarTrackWidth(200);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasRecords, Is.True);
            Assert.That(vm.IsEmpty, Is.False);
            Assert.That(vm.TotalPlayTimeText, Is.EqualTo("180m"));
            Assert.That(vm.ActiveDaysText, Is.EqualTo("2 days"));
            Assert.That(vm.AveragePerDayText, Is.EqualTo("90m"));
            Assert.That(vm.PeakDayDurationText, Is.EqualTo("120m"));
            Assert.That(vm.PeakDayDateText, Is.EqualTo("2026-12-30"));
            Assert.That(vm.PlayCountText, Is.EqualTo("6 sessions"));
            Assert.That(vm.Items[0].Date, Is.EqualTo("2027-01-01"));
            Assert.That(vm.Items[0].Width, Is.EqualTo(100).Within(0.01));
            Assert.That(vm.Items[1].Width, Is.EqualTo(200).Within(0.01));
        });

        vm.SortByDurationCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsSortByDuration, Is.True);
            Assert.That(vm.IsSortByDate, Is.False);
            Assert.That(vm.Items[0].Date, Is.EqualTo("2026-12-30"));
            Assert.That(vm.Items[0].Width, Is.EqualTo(200).Within(0.01));
        });
    }
}
