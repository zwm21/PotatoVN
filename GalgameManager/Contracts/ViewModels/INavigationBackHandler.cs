namespace GalgameManager.Contracts.ViewModels;

/// <summary>
/// 支持页面内局部返回历史（如子文件夹、子页签）的 ViewModel 或 Page 契约。
/// 全局返回按钮、快捷键及鼠标侧键会优先委派给当前页面的该处理器。
/// </summary>
public interface INavigationBackHandler
{
    bool CanGoBack { get; }

    event EventHandler? CanGoBackChanged;

    bool TryGoBack();
}
