using Microsoft.UI.Xaml.Navigation;

namespace GalgameManager.Contracts.ViewModels;

/// <summary>
/// 需要区分正向导航（<see cref="NavigationMode.New"/>）与返回导航（<see cref="NavigationMode.Back"/>）的 ViewModel 契约。
/// </summary>
public interface INavigationModeAware : INavigationAware
{
    void OnNavigatedTo(object parameter, NavigationMode navigationMode);
}
