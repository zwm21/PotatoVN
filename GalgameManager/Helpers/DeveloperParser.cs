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
        List<string> result = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        int index = 0;
        while (index < value.Length)
        {
            index = SkipSeparatorsAndWhitespace(value, index);
            if (index >= value.Length) break;

            KnownDeveloperName? match = FindKnownNameAt(value, index);
            if (match is not null)
            {
                string name = match.Producer?.Name ?? value.Substring(index, match.Name.Length);
                Add(name);
                index += match.Name.Length;
                continue;
            }

            int next = value.IndexOfAny(Separators, index);
            if (next < 0) next = value.Length;
            string segment = value[index..next].Trim();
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

        Dictionary<string, (string Name, Producer? Producer)> names = new(StringComparer.OrdinalIgnoreCase);
        foreach (Producer producer in ProducerDataHelper.Producers)
        {
            foreach (string name in producer.Names)
            {
                string normalized = name.Trim().Normalize(NormalizationForm.FormKC);
                if (normalized.Length == 0) continue;

                if (names.TryGetValue(normalized, out (string Name, Producer? Producer) existing))
                {
                    if (existing.Producer is not null && existing.Producer.Id != producer.Id)
                        names[normalized] = (existing.Name, null);
                }
                else
                {
                    names[normalized] = (name.Trim(), producer);
                }
            }
        }

        _knownNames = names.Values
            .Select(item => new KnownDeveloperName(item.Name, item.Producer))
            .OrderByDescending(item => item.Name.Length)
            .ToList();
    }

    private static KnownDeveloperName? FindKnownNameAt(string value, int index)
    {
        foreach (KnownDeveloperName candidate in _knownNames!)
        {
            if (candidate.Name.Length > value.Length - index) continue;
            if (string.Compare(value, index, candidate.Name, 0, candidate.Name.Length,
                    StringComparison.OrdinalIgnoreCase) != 0)
                continue;

            int end = index + candidate.Name.Length;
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

    private sealed record KnownDeveloperName(string Name, Producer? Producer);
}
