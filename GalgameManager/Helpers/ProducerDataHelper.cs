using System.Globalization;
using System.Text;
using System.Text.Json;
using GalgameManager.Helpers;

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

    private static ProducerIndex LoadIndex() => LoadFromPath(ProducerFile);

    internal static ProducerIndex LoadFromPath(string path)
    {
        List<Producer> producers = [];
        Dictionary<string, Producer?> byNormalizedName = new(StringComparer.OrdinalIgnoreCase);
        ProducerTokenHandler handler = new(producers, byNormalizedName);
        GzipJsonFile.ReadTokens(path, handler);
        return new ProducerIndex(producers, byNormalizedName);
    }

    private static string? ReadString(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return IsNullLiteral(value) ? null : value;
    }

    private static string? ReadPrimitive(ref Utf8JsonReader reader)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return reader.GetString();
            case JsonTokenType.Number:
                if (reader.TryGetInt64(out long integer))
                    return integer.ToString(CultureInfo.InvariantCulture);
                if (reader.TryGetDecimal(out decimal dec))
                    return dec.ToString(CultureInfo.InvariantCulture);
                return reader.GetDouble().ToString(CultureInfo.InvariantCulture);
            case JsonTokenType.True:
                return bool.TrueString;
            case JsonTokenType.False:
                return bool.FalseString;
            case JsonTokenType.Null:
                return string.Empty;
            default:
                return null;
        }
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().Normalize(NormalizationForm.FormKC);
        return IsNullLiteral(normalized) ? null : normalized;
    }

    private static bool IsNullLiteral(string value) =>
        string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);

    internal sealed record ProducerIndex(List<Producer> Producers, Dictionary<string, Producer?> ByNormalizedName);

    private sealed class ProducerTokenHandler : IGzipJsonTokenHandler
    {
        private readonly List<Producer> _producers;
        private readonly Dictionary<string, Producer?> _byNormalizedName;
        private int _depth;
        private string? _property;
        private string? _id;
        private string? _name;
        private string? _latin;
        private string? _alias;
        private string? _website;
        private string? _description;

        public ProducerTokenHandler(List<Producer> producers, Dictionary<string, Producer?> byNormalizedName)
        {
            _producers = producers;
            _byNormalizedName = byNormalizedName;
        }

        public void OnToken(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.StartObject:
                    if (_depth == 2) _property = null;
                    _depth++;
                    if (_depth == 2)
                    {
                        _id = _name = _latin = _alias = _website = _description = null;
                        _property = null;
                    }
                    break;
                case JsonTokenType.EndObject:
                    if (_depth == 2) AddProducer();
                    _depth--;
                    break;
                case JsonTokenType.StartArray:
                    if (_depth == 2) _property = null;
                    _depth++;
                    break;
                case JsonTokenType.EndArray:
                    _depth--;
                    break;
                case JsonTokenType.PropertyName:
                    if (_depth == 2) _property = reader.GetString();
                    break;
                case JsonTokenType.String:
                case JsonTokenType.Number:
                case JsonTokenType.True:
                case JsonTokenType.False:
                case JsonTokenType.Null:
                    if (_depth == 2 && _property is not null)
                    {
                        string? value = ReadPrimitive(ref reader);
                        switch (_property)
                        {
                            case "id": _id = value; break;
                            case "name": _name = value; break;
                            case "latin": _latin = value; break;
                            case "alias": _alias = value; break;
                            case "website": _website = value; break;
                            case "description": _description = value; break;
                        }
                        _property = null;
                    }
                    break;
            }
        }

        public void OnCompleted()
        {
        }

        private void AddProducer()
        {
            if (string.IsNullOrEmpty(_name)) return;

            List<string> aliases = (ReadString(_alias) ?? string.Empty)
                .Split('\n')
                .Select(alias => alias.Trim())
                .Where(alias => alias.Length > 0 && !IsNullLiteral(alias))
                .ToList();
            Producer producer = new(
                _id ?? string.Empty,
                _name,
                ReadString(_latin) ?? string.Empty,
                aliases,
                ReadString(_website) ?? string.Empty,
                ReadString(_description) ?? string.Empty
            );
            _producers.Add(producer);

            foreach (string producerName in producer.Names)
            {
                string? normalized = NormalizeName(producerName);
                if (normalized is null) continue;

                if (_byNormalizedName.TryGetValue(normalized, out Producer? existing))
                {
                    if (existing is not null && !string.Equals(existing.Id, producer.Id, StringComparison.Ordinal))
                        _byNormalizedName[normalized] = null;
                }
                else
                {
                    _byNormalizedName[normalized] = producer;
                }
            }
        }
    }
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
