namespace GalgameManager.Helpers;

/// <summary>配置项的值类型。<c>config get</c> 靠它静态分派到正确的 <c>ReadSettingAsync&lt;T&gt;</c>。</summary>
public enum ConsoleConfigValueKind
{
    /// <summary>bool。</summary>
    Bool,

    /// <summary>int。</summary>
    Int,

    /// <summary>string。</summary>
    String,
}

/// <summary>
/// 控制台 <c>config list</c> / <c>config get</c> 的安全只读配置白名单。<br/>
/// <b>为什么必须用显式白名单而不是反射枚举 <see cref="Enums.KeyValues"/></b>：
/// 客户端是 <c>PublishTrimmed=true</c> 的自包含便携包，反射静态类字段会被裁剪，
/// 且 AGENTS.md 的 Hard Constraints 明确禁止引入需要反射的功能。<br/>
/// <b>为什么每条都要带 <see cref="ValueKind"/></b>：<c>LocalSettingsService</c> 的非 MSIX
/// 小值分支是 <c>JsonConvert.DeserializeObject&lt;T&gt;(settingItem.Value)</c>，
/// T 与 JSON 里的实际类型不匹配时反序列化会静默失败或抛异常。白名单只收录
/// bool / int / string 三种基础类型键，不收录任何枚举键（如 <c>PlayingWindowMode</c>、
/// <c>BackgroundMaterial</c>）与集合键（如 <c>SidebarButtonVisibility</c>）。<br/>
/// 每个 key 的存储类型都对着真实读取点核对过（<c>ReadSettingAsync&lt;T&gt;</c> 的实参），
/// 不是照 <c>TryGetDefaultValue</c> 猜的。
/// </summary>
public static class ConsoleConfigKeys
{
    /// <summary>命中这些关键词（大小写不敏感子串）的配置项一律脱敏。</summary>
    private static readonly string[] SensitiveKeywords =
    [
        "Token", "Auth", "Cookie", "Password", "Secret", "Account",
        "Credential", "Session", "Bearer", "ApiKey", "OAuth", "UserName",
    ];

    /// <summary>脱敏后统一返回的占位符。</summary>
    public const string Redacted = "<redacted>";

    /// <summary>
    /// 显式维护的安全只读白名单。<br/>
    /// 刻意排除了两类键：<br/>
    /// · 涉及凭据/账户/PII 的（<c>BangumiAccount</c>、<c>PvnAccount</c>、
    ///   <c>PvnAccountUserName</c>、<c>VndbAccount</c>、<c>BangumiToken</c>、
    ///   <c>BangumiOAuthState</c>、<c>CustomPasswordSaverName</c>、
    ///   <c>CustomPasswordDisplayName</c>、<c>AuthenticationType</c>）；<br/>
    /// · 非基础类型的（枚举 / 数组 / List / Dictionary / 自定义 record），
    ///   以及 <c>RemoteFolder</c>——它是 OneDrive 绝对路径，会带上 Windows 用户名。
    /// </summary>
    private static readonly ConsoleConfigKey[] Keys =
    [
        // ---- 布尔 ----
        new(Enums.KeyValues.SearchChildFolder, ConsoleConfigValueKind.Bool, "扫描子文件夹"),
        new(Enums.KeyValues.IgnoreFetchResult, ConsoleConfigValueKind.Bool, "忽略搜刮结果"),
        new(Enums.KeyValues.AutoCategory, ConsoleConfigValueKind.Bool, "自动分类"),
        new(Enums.KeyValues.MemoryImprove, ConsoleConfigValueKind.Bool, "优化内存占用"),
        new(Enums.KeyValues.MagpieTotalSwitch, ConsoleConfigValueKind.Bool, "Magpie 总开关"),
        new(Enums.KeyValues.AlwaysEnableMagpie, ConsoleConfigValueKind.Bool, "无视游戏设置总是启用 Magpie"),
        new(Enums.KeyValues.AlwaysMuteInBackground, ConsoleConfigValueKind.Bool, "后台时静音游戏"),
        new(Enums.KeyValues.GameReMapEnabled, ConsoleConfigValueKind.Bool, "启用快捷键映射"),
        new(Enums.KeyValues.RecordOnlyWhenForeground, ConsoleConfigValueKind.Bool, "仅前台时记录游玩时间"),
        new(Enums.KeyValues.MinToTrayWhenAutoStart, ConsoleConfigValueKind.Bool, "开机自启时最小化到托盘"),
        new(Enums.KeyValues.TimeAsHour, ConsoleConfigValueKind.Bool, "时间显示为 __h__m"),
        new(Enums.KeyValues.TransparentNavigationView, ConsoleConfigValueKind.Bool, "透明导航栏背景"),
        new(Enums.KeyValues.FixHorizontalPicture, ConsoleConfigValueKind.Bool, "裁剪横图"),
        new(Enums.KeyValues.DisplayVirtualGame, ConsoleConfigValueKind.Bool, "显示虚拟游戏"),
        new(Enums.KeyValues.SpecialDisplayVirtualGame, ConsoleConfigValueKind.Bool, "虚拟游戏降低透明度"),
        new(Enums.KeyValues.ShowGameNameInControl, ConsoleConfigValueKind.Bool, "游戏控件显示名称"),
        new(Enums.KeyValues.LibraryNavBar, ConsoleConfigValueKind.Bool, "显示库页导航栏"),
        new(Enums.KeyValues.LibraryStatistics, ConsoleConfigValueKind.Bool, "显示库页统计信息"),
        new(Enums.KeyValues.CustomBackgroundEnabled, ConsoleConfigValueKind.Bool, "启用自定义背景图"),
        new(Enums.KeyValues.UseBannerAsBackground, ConsoleConfigValueKind.Bool, "用最后一次启动的游戏横幅作背景"),
        new(Enums.KeyValues.NotifyWhenGetGalgameInFolder, ConsoleConfigValueKind.Bool, "完成扫描文件夹通知"),
        new(Enums.KeyValues.EventGetGalgameInFolderEmpty, ConsoleConfigValueKind.Bool, "扫描文件夹空结果通知"),
        new(Enums.KeyValues.NotifyWhenUnpackGame, ConsoleConfigValueKind.Bool, "完成解压通知"),
        new(Enums.KeyValues.EventPvnSyncNotify, ConsoleConfigValueKind.Bool, "同步事件通知"),
        new(Enums.KeyValues.EventPvnSyncEmptyNotify, ConsoleConfigValueKind.Bool, "同步空事件通知"),
        new(Enums.KeyValues.NotifyPlayTimeSummary, ConsoleConfigValueKind.Bool, "退出游戏后弹游玩小结"),
        new(Enums.KeyValues.SyncGames, ConsoleConfigValueKind.Bool, "同步游玩时长/状态/列表"),
        new(Enums.KeyValues.SyncGameCharacters, ConsoleConfigValueKind.Bool, "同步游戏角色"),
        new(Enums.KeyValues.SyncStaff, ConsoleConfigValueKind.Bool, "同步 staff"),
        new(Enums.KeyValues.SyncHeaderImage, ConsoleConfigValueKind.Bool, "同步 header 图"),
        new(Enums.KeyValues.FingerprintPlanEnabled, ConsoleConfigValueKind.Bool, "加入指纹共享计划"),
        new(Enums.KeyValues.DevelopmentMode, ConsoleConfigValueKind.Bool, "开发者模式"),

        // ---- 整数 ----
        new(Enums.KeyValues.MinPlayTimeRecordThreshold, ConsoleConfigValueKind.Int, "计入游玩次数的最小时长（分钟）"),
        new(Enums.KeyValues.MixedPhraserTimeout, ConsoleConfigValueKind.Int, "混合搜刮器统一超时（秒）"),
        new(Enums.KeyValues.BreakReminderInterval, ConsoleConfigValueKind.Int, "定时休息提醒间隔（分钟，0 关闭）"),
        new(Enums.KeyValues.GlassAlpha, ConsoleConfigValueKind.Int, "透明玻璃透明度 0-255"),

        // ---- 字符串 ----
        new(Enums.KeyValues.RegexPattern, ConsoleConfigValueKind.String, "游戏名正则"),
        new(Enums.KeyValues.GameFolderMustContain, ConsoleConfigValueKind.String, "游戏文件夹必须包含"),
        new(Enums.KeyValues.GameFolderShouldContain, ConsoleConfigValueKind.String, "游戏文件夹应当包含"),
        new(Enums.KeyValues.GlassColor, ConsoleConfigValueKind.String, "透明玻璃颜色 hex RGB"),
    ];

    /// <summary>全部白名单项，按 <see cref="ConsoleConfigKey.Key"/> 升序。</summary>
    public static IReadOnlyList<ConsoleConfigKey> All => Keys;

    /// <summary>
    /// 按 key 查找白名单项，大小写不敏感。<br/>
    /// 不在白名单内的 key 一律返回 <c>false</c>——这是默认拒绝，不是默认放行。
    /// </summary>
    public static bool TryGet(string? key, out ConsoleConfigKey? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(key)) return false;
        string needle = key.Trim();
        for (var i = 0; i < Keys.Length; i++)
            if (string.Equals(Keys[i].Key, needle, StringComparison.OrdinalIgnoreCase))
            {
                result = Keys[i];
                return true;
            }
        return false;
    }

    /// <summary>
    /// 按前缀筛选白名单项（大小写不敏感）；前缀为空返回全量。<br/>
    /// 前缀本身不含通配符——<c>config list</c> 的用法提示里就写「按 key 前缀过滤」。
    /// </summary>
    public static IReadOnlyList<ConsoleConfigKey> List(string? prefix)
    {
        if (string.IsNullOrWhiteSpace(prefix)) return Keys;
        string needle = prefix.Trim();
        List<ConsoleConfigKey> result = [];
        for (var i = 0; i < Keys.Length; i++)
            if (Keys[i].Key.Contains(needle, StringComparison.OrdinalIgnoreCase))
                result.Add(Keys[i]);
        return result;
    }

    /// <summary>
    /// 配置键名是否命中敏感关键词。<br/>
    /// 这是纵深防御的第二道闸：白名单本身已默认拒绝，但万一将来有人误把敏感键加进来，
    /// 这一层还能保证它的值不会原样打到屏幕上。
    /// </summary>
    public static bool IsSensitiveName(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return false;
        foreach (string keyword in SensitiveKeywords)
            if (key.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    /// <summary>
    /// 格式化配置值：命中敏感词一律返回 <see cref="Redacted"/>，否则原样返回。<br/>
    /// 空值返回空串而不是 <c>null</c>，便于直接拼进命令输出。
    /// </summary>
    public static string FormatValue(string key, string? rawValue)
        => IsSensitiveName(key) ? Redacted : (rawValue ?? string.Empty);
}

/// <summary>白名单中的一项。</summary>
/// <param name="Key">设置键（<see cref="Enums.KeyValues"/> 中的常量值）</param>
/// <param name="ValueKind">存储类型，决定 <c>config get</c> 用哪个泛型参数读取</param>
/// <param name="Description">中文说明，<c>config list</c> 输出用</param>
public sealed record ConsoleConfigKey(string Key, ConsoleConfigValueKind ValueKind, string Description);
