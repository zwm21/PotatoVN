using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.WinApp.Base.Models.Plugin;
using Moq;

namespace GalgameManager.Test;

[TestFixture]
public class SidebarServiceTest
{
    [Test]
    public async Task SaveVisibilityAsync_ShouldKeepSettingsButtonVisible()
    {
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool> { [SidebarButtonIds.Settings] = false });
        settings.Setup(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
                It.IsAny<Dictionary<string, bool>>(), false, false, null, false))
            .Returns(Task.CompletedTask);

        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), Mock.Of<IPluginService>());

        await service.SaveVisibilityAsync(new Dictionary<string, bool> { [SidebarButtonIds.Home] = false });

        SidebarButton settingsButton = service.GetButtons().Single(b => b.UniqueId == SidebarButtonIds.Settings);
        Assert.That(settingsButton.IsVisible, Is.True);
    }

    [Test]
    public async Task SaveVisibilityAsync_ShouldKeepLockedPluginOverride()
    {
        // 插件页签 AllowOverride = false：对话框提交的表里没有它，
        // 但现有覆盖表里的 builtin:plugin = true 必须被保留，
        // 否则设置里开着「始终显示」却在对话框点一次确定就失效了。
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool> { [SidebarButtonIds.Plugin] = true });
        settings.Setup(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
                It.IsAny<Dictionary<string, bool>>(), false, false, null, false))
            .Returns(Task.CompletedTask);

        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), Mock.Of<IPluginService>());

        await service.SaveVisibilityAsync(new Dictionary<string, bool> { [SidebarButtonIds.Home] = false });

        settings.Verify(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
            It.Is<Dictionary<string, bool>>(map =>
                map.ContainsKey(SidebarButtonIds.Plugin) && map[SidebarButtonIds.Plugin] &&
                map.ContainsKey(SidebarButtonIds.Home) && map[SidebarButtonIds.Home] == false),
            false, false, null, false), Times.Once);
    }

    [Test]
    public async Task ClearOverrideAsync_ShouldRemoveOverrideAndPersist()
    {
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool>
            {
                [SidebarButtonIds.Plugin] = true,
                [SidebarButtonIds.Home] = false,
            });
        settings.Setup(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
                It.IsAny<Dictionary<string, bool>>(), false, false, null, false))
            .Returns(Task.CompletedTask);

        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), Mock.Of<IPluginService>());
        Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.True);

        await service.ClearOverrideAsync(SidebarButtonIds.Plugin);

        Assert.Multiple(() =>
        {
            Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.False);
            settings.Verify(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
                It.Is<Dictionary<string, bool>>(map =>
                    !map.ContainsKey(SidebarButtonIds.Plugin) &&
                    map.ContainsKey(SidebarButtonIds.Home) && map[SidebarButtonIds.Home] == false),
                false, false, null, false), Times.Once);
        });
    }

    [Test]
    public void GetButtons_PluginTab_ShouldFollowPluginCount()
    {
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool>());
        Mock<IPluginService> plugins = new();
        plugins.Setup(x => x.PluginCount).Returns(0);

        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), plugins.Object);

        Assert.That(service.GetButtons().Single(b => b.UniqueId == SidebarButtonIds.Plugin).IsVisible, Is.False);

        // 插件数从 0 变 1：即使没有任何显式刷新调用，GetButtons 重算就应露出页签
        plugins.Setup(x => x.PluginCount).Returns(1);
        Assert.That(service.GetButtons().Single(b => b.UniqueId == SidebarButtonIds.Plugin).IsVisible, Is.True);
    }

    [Test]
    public void GetButtons_PluginTab_WithLegacyForceHideOverride_ShouldStillShowWhenPluginsExist()
    {
        // 老用户本地存过 builtin:plugin = false（旧版默认可见时手动隐藏的）。
        // 升级后装了插件，页签必须能出来——AllowOverride = false 下 ForceHide 不压制 autoVisible。
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool> { [SidebarButtonIds.Plugin] = false });
        Mock<IPluginService> plugins = new();
        plugins.Setup(x => x.PluginCount).Returns(3);

        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), plugins.Object);

        Assert.That(service.GetButtons().Single(b => b.UniqueId == SidebarButtonIds.Plugin).IsVisible, Is.True);
    }

    [Test]
    public void RegisterPluginButton_ShouldExposePluginButton()
    {
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool>());

        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), Mock.Of<IPluginService>());
        Guid pluginId = Guid.NewGuid();

        service.RegisterPluginButton(pluginId, "Test Plugin", new SidebarButtonInfo
        {
            Id = "button",
            Text = "Plugin Button",
            Placement = SidebarButtonPlacement.Footer,
            FallbackGlyph = "\uE8A7",
        }, () => Task.CompletedTask);

        SidebarButton button = service.GetButtons().Single(b => b.UniqueId == SidebarButtonIds.CreatePluginButtonId(pluginId, "button"));
        Assert.Multiple(() =>
        {
            Assert.That(button.IsPlugin, Is.True);
            Assert.That(button.Title, Is.EqualTo("Plugin Button"));
            Assert.That(button.Placement, Is.EqualTo(SidebarButtonPlacement.Footer));
        });
    }
}
