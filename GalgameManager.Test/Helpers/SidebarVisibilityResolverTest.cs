using GalgameManager.Helpers;
using GalgameManager.Models;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="SidebarVisibilityResolver"/> 测试。<br/>
/// 全部用例都是纯托管断言：入参只有 int / Dictionary / string / bool，不碰 <c>App</c>、
/// 不碰 <c>ResourceLoader</c>，所以能在没有 WinAppSDK bootstrap 的测试进程里直接跑。<br/>
/// 两类最关键的性质：<br/>
/// 1. <see cref="SidebarVisibilityResolver.ResolveVisible"/> 在 <c>allowOverride = false</c> 时
///    只有 ForceShow 能改变结果——这条钉住「老用户存过的 builtin:plugin = false 不会把
///    装了插件后的页签永久锁死」。<br/>
/// 2. <see cref="SidebarVisibilityResolver.MergeUserVisibility"/> 保留锁定项的既有覆盖位——
///    这条钉住「在对话框点确定不会抹掉设置页开关刚写进去的覆盖」。
/// </summary>
[TestFixture]
public class SidebarVisibilityResolverTest
{
    private const string PluginId = SidebarButtonIds.Plugin;
    private const string HomeId = SidebarButtonIds.Home;

    #region ShouldShowPluginTab

    [Test]
    public void ShouldShowPluginTab_NegativeCount_ReturnsFalse()
    {
        Assert.That(SidebarVisibilityResolver.ShouldShowPluginTab(-1), Is.False);
    }

    [Test]
    public void ShouldShowPluginTab_ZeroCount_ReturnsFalse()
    {
        Assert.That(SidebarVisibilityResolver.ShouldShowPluginTab(0), Is.False);
    }

    [Test]
    public void ShouldShowPluginTab_PositiveCount_ReturnsTrue()
    {
        Assert.That(SidebarVisibilityResolver.ShouldShowPluginTab(1), Is.True);
        Assert.That(SidebarVisibilityResolver.ShouldShowPluginTab(100), Is.True);
    }

    #endregion

    #region ToMode

    [Test]
    public void ToMode_NullMap_ReturnsAuto()
    {
        Assert.That(SidebarVisibilityResolver.ToMode(null, PluginId),
            Is.EqualTo(SidebarVisibilityMode.Auto));
    }

    [Test]
    public void ToMode_EmptyMap_ReturnsAuto()
    {
        Assert.That(SidebarVisibilityResolver.ToMode(new Dictionary<string, bool>(), PluginId),
            Is.EqualTo(SidebarVisibilityMode.Auto));
    }

    [Test]
    public void ToMode_StoredTrue_ReturnsForceShow()
    {
        Dictionary<string, bool> map = new() { [PluginId] = true };

        Assert.That(SidebarVisibilityResolver.ToMode(map, PluginId),
            Is.EqualTo(SidebarVisibilityMode.ForceShow));
    }

    [Test]
    public void ToMode_StoredFalse_ReturnsForceHide()
    {
        Dictionary<string, bool> map = new() { [PluginId] = false };

        Assert.That(SidebarVisibilityResolver.ToMode(map, PluginId),
            Is.EqualTo(SidebarVisibilityMode.ForceHide));
    }

    [Test]
    public void ToMode_UnrelatedKeyOnly_ReturnsAuto()
    {
        Dictionary<string, bool> map = new() { [HomeId] = true };

        Assert.That(SidebarVisibilityResolver.ToMode(map, PluginId),
            Is.EqualTo(SidebarVisibilityMode.Auto));
    }

    [Test]
    public void ToMode_NullOrEmptyUniqueId_ReturnsAuto()
    {
        Dictionary<string, bool> map = new() { [PluginId] = true };

        Assert.That(SidebarVisibilityResolver.ToMode(map, null), Is.EqualTo(SidebarVisibilityMode.Auto));
        Assert.That(SidebarVisibilityResolver.ToMode(map, string.Empty), Is.EqualTo(SidebarVisibilityMode.Auto));
    }

    #endregion

    #region ResolveVisible

    [Test]
    public void ResolveVisible_AllowOverride_Auto_FollowsAutoVisible()
    {
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, true, true), Is.True);
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, false, true), Is.False);
    }

    [Test]
    public void ResolveVisible_AllowOverride_ForceShow_AlwaysTrue()
    {
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceShow, false, true), Is.True);
    }

    [Test]
    public void ResolveVisible_AllowOverride_ForceHide_AlwaysFalse()
    {
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, true, true), Is.False);
    }

    [Test]
    public void ResolveVisible_NotAllowOverride_ForceShow_StillTrue()
    {
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceShow, false, false), Is.True);
    }

    [Test]
    public void ResolveVisible_NotAllowOverride_Auto_FollowsAutoVisible()
    {
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, true, false), Is.True);
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, false, false), Is.False);
    }

    [Test]
    public void ResolveVisible_NotAllowOverride_LegacyForceHide_DoesNotSuppressAutoVisible()
    {
        // 纠偏核心：老用户本地存过的 builtin:plugin = false 不得压制 autoVisible = true。
        // 否则升级后无论装多少插件，页签都永远出不来。
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, true, false), Is.True);
        Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, false, false), Is.False);
    }

    [Test]
    public void ResolveVisible_NotAllowOverride_FullTruthTable()
    {
        Assert.Multiple(() =>
        {
            // allowOverride = true：三态各自生效
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, true, true), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, false, true), Is.False);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceShow, true, true), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceShow, false, true), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, true, true), Is.False);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, false, true), Is.False);

            // allowOverride = false：只有 ForceShow 能改变结果
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, true, false), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.Auto, false, false), Is.False);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceShow, true, false), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceShow, false, false), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, true, false), Is.True);
            Assert.That(SidebarVisibilityResolver.ResolveVisible(SidebarVisibilityMode.ForceHide, false, false), Is.False);
        });
    }

    [Test]
    public void ResolveVisible_UndefinedMode_FallsBackToAutoVisible()
    {
        // 枚举值越界时不能抛异常，按最保守的 autoVisible 处理
        Assert.That(SidebarVisibilityResolver.ResolveVisible((SidebarVisibilityMode)99, true, true), Is.True);
        Assert.That(SidebarVisibilityResolver.ResolveVisible((SidebarVisibilityMode)99, false, false), Is.False);
    }

    #endregion

    #region MergeUserVisibility

    [Test]
    public void MergeUserVisibility_LockedOverride_IsPreservedFromExistingMap()
    {
        // 场景：用户在设置里开了「始终显示插件页签」（map[plugin] = true），
        // 随后打开侧边栏显隐对话框点「确定」。可编辑表里没有 plugin 这一项，
        // 但已存在的覆盖位必须被保留，否则页签会莫名消失。
        Dictionary<string, bool> existing = new() { [PluginId] = true, [HomeId] = false };
        Dictionary<string, bool> editable = new() { [HomeId] = true };

        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(existing, editable, new HashSet<string> { PluginId });

        Assert.Multiple(() =>
        {
            Assert.That(merged[PluginId], Is.True, "锁定项的既有覆盖位必须保留");
            Assert.That(merged[HomeId], Is.True, "可编辑项按提交值覆写");
        });
    }

    [Test]
    public void MergeUserVisibility_EditableItems_AreAddedAndUpdated()
    {
        // 合并以现有表为基底，因此未被提交的既有条目不会丢；
        // 提交表里的可编辑项正常覆写 / 新增。
        Dictionary<string, bool> existing = new() { [HomeId] = false, [SidebarButtonIds.Library] = true };
        Dictionary<string, bool> editable = new()
        {
            [HomeId] = true,
            [SidebarButtonIds.Category] = false,
        };

        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(existing, editable, new HashSet<string> { PluginId });

        Assert.Multiple(() =>
        {
            Assert.That(merged[HomeId], Is.True, "可编辑项按提交值覆写");
            Assert.That(merged.ContainsKey(SidebarButtonIds.Category), Is.True);
            Assert.That(merged[SidebarButtonIds.Category], Is.False, "新增的可编辑项落表");
            Assert.That(merged[SidebarButtonIds.Library], Is.True, "未被提交的既有条目保留");
        });
    }

    [Test]
    public void MergeUserVisibility_LockedKeyCarriedBySubmittedMap_IsIgnored()
    {
        // 对话框本该只提交可编辑项，但若因为某种原因意外携带了锁定键，
        // 也必须以现有表为准——绝不允许对话框篡改由设置页开关托管的按钮。
        Dictionary<string, bool> existing = new() { [PluginId] = true, [HomeId] = false };
        Dictionary<string, bool> submitted = new()
        {
            [PluginId] = false,   // 意外携带的锁定键，应被忽略
            [HomeId] = true,
        };

        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(existing, submitted, new HashSet<string> { PluginId });

        Assert.Multiple(() =>
        {
            Assert.That(merged[PluginId], Is.True, "锁定键被忽略，沿用现有表的值");
            Assert.That(merged[HomeId], Is.True);
        });
    }

    [Test]
    public void MergeUserVisibility_LockedKeyNotInExistingMap_IsNotIntroduced()
    {
        // 现有表里没有锁定键、提交表里却带了：不能凭提交表把锁定项写进去
        Dictionary<string, bool> existing = new() { [HomeId] = false };
        Dictionary<string, bool> submitted = new() { [PluginId] = true, [HomeId] = true };

        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(existing, submitted, new HashSet<string> { PluginId });

        Assert.Multiple(() =>
        {
            Assert.That(merged.ContainsKey(PluginId), Is.False);
            Assert.That(merged[HomeId], Is.True);
        });
    }

    [Test]
    public void MergeUserVisibility_NoLockedIdInExistingMap_NothingExtraAdded()
    {
        Dictionary<string, bool> existing = new() { [HomeId] = false };
        Dictionary<string, bool> editable = new() { [HomeId] = true };

        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(existing, editable, new HashSet<string> { PluginId });

        Assert.Multiple(() =>
        {
            Assert.That(merged.Count, Is.EqualTo(1));
            Assert.That(merged[HomeId], Is.True);
        });
    }

    [Test]
    public void MergeUserVisibility_NullOrEmptyInputs_DoesNotThrow()
    {
        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(null, null, null);

        Assert.That(merged, Is.Empty);
    }

    [Test]
    public void MergeUserVisibility_EmptyLockedIds_PreservesExistingAndOverlays()
    {
        // lockedIds 为空表示没有锁定项，此时就是纯粹的「现有表 + 提交表覆写」
        Dictionary<string, bool> existing = new() { [PluginId] = true, [HomeId] = false };
        Dictionary<string, bool> editable = new() { [HomeId] = true };

        Dictionary<string, bool> merged =
            SidebarVisibilityResolver.MergeUserVisibility(existing, editable, new HashSet<string>());

        Assert.Multiple(() =>
        {
            Assert.That(merged.Count, Is.EqualTo(2));
            Assert.That(merged[PluginId], Is.True);
            Assert.That(merged[HomeId], Is.True);
        });
    }

    #endregion
}
