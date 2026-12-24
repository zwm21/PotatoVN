using System.Configuration;
using System.Diagnostics;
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
using FileAttributes = System.IO.FileAttributes;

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

    private const int ReadCacheCapacity = 256;
    private const int MaxTypedValuesPerEntry = 16;
    private readonly object _readCacheLock = new();
    private readonly object _settingWriteLock = new();
    private LruCache<string, CachedSetting> _readCache = new(ReadCacheCapacity);
    private long _readCacheGeneration;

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
        Upgrade().Wait();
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
    /// 更新配置
    /// </summary>
    private async Task Upgrade()
    {
        if (_isUpgrade) return;
        InitSettingDatabase(); //以下为最早会读取配置的地方，在此之前必须初始化SettingDatabase
        if (await ReadSettingAsync<bool>(KeyValues.SortKeysUpgraded) == false)
        {
            SortKeys? sortKey1 = await ReadSettingAsync<SortKeys?>("sortKey1");
            SortKeys? sortKey2 = await ReadSettingAsync<SortKeys?>("sortKey2");
            if (sortKey1 != null && sortKey2 != null)
            {
                await SaveSettingAsync(KeyValues.SortKeys, new []{sortKey1.Value, sortKey2.Value});
                await SaveSettingAsync(KeyValues.SortKeysAscending, new []{false, false});
            }
            await SaveSettingAsync(KeyValues.SortKeysUpgraded, true);
        }

        await UpgradeManagedAccountPaths();
        _isUpgrade = true;
    }

    private async Task UpgradeManagedAccountPaths()
    {
        if (await ReadSettingAsync<bool>(KeyValues.ManagedSettingsPathsUpgraded)) return;
        string dataRoot = AppStoragePaths.LocalDataPath;
        string[] accountKeys = [KeyValues.BangumiAccount, KeyValues.BangumiOAuthState, KeyValues.PvnAccount];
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
                    SettingItem? item = _settingCollection?.FindById(key);
                    if (item is null) continue;
                    string normalized = ManagedPathHelper.NormalizeAccountJson(item.Value, dataRoot);
                    if (string.Equals(item.Value, normalized, StringComparison.Ordinal)) continue;
                    item.Value = normalized;
                    _settingCollection!.Upsert(item);
                }
            }
            catch (Exception e)
            {
                success = false;
                Serilog.Log.Warning(e, "LocalSettingsService: 迁移账号托管路径失败 {Key}", key);
            }
        }

        if (success) await SaveSettingAsync(KeyValues.ManagedSettingsPathsUpgraded, true);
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
        ResetReadCache();
    }

    internal void DisposeSettingDatabase()
    {
        ResetReadCache();
        _settingDatabase?.Dispose();
        _settingDatabase = null;
        _settingCollection = null;
    }

    /// <summary>
    /// 读取配置
    /// </summary>
    /// <param name="key">key</param>
    /// <param name="isLarge">是否从统一的大文件json中读取</param>
    /// <param name="converters">额外的Converter列表，会添加在默认列表之后</param>
    /// <param name="typeNameHandling">json配置中是否包含TypeName信息</param>
    /// <returns>若无相关配置，且无默认配置，返回default</returns>
    public async Task<T?> ReadSettingAsync<T>(string key, bool isLarge = false, List<JsonConverter>? converters = null,
        bool typeNameHandling = false)
    {
        JsonSerializerSettings serializerSettings = CreateSerializerSettings(converters, typeNameHandling);
        if (RuntimeHelper.IsMSIX && !isLarge)
        {
            if (ApplicationData.Current.LocalSettings.Values.TryGetValue(key, out var obj))
            {
                if (obj is not string json) return default;
                return HydrateSettingValue(key, JsonConvert.DeserializeObject<T>(json, serializerSettings));
            }
        }
        else if (!RuntimeHelper.IsMSIX && !isLarge)
        {
            bool cacheable = converters is null && !typeNameHandling && !IsAccountSettingKey(key) &&
                             _settingCollection is not null;
            if (cacheable)
            {
                CacheLookupResult lookup = TryReadFromCache<T>(key, out T? cached);
                if (lookup == CacheLookupResult.Hit) return cached;
                if (lookup == CacheLookupResult.Missing)
                {
                    T? defaultValue = TryGetDefaultValue<T>(key);
                    if (key != KeyValues.RemoteFolder && IsImmutableSettingType(typeof(T)))
                        TryStoreDefaultValue(key, typeof(T), defaultValue);
                    return defaultValue;
                }
            }

            long generation = Volatile.Read(ref _readCacheGeneration);
            SettingItem? settingItem = _settingCollection?.FindById(key);
            if (settingItem != null)
            {
                if (cacheable)
                    return DeserializeAndCache<T>(key, settingItem.Value, generation);
                return HydrateSettingValue(key,
                    JsonConvert.DeserializeObject<T>(settingItem.Value, serializerSettings));
            }
            if (cacheable)
                TryStoreMissing(key, generation);
        }
        else
        {
            await InitializeAsync();
            if (_settings.TryGetValue(key, out var obj))
            {
                if (obj is T value) return HydrateSettingValue(key, value);
                _settings[key] = JsonConvert.DeserializeObject<T>(obj.ToString()!, serializerSettings)!;
                obj = _settings[key];
                return HydrateSettingValue(key, (T?)obj);
            }
        }

        return TryGetDefaultValue<T>(key);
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

    private CacheLookupResult TryReadFromCache<T>(string key, out T? value)
    {
        value = default;
        CachedSetting? entry;
        lock (_readCacheLock)
        {
            if (!_readCache.TryGet(key, out entry)) return CacheLookupResult.Miss;
            Type type = typeof(T);
            if (entry.TypedValues is not null &&
                entry.TypedValues.TryGetValue(type, out object? cached))
            {
                value = cached is null ? default : (T)cached;
                return CacheLookupResult.Hit;
            }
            if (!entry.Exists) return CacheLookupResult.Missing;
        }

        string? json = entry.Json;
        if (json is null) return CacheLookupResult.Miss;
        T? parsed = JsonConvert.DeserializeObject<T>(json, _serializerSettings);
        if (IsImmutableSettingType(typeof(T)))
            TryStoreTypedValue(key, entry, typeof(T), parsed);
        value = parsed;
        return CacheLookupResult.Hit;
    }

    private void TryStoreTypedValue(string key, CachedSetting expected, Type type, object? value)
    {
        lock (_readCacheLock)
        {
            if (!_readCache.TryGetNoTouch(key, out CachedSetting? current) || !ReferenceEquals(current, expected))
                return;
            StoreTypedValue(current, type, value);
        }
    }

    private void TryStoreDefaultValue(string key, Type type, object? value)
    {
        lock (_readCacheLock)
        {
            if (!_readCache.TryGetNoTouch(key, out CachedSetting? current) || current.Exists) return;
            StoreTypedValue(current, type, value);
        }
    }

    private static void StoreTypedValue(CachedSetting entry, Type type, object? value)
    {
        entry.TypedValues ??= new Dictionary<Type, object?>();
        if (entry.TypedValues.Count >= MaxTypedValuesPerEntry && !entry.TypedValues.ContainsKey(type))
            entry.TypedValues.Clear();
        entry.TypedValues[type] = value;
    }

    private T? DeserializeAndCache<T>(string key, string json, long generation)
    {
        T? parsed = JsonConvert.DeserializeObject<T>(json, _serializerSettings);
        CachedSetting entry = new() { Exists = true, Json = json };
        if (IsImmutableSettingType(typeof(T)))
            entry.TypedValues = new Dictionary<Type, object?> { [typeof(T)] = parsed };
        lock (_readCacheLock)
        {
            if (_readCacheGeneration == generation)
                _readCache.Add(key, entry);
        }
        return parsed;
    }

    private void TryStoreMissing(string key, long generation)
    {
        lock (_readCacheLock)
        {
            if (_readCacheGeneration == generation)
                _readCache.Add(key, new CachedSetting());
        }
    }

    private void UpdateReadCacheAfterSave<T>(string key, string json, T value, bool cacheable)
    {
        lock (_readCacheLock)
        {
            _readCacheGeneration++;
            if (!cacheable || _settingCollection is null)
            {
                _readCache.Remove(key);
                return;
            }
            CachedSetting entry = new() { Exists = true, Json = json };
            if (IsImmutableSettingType(typeof(T)))
                entry.TypedValues = new Dictionary<Type, object?> { [typeof(T)] = value };
            _readCache.Add(key, entry);
        }
    }

    private void InvalidateReadCache(string key)
    {
        lock (_readCacheLock)
        {
            _readCacheGeneration++;
            _readCache.Remove(key);
        }
    }

    private void ResetReadCache()
    {
        lock (_readCacheLock)
        {
            _readCacheGeneration++;
            _readCache = new LruCache<string, CachedSetting>(ReadCacheCapacity);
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
        key is KeyValues.BangumiAccount or KeyValues.BangumiOAuthState or KeyValues.PvnAccount;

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
            case KeyValues.RemoteFolder:
                var saveFolderName = "GameSaves";
                // NOTE(kuriko): 优先使用个人版 OneDrive，其次使用任意可行的 OneDrive 路径
                //      防止默认值为 SharePoint 等 OneDrive 路径
                var root = Environment.GetEnvironmentVariable("OneDriveConsumer")
                           ?? Environment.GetEnvironmentVariable("OneDrive");
                if (root.IsNullOrWhiteSpace()) return (T?)(object?)null;;

                root = root.Trim();
                var finalPath = Path.Combine(root, saveFolderName);
                if (Path.Exists(finalPath)) return (T?)(object?)finalPath;

                // Note(kuriko): 进行一次快速的搜索
                try
                {
                    var maxSearchDepth = 2;
                    var maxSearchTimeout = 500;

                    Stopwatch sw = Stopwatch.StartNew();
                    EnumerationOptions options = new()
                    {
                        IgnoreInaccessible = true,
                        RecurseSubdirectories = true,
                        MaxRecursionDepth = maxSearchDepth,
                        AttributesToSkip = FileAttributes.ReparsePoint
                                           | FileAttributes.System | FileAttributes.Hidden,
                    };
                    IEnumerable<string> dirs = Directory.EnumerateDirectories(root, "*", options);
                    foreach (var dir in dirs)
                    {
                        if (sw.ElapsedMilliseconds > maxSearchTimeout) break;
                        if (string.Equals(Path.GetFileName(dir), saveFolderName, StringComparison.OrdinalIgnoreCase))
                        {
                            finalPath = dir;
                            break;
                        }
                    }
                } catch (Exception) { /* ignroed */ }
                return (T?)(object?)finalPath;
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
            case KeyValues.EventPvnSyncNotify:
            case KeyValues.NotifyPlayTimeSummary:
                return (T?)(object)true;
            case KeyValues.DisplayVirtualGame:
            case KeyValues.SpecialDisplayVirtualGame:
            case KeyValues.HomeFilterShowPlayStatusAndSourcePanel:
            case KeyValues.HomeFilterShowDeveloperPanel:
            case KeyValues.HomeFilterShowTagPanel:
            case KeyValues.LibraryNavBar:
            case KeyValues.LibraryStatistics:
            case KeyValues.SyncGameCharacters:
            case KeyValues.SyncStaff:
            case KeyValues.SyncHeaderImage:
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
            case KeyValues.VndbTranslateTags:
            case KeyValues.VndbCensorTags:
            case KeyValues.VndbRemoveSpoilerTags:
                return (T?)(object)true;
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
                SettingItem settingItem = _settingCollection?.FindById(key) ?? new SettingItem { Key = key };
                settingItem.Value = json;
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

    private enum CacheLookupResult
    {
        Miss,
        Hit,
        Missing,
    }

    private sealed class CachedSetting
    {
        public bool Exists { get; init; }
        public string? Json { get; init; }
        public Dictionary<Type, object?>? TypedValues { get; set; }
    }

    public class SettingItem
    {
        [BsonId] public string Key { get; set; } = string.Empty;
        public string Value { get; set; } = string.Empty;
    }
}
