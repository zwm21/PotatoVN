using System.Text;
using GalgameManager.Helpers;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Helpers;

public static class ProducerDataHelper
{
    private const string ProducerFile = @"Assets\Data\producers.json.gz";
    private static bool _isInit = false;
    private static List<Producer> _producers = new ();

    private static void Init()
    {
        // 数据文件不在就跳过（与旧的 File.Exists 短路一致）；GzipJsonFile.Parse 负责解压
        JToken? json = GzipJsonFile.Parse(ProducerFile);
        if (json is null) return;

        List<JToken>? producersJson = json.ToObject<List<JToken>>();
        producersJson!.ForEach(dev =>
        {
            if (!string.IsNullOrEmpty(dev["name"]!.ToString()))
            {
                List<string> aliases = (ReadString(dev, "alias") ?? string.Empty)
                    .Split('\n')
                    .Select(alias => alias.Trim())
                    .Where(alias => alias.Length > 0 && !IsNullLiteral(alias))
                    .ToList();
                _producers.Add(new Producer(
                    dev["id"]!.ToString(),
                    dev["name"]!.ToString(),
                    ReadString(dev, "latin") ?? string.Empty,
                    aliases,
                    ReadString(dev, "website") ?? string.Empty,
                    ReadString(dev, "description") ?? string.Empty
                ));
            }
        });
        _isInit = true;
    }

    public static List<Producer> Producers
    {
        get
        {
            if (!_isInit) Init();
            return _producers;
        }
    }

    public static Producer? FindUniqueByName(string? name)
    {
        string? normalizedName = NormalizeName(name);
        if (normalizedName is null) return null;

        Producer? result = null;
        foreach (Producer producer in Producers)
        {
            bool matched = false;
            foreach (string producerName in producer.Names)
            {
                if (string.Equals(NormalizeName(producerName), normalizedName, StringComparison.OrdinalIgnoreCase))
                {
                    matched = true;
                    break;
                }
            }

            if (!matched) continue;
            if (result is not null && !string.Equals(result.Id, producer.Id, StringComparison.Ordinal))
                return null;
            result = producer;
        }

        return result;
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
        string normalized = value.Trim().Normalize(NormalizationForm.FormKC);
        return IsNullLiteral(normalized) ? null : normalized;
    }

    private static bool IsNullLiteral(string value) =>
        string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);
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
