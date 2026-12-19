using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class StaffViewModelTest
{
    private StaffViewModel _viewModel = null!;

    [SetUp]
    public void SetUp()
    {
        Mock<INavigationService> navigationService = new();
        Mock<IFilterService> filterService = new();
        Mock<IStaffService> staffService = new();
        _viewModel = new StaffViewModel(navigationService.Object, filterService.Object, staffService.Object);
    }

    [Test]
    public void OnNavigatedTo_NoValidIdsHidesAllExternalWebsiteButtons()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "-1";
        staff.Ids[(int)RssType.Vndb] = "invalid";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri, Is.Null);
            Assert.That(_viewModel.VndbUri, Is.Null);
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_OnlyBangumiShowsSingleBgmButton()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/1173"));
            Assert.That(_viewModel.VndbUri, Is.Null);
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.True);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_OnlyVndbShowsSingleVndbButton()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Vndb] = "s123";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri, Is.Null);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s123"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.False);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.True);
        });
    }

    [Test]
    public void OnNavigatedTo_BothBangumiAndVndbShowsDropdownButton()
    {
        Staff staff = new();
        staff.Ids[(int)RssType.Bangumi] = "1173";
        staff.Ids[(int)RssType.Vndb] = "123";

        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.BgmUri?.AbsoluteUri, Is.EqualTo("https://bgm.tv/person/1173"));
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s123"));
            Assert.That(_viewModel.CanOpenInExternalWebsite, Is.True);
            Assert.That(_viewModel.CanOpenInMultipleWebsites, Is.True);
            Assert.That(_viewModel.ShowSingleBgmButton, Is.False);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.False);
        });
    }

    [Test]
    public void OnNavigatedTo_SameStaffInstanceRefreshesUpdatedIds()
    {
        Staff staff = new();
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });
        Assert.That(_viewModel.CanOpenInExternalWebsite, Is.False);

        staff.Ids[(int)RssType.Vndb] = "s99";
        _viewModel.OnNavigatedTo(new StaffPageNavParameter { Staff = staff });

        Assert.Multiple(() =>
        {
            Assert.That(_viewModel.CanOpenInVndb, Is.True);
            Assert.That(_viewModel.ShowSingleVndbButton, Is.True);
            Assert.That(_viewModel.VndbUri?.AbsoluteUri, Is.EqualTo("https://vndb.org/s99"));
        });
    }
}
