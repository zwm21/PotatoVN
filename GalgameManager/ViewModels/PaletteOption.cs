using CommunityToolkit.Mvvm.ComponentModel;
using GalgameManager.Helpers;

namespace GalgameManager.ViewModels;

/// <summary>设置页配色预览卡片的可观察包装：提供选中态并保留预设定义。</summary>
public partial class PaletteOption : ObservableObject
{
    public ThemePaletteDefinition Definition { get; }
    public string Id => Definition.Id;
    public string DisplayName => Definition.DisplayName;

    [ObservableProperty] private bool _isSelected;

    public PaletteOption(ThemePaletteDefinition definition)
    {
        Definition = definition;
    }
}
