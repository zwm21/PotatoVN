namespace GalgameManager.Helpers;

/// <summary>
/// 自绘侧栏选中指示条的坐标合法性判断。<br/>
/// NavigationView 首次布局期间 SplitView 会短暂使用默认 320 宽度，NavigationViewItem
/// 被居中到内容区（X 约 124 DIPs）；此时必须拒绝显示，等布局落定后再对齐。
/// </summary>
internal static class SelectionIndicatorLayoutHelper
{
    private const double MinLeft = -2;
    private const double RightTolerance = 4;

    /// <summary>
    /// 判断相对 RootGrid 的项边界是否落在左侧栏合理范围内。
    /// </summary>
    /// <param name="left">项左边界（DIPs）。</param>
    /// <param name="right">项右边界（DIPs）。</param>
    /// <param name="paneWidth">当前侧栏宽度（OpenPaneLength 或 CompactPaneLength）。</param>
    /// <param name="itemWidth">项实际宽度（DIPs）。</param>
    public static bool IsBoundsWithinPane(double left, double right, double paneWidth, double itemWidth)
    {
        if (!double.IsFinite(left) || !double.IsFinite(right) ||
            !double.IsFinite(paneWidth) || !double.IsFinite(itemWidth))
            return false;
        if (paneWidth <= 0 || itemWidth <= 0) return false;

        // 窄栏（Compact）下项宽于侧栏时会被居中，允许左边界随居中量略微越出侧栏。
        double minLeft = Math.Min(MinLeft, (paneWidth - itemWidth) / 2.0 + MinLeft);
        double maxRight = Math.Max(paneWidth, itemWidth) + RightTolerance;
        return left >= minLeft && left < paneWidth && right <= maxRight;
    }
}
