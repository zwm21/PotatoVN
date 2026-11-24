using GalgameManager.Models;
using GalgameManager.WinApp.Base.Models.Plugin;

namespace GalgameManager.Contracts.Services;

public interface ISidebarService
{
    event Action? ButtonsChanged;

    IReadOnlyList<SidebarButton> GetButtons();

    Task SaveVisibilityAsync(IReadOnlyDictionary<string, bool> visibility);

    Task SetVisibilityAsync(string uniqueId, bool isVisible);

    /// <summary>
    /// 某个按钮当前是否被用户强制显示（覆盖表里显式存了 <c>true</c>）。<br/>
    /// 供设置页的「始终显示 XXX 页签」开关回显状态用——开关只表达
    /// 「强制显示 / 自动」两态，所以读的是覆盖位而不是解析后的 <see cref="SidebarButton.IsVisible"/>。
    /// </summary>
    bool IsForceShown(string uniqueId);

    /// <summary>
    /// 清除某个按钮的用户覆盖位，让它回到 <see cref="SidebarVisibilityMode.Auto"/>。<br/>
    /// 设置页把「始终显示」关掉时应该调这个而不是写 <c>false</c>：对可覆盖按钮而言
    /// 写 <c>false</c> 是「强制隐藏」，删键才是「恢复自动」，两者语义不同。
    /// </summary>
    Task ClearOverrideAsync(string uniqueId);

    void RegisterPluginButton(Guid pluginId, string pluginName, SidebarButtonInfo button, Func<Task> onClick);

    void UnregisterPluginButton(Guid pluginId, string buttonId);

    void UnregisterAllPluginButtons(Guid pluginId);

    bool IsPluginButton(string uniqueId);

    Task InvokeButtonAsync(string uniqueId);
}
