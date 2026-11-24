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
    /// 合并对话框提交的显隐表：以 <paramref name="updatedEditableMap"/>（可编辑项）为基底，
    /// 再把 <paramref name="existingMap"/> 中属于 <paramref name="lockedIds"/> 的既有键值对原样盖回来。<br/>
    /// 没有这一步，在 <c>SidebarButtonVisibilityDialog</c> 点一次「确定」就会把设置页开关
    /// 刚写进 <c>builtin:plugin</c> 的覆盖位抹掉，导致「设置里开着、页签却不显示」的双头状态。
    /// </summary>
    /// <param name="existingMap">当前已持久化的覆盖表</param>
    /// <param name="updatedEditableMap">对话框提交的、只含可编辑项的新表</param>
    /// <param name="lockedIds">不允许被对话框改写的按钮 id（<c>AllowOverride == false</c>）</param>
    public static Dictionary<string, bool> MergeUserVisibility(
        IReadOnlyDictionary<string, bool>? existingMap,
        IReadOnlyDictionary<string, bool>? updatedEditableMap,
        IReadOnlySet<string>? lockedIds)
    {
        Dictionary<string, bool> merged = [];
        if (updatedEditableMap is not null)
            foreach (KeyValuePair<string, bool> pair in updatedEditableMap)
                merged[pair.Key] = pair.Value;
        if (existingMap is not null && lockedIds is not null)
            foreach (string id in lockedIds)
                if (existingMap.TryGetValue(id, out bool locked))
                    merged[id] = locked;
        return merged;
    }
}
