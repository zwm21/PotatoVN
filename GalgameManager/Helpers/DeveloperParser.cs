using System.Globalization;
using System.Text;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public static class DeveloperParser
{
    private static readonly char[] Separators = [',', '，', '、'];
    private static readonly Lazy<IReadOnlyDictionary<char, IReadOnlyList<KnownDeveloperName>>> SeparatorKnownNames =
        new(BuildSeparatorKnownNames, LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlyList<string> Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == Galgame.DefaultString)
            return [];

        Producer? wholeProducer = ProducerDataHelper.FindUniqueByName(value);
        if (wholeProducer is not null)
            return [wholeProducer.Name];

        var normalizedWhole = value.Normalize(NormalizationForm.FormKC);
        if (normalizedWhole.IndexOfAny(Separators) < 0)
            return [value.Trim()];

        (string normalized, int[] origStarts, int[] origEnds) = NormalizeWithOriginalBounds(value);
        List<string> result = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        var index = 0;
        while (index < normalized.Length)
        {
            index = SkipSeparatorsAndWhitespace(normalized, index);
            if (index >= normalized.Length) break;

            KnownDeveloperName? match = FindSeparatorNameAt(normalized, index);
            if (match is not null)
            {
                var name = match.Producer?.Name ??
                           SliceOriginal(value, origStarts, origEnds, index, index + match.NormalizedName.Length);
                Add(name);
                index += match.NormalizedName.Length;
                continue;
            }

            var next = normalized.IndexOfAny(Separators, index);
            if (next < 0) next = normalized.Length;
            var normalizedSegment = normalized[index..next].Trim();
            if (normalizedSegment.Length > 0)
            {
                var rawSegment = SliceOriginal(value, origStarts, origEnds, index, next).Trim();
                Add(ProducerDataHelper.FindUniqueByName(normalizedSegment)?.Name ?? rawSegment);
            }
            index = next;
        }

        return result;

        void Add(string name)
        {
            var trimmed = name.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
                result.Add(trimmed);
        }
    }

    public static string Join(IEnumerable<string?>? developers)
    {
        if (developers is null) return Galgame.DefaultString;

        List<string> items = [];
        foreach (string? developer in developers)
        {
            if (string.IsNullOrWhiteSpace(developer)) continue;
            var trimmed = developer.Trim();
            if (trimmed.Length > 0 && trimmed != Galgame.DefaultString)
                items.Add(trimmed);
        }

        return items.Count > 0 ? string.Join(",", items) : Galgame.DefaultString;
    }

    internal static bool ContainsSeparator(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Normalize(NormalizationForm.FormKC).IndexOfAny(Separators) >= 0;

    private static IReadOnlyDictionary<char, IReadOnlyList<KnownDeveloperName>> BuildSeparatorKnownNames()
    {
        Dictionary<char, List<KnownDeveloperName>> buckets = new();
        foreach (KeyValuePair<string, Producer?> item in ProducerDataHelper.NormalizedNames)
        {
            // 仅内部含分隔符的公司名才可能被 IndexOfAny 错误拆分，其余名称可切分后直接 O(1) 查表。
            if (item.Key.IndexOfAny(Separators) < 0) continue;

            var keyChar = char.ToUpperInvariant(item.Key[0]);
            if (!buckets.TryGetValue(keyChar, out List<KnownDeveloperName>? bucket))
            {
                bucket = [];
                buckets[keyChar] = bucket;
            }
            bucket.Add(new KnownDeveloperName(item.Key, item.Value));
        }

        return buckets.ToDictionary(
            pair => pair.Key,
            pair => (IReadOnlyList<KnownDeveloperName>)pair.Value
                .OrderByDescending(item => item.NormalizedName.Length)
                .ToList());
    }

    private static (string Normalized, int[] OrigStarts, int[] OrigEnds) NormalizeWithOriginalBounds(string value)
    {
        StringBuilder normalized = new(value.Length);
        List<int> origStarts = new(value.Length);
        List<int> origEnds = new(value.Length);
        var index = 0;
        while (index < value.Length)
        {
            var elemLength = StringInfo.GetNextTextElementLength(value, index);
            var origEnd = index + elemLength;
            var normElem = value.Substring(index, elemLength).Normalize(NormalizationForm.FormKC);
            normalized.Append(normElem);
            for (var i = 0; i < normElem.Length; i++)
            {
                origStarts.Add(index);
                origEnds.Add(origEnd);
            }
            index = origEnd;
        }

        return (normalized.ToString(), origStarts.ToArray(), origEnds.ToArray());
    }

    private static string SliceOriginal(string value, int[] origStarts, int[] origEnds, int normStart, int normEnd)
    {
        if (normStart >= normEnd || normStart >= origStarts.Length) return string.Empty;
        var origStart = origStarts[normStart];
        var origEnd = origEnds[Math.Min(normEnd, origEnds.Length) - 1];
        return value[origStart..origEnd];
    }

    private static KnownDeveloperName? FindSeparatorNameAt(string value, int index)
    {
        if (!SeparatorKnownNames.Value.TryGetValue(char.ToUpperInvariant(value[index]),
                out IReadOnlyList<KnownDeveloperName>? candidates))
            return null;

        foreach (KnownDeveloperName candidate in candidates)
        {
            if (candidate.NormalizedName.Length > value.Length - index) continue;
            if (string.Compare(value, index, candidate.NormalizedName, 0, candidate.NormalizedName.Length,
                    StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            var end = index + candidate.NormalizedName.Length;
            var boundary = end;
            while (boundary < value.Length && char.IsWhiteSpace(value[boundary]))
                boundary++;
            if (boundary < value.Length && !IsSeparator(value[boundary]))
                continue;

            return candidate;
        }

        return null;
    }

    private static int SkipSeparatorsAndWhitespace(string value, int index)
    {
        while (index < value.Length && (IsSeparator(value[index]) || char.IsWhiteSpace(value[index])))
            index++;
        return index;
    }

    private static bool IsSeparator(char value) => value is ',' or '，' or '、';

    private sealed record KnownDeveloperName(string NormalizedName, Producer? Producer);
}
