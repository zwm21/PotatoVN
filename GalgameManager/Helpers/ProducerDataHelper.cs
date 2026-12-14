using System.Text;
using GalgameManager.Helpers;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Helpers;

public static class ProducerDataHelper
{
    private const string ProducerFile = @"Assets\Data\producers.json.gz";
    private static readonly Lazy<ProducerIndex> Index =
        new(LoadIndex, LazyThreadSafetyMode.ExecutionAndPublication);

    public static List<Producer> Producers => Index.Value.Producers;

    internal static IReadOnlyDictionary<string, Producer?> NormalizedNames => Index.Value.ByNormalizedName;

    public static Producer? FindUniqueByName(string? name) =>
        NormalizeName(name) is { } normalized ? Index.Value.ByNormalizedName.GetValueOrDefault(normalized) : null;

    private static ProducerIndex LoadIndex()
    {
        List<Producer> producers = [];
        Dictionary<string, Producer?> byNormalizedName = new(StringComparer.OrdinalIgnoreCase);

        // 数据文件不在就跳过（与旧的 File.Exists 短路一致）；GzipJsonFile.Parse 负责解压
        JToken? json = GzipJsonFile.Parse(ProducerFile);
        if (json is null)
            return new ProducerIndex(producers, byNormalizedName);

        List<JToken>? producersJson = json.ToObject<List<JToken>>();
        producersJson!.ForEach(dev =>
        {
            if (string.IsNullOrEmpty(dev["name"]!.ToString())) return;

            List<string> aliases = (ReadString(dev, "alias") ?? string.Empty)
                .Split('\n')
                .Select(alias => alias.Trim())
                .Where(alias => alias.Length > 0 && !IsNullLiteral(alias))
                .ToList();
            Producer producer = new(
                dev["id"]!.ToString(),
                dev["name"]!.ToString(),
                ReadString(dev, "latin") ?? string.Empty,
                aliases,
                ReadString(dev, "website") ?? string.Empty,
                ReadString(dev, "description") ?? string.Empty
            );
            producers.Add(producer);

            foreach (string producerName in producer.Names)
            {
                string? normalized = NormalizeName(producerName);
                if (normalized is null) continue;

                if (byNormalizedName.TryGetValue(normalized, out Producer? existing))
                {
                    if (existing is not null && !string.Equals(existing.Id, producer.Id, StringComparison.Ordinal))
                        byNormalizedName[normalized] = null;
                }
                else
                {
                    byNormalizedName[normalized] = producer;
                }
            }
        });

        return new ProducerIndex(producers, byNormalizedName);
    }

    private static string? ReadString(JToken token, string property)
    {
        string? value = token[property]?.ToString();
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return IsNullLiteral(value) ? null : value;
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().Normalize(NormalizationForm.FormKC);
        return IsNullLiteral(normalized) ? null : normalized;
    }

    private static bool IsNullLiteral(string value) =>
        string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);

    private sealed record ProducerIndex(List<Producer> Producers, Dictionary<string, Producer?> ByNormalizedName);
}

public class Producer
{
    /// <summary>
    /// Id: string, start with p
    /// eg: p123
    /// </summary>
    public string Id;
    public string Name;
    public string Latin;
    public List<string> Alias;
    public List<string> Names;
    public string Website;
    public string Description;

    public Producer(string id, string name, string latin, List<string> alias)
        : this(id, name, latin, alias, string.Empty, string.Empty)
    {
    }

    public Producer(string id, string name, string latin, List<string> alias, string website, string description)
    {
        Id = id;
        Name = name;
        Latin = latin;
        Alias = alias;
        Website = website;
        Description = description;
        Names = new List<string>();
        if (!string.IsNullOrEmpty(name)) Names.Add(name);
        if (!string.IsNullOrEmpty(latin) && !IsNullLiteral(latin)) Names.Add(latin);
        Names.AddRange(Alias.Where(alias => !string.IsNullOrEmpty(alias) && !IsNullLiteral(alias)));
    }

    public Producer(string name)
    {
        Id = string.Empty;
        Name = name;
        Latin = string.Empty;
        Alias = new List<string>();
        Website = string.Empty;
        Description = string.Empty;
        Names = new List<string> {name};
    }

    private static bool IsNullLiteral(string value) =>
        string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);
}
