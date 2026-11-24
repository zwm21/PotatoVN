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

    #region 单项路径与批量路径的语义隔离（回归）

    private static (SidebarService Service, Mock<ILocalSettingsService> Settings, Mock<IPluginService> Plugins)
        CreateService(Dictionary<string, bool> existingMap, int pluginCount = 0)
    {
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<Dictionary<string, bool>>(KeyValues.SidebarButtonVisibility, false, null, false))
            .ReturnsAsync(new Dictionary<string, bool>(existingMap));
        settings.Setup(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
                It.IsAny<Dictionary<string, bool>>(), false, false, null, false))
            .Returns(Task.CompletedTask);
        Mock<IPluginService> plugins = new();
        plugins.Setup(x => x.PluginCount).Returns(pluginCount);
        SidebarService service = new(settings.Object, Mock.Of<IInfoService>(), plugins.Object);
        return (service, settings, plugins);
    }

    private static bool PluginTabVisible(SidebarService service) =>
        service.GetButtons().Single(b => b.UniqueId == SidebarButtonIds.Plugin).IsVisible;

    [Test]
    public async Task SetVisibilityAsync_OnLockedPluginButton_ShouldTakeEffect()
    {
        // 回归 1：锁定项（AllowOverride = false）必须能通过单项路径写入。
        // 曾经的实现让 SetVisibilityAsync 走合并逻辑，锁定项被「保留旧值」吞掉，
        // 导致设置页的「始终显示插件页签」彻底失效。
        (SidebarService service, _, _) = CreateService(new Dictionary<string, bool>(), pluginCount: 0);
        Assert.That(PluginTabVisible(service), Is.False, "无插件时默认隐藏");

        await service.SetVisibilityAsync(SidebarButtonIds.Plugin, true);

        Assert.Multiple(() =>
        {
            Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.True);
            Assert.That(PluginTabVisible(service), Is.True, "插件数为 0 也应强制显示");
        });

        await service.ClearOverrideAsync(SidebarButtonIds.Plugin);

        Assert.Multiple(() =>
        {
            Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.False, "清除覆盖位");
            Assert.That(PluginTabVisible(service), Is.False, "回到自动规则：无插件则隐藏");
        });
    }

    [Test]
    public async Task SetVisibilityAsync_OnLockedPluginButton_WithLegacyEntry_ShouldTakeEffect()
    {
        // 回归 1 的加强版：老用户本地已存过 builtin:plugin = false。
        // 旧实现走合并逻辑时「保留旧值」，这一次调用会被完全吞掉——
        // 从空表起步反而测不出来，所以必须带上历史条目。
        (SidebarService service, _, _) = CreateService(
            new Dictionary<string, bool> { [SidebarButtonIds.Plugin] = false }, pluginCount: 0);

        await service.SetVisibilityAsync(SidebarButtonIds.Plugin, true);

        Assert.Multiple(() =>
        {
            Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.True);
            Assert.That(PluginTabVisible(service), Is.True);
        });
    }

    [Test]
    public async Task SetVisibilityAsync_SingleItem_ShouldNotWipeOtherButtons()
    {
        // 回归 2：单项更新只改一个键，绝不清空其他按钮已保存的配置。
        // 曾经的实现把单项更新也送进合并逻辑，「以提交表为准」把其余键全丢了。
        (SidebarService service, Mock<ILocalSettingsService> settings, _) =
            CreateService(new Dictionary<string, bool>());
        await service.SetVisibilityAsync(SidebarButtonIds.Home, false);
        await service.SetVisibilityAsync(SidebarButtonIds.Plugin, true);

        await service.SetVisibilityAsync(SidebarButtonIds.Category, false);

        settings.Verify(x => x.SaveSettingAsync(KeyValues.SidebarButtonVisibility,
            It.Is<Dictionary<string, bool>>(map =>
                map.ContainsKey(SidebarButtonIds.Home) && map[SidebarButtonIds.Home] == false &&
                map.ContainsKey(SidebarButtonIds.Plugin) && map[SidebarButtonIds.Plugin] &&
                map.ContainsKey(SidebarButtonIds.Category) && map[SidebarButtonIds.Category] == false),
            false, false, null, false), Times.Once);
    }

    [Test]
    public async Task SaveVisibilityAsync_FromDialog_ShouldNotOverrideLockedPluginButton()
    {
        // 回归 3a：对话框提交的表里不含 Plugin 键，锁定项的覆盖位必须保留
        (SidebarService service, _, _) = CreateService(new Dictionary<string, bool>());
        await service.SetVisibilityAsync(SidebarButtonIds.Plugin, true);

        await service.SaveVisibilityAsync(new Dictionary<string, bool> { [SidebarButtonIds.Home] = false });

        Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.True);
    }

    [Test]
    public async Task SaveVisibilityAsync_FromDialog_ShouldIgnoreAccidentalLockedKey()
    {
        // 回归 3b：对话框意外携带了 Plugin = false，也必须被忽略
        (SidebarService service, _, _) = CreateService(new Dictionary<string, bool>());
        await service.SetVisibilityAsync(SidebarButtonIds.Plugin, true);

        await service.SaveVisibilityAsync(new Dictionary<string, bool>
        {
            [SidebarButtonIds.Plugin] = false,
            [SidebarButtonIds.Home] = false,
        });

        Assert.That(service.IsForceShown(SidebarButtonIds.Plugin), Is.True);
    }

    #endregion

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
