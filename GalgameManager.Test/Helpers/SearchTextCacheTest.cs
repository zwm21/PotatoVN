using GalgameManager.Helpers;
using TinyPinyin;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class SearchTextCacheTest
{
    [Test]
    public void Cache_IsBoundedAndCanBeCleared()
    {
        SearchTextCache cache = SearchTextCache.Instance;
        cache.Clear();
        for (var i = 0; i < SearchTextCache.Capacity + 128; i++)
            cache.GetContainNormalized($"value-{i}");

        Assert.That(cache.Count, Is.EqualTo(SearchTextCache.Capacity));
        cache.Clear();
        Assert.That(cache.Count, Is.Zero);
    }

    [Test]
    public void Normalization_PreservesContainAndCompareRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That("A_B-C".CompareX("abc"), Is.Zero);
            Assert.That("Hello World".ContainX("helloworld"), Is.True);
            Assert.That("标签".ContainX("bq"), Is.True);
            Assert.That("标签".ContainX("biaoqian"), Is.True);
            Assert.That("ゆずソフト".ContainX("yuzusofuto"), Is.True);
            Assert.That("标签".ContainX("missing"), Is.False);
            Assert.That("___".ContainX("123"), Is.False);
            Assert.That("!!!".ContainX("123"), Is.False);
        });
    }

    [Test]
    public void BatchFilter_DoesNotTreatUnmatchedValuesAsMatches()
    {
        SearchTextCache cache = SearchTextCache.Instance;
        cache.Clear();
        List<string> values = ["___", "!!!", "123", "123", "Tag_One"];

        Assert.That(cache.FilterValues(values, "123"), Is.EqualTo(new[] { "123", "123" }));
        Assert.That(cache.FilterKeyed(values, "123").Select(match => match.Value),
            Is.EqualTo(new[] { "123", "123" }));
    }

    [Test]
    public void CompiledQuery_MatchesContainsAndReleasesScope()
    {
        SearchTextCache cache = SearchTextCache.Instance;
        cache.Clear();
        string[] values = ["标签", "ゆずソフト", "Hello World", "___"];
        foreach (string target in new[] { "bq", "biaoqian", "yuzusofuto", "missing", "" })
        {
            using (SearchTextCache.CompiledQuery query = cache.CompileQuery(target))
            {
                foreach (string value in values)
                    Assert.That(query.Contains(value), Is.EqualTo(cache.Contains(value, target)),
                        $"target={target}, value={value}");
            }
        }

        cache.Clear();
        Assert.That(cache.Contains("标签", "bq"), Is.True);
    }

    [Test]
    public void UnicodeGates_CoverEveryChangedBmpCharacter()
    {
        SearchTextCache.Instance.Clear();
        var pinyinChangedCount = 0;
        var romajiChangedCount = 0;
        for (var value = 0; value <= 0xFFFF; value++)
        {
            if (char.IsSurrogate((char)value)) continue;
            string text = ((char)value).ToString();
            string pinyin = PinyinHelper.GetPinyin(text, string.Empty);
            if (!string.Equals(pinyin, text, StringComparison.Ordinal))
            {
                pinyinChangedCount++;
                if (pinyin.Length > 6) Assert.Fail($"Pinyin length bound exceeded for U+{value:X4}: {pinyin}.");
                bool pinyinGate = value == 0x3007 || value is >= 0x4E00 and <= 0x9FA5;
                if (!pinyinGate) Assert.Fail($"Pinyin changes U+{value:X4} outside the conservative gate.");
                Assert.That(text.ContainX(pinyin.ToLowerInvariant()), Is.True,
                    $"Character-level pinyin rebuild failed for U+{value:X4}: char={PinyinHelper.GetPinyin((char)value)}, string={pinyin}.");
            }

            string romaji = WanaKanaShaapu.WanaKana.ToRomaji(text);
            if (string.Equals(romaji, text, StringComparison.Ordinal)) continue;
            romajiChangedCount++;
            if (romaji.Length > 4) Assert.Fail($"Romaji length bound exceeded for U+{value:X4}: {romaji}.");
            bool romajiGate = value is >= 0x3000 and <= 0x30FF or >= 0x31F0 and <= 0x31FF or >= 0xFF00 and <= 0xFFEF;
            if (!romajiGate) Assert.Fail($"Romaji changes U+{value:X4} outside the conservative gate.");
            if (SearchTextCache.IsFullyAscii(romaji))
                Assert.That(text.ContainX(romaji.ToLowerInvariant()), Is.True,
                    $"Romaji gate skipped U+{value:X4}.");
        }

        Assert.That(pinyinChangedCount, Is.GreaterThan(0));
        Assert.That(romajiChangedCount, Is.GreaterThan(0));
        SearchTextCache.Instance.Clear();
    }

    [Test]
    public void UnicodeBoundaries_PreservePinyinAndRomajiBehavior()
    {
        Assert.Multiple(() =>
        {
            Assert.That("〇".ContainX("ling"), Is.True);
            Assert.That("龥".ContainX("yue"), Is.True);
            Assert.That("龦".ContainX("yue"), Is.False);
            Assert.That("ｶﾀｶﾅ".ContainX("katakana"), Is.False);
            Assert.That("。".ContainX("."), Is.True);
            Assert.That("、".ContainX(","), Is.True);
            Assert.That("！".ContainX("!"), Is.True);
            Assert.That("（".ContainX("("), Is.True);
        });
    }
}
