using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.WinApp.Base.Models.Plugin;
namespace GalgameManager.Models;

public static class SidebarButtonIds
{
    public const string MultiStream = "builtin:multi-stream";
    public const string Home = "builtin:home";
    public const string Library = "builtin:library";
    public const string Category = "builtin:category";
    public const string Characters = "builtin:characters";
    public const string AnnualReport = "builtin:annual-report";
    public const string Info = "builtin:info";
    public const string Account = "builtin:account";
    public const string Plugin = "builtin:plugin";
    public const string Console = "builtin:console";
    public const string Settings = "builtin:settings";

    public static string CreatePluginButtonId(Guid pluginId, string buttonId)
        => $"plugin:{pluginId:N}:{buttonId}";
}

public class SidebarButton
{
    public required string UniqueId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public SidebarButtonPlacement Placement { get; init; }
    public bool IsVisible { get; init; }

    /// <summary>
    /// 是否允许用户在 <c>SidebarButtonVisibilityDialog</c> 里改这个按钮的显隐。<br/>
    /// <c>false</c> 表示该按钮由专门规则或设置页开关托管（如插件页签的自动显隐），
    /// 对话框里对应行会被禁用，且保存时不写入覆盖表——否则会与设置页开关两头打架。
    /// </summary>
    public bool AllowOverride { get; init; } = true;

    public bool IsPlugin { get; init; }
    public string? FallbackGlyph { get; init; }
    public string? FluentGlyph { get; init; }
    public int Order { get; init; }
}

public partial class SidebarBtnSettingItem : ObservableObject
{
    public string UniqueId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Description { get; set; }
    public SidebarButtonPlacement Placement { get; set; }
    public int Order { get; set; }
    [ObservableProperty] private bool _canToggle;
    [ObservableProperty]  private bool _isVisible;
}
