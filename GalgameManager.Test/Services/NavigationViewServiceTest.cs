using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Contracts.ViewModels;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.BgTasks;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Navigation;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class NavigationViewServiceTest
{
    private Mock<INavigationService> _navigationService = null!;
    private Mock<IPageService> _pageService = null!;
    private INavigationBackHandler? _activeHandler;
    private NavigationViewService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _navigationService = new Mock<INavigationService>();
        _pageService = new Mock<IPageService>();
        _activeHandler = null;
        _service = new NavigationViewService(_navigationService.Object, _pageService.Object, () => _activeHandler);
        _service.AttachNavigationEvents();
    }

    [TearDown]
    public void TearDown()
    {
        _service.UnregisterEvents();
    }

    [Test]
    public void GoBack_DelegatesToActiveBackHandlerBeforeFrameNavigation()
    {
        FakeBackHandler handler = new(canGoBack: true);
        _activeHandler = handler;
        _navigationService.SetupGet(x => x.CanGoBack).Returns(true);
        _navigationService.Setup(x => x.GoBack()).Returns(true);

        bool first = _service.GoBack();
        handler.SetCanGoBack(false);
        bool second = _service.GoBack();

        Assert.Multiple(() =>
        {
            Assert.That(first, Is.True);
            Assert.That(handler.TryGoBackCount, Is.EqualTo(1));
            Assert.That(second, Is.True);
            _navigationService.Verify(x => x.GoBack(), Times.Once);
        });
    }

    [Test]
    public void CanGoBack_IsTrueWhenHandlerCanGoBackEvenIfFrameCannot()
    {
        FakeBackHandler handler = new(canGoBack: false);
        _activeHandler = handler;
        _navigationService.SetupGet(x => x.CanGoBack).Returns(false);

        int changedCount = 0;
        _service.CanGoBackChanged += (_, _) => changedCount++;

        Assert.That(_service.CanGoBack, Is.False);

        _navigationService.Raise(x => x.Navigated += null, this, (NavigationEventArgs)null!);
        Assert.That(_service.CanGoBack, Is.False);

        handler.SetCanGoBack(true);
        Assert.Multiple(() =>
        {
            Assert.That(_service.CanGoBack, Is.True);
            Assert.That(changedCount, Is.EqualTo(2));
        });

        handler.SetCanGoBack(false);
        Assert.That(_service.CanGoBack, Is.False);
    }

    [Test]
    public void OnNavigated_DetachesPreviousHandlerAndAttachesCurrentHandler()
    {
        FakeBackHandler oldHandler = new(canGoBack: false);
        FakeBackHandler newHandler = new(canGoBack: false);
        _activeHandler = oldHandler;
        _navigationService.Raise(x => x.Navigated += null, this, (NavigationEventArgs)null!);

        _activeHandler = newHandler;
        _navigationService.Raise(x => x.Navigated += null, this, (NavigationEventArgs)null!);

        int changedCount = 0;
        _service.CanGoBackChanged += (_, _) => changedCount++;

        oldHandler.SetCanGoBack(true);
        Assert.That(changedCount, Is.EqualTo(0), "旧页面的处理器已解绑，不应该再触发 CanGoBackChanged");

        newHandler.SetCanGoBack(true);
        Assert.That(changedCount, Is.EqualTo(1));
    }

    [Test]
    public void ShellViewModel_TracksCanGoBackChangedAndDelegatesGoBack()
    {
        FakeBackHandler handler = new(canGoBack: false);
        _activeHandler = handler;
        _navigationService.SetupGet(x => x.CanGoBack).Returns(false);
        _navigationService.Setup(x => x.GoBack()).Returns(true);

        Mock<IBgTaskService> bgTaskService = new();
        bgTaskService.Setup(x => x.GetBgTasks()).Returns(Array.Empty<BgTaskBase>());
        Mock<ILocalSettingsService> localSettings = new();
        localSettings.Setup(x => x.ReadSettingAsync<bool>(KeyValues.DevelopmentMode, false, null, false))
            .ReturnsAsync(false);
        Mock<IInfoService> infoService = new();
        infoService.SetupGet(x => x.Infos).Returns(new ObservableCollection<Info>());

        ShellViewModel shellViewModel = new(
            _navigationService.Object,
            _service,
            bgTaskService.Object,
            localSettings.Object,
            infoService.Object);
        _service.AttachNavigationEvents();

        Assert.That(shellViewModel.IsBackEnabled, Is.False);

        handler.SetCanGoBack(true);
        Assert.That(shellViewModel.IsBackEnabled, Is.True);

        bool handledByPage = shellViewModel.GoBack();
        Assert.Multiple(() =>
        {
            Assert.That(handledByPage, Is.True);
            Assert.That(handler.TryGoBackCount, Is.EqualTo(1));
            _navigationService.Verify(x => x.GoBack(), Times.Never);
        });

        handler.SetCanGoBack(false);
        Assert.That(shellViewModel.IsBackEnabled, Is.False);
    }

    private sealed class FakeBackHandler(bool canGoBack) : INavigationBackHandler
    {
        private bool _canGoBack = canGoBack;

        public bool CanGoBack => _canGoBack;

        public int TryGoBackCount { get; private set; }

        public event EventHandler? CanGoBackChanged;

        public void SetCanGoBack(bool value)
        {
            _canGoBack = value;
            CanGoBackChanged?.Invoke(this, EventArgs.Empty);
        }

        public bool TryGoBack()
        {
            if (!_canGoBack)
                return false;
            TryGoBackCount++;
            return true;
        }
    }
}
