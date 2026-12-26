using System.Globalization;
using System.Text.Json;

namespace GalgameManager.Helpers.Phrase;

internal readonly record struct VndbTagEntry(string Name, string Category);

internal static class VndbTagDbLoader
{
    private const string TagDbFile = @"Assets\Data\vndb-tags-latest.json.gz";
    // 标签翻译文件来源: https://greasyfork.org/zh-CN/scripts/445990-vndbtranslatorlib
    // 作者: rui li 2
    // 协议: MIT
    private const string TagTranslationFile = @"Assets\Data\vndb-tags-translation.json.gz";

    /// <summary>
    /// 流式加载 VNDB 标签库；返回 null 表示标签库文件不存在（调用方保留原状态）。
    /// </summary>
    internal static Dictionary<int, VndbTagEntry>? Load(bool translate)
    {
        Dictionary<int, VndbTagEntry> tagDb = new();
        TagDbTokenHandler tagHandler = new(tagDb);
        if (!GzipJsonFile.ReadTokens(TagDbFile, tagHandler)) return null;
        if (!translate) return tagDb;

        Dictionary<string, string> translations = new(StringComparer.Ordinal);
        TranslationTokenHandler translationHandler = new(translations);
        if (!GzipJsonFile.ReadTokens(TagTranslationFile, translationHandler)) return tagDb;

        try
        {
            foreach (int id in tagDb.Keys.ToArray())
            {
                VndbTagEntry entry = tagDb[id];
                if (translations.TryGetValue(entry.Name, out string? translated))
                    tagDb[id] = entry with { Name = translated };
            }
        }
        catch (Exception)
        {
            // 翻译过程中出错，但不影响基本功能
        }

        return tagDb;
    }

    private sealed class TagDbTokenHandler : IGzipJsonTokenHandler
    {
        private readonly Dictionary<int, VndbTagEntry> _tagDb;
        private int _depth;
        private string? _property;
        private string? _id;
        private string? _name;
        private string? _cat;

        public TagDbTokenHandler(Dictionary<int, VndbTagEntry> tagDb)
        {
            _tagDb = tagDb;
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
                        _id = _name = _cat = null;
                        _property = null;
                    }
                    break;
                case JsonTokenType.EndObject:
                    if (_depth == 2) AddTag();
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
                            case "cat": _cat = value; break;
                        }
                        _property = null;
                    }
                    break;
            }
        }

        public void OnCompleted()
        {
        }

        private void AddTag()
        {
            if (_id is null) return;
            _tagDb.Add(int.Parse(_id, CultureInfo.InvariantCulture),
                new VndbTagEntry(_name ?? string.Empty, _cat ?? string.Empty));
        }
    }

    private sealed class TranslationTokenHandler : IGzipJsonTokenHandler
    {
        private readonly Dictionary<string, string> _translations;
        private string? _key;

        public TranslationTokenHandler(Dictionary<string, string> translations)
        {
            _translations = translations;
        }

        public void OnToken(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    _key = reader.GetString();
                    break;
                case JsonTokenType.String:
                case JsonTokenType.Number:
                case JsonTokenType.True:
                case JsonTokenType.False:
                case JsonTokenType.Null:
                    if (_key is not null)
                    {
                        _translations[_key] = ReadPrimitive(ref reader) ?? string.Empty;
                        _key = null;
                    }
                    break;
                case JsonTokenType.StartObject:
                case JsonTokenType.StartArray:
                    _key = null;
                    break;
            }
        }

        public void OnCompleted()
        {
        }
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
}
