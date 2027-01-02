using System.Configuration;
using Windows.Storage;
using Windows.System;
using GalgameManager.Contracts.Services;
using GalgameManager.Core.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;
using Microsoft.Extensions.Options;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using LiteDB;
using Serilog;

namespace GalgameManager.Services;

public class LocalSettingsService : ILocalSettingsService
{
    private const string ErrorFileName ="You_Should_Not_See_This_File.Check_AppSettingsJson.json";
    private const string FailDataFolderName = "FailData";
    // 提升为 internal 是为了让 ConsolePaths 复用这两个文件名，避免两处硬编码漂移。
    // （GalgameManager.csproj 已配置 InternalsVisibleTo("GalgameManager.Test")，测试可直接覆盖）
    internal const string DatabaseFileName = "pvn_data.db";
    internal const string SettingDatabaseFileName = "pvn_settings.db"; //这个数据库只在非MSIX模式下使用

    private readonly IFileService _fileService;

    private readonly string _applicationDataFolder;
    private readonly string _localsettingsFile;
    private readonly DirectoryInfo _settingsFolder;

    private readonly JsonSerializerSettings _serializerSettings;

    private IDictionary<string, object> _settings;

    private bool _isInitialized;
    private bool _isUpgrade;

    private const int MaxTypedValuesPerEntry = 16;
    private readonly object _readCacheLock = new();
    private readonly object _settingWriteLock = new();
    private readonly Dictionary<string, CachedSetting> _settingsCache = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<Type, object?>> _missingDefaultCache = new(StringComparer.Ordinal);
    private bool _settingCachePreloaded;

    public event ILocalSettingsService.Delegate? OnSettingChanged;
    public DirectoryInfo LocalFolder => new(AppStoragePaths.LocalDataPath);
    public DirectoryInfo TemporaryFolder => new(AppStoragePaths.TempPath);
    private DirectoryInfo SettingsFolder => _settingsFolder;
    public LiteDatabase Database { get; private set; } = null!;
    private LiteDatabase? _settingDatabase; //这个数据库只在非MSIX模式下使用
    private ILiteCollection<SettingItem>? _settingCollection; //这个表只在非MSIX模式下使用
    public bool IsDatabaseUsable { get; private set; }

    /// <summary>
    /// 设置数据库所在文件夹：数据目录（UserData）的兄弟目录 Settings。<br/>
    /// 该文件夹在 LocalFolder 之外，因此「导出数据」不会包含它，完整备份需要单独处理。<br/>
    /// 提升为 internal 供 <see cref="Helpers.ConsolePaths"/> 复用，避免两处硬编码漂移。
    /// </summary>
    internal static DirectoryInfo GetSettingsFolder(DirectoryInfo localFolder) =>
        new(Path.Combine(localFolder.FullName, "..", "Settings"));

    public LocalSettingsService(IFileService fileService, IOptions<LocalSettingsOptions> options)
        : this(fileService, options, registerLifecycle: true, settingsFolderPath: null)
    {
    }

    internal LocalSettingsService(IFileService fileService, IOptions<LocalSettingsOptions> options,
        bool registerLifecycle, string? settingsFolderPath = null)
    {
        _fileService = fileService;
        LocalSettingsOptions op = options.Value;

        _serializerSettings = new JsonSerializerSettings();

        _applicationDataFolder = AppStoragePaths.LocalDataPath;
        _localsettingsFile = op.LocalSettingsFile ?? ErrorFileName;
        _settingsFolder = settingsFolderPath is null
            ? GetSettingsFolder(LocalFolder)
            : new DirectoryInfo(settingsFolderPath);

        _settings = new Dictionary<string, object>();

        if (!registerLifecycle) return;

        async void OnAppClosing()
        {
            IsDatabaseUsable = false;
            Database.Dispose();
            _settingDatabase?.Dispose();
            await _fileService.WaitForWriteFinishAsync();
        }

        App.OnAppClosing += OnAppClosing;
        Upgrade();
    }

    /// <summary>
    /// 仅在读大文件时调用
    /// </summary>
    /// <exception cref="ConfigurationErrorsException"></exception>
    private async Task InitializeAsync()
    {
        if (_isInitialized) return;
        await UpgradeSaveFormat();
        foreach(var path in Directory.GetFiles(_applicationDataFolder, "data.*.json"))
        {
            try
            {
                var key = Path.GetFileName(path)[5..^5];
                var content = await File.ReadAllTextAsync(path);
                _settings[key] = content; // 第一次读取时再反序列化
            }
            catch (Exception e)
            {
                App.GetService<IInfoService>().DeveloperEvent(e: e);
            }
        }
        _isInitialized = true;
    }

    /// <summary>
    /// 更新存储格式, 用于大文件
    /// </summary>
    private async Task UpgradeSaveFormat()
    {
        if (await ReadSettingAsync<bool>(KeyValues.SaveFormatUpgraded) == false)
        {
            IDictionary<string, object> old = _fileService.Read<IDictionary<string, object>>
                (_applicationDataFolder, _localsettingsFile) ??new Dictionary<string, object>();
            // 原本莫名其妙把数据序列化了两次，弱智了
            // 把被序列化两次的数据恢复过来
            Dictionary<string, object> tmp = new();
            foreach (var key in old.Keys)
                tmp[key] = JsonConvert.DeserializeObject(old[key].ToString()!)!;
            _fileService.SaveNow(_applicationDataFolder, _localsettingsFile, tmp);
            await SaveSettingAsync(KeyValues.SaveFormatUpgraded, true);
        }

        // 以上的配置均在可导出数据版本前，不需要特殊处理迁移问题

        LocalSettingStatus status = _fileService.Read<LocalSettingStatus>
            (_applicationDataFolder, $"data.{KeyValues.DataStatus}.json") ?? new();

        // 大配置分离保存，而非像原先那样全部放在一个大json中
        if (status.LargerFileSeparateUpgraded == false)
        {
            IDictionary<string, object> old = _fileService.Read<IDictionary<string, object>>
                (_applicationDataFolder, _localsettingsFile) ??new Dictionary<string, object>();
            foreach(var key in old.Keys)
            {
                _fileService.SaveWithoutJson(_applicationDataFolder, $"data.{key}.json", old[key].ToString()!);
            }
            _fileService.Delete(_applicationDataFolder, _localsettingsFile);
            _fileService.Delete(_applicationDataFolder, "LocalSettings.backup.json");
            await _fileService.WaitForWriteFinishAsync();
            status.LargerFileSeparateUpgraded = true;
            _fileService.SaveNow(_applicationDataFolder, $"data.{KeyValues.DataStatus}.json", status);
        }
    }

    /// <summary>
    /// 构造期同步升级小配置。此时尚无 <see cref="OnSettingChanged"/> 订阅者，直接同步落盘并更新内存缓存即可，
    /// 避免在构造函数内对异步方法做 <c>.Wait()</c>。
    /// </summary>
    private void Upgrade()
    {
        if (_isUpgrade) return;
        InitSettingDatabase(); //以下为最早会读取配置的地方，在此之前必须初始化SettingDatabase
        if (ReadSetting<bool>(KeyValues.SortKeysUpgraded) == false)
        {
            SortKeys? sortKey1 = ReadSetting<SortKeys?>("sortKey1");
            SortKeys? sortKey2 = ReadSetting<SortKeys?>("sortKey2");
            if (sortKey1 != null && sortKey2 != null)
            {
                SaveSmallSettingSync(KeyValues.SortKeys, new[] { sortKey1.Value, sortKey2.Value });
                SaveSmallSettingSync(KeyValues.SortKeysAscending, new[] { false, false });
            }
            SaveSmallSettingSync(KeyValues.SortKeysUpgraded, true);
        }

        UpgradeManagedAccountPaths();
        _isUpgrade = true;
    }

    private void UpgradeManagedAccountPaths()
    {
        if (ReadSetting<bool>(KeyValues.ManagedSettingsPathsUpgraded)) return;
        string dataRoot = AppStoragePaths.LocalDataPath;
        string[] accountKeys = [KeyValues.BangumiAccount, KeyValues.BangumiOAuthState];
        bool success = true;

        foreach (string key in accountKeys)
        {
            try
            {
                if (RuntimeHelper.IsMSIX)
                {
                    if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out object? value) &&
                        value is string json)
                    {
                        string normalized = ManagedPathHelper.NormalizeAccountJson(json, dataRoot);
                        if (!string.Equals(json, normalized, StringComparison.Ordinal))
                            ApplicationData.Current.LocalSettings.Values[key] = normalized;
                    }
                }
                else
                {
                    lock (_settingWriteLock)
                    {
                        SettingItem? item = _settingCollection?.FindById(key);
                        if (item is null) continue;
                        string normalized = ManagedPathHelper.NormalizeAccountJson(item.Value, dataRoot);
                        if (string.Equals(item.Value, normalized, StringComparison.Ordinal)) continue;
                        item.Value = normalized;
                        _settingCollection!.Upsert(item);
                        UpdateReadCacheAfterSave(key, normalized, value: (object?)null, cacheTypedValue: false);
                    }
                }
            }
            catch (Exception e)
            {
                success = false;
                Serilog.Log.Warning(e, "LocalSettingsService: 迁移账号托管路径失败 {Key}", key);
            }
        }

        if (success) SaveSmallSettingSync(KeyValues.ManagedSettingsPathsUpgraded, true);
    }

    private void SaveSmallSettingSync<T>(string key, T value)
    {
        object? serializableValue = NormalizeSettingValueForPersistence(key, value);
        if (RuntimeHelper.IsMSIX)
        {
            ApplicationData.Current.LocalSettings.Values[key] =
                JsonConvert.SerializeObject(serializableValue, _serializerSettings);
            return;
        }

        string json = JsonConvert.SerializeObject(serializableValue, _serializerSettings);
        bool cacheTypedValue = !IsAccountSettingKey(key);
        lock (_settingWriteLock)
        {
            SettingItem settingItem = new() { Key = key, Value = json };
            _settingCollection?.Upsert(settingItem);
            UpdateReadCacheAfterSave(key, json, value, cacheTypedValue);
        }
    }

    public void InitDatabase()
    {
        LiteDbMapper.Initialize();
        Database = new(Path.Combine(LocalFolder.FullName, DatabaseFileName));
        IsDatabaseUsable = true;
    }

    public void InitSettingDatabase()
    {
        if (RuntimeHelper.IsMSIX) return;
        if (_settingDatabase is not null) return;
        if (!SettingsFolder.Exists) SettingsFolder.Create();
        _settingDatabase = new(Path.Combine(SettingsFolder.FullName, SettingDatabaseFileName));
        _settingCollection = _settingDatabase.GetCollection<SettingItem>("settings");
        PreloadSettingCache();
    }

    internal void DisposeSettingDatabase()
    {
        ResetReadCache();
        _settingDatabase?.Dispose();
        _settingDatabase = null;
        _settingCollection = null;
    }

    /// <summary>
    /// 同步读取小配置（非大文件）。非 MSIX 模式下直接命中启动时预加载的全量内存表，零磁盘 IO。
    /// </summary>
    public T? ReadSetting<T>(string key, List<JsonConverter>? converters = null, bool typeNameHandling = false)
    {
        JsonSerializerSettings serializerSettings = CreateSerializerSettings(converters, typeNameHandling);
        if (RuntimeHelper.IsMSIX)
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out object? obj))
            {
                if (obj is not string json) return default;
                return HydrateSettingValue(key, JsonConvert.DeserializeObject<T>(json, serializerSettings));
            }
            return TryGetDefaultValue<T>(key);
        }

        bool cacheableTyped = converters is null && !typeNameHandling && !IsAccountSettingKey(key);
        CachedSetting? entry;
        lock (_readCacheLock)
        {
            if (!_settingCachePreloaded)
                return TryGetDefaultValue<T>(key);

            if (_settingsCache.TryGetValue(key, out entry))
            {
                if (cacheableTyped &&
                    entry.TypedValues is not null &&
                    entry.TypedValues.TryGetValue(typeof(T), out object? cached))
                {
                    return cached is null ? default : (T)cached;
                }
            }
            else
            {
                if (cacheableTyped &&
                    _missingDefaultCache.TryGetValue(key, out Dictionary<Type, object?>? defaults) &&
                    defaults.TryGetValue(typeof(T), out object? cachedDefault))
                {
                    return cachedDefault is null ? default : (T)cachedDefault;
                }
                entry = null;
            }
        }

        if (entry is null)
        {
            T? defaultValue = TryGetDefaultValue<T>(key);
            if (cacheableTyped && IsImmutableSettingType(typeof(T)))
                TryStoreMissingDefault(key, typeof(T), defaultValue);
            return defaultValue;
        }

        T? parsed = JsonConvert.DeserializeObject<T>(entry.Json, serializerSettings);
        if (cacheableTyped)
        {
            if (IsImmutableSettingType(typeof(T)))
                TryStoreTypedValue(key, entry, typeof(T), parsed);
            return parsed;
        }

        return HydrateSettingValue(key, parsed);
    }

    /// <summary>
    /// 读取配置
    /// </summary>
    /// <param name="key">key</param>
    /// <param name="isLarge">是否从统一的大文件json中读取</param>
    /// <param name="converters">额外的Converter列表，会添加在默认列表之后</param>
    /// <param name="typeNameHandling">json配置中是否包含TypeName信息</param>
    /// <returns>若无相关配置，且无默认配置，返回default</returns>
    public Task<T?> ReadSettingAsync<T>(string key, bool isLarge = false, List<JsonConverter>? converters = null,
        bool typeNameHandling = false)
    {
        if (!isLarge)
            return Task.FromResult(ReadSetting<T>(key, converters, typeNameHandling));
        return ReadLargeSettingAsync<T>(key, converters, typeNameHandling);
    }

    private async Task<T?> ReadLargeSettingAsync<T>(string key, List<JsonConverter>? converters, bool typeNameHandling)
    {
        JsonSerializerSettings serializerSettings = CreateSerializerSettings(converters, typeNameHandling);
        await InitializeAsync();
        if (_settings.TryGetValue(key, out var obj))
        {
            if (obj is T value) return HydrateSettingValue(key, value);
            _settings[key] = JsonConvert.DeserializeObject<T>(obj.ToString()!, serializerSettings)!;
            obj = _settings[key];
            return HydrateSettingValue(key, (T?)obj);
        }
        return TryGetDefaultValue<T>(key);
    }

    private void PreloadSettingCache()
    {
        List<SettingItem> items = _settingCollection?.FindAll().ToList() ?? [];
        lock (_readCacheLock)
        {
            _settingsCache.Clear();
            _missingDefaultCache.Clear();
            foreach (SettingItem item in items)
            {
                if (string.IsNullOrEmpty(item.Key)) continue;
                _settingsCache[item.Key] = new CachedSetting { Json = item.Value };
            }
            _settingCachePreloaded = _settingCollection is not null;
        }
    }

    private JsonSerializerSettings CreateSerializerSettings(List<JsonConverter>? converters, bool typeNameHandling)
    {
        if (converters is null && !typeNameHandling) return _serializerSettings;
        JsonSerializerSettings settings = new()
        {
            TypeNameHandling = typeNameHandling ? TypeNameHandling.All : _serializerSettings.TypeNameHandling,
            Converters = new List<JsonConverter>(_serializerSettings.Converters),
        };
        converters?.ForEach(settings.Converters.Add);
        return settings;
    }

    private void TryStoreTypedValue(string key, CachedSetting expected, Type type, object? value)
    {
        lock (_readCacheLock)
        {
            if (!_settingsCache.TryGetValue(key, out CachedSetting? current) || !ReferenceEquals(current, expected))
                return;
            StoreTypedValue(current, type, value);
        }
    }

    private void TryStoreMissingDefault(string key, Type type, object? value)
    {
        lock (_readCacheLock)
        {
            if (!_settingCachePreloaded || _settingsCache.ContainsKey(key)) return;
            if (!_missingDefaultCache.TryGetValue(key, out Dictionary<Type, object?>? defaults))
            {
                defaults = new Dictionary<Type, object?>();
                _missingDefaultCache[key] = defaults;
            }
            if (defaults.Count >= MaxTypedValuesPerEntry && !defaults.ContainsKey(type))
                defaults.Clear();
            defaults[type] = value;
        }
    }

    private static void StoreTypedValue(CachedSetting entry, Type type, object? value)
    {
        entry.TypedValues ??= new Dictionary<Type, object?>();
        if (entry.TypedValues.Count >= MaxTypedValuesPerEntry && !entry.TypedValues.ContainsKey(type))
            entry.TypedValues.Clear();
        entry.TypedValues[type] = value;
    }

    private void UpdateReadCacheAfterSave<T>(string key, string json, T value, bool cacheTypedValue)
    {
        lock (_readCacheLock)
        {
            _missingDefaultCache.Remove(key);
            if (!_settingCachePreloaded) return;
            CachedSetting entry = new() { Json = json };
            if (cacheTypedValue && IsImmutableSettingType(typeof(T)))
                entry.TypedValues = new Dictionary<Type, object?> { [typeof(T)] = value };
            _settingsCache[key] = entry;
        }
    }

    private void InvalidateReadCache(string key)
    {
        lock (_readCacheLock)
        {
            _settingsCache.Remove(key);
            _missingDefaultCache.Remove(key);
        }
    }

    private void ResetReadCache()
    {
        lock (_readCacheLock)
        {
            _settingsCache.Clear();
            _missingDefaultCache.Clear();
            _settingCachePreloaded = false;
        }
    }

    private static bool IsImmutableSettingType(Type type)
    {
        Type underlying = Nullable.GetUnderlyingType(type) ?? type;
        if (underlying == typeof(string) || underlying == typeof(bool) || underlying == typeof(char)) return true;
        if (underlying.IsEnum) return true;
        return underlying == typeof(byte) || underlying == typeof(sbyte) ||
               underlying == typeof(short) || underlying == typeof(ushort) ||
               underlying == typeof(int) || underlying == typeof(uint) ||
               underlying == typeof(long) || underlying == typeof(ulong) ||
               underlying == typeof(float) || underlying == typeof(double) ||
               underlying == typeof(decimal);
    }

    private static bool IsAccountSettingKey(string key) =>
        key is KeyValues.BangumiAccount or KeyValues.BangumiOAuthState;

    private static T? HydrateSettingValue<T>(string key, T? value) =>
        IsAccountSettingKey(key)
            ? ManagedPathHelper.HydrateAccount(value, AppStoragePaths.LocalDataPath)
            : value;

    private static object? NormalizeSettingValueForPersistence(string key, object? value)
    {
        if (!IsAccountSettingKey(key) || value is null) return value;
        JObject account = JObject.FromObject(value);
        if (account["Avatar"] is not { Type: JTokenType.String }) return value;

        string? avatar = account["Avatar"]!.Value<string>();
        string? normalized = ManagedPathHelper.NormalizeForPersistence(avatar, AppStoragePaths.LocalDataPath);
        if (string.Equals(avatar, normalized, StringComparison.Ordinal)) return value;

        account["Avatar"] = normalized;
        return account;
    }

    public Task<T?> ReadOldSettingAsync<T>(string key, T template, JsonSerializerSettings? settings = null)
    {
        return Task.Run(() =>
        {
            var content = _fileService.ReadWithoutJson(_applicationDataFolder, $"data.{key}.json");
            if (string.IsNullOrEmpty(content)) return default;
            return JsonConvert.DeserializeAnonymousType(content, template, settings!);
        });
    }

    /// <summary>
    /// 取某个设置项的默认值。<br/>
    /// 设为 <c>internal</c> 而非 <c>private</c> 是为了让单元测试能直接覆盖：
    /// 真实的 <see cref="LocalSettingsService"/> 构造函数会触碰 <c>App.OnAppClosing</c>，
    /// 而 <c>App</c> 的静态构造在无 WinAppSDK bootstrap 的测试进程中会失败
    /// （见 <c>UiThreadInvokeHelper</c> 的注释），无法在测试里实例化。<br/>
    /// 注意每个 case 都是 <c>(T?)(object?)value</c> 硬转型：<b>T 与 value 的实际类型
    /// 不一致时会抛 InvalidCastException</b>，新增设置项时务必保持两边对齐，
    /// <c>LocalSettingsServiceTest.TryGetDefaultValue_*</c> 会对齐做回归保护。
    /// </summary>
    internal static T? TryGetDefaultValue<T>(string key)
    {
        switch (key)
        {
            case KeyValues.RssType:
                return (T?)(object?)RssType.Bangumi;
            case KeyValues.SortKeys:
                return (T?)(object?)new [] { SortKeys.LastPlay , SortKeys.Developer};
            case KeyValues.PrimarySortKey:
                return (T?)(object?)SortKeys.LastPlay;
            case KeyValues.SecondarySortKey:
                return (T?)(object?)SortKeys.Name;
            case KeyValues.LibrarySortKey:
                return (T?)(object?)SortKeys.LastPlay;
            case KeyValues.LibraryFolderSortKey:
                return (T?)(object?)SortKeys.Name;
            case KeyValues.CategorySortKey:
                return (T?)(object?)CategorySortKey.Default;
            case KeyValues.PrimarySortDescending:
            case KeyValues.LibraryGameSortDescending:
                return (T?)(object?)true;
            case KeyValues.SortKeysAscending:
                return (T?)(object?)new [] { false , false};
            case KeyValues.SearchChildFolder:
                return (T?)(object?)true;
            case KeyValues.SearchChildFolderDepth:
                return (T?)(object?)1;  // 现在这个设置已被废弃
            case KeyValues.RegexPattern:
                return (T?)(object?)@".+";
            case KeyValues.GameFolderMustContain:
                return (T?)(object)".exe";
            case KeyValues.GameFolderShouldContain:
                return (T?)(object)".xp3\n.arc\n.dat\n.ini\n.dll\n.txt\n.pac\n.noa\n.sh\n.bin\n.pck";
            case KeyValues.SaveBackupMetadata:
            case KeyValues.CategorySortDescending:
                return (T?)(object)false;
            case KeyValues.CategoryHideEmpty:
                return (T?)(object)true;
            case KeyValues.FixHorizontalPicture:
                return (T?)(object)true;
            case KeyValues.AutoCategory:
            case KeyValues.DownloadCharacters:
            case KeyValues.UsePvnBanner:
            case KeyValues.DownloadStaffs:
                return (T?)(object)true;
            case KeyValues.OverrideLocalNameWithChinese:
            case KeyValues.MemoryImprove:
                return (T?)(object)true;
            case KeyValues.MagpieHotkeys:
                return (T?)(object)new List<int>([(int)VirtualKey.LeftWindows, (int)VirtualKey.Shift, (int)VirtualKey.A]);
            case KeyValues.PlayingWindowMode:
                return (T?)(object)WindowMode.Minimize;
            case KeyValues.NotifyWhenGetGalgameInFolder:
            case KeyValues.NotifyWhenUnpackGame:
            case KeyValues.NotifyPlayTimeSummary:
                return (T?)(object)true;
            case KeyValues.DisplayVirtualGame:
            case KeyValues.SpecialDisplayVirtualGame:
            case KeyValues.HomeFilterShowPlayStatusAndSourcePanel:
            case KeyValues.HomeFilterShowDeveloperPanel:
            case KeyValues.HomeFilterShowTagPanel:
            case KeyValues.LibraryNavBar:
            case KeyValues.LibraryStatistics:
            case KeyValues.GalgamePageNewLayout_ShowPainter:
            case KeyValues.GalgamePageNewLayout_ShowSeiyu:
            case KeyValues.GalgamePageNewLayout_ShowWriter:
            case KeyValues.GalgamePageNewLayout_ShowMusician:
            case KeyValues.GalgamePageNewLayout_ShowHeaderImage:
            case KeyValues.GalgamePageNewLayout_CoverImage:
            case KeyValues.GalgamePageNewLayout_ShowCoverWhenNoBackground:
            case KeyValues.GalgameSourcePageShowSubSourceGames:
            case KeyValues.ShowGameNameInControl:
            case KeyValues.GalgamePageNewLayout_ShowExpectedPlayTime:
            case KeyValues.GalgamePageNewLayout_ShowRating:
            case KeyValues.GalgamePageNewLayout_ShowTags:
            case KeyValues.GalgamePageNewLayout_ShowCharacters:
            case KeyValues.GalgamePageNewLayout_ShowRelations:
            case KeyValues.GalgamePageNewLayout_ShowInsightsPanel:
                return (T?)(object)true;
            case KeyValues.DefaultGameName:
                return (T?)(object)DisplayName.Name;
            case KeyValues.GalgamePagePrimaryTitleType:
                return (T?)(object)DisplayName.ChineseName;
            case KeyValues.GalgamePageSecondaryTitleType:
                return (T?)(object)DisplayName.OriginalName;
            case KeyValues.MinPlayTimeRecordThreshold:
                return (T?)(object)5; // 默认5分钟
            case KeyValues.BreakReminderInterval:
                return (T?)(object)0; // 默认关闭
            case KeyValues.CustomTextFileExtensions:
                return (T?)(object)new List<string> { ".doc", ".docx", ".pdf", ".txt", ".md" };
            case KeyValues.WatchedBirthdays:
                return (T?)(object)new List<string>();
            case KeyValues.VndbTranslateTags:
            case KeyValues.VndbCensorTags:
            case KeyValues.VndbRemoveSpoilerTags:
                return (T?)(object)true;
            case KeyValues.ColorPalette:
                return (T?)(object?)"Default";
            default:
                return default;
        }
    }

    /// <summary>
    /// 保存配置
    /// </summary>
    /// <param name="key">key</param>
    /// <param name="value">value</param>
    /// <param name="isLarge">是否从统一的保存到大文件json中</param>
    /// <param name="triggerEventWhenNull">当value为null时是否要触发OnSettingChanged事件</param>
    /// <param name="converters">额外的Converter列表</param>
    /// <param name="typeNameHandling">json配置中是否包含TypeName信息</param>
    public async Task SaveSettingAsync<T>(string key, T value, bool isLarge = false, bool triggerEventWhenNull = false,
        List<JsonConverter>? converters = null, bool typeNameHandling = false)
    {
        JsonSerializerSettings serializerSettings = CreateSerializerSettings(converters, typeNameHandling);
        object? serializableValue = NormalizeSettingValueForPersistence(key, value);
        if (RuntimeHelper.IsMSIX && !isLarge)
        {
            ApplicationData.Current.LocalSettings.Values[key] =
                JsonConvert.SerializeObject(serializableValue, serializerSettings);
        }
        else if (!RuntimeHelper.IsMSIX && !isLarge)
        {
            string json = JsonConvert.SerializeObject(serializableValue, serializerSettings);
            bool cacheable = converters is null && !typeNameHandling && !IsAccountSettingKey(key);
            lock (_settingWriteLock)
            {
                SettingItem settingItem = new() { Key = key, Value = json };
                _settingCollection?.Upsert(settingItem);
                UpdateReadCacheAfterSave(key, json, value, cacheable);
            }
        }
        else if (value != null)
        {
            await InitializeAsync();
            _settings[key] = value;
            _fileService.Save(_applicationDataFolder, $"data.{key}.json", value, serializerSettings);
        }

        if (value != null || triggerEventWhenNull)
            await UiThreadInvokeHelper.InvokeAsync(() => OnSettingChanged?.Invoke(key, value));
    }

    public async Task RemoveSettingAsync(string key, bool isLarge = false)
    {
        if (RuntimeHelper.IsMSIX && !isLarge)
        {
            ApplicationData.Current.LocalSettings.Values.Remove(key);
        }
        else if (!RuntimeHelper.IsMSIX && !isLarge)
        {
            lock (_settingWriteLock)
            {
                _settingCollection?.Delete(key);
                InvalidateReadCache(key);
            }
        }
        else
        {
            await InitializeAsync();
            _settings.Remove(key);
            _fileService.Delete(_applicationDataFolder, $"data.{key}.json");
        }
        await UiThreadInvokeHelper.InvokeAsync(() => OnSettingChanged?.Invoke(key, null));
    }

    public async Task<string?> GetImageFromImportAsync(string? imagePath)
    {
        await Task.CompletedTask; // 预留异步坑位
        if (string.IsNullOrEmpty(imagePath)) return null;
        if (Path.IsPathRooted(imagePath)) return imagePath;
        if (imagePath == Galgame.DefaultImagePath || imagePath == Galgame.DefaultCharacterImagePath) return imagePath;
        try
        {
            var path = Path.GetFullPath(Path.Combine(LocalFolder.FullName, imagePath));
            return File.Exists(path) ? path : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    public async Task<string> BackupFailedDataAsync(bool removeAfterBackup = false)
    {
        DirectoryInfo failedFolder = TemporaryFolder.CreateSubdirectory(FailDataFolderName);
        await Task.Run(() =>
        {
            failedFolder.Delete(true);
            try
            {
                // 把LocalFolder所有内容移动至FailData文件夹
                FolderOperations.CopyEx(LocalFolder.FullName, failedFolder.FullName, allowDecrypted: true);
            }
            catch (Exception e)
            {
                App.GetService<IInfoService>().DeveloperEvent(e: e);
            }
            if (removeAfterBackup)
            {
                LocalFolder.Delete(true);
                LocalFolder.Create();
            }
        });
        return failedFolder.FullName;
    }

    public async Task ImportPageSettingsAsync()
    {
        try
        {
            LocalSettingStatus? status = await ReadSettingAsync<LocalSettingStatus>(KeyValues.DataStatus, true);
            if (status?.ImportPageSettings is not false) return; // 仅在来自导入且未处理过的数据上执行

            PageSettings? pageSettings = await ReadSettingAsync<PageSettings>(KeyValues.PageSettings, true);
            if (pageSettings is not null)
            {
                if (pageSettings.PrimarySortKey is { } primarySortKey)
                    await SaveSettingAsync(KeyValues.PrimarySortKey, primarySortKey);
                if (pageSettings.PrimarySortDescending is { } primaryDescending)
                    await SaveSettingAsync(KeyValues.PrimarySortDescending, primaryDescending);
                if (pageSettings.SecondarySortKey is { } secondarySortKey)
                    await SaveSettingAsync(KeyValues.SecondarySortKey, secondarySortKey);
                if (pageSettings.SecondarySortDescending is { } secondaryDescending)
                    await SaveSettingAsync(KeyValues.SecondarySortDescending, secondaryDescending);
                if (pageSettings.CustomSortOrder is { } customSortOrder)
                    await SaveSettingAsync(KeyValues.CustomSortOrder, customSortOrder, true);
                if (pageSettings.LibrarySortKey is { } librarySortKey)
                    await SaveSettingAsync(KeyValues.LibrarySortKey, librarySortKey);
                if (pageSettings.LibraryGameSortDescending is { } libraryGameSortDescending)
                    await SaveSettingAsync(KeyValues.LibraryGameSortDescending, libraryGameSortDescending);
                if (pageSettings.LibraryFolderSortKey is { } libraryFolderSortKey)
                    await SaveSettingAsync(KeyValues.LibraryFolderSortKey, libraryFolderSortKey);
                if (pageSettings.LibraryFolderSortDescending is { } libraryFolderSortDescending)
                    await SaveSettingAsync(KeyValues.LibraryFolderSortDescending, libraryFolderSortDescending);
                // 背景图本身已随导出包解压到 Background 文件夹
                if (pageSettings.CustomBackgroundEnabled is { } customBackgroundEnabled)
                    await SaveSettingAsync(KeyValues.CustomBackgroundEnabled, customBackgroundEnabled);
                if (pageSettings.UseBannerAsBackground is { } useBannerAsBackground)
                    await SaveSettingAsync(KeyValues.UseBannerAsBackground, useBannerAsBackground);
                if (pageSettings.BackgroundStretchMode is { } backgroundStretchMode)
                    await SaveSettingAsync(KeyValues.BackgroundStretchMode, (BackgroundStretchMode)backgroundStretchMode);
            }

            status.ImportPageSettings = true;
            await SaveSettingAsync(KeyValues.DataStatus, status, true);
            await RemoveSettingAsync(KeyValues.PageSettings, true); // 清理仅供导入使用的临时文件
        }
        catch (Exception e)
        {
            App.GetService<IInfoService>().DeveloperEvent(e: e);
        }
    }

    private sealed class CachedSetting
    {
        public string Json { get; init; } = string.Empty;
        public Dictionary<Type, object?>? TypedValues { get; set; }
    }

    public class SettingItem
    {
        [BsonId] public string Key { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }
}
