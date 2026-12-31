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
        new(Enums.KeyValues.SearchChildFolder, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_SearchChildFolder"),
        new(Enums.KeyValues.IgnoreFetchResult, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_IgnoreFetchResult"),
        new(Enums.KeyValues.AutoCategory, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_AutoCategory"),
        new(Enums.KeyValues.MemoryImprove, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_MemoryImprove"),
        new(Enums.KeyValues.MagpieTotalSwitch, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_MagpieTotalSwitch"),
        new(Enums.KeyValues.AlwaysEnableMagpie, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_AlwaysEnableMagpie"),
        new(Enums.KeyValues.AlwaysMuteInBackground, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_AlwaysMuteInBackground"),
        new(Enums.KeyValues.GameReMapEnabled, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_GameReMapEnabled"),
        new(Enums.KeyValues.RecordOnlyWhenForeground, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_RecordOnlyWhenForeground"),
        new(Enums.KeyValues.MinToTrayWhenAutoStart, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_MinToTrayWhenAutoStart"),
        new(Enums.KeyValues.TimeAsHour, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_TimeAsHour"),
        new(Enums.KeyValues.TransparentNavigationView, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_TransparentNavigationView"),
        new(Enums.KeyValues.FixHorizontalPicture, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_FixHorizontalPicture"),
        new(Enums.KeyValues.DisplayVirtualGame, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_DisplayVirtualGame"),
        new(Enums.KeyValues.SpecialDisplayVirtualGame, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_SpecialDisplayVirtualGame"),
        new(Enums.KeyValues.ShowGameNameInControl, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_ShowGameNameInControl"),
        new(Enums.KeyValues.LibraryNavBar, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_LibraryNavBar"),
        new(Enums.KeyValues.LibraryStatistics, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_LibraryStatistics"),
        new(Enums.KeyValues.CustomBackgroundEnabled, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_CustomBackgroundEnabled"),
        new(Enums.KeyValues.UseBannerAsBackground, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_UseBannerAsBackground"),
        new(Enums.KeyValues.NotifyWhenGetGalgameInFolder, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_NotifyWhenGetGalgameInFolder"),
        new(Enums.KeyValues.EventGetGalgameInFolderEmpty, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_EventGetGalgameInFolderEmpty"),
        new(Enums.KeyValues.NotifyWhenUnpackGame, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_NotifyWhenUnpackGame"),
        new(Enums.KeyValues.NotifyPlayTimeSummary, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_NotifyPlayTimeSummary"),
        new(Enums.KeyValues.FingerprintPlanEnabled, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_FingerprintPlanEnabled"),
        new(Enums.KeyValues.DevelopmentMode, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_DevelopmentMode"),
        new(Enums.KeyValues.SyncPlayStatusWhenPhrasing, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_SyncPlayStatusWhenPhrasing"),
        new(Enums.KeyValues.AddGameToTop, ConsoleConfigValueKind.Bool, "ConsoleConfigDesc_AddGameToTop"),

        // ---- 整数 ----
        new(Enums.KeyValues.MinPlayTimeRecordThreshold, ConsoleConfigValueKind.Int, "ConsoleConfigDesc_MinPlayTimeRecordThreshold"),
        new(Enums.KeyValues.BreakReminderInterval, ConsoleConfigValueKind.Int, "ConsoleConfigDesc_BreakReminderInterval"),
        new(Enums.KeyValues.GlassAlpha, ConsoleConfigValueKind.Int, "ConsoleConfigDesc_GlassAlpha"),

        // ---- 字符串 ----
        new(Enums.KeyValues.RegexPattern, ConsoleConfigValueKind.String, "ConsoleConfigDesc_RegexPattern"),
        new(Enums.KeyValues.GameFolderMustContain, ConsoleConfigValueKind.String, "ConsoleConfigDesc_GameFolderMustContain"),
        new(Enums.KeyValues.GameFolderShouldContain, ConsoleConfigValueKind.String, "ConsoleConfigDesc_GameFolderShouldContain"),
        new(Enums.KeyValues.GlassColor, ConsoleConfigValueKind.String, "ConsoleConfigDesc_GlassColor"),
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
/// <param name="Description">说明文案的本地化资源 key，由调用方 <c>GetLocalized()</c> 渲染</param>
public sealed record ConsoleConfigKey(string Key, ConsoleConfigValueKind ValueKind, string Description);
