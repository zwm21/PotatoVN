using GalgameManager.ViewModels;
using GalgameManager.Views;

namespace GalgameManager.Test.ViewModels;

/// <summary>
/// <see cref="ShellViewModel.ShouldShowPageSubtitle"/> 测试：顶级页与游戏详情页隐藏副标题，其余二级页显示。
/// </summary>
[TestFixture]
public class ShellViewModelTest
{
    [Test]
    public void ShouldShowPageSubtitle_TopLevelAndDetailHidden_SecondaryPagesVisible()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(GalgameManager.Views.MultiStreamPage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(HomePage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(SettingsPage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(HomeDetailPage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(GalgameSettingPage)), Is.True);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(StaffPage)), Is.True);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(ScanResultPage)), Is.True);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(null), Is.True);
        });
    }
}
