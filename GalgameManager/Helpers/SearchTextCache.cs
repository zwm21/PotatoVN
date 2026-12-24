using System.Globalization;
using TinyPinyin;

namespace GalgameManager.Helpers;

internal sealed class SearchTextCache
{
    public const int Capacity = 16_384;

    private static readonly ulong PinyinOutputMask = BuildPinyinOutputMask();

    private static readonly string?[] PinyinByChar = new string?[char.MaxValue + 1];

    private readonly object _lock = new();
    private long _queryGeneration;
    private long _cacheGeneration;
    private LruCache<(string Value, string Culture), TextVariants> _cache = new(Capacity);

    private SearchTextCache()
    {
    }

    public static SearchTextCache Instance { get; } = new();

    public long Generation
    {
        get
        {
            lock (_lock)
                return _cacheGeneration;
        }
    }

    public int Count
    {
        get
        {
            lock (_lock)
                return _cache.Count;
        }
    }

    public string GetContainNormalized(string value)
    {
        lock (_lock)
            return GetLocked(value).ContainNormalized;
    }

    public string GetCompareNormalized(string value)
    {
        lock (_lock)
            return GetLocked(value).CompareNormalized;
    }

    public TextVariants[] GetEntries(IReadOnlyList<string> values)
    {
        lock (_lock)
        {
            TextVariants[] entries = new TextVariants[values.Count];
            for (var i = 0; i < values.Count; i++)
                entries[i] = GetLocked(values[i]);
            return entries;
        }
    }

    public SearchQuery CreateQuery(string target)
    {
        lock (_lock)
            return CreateQueryLocked(target);
    }

    public bool Contains(string self, string target)
    {
        lock (_lock)
        {
            SearchQuery query = CreateQueryLocked(target);
            return ContainsLocked(self, query, out _);
        }
    }

    public bool Contains(string self, SearchQuery query)
    {
        lock (_lock)
            return ContainsLocked(self, query, out _);
    }

    /// <summary>
    /// 编译一次查询并在返回的作用域内持有缓存锁，避免逐字段进出锁；调用方必须在 try/finally 中释放。
    /// </summary>
    public CompiledQuery CompileQuery(string target)
    {
        Monitor.Enter(_lock);
        try
        {
            SearchQuery query = CreateQueryLocked(target);
            return new CompiledQuery(this, query, CultureInfo.CurrentCulture.Name);
        }
        catch
        {
            Monitor.Exit(_lock);
            throw;
        }
    }

    private void ReleaseCompiledQuery() => Monitor.Exit(_lock);

    private bool ContainsCompiledLocked(string self, SearchQuery query, string cultureName)
    {
        var key = (self, cultureName);
        if (!_cache.TryGetNoTouch(key, out TextVariants? variants))
        {
            variants = new TextVariants(self);
            _cache.Add(key, variants);
        }
        return ContainsLocked(variants, query);
    }

    public List<KeyedText> FilterKeyed(IEnumerable<string?> values, string target)
    {
        lock (_lock)
        {
            SearchQuery query = CreateQueryLocked(target);
            long generation = ++_queryGeneration;
            List<KeyedText> matches = [];
            if (query.IsEmpty)
            {
                Dictionary<string, TextVariants> variantsByValue = new(StringComparer.Ordinal);
                foreach (string? value in values)
                {
                    if (value is null) continue;
                    if (!variantsByValue.TryGetValue(value, out TextVariants? variants))
                    {
                        variants = GetLocked(value);
                        variantsByValue.Add(value, variants);
                    }
                    matches.Add(new KeyedText(value, variants.CompareNormalized));
                }
                return matches;
            }

            foreach (string? value in values)
            {
                if (value is null) continue;
                TextVariants variants = GetLockedForBatch(value, generation);
                if (variants.QueryGeneration != generation)
                {
                    variants.QueryGeneration = generation;
                    variants.QueryMatched = ContainsLocked(variants, query);
                }
                if (variants.QueryMatched)
                    matches.Add(new KeyedText(value, variants.CompareNormalized));
            }
            return matches;
        }
    }

    public List<KeyedText> FilterKeyed(IReadOnlyList<string> uniqueValues, IReadOnlyList<int> occurrenceIds,
        string target)
    {
        lock (_lock)
            return FilterKeyed(GetEntries(uniqueValues), occurrenceIds, target);
    }

    public List<KeyedText> FilterKeyed(TextVariants[] entries, IReadOnlyList<int> occurrenceIds, string target)
    {
        lock (_lock)
        {
            SearchQuery query = CreateQueryLocked(target);
            long generation = ++_queryGeneration;
            for (var i = 0; i < entries.Length; i++)
            {
                TextVariants entry = entries[i];
                if (entry.QueryGeneration != generation)
                {
                    entry.QueryGeneration = generation;
                    entry.QueryMatched = query.IsEmpty || ContainsLocked(entry, query);
                }
                entry.QueryEmitted = false;
            }

            Dictionary<string, int> keyCounts = new(StringComparer.Ordinal);
            foreach (TextVariants entry in entries)
            {
                if (!entry.QueryMatched) continue;
                string key = entry.CompareNormalized;
                keyCounts.TryGetValue(key, out int count);
                keyCounts[key] = count + 1;
            }

            bool hasKeyCollisions = false;
            foreach (int count in keyCounts.Values)
            {
                if (count <= 1) continue;
                hasKeyCollisions = true;
                break;
            }

            List<KeyedText> matches = [];
            foreach (int id in occurrenceIds)
            {
                TextVariants entry = entries[id];
                if (!entry.QueryMatched) continue;
                string key = entry.CompareNormalized;
                if (!hasKeyCollisions)
                {
                    if (entry.QueryEmitted) continue;
                    entry.QueryEmitted = true;
                }
                matches.Add(new KeyedText(entry.Value, key));
            }
            return matches;
        }
    }

    public List<string> FilterValues(IEnumerable<string?> values, string target)
    {
        lock (_lock)
            return FilterValuesLocked(values, CreateQueryLocked(target));
    }

    public List<string> FilterValues(IEnumerable<string?> values, SearchQuery query)
    {
        lock (_lock)
            return FilterValuesLocked(values, query);
    }

    private List<string> FilterValuesLocked(IEnumerable<string?> values, SearchQuery query)
    {
        List<string> matches = [];
        if (query.IsEmpty)
        {
            foreach (string? value in values)
            {
                if (value is not null) matches.Add(value);
            }
            return matches;
        }

        long generation = ++_queryGeneration;
        foreach (string? value in values)
        {
            if (value is null) continue;
            TextVariants variants = GetLocked(value);
            if (variants.QueryGeneration != generation)
            {
                variants.QueryGeneration = generation;
                variants.QueryMatched = ContainsLocked(variants, query);
            }
            if (variants.QueryMatched) matches.Add(value);
        }
        return matches;
    }

    public static bool IsFullyAscii(string value)
    {
        foreach (char character in value)
        {
            if (character > 127) return false;
        }
        return true;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _cacheGeneration++;
            Array.Clear(PinyinByChar);
            _cache = new LruCache<(string Value, string Culture), TextVariants>(Capacity);
        }
    }

    private SearchQuery CreateQueryLocked(string target)
    {
        TextVariants variants = GetLocked(target);
        return new SearchQuery(variants.ContainNormalized, variants.ContainMask,
            variants.ContainNormalized.Length == 0, variants.IsFullyAscii);
    }

    private bool ContainsLocked(string self, SearchQuery query, out TextVariants variants)
    {
        variants = GetLocked(self);
        return ContainsLocked(variants, query);
    }

    private static bool ContainsLocked(TextVariants variants, SearchQuery query)
    {
        if (query.IsEmpty) return true;

        if ((variants.ContainMask & query.Mask) == query.Mask &&
            variants.ContainNormalized.Contains(query.Normalized, StringComparison.Ordinal))
            return true;
        if (!query.IsFullyAscii) return false;

        if (query.Length <= variants.ContainNormalized.Length &&
            (variants.InitialsPotentialMask & query.Mask) == query.Mask &&
            variants.TryGetInitials(out string? initials) &&
            initials is not null &&
            (variants.InitialsMask & query.Mask) == query.Mask &&
            initials.Contains(query.Normalized, StringComparison.Ordinal))
            return true;

        if (query.Length <= variants.PinyinMaxLength &&
            (variants.PinyinPotentialMask & query.Mask) == query.Mask &&
            variants.TryGetPinyin(out string? pinyin) &&
            pinyin is not null &&
            (variants.PinyinMask & query.Mask) == query.Mask &&
            pinyin.Contains(query.Normalized, StringComparison.Ordinal))
            return true;

        if (query.Length <= variants.RomajiMaxLength &&
            (variants.RomajiPotentialMask & query.Mask) == query.Mask &&
            variants.TryGetRomaji(out string? romaji) &&
            romaji is not null &&
            (variants.RomajiMask & query.Mask) == query.Mask &&
            romaji.Contains(query.Normalized, StringComparison.Ordinal))
            return true;

        return false;
    }

    private TextVariants GetLocked(string value)
    {
        var key = (value, CultureInfo.CurrentCulture.Name);
        if (_cache.TryGet(key, out TextVariants? variants)) return variants;
        variants = new TextVariants(value);
        _cache.Add(key, variants);
        return variants;
    }

    private TextVariants GetLockedForBatch(string value, long generation)
    {
        var key = (value, CultureInfo.CurrentCulture.Name);
        if (_cache.TryGetNoTouch(key, out TextVariants? variants))
        {
            if (variants.QueryGeneration != generation) _cache.Touch(key);
            return variants;
        }
        variants = new TextVariants(value);
        _cache.Add(key, variants);
        return variants;
    }

    private static ulong BuildPinyinOutputMask()
    {
        ulong mask = 0;
        for (var character = 'a'; character <= 'z'; character++)
            mask |= CharacterMask(character);
        return mask | CharacterMask('^');
    }

    private static ulong CharacterMask(char character) => 1UL << (character & 63);

    private static ulong CreateMask(string value)
    {
        ulong mask = 0;
        foreach (char character in value)
            mask |= CharacterMask(character);
        return mask;
    }

    private static bool IsPinyinCandidate(char character) =>
        character == '\u3007' || character is >= '\u4E00' and <= '\u9FA5' || char.IsSurrogate(character);

    private static bool IsRomajiCandidate(char character) =>
        character is >= '\u3000' and <= '\u30FF' or >= '\u31F0' and <= '\u31FF' or >= '\uFF00' and <= '\uFFEF' ||
        char.IsSurrogate(character);

    internal sealed class TextVariants
    {
        private readonly string _value;
        private string? _compareNormalized;
        private bool _metadataInitialized;
        private ulong _containMask;
        private bool _isFullyAscii;
        private int _pinyinMaxLength;
        private int _romajiMaxLength;
        private ulong _initialsPotentialMask;
        private ulong _pinyinPotentialMask;
        private ulong _romajiPotentialMask;
        private bool _initialsInitialized;
        private bool _pinyinInitialized;
        private bool _romajiInitialized;
        private string? _initials;
        private string? _pinyin;
        private string? _romaji;
        private ulong _initialsMask;
        private ulong _pinyinMask;
        private ulong _romajiMask;

        public TextVariants(string value)
        {
            _value = value;
            string lower = value.ToLower();
            ContainNormalized = lower.Replace(" ", string.Empty);
        }

        private void EnsureMetadata()
        {
            if (_metadataInitialized) return;
            _metadataInitialized = true;

            ulong containMask = 0;
            var fullyAscii = true;
            var pinyinCharacters = 0;
            var mayContainPinyin = false;
            var mayContainRomaji = false;
            foreach (char character in ContainNormalized)
            {
                containMask |= CharacterMask(character);
                if (character > 127) fullyAscii = false;
                if (IsPinyinCandidate(character))
                {
                    mayContainPinyin = true;
                    pinyinCharacters++;
                }
                if (IsRomajiCandidate(character)) mayContainRomaji = true;
            }
            _containMask = containMask;
            _isFullyAscii = fullyAscii;
            _pinyinMaxLength = ContainNormalized.Length + pinyinCharacters * 5;
            _romajiMaxLength = mayContainRomaji ? ContainNormalized.Length * 4 : ContainNormalized.Length;
            _initialsPotentialMask = containMask;
            _pinyinPotentialMask = containMask;
            if (mayContainPinyin)
            {
                _initialsPotentialMask |= PinyinOutputMask;
                _pinyinPotentialMask |= PinyinOutputMask;
            }
            _romajiPotentialMask = mayContainRomaji ? ulong.MaxValue : containMask;
        }

        public string ContainNormalized { get; }
        public string Value => _value;
        public string CompareNormalized => _compareNormalized ??= _value.ToLower().Replace("_", string.Empty)
            .Replace(" ", string.Empty)
            .Replace("-", string.Empty);
        public ulong ContainMask
        {
            get
            {
                EnsureMetadata();
                return _containMask;
            }
        }
        public bool IsFullyAscii
        {
            get
            {
                EnsureMetadata();
                return _isFullyAscii;
            }
        }
        public int PinyinMaxLength
        {
            get
            {
                EnsureMetadata();
                return _pinyinMaxLength;
            }
        }
        public int RomajiMaxLength
        {
            get
            {
                EnsureMetadata();
                return _romajiMaxLength;
            }
        }
        public ulong InitialsPotentialMask
        {
            get
            {
                EnsureMetadata();
                return _initialsPotentialMask;
            }
        }
        public ulong PinyinPotentialMask
        {
            get
            {
                EnsureMetadata();
                return _pinyinPotentialMask;
            }
        }
        public ulong RomajiPotentialMask
        {
            get
            {
                EnsureMetadata();
                return _romajiPotentialMask;
            }
        }
        public ulong InitialsMask => _initialsMask;
        public ulong PinyinMask => _pinyinMask;
        public ulong RomajiMask => _romajiMask;
        public long QueryGeneration { get; set; }
        public bool QueryMatched { get; set; }
        public bool QueryEmitted { get; set; }

        public bool TryGetInitials(out string? initials)
        {
            if (!_initialsInitialized)
            {
                _initialsInitialized = true;
                if (InitialsPotentialMask != ContainMask || PinyinMaxLength != ContainNormalized.Length)
                {
                    try
                    {
                        _initials = BuildInitials();
                        _initialsMask = CreateMask(_initials);
                    }
                    catch (Exception)
                    {
                        _initials = null;
                    }
                }
            }
            initials = _initials;
            return initials is not null;
        }

        public bool TryGetPinyin(out string? pinyin)
        {
            if (!_pinyinInitialized)
            {
                _pinyinInitialized = true;
                if (PinyinMaxLength != ContainNormalized.Length)
                {
                    try
                    {
                        _pinyin = BuildPinyin();
                        _pinyinMask = CreateMask(_pinyin);
                    }
                    catch (Exception)
                    {
                        _pinyin = null;
                    }
                }
            }
            pinyin = _pinyin;
            return pinyin is not null;
        }

        public bool TryGetRomaji(out string? romaji)
        {
            if (!_romajiInitialized)
            {
                _romajiInitialized = true;
                if (RomajiPotentialMask == ulong.MaxValue)
                {
                    try
                    {
                        _romaji = WanaKanaShaapu.WanaKana.ToRomaji(ContainNormalized).ToLower();
                        _romajiMask = CreateMask(_romaji);
                    }
                    catch (Exception)
                    {
                        _romaji = null;
                    }
                }
            }
            romaji = _romaji;
            return romaji is not null;
        }

        private string BuildInitials()
        {
            int length = 0;
            foreach (char character in ContainNormalized)
            {
                string? pinyin = GetCachedPinyin(character);
                if (pinyin is null || pinyin.Length > 0) length++;
            }

            return string.Create(length, (Cache: this, Value: ContainNormalized),
                static (span, state) =>
                {
                    var offset = 0;
                    foreach (char character in state.Value)
                    {
                        string? pinyin = state.Cache.GetCachedPinyin(character);
                        if (pinyin is null)
                            span[offset++] = character;
                        else if (pinyin.Length > 0)
                            span[offset++] = pinyin[0];
                    }
                });
        }

        private string BuildPinyin()
        {
            int length = 0;
            foreach (char character in ContainNormalized)
                length += GetCachedPinyin(character)?.Length ?? 1;

            return string.Create(length, (Cache: this, Value: ContainNormalized),
                static (span, state) =>
                {
                    var offset = 0;
                    foreach (char character in state.Value)
                    {
                        string? pinyin = state.Cache.GetCachedPinyin(character);
                        if (pinyin is null)
                        {
                            span[offset++] = character;
                        }
                        else
                        {
                            pinyin.AsSpan().CopyTo(span[offset..]);
                            offset += pinyin.Length;
                        }
                    }
                });
        }

        private string? GetCachedPinyin(char character)
        {
            if (!IsPinyinCandidate(character)) return null;
            string? pinyin = Volatile.Read(ref PinyinByChar[character]);
            if (pinyin is null)
            {
                pinyin = PinyinHelper.GetPinyin(character).ToLowerInvariant();
                Volatile.Write(ref PinyinByChar[character], pinyin);
            }
            return pinyin;
        }
    }

    internal readonly record struct SearchQuery(string Normalized, ulong Mask, bool IsEmpty,
        bool IsFullyAscii)
    {
        public int Length => Normalized.Length;
    }

    public sealed class CompiledQuery : IDisposable
    {
        private SearchTextCache? _cache;
        private readonly SearchQuery _query;
        private readonly string _cultureName;
        private bool _disposed;

        internal CompiledQuery(SearchTextCache cache, SearchQuery query, string cultureName)
        {
            _cache = cache;
            _query = query;
            _cultureName = cultureName;
        }

        public bool Contains(string self)
        {
            if (_disposed || _cache is null) throw new ObjectDisposedException(nameof(CompiledQuery));
            return _cache.ContainsCompiledLocked(self, _query, _cultureName);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            SearchTextCache? cache = _cache;
            _cache = null;
            cache?.ReleaseCompiledQuery();
        }
    }

    internal readonly record struct KeyedText(string Value, string Key);
}
