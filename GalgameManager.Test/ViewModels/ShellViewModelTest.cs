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

    [Test]
    public void ShellEventViewModel_ExecuteCallback_InvokesCallbackAndDismisses()
    {
        var callbackCount = 0;
        var dismissCount = 0;
        ShellEventViewModel vm = new()
        {
            Title = "记录游戏时长任务完成",
            Message = "本次游玩 33m",
            CallbackAction = () => callbackCount++,
            DismissAction = () => dismissCount++,
        };

        vm.ExecuteCallbackCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(callbackCount, Is.EqualTo(1));
            Assert.That(dismissCount, Is.EqualTo(1));
        });
    }

    [Test]
    public void ShellEventViewModel_Dismiss_InvokesDismissWithoutCallback()
    {
        var callbackCount = 0;
        var dismissCount = 0;
        ShellEventViewModel vm = new()
        {
            CallbackAction = () => callbackCount++,
            DismissAction = () => dismissCount++,
        };

        vm.DismissCommand.Execute(null);

        Assert.Multiple(() =>
        {
            Assert.That(callbackCount, Is.Zero);
            Assert.That(dismissCount, Is.EqualTo(1));
        });
    }
}
