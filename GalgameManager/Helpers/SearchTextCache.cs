using System.Globalization;
using TinyPinyin;

namespace GalgameManager.Helpers;

internal sealed class SearchTextCache
{
    public const int Capacity = 16_384;

    private readonly object _lock = new();
    private LruCache<(string Value, string Culture), TextVariants> _cache = new(Capacity);

    private SearchTextCache()
    {
    }

    public static SearchTextCache Instance { get; } = new();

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

    public bool ContainsPinyin(string self, string target)
    {
        lock (_lock)
        {
            TextVariants variants = GetLocked(self);
            if (!variants.TryGetInitials(out string? initials)) return false;
            if (initials is not null && initials.Contains(target)) return true;
            return variants.TryGetPinyin(out string? pinyin) && pinyin is not null && pinyin.Contains(target);
        }
    }

    public bool ContainsRomaji(string self, string target)
    {
        lock (_lock)
        {
            TextVariants variants = GetLocked(self);
            return variants.TryGetRomaji(out string? romaji) && romaji is not null && romaji.Contains(target);
        }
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
            _cache = new LruCache<(string Value, string Culture), TextVariants>(Capacity);
    }

    private TextVariants GetLocked(string value)
    {
        var key = (value, CultureInfo.CurrentCulture.Name);
        if (_cache.TryGet(key, out TextVariants? variants)) return variants;
        variants = new TextVariants(value);
        _cache.Add(key, variants);
        return variants;
    }

    private sealed class TextVariants
    {
        private bool _initialsInitialized;
        private bool _pinyinInitialized;
        private bool _romajiInitialized;
        private string? _initials;
        private string? _pinyin;
        private string? _romaji;

        public TextVariants(string value)
        {
            string lower = value.ToLower();
            ContainNormalized = lower.Replace(" ", string.Empty);
            CompareNormalized = lower.Replace("_", string.Empty)
                .Replace(" ", string.Empty)
                .Replace("-", string.Empty);
        }

        public string ContainNormalized { get; }
        public string CompareNormalized { get; }

        public bool TryGetInitials(out string? initials)
        {
            if (!_initialsInitialized)
            {
                _initialsInitialized = true;
                try
                {
                    _initials = PinyinHelper.GetPinyinInitials(ContainNormalized).ToLower();
                }
                catch (Exception)
                {
                    _initials = null;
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
                try
                {
                    _pinyin = PinyinHelper.GetPinyin(ContainNormalized, string.Empty).ToLower();
                }
                catch (Exception)
                {
                    _pinyin = null;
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
                try
                {
                    _romaji = WanaKanaShaapu.WanaKana.ToRomaji(ContainNormalized).ToLower();
                }
                catch (Exception)
                {
                    _romaji = null;
                }
            }
            romaji = _romaji;
            return romaji is not null;
        }
    }
}
