namespace GalgameManager.Helpers;

/// <summary>
/// 侧边栏按钮显隐的三态模式。<br/>
/// 历史上 <c>KeyValues.SidebarButtonVisibility</c> 只存 <see cref="bool"/>，
/// 「没有覆盖」与「强制显示」被压成了同一个 <c>true</c>；引入三态后才能表达
/// 「按按钮自带规则决定」这一档，插件页签的自动显隐与控制台页签的默认隐藏都依赖它。
/// </summary>
public enum SidebarVisibilityMode
{
    /// <summary>无用户覆盖，按按钮自带的 <c>AutoVisible</c> 规则决定。</summary>
    Auto,

    /// <summary>用户强制显示（覆盖任何自动规则）。</summary>
    ForceShow,

    /// <summary>用户强制隐藏（仅对可覆盖按钮生效）。</summary>
    ForceHide,
}

/// <summary>
/// 侧边栏按钮的显隐判定与用户覆盖表合并。纯静态、零 WinRT / <c>App</c> 依赖，便于单测。<br/>
/// 使用者：<c>SidebarService</c>（判定与持久化）、<c>SidebarButtonVisibilityDialog</c>（过滤可编辑项）。
/// </summary>
public static class SidebarVisibilityResolver
{
    /// <summary>
    /// 插件页签的自动规则：有插件才显示。<br/>
    /// 装了但被禁用的插件同样算「有」——用户需要能进页面去启用或卸载它。
    /// </summary>
    public static bool ShouldShowPluginTab(int pluginCount) => pluginCount > 0;

    /// <summary>
    /// 从用户覆盖表里读出某个按钮的模式；表为 null、键为空或表中无该键时均为 <see cref="SidebarVisibilityMode.Auto"/>。
    /// </summary>
    public static SidebarVisibilityMode ToMode(IReadOnlyDictionary<string, bool>? map, string? uniqueId)
    {
        if (map is null || string.IsNullOrEmpty(uniqueId)) return SidebarVisibilityMode.Auto;
        return map.TryGetValue(uniqueId, out bool value)
            ? (value ? SidebarVisibilityMode.ForceShow : SidebarVisibilityMode.ForceHide)
            : SidebarVisibilityMode.Auto;
    }

    /// <summary>
    /// 把模式与自动规则合成最终的显隐。<br/>
    /// <paramref name="allowOverride"/> 为 <c>true</c>（常规按钮）时三种模式各自生效；
    /// 为 <c>false</c>（由专门规则或设置开关托管的按钮，如插件页签）时，
    /// <b>只有 <see cref="SidebarVisibilityMode.ForceShow"/> 能改变结果</b>，
    /// <see cref="SidebarVisibilityMode.ForceHide"/> 与 <see cref="SidebarVisibilityMode.Auto"/>
    /// 一律回落到 <paramref name="autoVisible"/>。<br/>
    /// 之所以让历史 <c>ForceHide</c> 失效：老用户本地可能存过
    /// <c>builtin:plugin = false</c>（旧版默认可见时手动隐藏的），若让它继续压制，
    /// 升级后装了插件页签也永远出不来。
    /// </summary>
    public static bool ResolveVisible(SidebarVisibilityMode mode, bool autoVisible, bool allowOverride)
    {
        if (allowOverride)
            return mode switch
            {
                SidebarVisibilityMode.ForceShow => true,
                SidebarVisibilityMode.ForceHide => false,
                _ => autoVisible,
            };
        return mode == SidebarVisibilityMode.ForceShow || autoVisible;
    }

    /// <summary>
    /// 合并对话框批量提交的显隐表。<br/>
    /// 语义是「以现有表为基底，用提交表里的<b>非锁定项</b>覆写」：<br/>
    /// 1. 现有表的全部条目先照搬——未被本次提交的键不会丢（单个按钮的更新走
    ///    <c>SetVisibilityAsync</c> 单项路径，不走这里，所以不存在「少提交就清空」的问题）；<br/>
    /// 2. 提交表逐项覆写，但 <b>跳过 <paramref name="lockedIds"/> 中的键</b>——
    ///    对话框绝不可能篡改由设置页开关托管的按钮（如插件页签的 <c>builtin:plugin</c>），
    ///    哪怕它因为某种原因意外携带了锁定键。<br/>
    /// 没有这套语义，在 <c>SidebarButtonVisibilityDialog</c> 点一次「确定」就会把设置页开关
    /// 刚写进去的覆盖位抹掉，变成「设置里开着、页签却不显示」的双头状态。
    /// </summary>
    /// <param name="existingMap">当前已持久化的覆盖表</param>
    /// <param name="updatedEditableMap">对话框提交的新表（应只含可编辑项）</param>
    /// <param name="lockedIds">不允许被对话框改写的按钮 id（<c>AllowOverride == false</c>）</param>
    public static Dictionary<string, bool> MergeUserVisibility(
        IReadOnlyDictionary<string, bool>? existingMap,
        IReadOnlyDictionary<string, bool>? updatedEditableMap,
        IReadOnlySet<string>? lockedIds)
    {
        Dictionary<string, bool> merged = [];
        if (existingMap is not null)
            foreach (KeyValuePair<string, bool> pair in existingMap)
                merged[pair.Key] = pair.Value;
        if (updatedEditableMap is not null)
            foreach (KeyValuePair<string, bool> pair in updatedEditableMap)
                if (lockedIds is null || !lockedIds.Contains(pair.Key))
                    merged[pair.Key] = pair.Value;
        return merged;
    }
}
