namespace GalgameManager.Helpers;

/// <summary>
/// 选中指示条的几何与边界判断。<br/>
/// 主侧栏首次布局期间 SplitView 会短暂使用默认 320 宽度，NavigationViewItem
/// 被居中到内容区（X 约 124 DIPs）；横向二级菜单则可能把项折进「更多」溢出菜单。
/// 这类瞬态/越界坐标必须拒绝显示，等布局落定后再对齐。
/// </summary>
internal static class SelectionIndicatorLayoutHelper
{
    private const double MinLeft = -2;
    private const double RightTolerance = 4;
    private const double EdgeTolerance = 2;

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

    /// <summary>
    /// 计算横向二级菜单（SelectorBar / 顶部 NavigationView）全宽细条指示条的几何位置。<br/>
    /// 项需落在宿主水平范围内（允许 <see cref="EdgeTolerance"/> 容差），避免把溢出菜单或
    /// 启动瞬态坐标画到内容区；越界或非法数值返回 false。
    /// </summary>
    public static bool TryComputeHorizontalPillGeometry(
        double itemLeft, double itemRight, double itemBottom,
        double hostWidth, double hostHeight,
        double horizontalInset, double bottomInset, double pillHeight,
        out double pillX, out double pillY, out double pillWidth)
    {
        pillX = 0;
        pillY = 0;
        pillWidth = 0;

        if (!double.IsFinite(itemLeft) || !double.IsFinite(itemRight) || !double.IsFinite(itemBottom) ||
            !double.IsFinite(hostWidth) || !double.IsFinite(hostHeight) ||
            !double.IsFinite(horizontalInset) || !double.IsFinite(bottomInset) || !double.IsFinite(pillHeight))
            return false;
        if (hostWidth <= 0 || hostHeight <= 0 || pillHeight <= 0) return false;
        if (horizontalInset < 0 || bottomInset < 0) return false;
        if (itemRight <= itemLeft) return false;
        if (itemLeft < -EdgeTolerance || itemRight > hostWidth + EdgeTolerance) return false;

        double x = itemLeft + horizontalInset;
        double width = itemRight - itemLeft - horizontalInset * 2;
        double y = itemBottom - bottomInset - pillHeight;
        if (width <= 0) return false;
        if (x < -EdgeTolerance || x + width > hostWidth + EdgeTolerance) return false;
        if (y < 0 || y + pillHeight > hostHeight + 0.5) return false;

        pillX = x;
        pillY = y;
        pillWidth = width;
        return true;
    }
}
