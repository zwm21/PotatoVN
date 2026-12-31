using GalgameManager.ViewModels;
using GalgameManager.Views;

namespace GalgameManager.Test.ViewModels;

/// <summary>
/// <see cref="ShellViewModel.ShouldShowPageSubtitle"/> 测试：顶级页隐藏副标题，详情页显示。
/// </summary>
[TestFixture]
public class ShellViewModelTest
{
    [Test]
    public void ShouldShowPageSubtitle_TopLevelPagesFalse_DetailPagesTrue()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(GalgameManager.Views.MultiStreamPage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(HomePage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(SettingsPage)), Is.False);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(typeof(HomeDetailPage)), Is.True);
            Assert.That(ShellViewModel.ShouldShowPageSubtitle(null), Is.True);
        });
    }
}
