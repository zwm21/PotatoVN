using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class SettingsViewModelTest : ServiceTestBase
{
    [Test]
    public async Task Constructor_RestoresSettingsWithoutSavingOrBlockingOnWindowsHello()
    {
        const string emulatorPath = @"C:\LE\LEProc.exe";
        const string magpiePath = @"C:\Magpie\Magpie.exe";
        List<int> magpieHotkeys = [91, 16, 65];
        await Settings.SaveSettingAsync(KeyValues.TimeAsHour, true);
        await Settings.SaveSettingAsync(KeyValues.LocaleEmulatorPath, emulatorPath);
        await Settings.SaveSettingAsync(KeyValues.MagpiePath, magpiePath);
        await Settings.SaveSettingAsync(KeyValues.RssType, RssType.Vndb);
        await Settings.SaveSettingAsync(KeyValues.QuitStart, true);
        await Settings.SaveSettingAsync(KeyValues.NotifyWhenGetGalgameInFolder, true);
        await Settings.SaveSettingAsync(KeyValues.EventGetGalgameInFolderEmpty, true);
        await Settings.SaveSettingAsync(KeyValues.NotifyWhenUnpackGame, true);
        await Settings.SaveSettingAsync(KeyValues.NotifyPlayTimeSummary, true);
        await Settings.SaveSettingAsync(KeyValues.BreakReminderInterval, 30);
        await Settings.SaveSettingAsync(KeyValues.MemoryImprove, true);
        await Settings.SaveSettingAsync(KeyValues.CloseMode, WindowMode.SystemTray);
        await Settings.SaveSettingAsync(KeyValues.DevelopmentMode, true);
        await Settings.SaveSettingAsync(KeyValues.MagpieHotkeys, magpieHotkeys);
        await Settings.SaveSettingAsync(KeyValues.AuthenticationType, AuthenticationType.WindowsHello);
        Settings.ClearTracking();

        Mock<IGalgameSourceCollectionService> sourceService = new();
        GalgameCollectionService galgameService = new(Settings, new Mock<IJumpListService>().Object,
            sourceService.Object, InfoService.Object, BgTaskService.Object, new WeakReferenceMessenger());
        Mock<IThemeSelectorService> themeService = new();
        Mock<ICategoryService> categoryService = new();
        Mock<ISidebarService> sidebarService = new();
        sidebarService.Setup(service => service.IsForceShown(It.IsAny<string>())).Returns(false);
        Mock<IPluginService> pluginService = new();
        Mock<INavigationService> navigationService = new();

        SettingsViewModel viewModel = new(themeService.Object, Settings, galgameService, categoryService.Object,
            InfoService.Object, BgTaskService.Object, sidebarService.Object, pluginService.Object,
            navigationService.Object);

        string[] keysThatMustNotBeSaved =
        [
            KeyValues.TimeAsHour, KeyValues.LocaleEmulatorPath, KeyValues.MagpiePath, KeyValues.RssType,
            KeyValues.QuitStart, KeyValues.NotifyWhenGetGalgameInFolder, KeyValues.EventGetGalgameInFolderEmpty,
            KeyValues.NotifyWhenUnpackGame, KeyValues.NotifyPlayTimeSummary, KeyValues.BreakReminderInterval,
            KeyValues.MemoryImprove, KeyValues.CloseMode, KeyValues.DevelopmentMode, KeyValues.MagpieHotkeys,
        ];
        Assert.Multiple(() =>
        {
            foreach (string key in keysThatMustNotBeSaved)
                Assert.That(Settings.SavedKeys, Does.Not.Contain(key), key);
            Assert.That(Settings.SavedKeys, Is.Empty);
            Assert.That(viewModel.TimeAsHour, Is.True);
            Assert.That(viewModel.LocalEmulatorPath, Is.EqualTo(emulatorPath));
            Assert.That(viewModel.MagpiePath, Is.EqualTo(magpiePath));
            Assert.That(viewModel.RssType, Is.EqualTo(RssType.Vndb));
            Assert.That(viewModel.QuitStart, Is.True);
            Assert.That(viewModel.NotifyWhenGetGalgameInFolder, Is.True);
            Assert.That(viewModel.EventWhenGetGalgameInFolderEmpty, Is.True);
            Assert.That(viewModel.NotifyWhenUnpackGame, Is.True);
            Assert.That(viewModel.NotifyPlayTimeSummary, Is.True);
            Assert.That(viewModel.BreakReminderInterval, Is.EqualTo(30));
            Assert.That(viewModel.MemoryImprove, Is.True);
            Assert.That(viewModel.CloseMode, Is.EqualTo(WindowMode.SystemTray));
            Assert.That(viewModel.DevelopmentMode, Is.True);
            Assert.That(viewModel.MagpieHotkeyKeys, Is.EqualTo(magpieHotkeys));
            Assert.That(viewModel.MagpieHotkeysString, Is.EqualTo("LeftWindows + Shift + A"));
            Assert.That(viewModel.AuthenticationType, Is.EqualTo(AuthenticationType.WindowsHello));
            Assert.That(viewModel.AuthenticationTypes, Is.InstanceOf<ObservableCollection<AuthenticationType>>());
            Assert.That(viewModel.AuthenticationTypes[0], Is.EqualTo(AuthenticationType.NoAuthentication));
            Assert.That(viewModel.AuthenticationTypes[^1], Is.EqualTo(AuthenticationType.CustomPassword));
            Assert.That(viewModel.AuthenticationTypes, Does.Contain(AuthenticationType.NoAuthentication));
            Assert.That(viewModel.AuthenticationTypes, Does.Contain(AuthenticationType.CustomPassword));
        });
    }
}
