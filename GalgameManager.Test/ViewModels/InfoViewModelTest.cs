using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class InfoViewModelTest
{
    [Test]
    public void MatchesFilter_CoversAllSeveritiesAccurately()
    {
        Assert.Multiple(() =>
        {
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Error, InfoSeverityFilter.All), Is.True);
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Error, InfoSeverityFilter.Error), Is.True);
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Warning, InfoSeverityFilter.Error), Is.False);
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Warning, InfoSeverityFilter.Warning), Is.True);
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Informational, InfoSeverityFilter.Info), Is.True);
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Success, InfoSeverityFilter.Info), Is.True);
            Assert.That(InfoViewModel.MatchesFilter(InfoBarSeverity.Error, InfoSeverityFilter.Info), Is.False);
        });
    }

    [Test]
    public void ViewModel_FiltersAndClearsMessagesProperly()
    {
        ObservableCollection<Info> infos =
        [
            new(InfoBarSeverity.Error, "Crash", "Stack trace"),
            new(InfoBarSeverity.Warning, "Warn", "Details"),
            new(InfoBarSeverity.Success, "Done", "Synced"),
        ];
        Mock<IInfoService> infoService = new();
        infoService.SetupGet(x => x.Infos).Returns(infos);

        Mock<IBgTaskService> bgTaskService = new();
        bgTaskService.Setup(x => x.GetBgTasks()).Returns(Array.Empty<BgTaskBase>());

        Mock<ILocalSettingsService> settingsService = new();
        settingsService.Setup(x => x.RemoveSettingAsync(It.IsAny<string>(), It.IsAny<bool>())).Returns(Task.CompletedTask);

        InfoViewModel vm = new(bgTaskService.Object, infoService.Object, settingsService.Object, static k => k);
        vm.OnNavigatedTo(null!);

        Assert.Multiple(() =>
        {
            Assert.That(infos.All(i => i.Read), Is.True);
            Assert.That(vm.HasInfos, Is.True);
            Assert.That(vm.InfoCountText, Is.EqualTo("3"));
            Assert.That(vm.FilteredInfos, Has.Count.EqualTo(3));
            Assert.That(vm.FilteredInfos[0].CopyText, Does.Contain("Crash").And.Contain("Stack trace"));
        });

        vm.FilterErrorCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(vm.IsFilterError, Is.True);
            Assert.That(vm.FilteredInfos, Has.Count.EqualTo(1));
            Assert.That(vm.FilteredInfos[0].IsErrorSeverity, Is.True);
            Assert.That(vm.ShowEmptyFiltered, Is.False);
        });

        vm.ClearInfosCommand.Execute(null);
        Assert.Multiple(() =>
        {
            Assert.That(infos, Is.Empty);
            Assert.That(vm.HasInfos, Is.False);
            Assert.That(vm.FilteredInfos, Is.Empty);
            Assert.That(vm.InfoCountText, Is.EqualTo("0"));
        });

        vm.OnNavigatedFrom();
    }
}
