using System.Xml.Linq;
using GalgameManager.Enums;
using GalgameManager.Helpers;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// <see cref="ConsoleConfigKeys"/> 测试。<br/>
/// 核心是两条安全性质：<br/>
/// 1. 白名单全量零敏感键——逐个断言比抽样更可靠，因为将来加键时忘了看就会被抓到；<br/>
/// 2. 已知的凭据/账户/PII 键与枚举/集合键都不在白名单里。
/// </summary>
[TestFixture]
public class ConsoleConfigKeysTest
{
    /// <summary>摸底时逐一排查出的敏感键，一个都不许进白名单。</summary>
    private static readonly string[] KnownSensitiveKeys =
    [
        KeyValues.CustomPasswordSaverName,
        KeyValues.CustomPasswordDisplayName,
        KeyValues.AuthenticationType,
        KeyValues.BangumiAccount,
        KeyValues.BangumiOAuthStateLastUpdate,
        KeyValues.PvnAccount,
        KeyValues.PvnAccountUserName,
        KeyValues.VndbAccount,
        KeyValues.BangumiToken,
        KeyValues.BangumiOAuthState,
    ];

    /// <summary>非基础类型（枚举 / 集合）或会泄露用户名的键，也不进白名单。</summary>
    private static readonly string[] KnownNonBasicKeys =
    [
        KeyValues.PlayingWindowMode,
        KeyValues.BackgroundMaterial,
        KeyValues.Language,
        KeyValues.SidebarButtonVisibility,
        KeyValues.RemoteFolder,
        KeyValues.MagpieHotkeys,
        KeyValues.CustomTextFileExtensions,
        KeyValues.WindowPlacement,
    ];

    private static readonly string[] SensitiveKeywords =
    [
        "Token", "Auth", "Cookie", "Password", "Secret", "Account",
        "Credential", "Session", "Bearer", "ApiKey", "OAuth", "UserName",
    ];

    #region 白名单安全性质

    [Test]
    public void AllKeys_AreNonSensitive()
    {
        foreach (ConsoleConfigKey key in ConsoleConfigKeys.All)
            Assert.That(ConsoleConfigKeys.IsSensitiveName(key.Key), Is.False,
                $"白名单混入了敏感键：{key.Key}");
    }

    [Test]
    public void KnownSensitiveKeys_AreNotWhitelisted()
    {
        foreach (string key in KnownSensitiveKeys)
            Assert.That(ConsoleConfigKeys.TryGet(key, out _), Is.False, $"敏感键不应可查：{key}");
    }

    [Test]
    public void KnownNonBasicKeys_AreNotWhitelisted()
    {
        foreach (string key in KnownNonBasicKeys)
            Assert.That(ConsoleConfigKeys.TryGet(key, out _), Is.False, $"非基础类型键不应可查：{key}");
    }

    [Test]
    public void AllKeys_HaveNonEmptyKeyAndDescription()
    {
        foreach (ConsoleConfigKey key in ConsoleConfigKeys.All)
            Assert.That(string.IsNullOrWhiteSpace(key.Description), Is.False, $"{key.Key} 缺少说明");
    }

    [Test]
    public void AllKeys_DescriptionsAreLocalizationKeysPresentInAllLanguages()
    {
        string repoRoot = FindRepositoryRoot();
        string[] descriptionKeys = ConsoleConfigKeys.All.Select(key => key.Description).ToArray();
        Assert.That(descriptionKeys, Is.All.StartWith("ConsoleConfigDesc_"));

        foreach (string language in new[] { "zh-CN", "en-US", "ja-JP" })
        {
            XDocument resources = XDocument.Load(Path.Combine(repoRoot, "GalgameManager", "Strings", language,
                "Resources.resw"));
            HashSet<string> resourceKeys = resources.Descendants("data")
                .Select(element => (string?)element.Attribute("name"))
                .Where(key => key is not null)
                .Select(key => key!)
                .ToHashSet(StringComparer.Ordinal);
            Assert.That(resourceKeys, Is.SupersetOf(descriptionKeys), language);
        }
    }

    [Test]
    public void NewlyAddedBoolKeys_AreWhitelistedAsBool()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleConfigKeys.TryGet(KeyValues.SyncPlayStatusWhenPhrasing, out ConsoleConfigKey? sync), Is.True);
            Assert.That(sync!.ValueKind, Is.EqualTo(ConsoleConfigValueKind.Bool));
            Assert.That(ConsoleConfigKeys.TryGet(KeyValues.AddGameToTop, out ConsoleConfigKey? top), Is.True);
            Assert.That(top!.ValueKind, Is.EqualTo(ConsoleConfigValueKind.Bool));
        });
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GalgameManager", "Views", "ConsolePage.xaml")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("无法定位 PotatoVN 仓库根目录");
    }

    [Test]
    public void AllKeys_AreUnique()
    {
        string[] keys = [.. ConsoleConfigKeys.All.Select(k => k.Key)];
        Assert.That(keys, Is.Unique);
    }

    [Test]
    public void AllKeys_OnlyUseBasicValueKinds()
    {
        foreach (ConsoleConfigKey key in ConsoleConfigKeys.All)
            Assert.That(key.ValueKind, Is.AnyOf(ConsoleConfigValueKind.Bool, ConsoleConfigValueKind.Int,
                ConsoleConfigValueKind.String), $"{key.Key} 用了非基础类型");
    }

    #endregion

    #region TryGet

    [Test]
    public void TryGet_IsCaseInsensitive()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleConfigKeys.TryGet("memoryimprove", out _), Is.True);
            Assert.That(ConsoleConfigKeys.TryGet("MemoryImprove", out _), Is.True);
            Assert.That(ConsoleConfigKeys.TryGet("MEMORYIMPROVE", out _), Is.True);
        });
    }

    [Test]
    public void TryGet_ReturnsCorrectValueKind()
    {
        Assert.That(ConsoleConfigKeys.TryGet(KeyValues.MemoryImprove, out ConsoleConfigKey? b), Is.True);
        Assert.That(b!.ValueKind, Is.EqualTo(ConsoleConfigValueKind.Bool));

        Assert.That(ConsoleConfigKeys.TryGet(KeyValues.BreakReminderInterval, out ConsoleConfigKey? i), Is.True);
        Assert.That(i!.ValueKind, Is.EqualTo(ConsoleConfigValueKind.Int));

        Assert.That(ConsoleConfigKeys.TryGet(KeyValues.GlassColor, out ConsoleConfigKey? s), Is.True);
        Assert.That(s!.ValueKind, Is.EqualTo(ConsoleConfigValueKind.String));
    }

    [Test]
    public void TryGet_UnknownKey_ReturnsFalse()
    {
        Assert.That(ConsoleConfigKeys.TryGet("definitelyNotARealKey", out _), Is.False);
    }

    [Test]
    public void TryGet_NullOrWhitespace_ReturnsFalse()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleConfigKeys.TryGet(null, out _), Is.False);
            Assert.That(ConsoleConfigKeys.TryGet(string.Empty, out _), Is.False);
            Assert.That(ConsoleConfigKeys.TryGet("   ", out _), Is.False);
        });
    }

    #endregion

    #region List 前缀筛选

    [Test]
    public void List_NullPrefix_ReturnsAll()
    {
        Assert.That(ConsoleConfigKeys.List(null).Count, Is.EqualTo(ConsoleConfigKeys.All.Count));
    }

    [Test]
    public void List_Prefix_FiltersCaseInsensitively()
    {
        IReadOnlyList<ConsoleConfigKey> result = ConsoleConfigKeys.List("notify");

        Assert.That(result, Is.Not.Empty);
        foreach (ConsoleConfigKey key in result)
            Assert.That(key.Key, Does.Contain("notify").IgnoreCase);
    }

    [Test]
    public void List_UnknownPrefix_ReturnsEmpty()
    {
        Assert.That(ConsoleConfigKeys.List("zzzNoSuchPrefix"), Is.Empty);
    }

    #endregion

    #region 敏感词与脱敏

    [Test]
    public void IsSensitiveName_MatchesEveryKeyword()
    {
        foreach (string keyword in SensitiveKeywords)
        {
            Assert.That(ConsoleConfigKeys.IsSensitiveName($"some{keyword}Field"), Is.True,
                $"{keyword} 未被识别为敏感词");
            Assert.That(ConsoleConfigKeys.IsSensitiveName(keyword.ToLowerInvariant()), Is.True,
                $"{keyword} 的小写形式未被识别");
            Assert.That(ConsoleConfigKeys.IsSensitiveName(keyword.ToUpperInvariant()), Is.True,
                $"{keyword} 的大写形式未被识别");
        }
    }

    [Test]
    public void IsSensitiveName_PlainKey_ReturnsFalse()
    {
        Assert.That(ConsoleConfigKeys.IsSensitiveName(KeyValues.MemoryImprove), Is.False);
        Assert.That(ConsoleConfigKeys.IsSensitiveName(KeyValues.BreakReminderInterval), Is.False);
        Assert.That(ConsoleConfigKeys.IsSensitiveName("glassColor"), Is.False);
    }

    [Test]
    public void IsSensitiveName_NullOrWhitespace_ReturnsFalse()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConsoleConfigKeys.IsSensitiveName(null), Is.False);
            Assert.That(ConsoleConfigKeys.IsSensitiveName(string.Empty), Is.False);
            Assert.That(ConsoleConfigKeys.IsSensitiveName("   "), Is.False);
        });
    }

    [Test]
    public void FormatValue_RedactsSensitiveKeys()
    {
        Assert.That(ConsoleConfigKeys.FormatValue("pvnAccount", "secret-token-123"),
            Is.EqualTo(ConsoleConfigKeys.Redacted));
        Assert.That(ConsoleConfigKeys.FormatValue("bangumiToken", "abc"),
            Is.EqualTo(ConsoleConfigKeys.Redacted));
    }

    [Test]
    public void FormatValue_PassesThroughSafeKeys()
    {
        Assert.That(ConsoleConfigKeys.FormatValue(KeyValues.MemoryImprove, "true"), Is.EqualTo("true"));
        Assert.That(ConsoleConfigKeys.FormatValue(KeyValues.GlassColor, "FFFFFF"), Is.EqualTo("FFFFFF"));
    }

    [Test]
    public void FormatValue_NullRawValue_ReturnsEmptyString()
    {
        Assert.That(ConsoleConfigKeys.FormatValue(KeyValues.GlassColor, null), Is.EqualTo(string.Empty));
    }

    #endregion
}
