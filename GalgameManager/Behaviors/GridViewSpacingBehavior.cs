using System.Collections.Specialized;
using CommunityToolkit.WinUI.Collections;
using DependencyPropertyGenerator;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace GalgameManager.Behaviors;

[DependencyProperty<GridView>("GridView")]
[DependencyProperty<double>("TargetWidth")]
[DependencyProperty<object>("ItemSource")]
[DependencyProperty<bool>("Calc")]
public partial class GridViewSpacingBehavior : UserControl
{
    partial void OnGridViewChanged(GridView? oldValue, GridView? newValue)
    {
        if (oldValue is not null)
            oldValue.SizeChanged -= OnGridViewSizeChanged;
        if (newValue is not null)
            newValue.SizeChanged += OnGridViewSizeChanged;
    }

    partial void OnItemSourceChanged(object? oldValue, object? newValue)
    {
        if (GetCollection(oldValue) is {} collection)
            collection.CollectionChanged -= CollectionOnCollectionChanged;
        if (GetCollection(newValue) is {} newCollection)
            newCollection.CollectionChanged += CollectionOnCollectionChanged;
    }

    private void CollectionOnCollectionChanged(object? sender, NotifyCollectionChangedEventArgs e) => Update();

    partial void OnTargetWidthChanged() => Update();

    private void OnGridViewSizeChanged(object sender, SizeChangedEventArgs e) => Update();

    partial void OnCalcChanged(bool newValue)
    {
        if (newValue) Update();
    }

    private void Update()
    {
        if (GridView is null || !Calc) return;
        var containerWidth = GridView.ActualWidth;
        var targetWidth = TargetWidth;
        containerWidth -= 16; // 为悬浮滚动条与右侧呼吸间距预留空间
        if (targetWidth <= 0 || containerWidth <= 0) return;

        var itemsPerRow = (int)(containerWidth / targetWidth);
        if (itemsPerRow <= 0) return; // 无法放下任何子项
        var totalItemWidth = itemsPerRow * targetWidth; // 整行用于放置 item 的总宽度

        // 间距 = 剩余空间 / itemsPerRow；左右对称分配给每个子项，总宽仍严格等于 containerWidth。
        var spacing = itemsPerRow > 1 ? (containerWidth - totalItemWidth) / itemsPerRow : 0;

        // GridView 子项按顺序摆放且无法逐行控制，因此给所有子项设置统一的左右对称 Margin。
        UIElementCollection? containers = GridView.ItemsPanelRoot?.Children;
        if (containers is null || containers.Count == 0) return;
        foreach (FrameworkElement itemContainer in containers.OfType<FrameworkElement>())
            itemContainer.Margin = new Thickness(spacing / 2, 0, spacing / 2, 0);
    }

    private static INotifyCollectionChanged? GetCollection(object? value)
    {
        return value switch
        {
            INotifyCollectionChanged collection => collection,
            AdvancedCollectionView adv => adv.Source as INotifyCollectionChanged,
            _ => null,
        };
    }
}