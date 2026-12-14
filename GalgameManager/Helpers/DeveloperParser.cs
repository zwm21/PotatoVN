using System.Text;
using GalgameManager.Models;

namespace GalgameManager.Helpers;

public static class DeveloperParser
{
    private static readonly char[] Separators = [',', '，', '、'];
    private static IReadOnlyList<KnownDeveloperName>? _knownNames;

    public static IReadOnlyList<string> Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() == Galgame.DefaultString)
            return [];

        Producer? wholeProducer = ProducerDataHelper.FindUniqueByName(value);
        if (wholeProducer is not null)
            return [wholeProducer.Name];

        EnsureKnownNames();
        string normalizedValue = value.Normalize(NormalizationForm.FormKC);
        bool useNormalizedValue = normalizedValue.Length == value.Length;
        string matchingValue = useNormalizedValue ? normalizedValue : value;
        List<string> result = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        while (index < value.Length)
        {
            index = SkipSeparatorsAndWhitespace(value, index);
            if (index >= value.Length) break;

            KnownDeveloperName? match = FindKnownNameAt(matchingValue, index);
            if (match is not null)
            {
                string name = match.Producer?.Name ?? value.Substring(index, match.NormalizedName.Length);
                Add(name);
                index += match.NormalizedName.Length;
                continue;
            }

            int next = matchingValue.IndexOfAny(Separators, index);
            if (next < 0) next = matchingValue.Length;
            string source = useNormalizedValue ? value : matchingValue;
            string segment = source[index..next].Trim();
            if (segment.Length > 0)
                Add(ProducerDataHelper.FindUniqueByName(segment)?.Name ?? segment);
            index = next;
        }

        return result;

        void Add(string name)
        {
            string trimmed = name.Trim();
            if (trimmed.Length > 0 && seen.Add(trimmed))
                result.Add(trimmed);
        }
    }

    private static void EnsureKnownNames()
    {
        if (_knownNames is not null) return;

        Dictionary<string, Producer?> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (Producer producer in ProducerDataHelper.Producers)
        {
            foreach (string name in producer.Names)
            {
                string normalized = name.Trim().Normalize(NormalizationForm.FormKC);
                if (normalized.Length == 0) continue;

                if (names.TryGetValue(normalized, out Producer? existing))
                {
                    if (existing is not null && existing.Id != producer.Id)
                        names[normalized] = null;
                }
                else
                {
                    names[normalized] = producer;
                }
            }
        }

        _knownNames = names
            .Select(item => new KnownDeveloperName(item.Key, item.Value))
            .OrderByDescending(item => item.NormalizedName.Length)
            .ToList();
    }

    private static KnownDeveloperName? FindKnownNameAt(string value, int index)
    {
        foreach (KnownDeveloperName candidate in _knownNames!)
        {
            if (candidate.NormalizedName.Length > value.Length - index) continue;
            if (string.Compare(value, index, candidate.NormalizedName, 0, candidate.NormalizedName.Length,
                    StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            int end = index + candidate.NormalizedName.Length;
            int boundary = end;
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
