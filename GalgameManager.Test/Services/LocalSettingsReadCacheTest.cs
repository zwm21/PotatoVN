using System.Collections.Generic;
using GalgameManager.Core.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using Microsoft.Extensions.Options;
using Moq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class LocalSettingsReadCacheTest
{
    private string _testDir = null!;
    private LocalSettingsService _service = null!;

    [SetUp]
    public void SetUp()
    {
        _testDir = Path.Combine(TestEnvironmentSetup.Root,
            $"{nameof(LocalSettingsReadCacheTest)}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_testDir);
        Assert.That(AppStoragePaths.LocalDataPath, Does.StartWith(TestEnvironmentSetup.Root));
        LiteDbMapper.Initialize();
        Mock<IFileService> fileService = new();
        _service = new LocalSettingsService(fileService.Object, Options.Create(new LocalSettingsOptions()),
            registerLifecycle: false, settingsFolderPath: Path.Combine(_testDir, "Settings"));
        _service.InitSettingDatabase();
    }

    [TearDown]
    public void TearDown()
    {
        _service.DisposeSettingDatabase();
        if (Directory.Exists(_testDir)) Directory.Delete(_testDir, recursive: true);
    }

    [Test]
    public async Task ImmutableValues_UseTypedCacheAndReturnSynchronously()
    {
        const string boolKey = "cache_immutable_bool";
        const string intKey = "cache_immutable_int";
        const string enumKey = "cache_immutable_enum";
        const string stringKey = "cache_immutable_string";
        const string nullableKey = "cache_immutable_nullable";
        const string nullStringKey = "cache_immutable_null_string";
        await _service.SaveSettingAsync(boolKey, true);
        await _service.SaveSettingAsync(intKey, 42);
        await _service.SaveSettingAsync(enumKey, SortKeys.Developer);
        await _service.SaveSettingAsync(stringKey, "hello");
        await _service.SaveSettingAsync(nullableKey, (int?)7);
        await _service.SaveSettingAsync<string?>(nullStringKey, null);

        Assert.That(ReadSync<bool>(_service, boolKey), Is.True);
        Assert.That(ReadSync<bool>(_service, boolKey), Is.True);
        Assert.That(ReadSync<int>(_service, intKey), Is.EqualTo(42));
        Assert.That(ReadSync<int>(_service, intKey), Is.EqualTo(42));
        Assert.That(ReadSync<SortKeys>(_service, enumKey), Is.EqualTo(SortKeys.Developer));
        Assert.That(ReadSync<SortKeys>(_service, enumKey), Is.EqualTo(SortKeys.Developer));
        Assert.That(ReadSync<string>(_service, stringKey), Is.EqualTo("hello"));
        Assert.That(ReadSync<string>(_service, stringKey), Is.EqualTo("hello"));
        Assert.That(ReadSync<int?>(_service, nullableKey), Is.EqualTo(7));
        Assert.That(ReadSync<int?>(_service, nullableKey), Is.EqualTo(7));
        Assert.That(ReadSync<string>(_service, nullStringKey), Is.Null);
        Assert.That(ReadSync<string>(_service, nullStringKey), Is.Null);
    }

    [Test]
    public async Task MutableValues_ReturnIndependentCopies()
    {
        const string dictKey = "cache_mutable_dict";
        await _service.SaveSettingAsync(dictKey, new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 });
        Dictionary<string, int> first = ReadSync<Dictionary<string, int>>(_service, dictKey)!;
        Dictionary<string, int> second = ReadSync<Dictionary<string, int>>(_service, dictKey)!;
        Assert.That(first, Is.Not.SameAs(second));
        first["a"] = 99;
        first["c"] = 3;
        Dictionary<string, int> third = ReadSync<Dictionary<string, int>>(_service, dictKey)!;
        Assert.That(third, Is.EqualTo(new Dictionary<string, int> { ["a"] = 1, ["b"] = 2 }));
        Assert.That(second["a"], Is.EqualTo(1));
        Assert.That(third.ContainsKey("c"), Is.False);

        const string listKey = "cache_mutable_list";
        await _service.SaveSettingAsync(listKey, new List<string> { "x", "y" });
        List<string> list1 = ReadSync<List<string>>(_service, listKey)!;
        list1.Add("z");
        List<string> list2 = ReadSync<List<string>>(_service, listKey)!;
        Assert.That(list1, Is.Not.SameAs(list2));
        Assert.That(list2, Is.EqualTo(new[] { "x", "y" }));
    }

    [Test]
    public async Task SaveAndRemove_UpdateOrInvalidateCache()
    {
        const string key = "cache_lifecycle_int";
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(0));
        await _service.SaveSettingAsync(key, 7);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(7));
        await _service.SaveSettingAsync(key, 8);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(8));
        await _service.RemoveSettingAsync(key);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(0));
        await _service.SaveSettingAsync(key, 9);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(9));

        const string dictKey = "cache_lifecycle_dict";
        await _service.SaveSettingAsync(dictKey, new Dictionary<string, int> { ["a"] = 1 });
        Assert.That(ReadSync<Dictionary<string, int>>(_service, dictKey)!["a"], Is.EqualTo(1));
        await _service.SaveSettingAsync(dictKey, new Dictionary<string, int> { ["a"] = 2 });
        Assert.That(ReadSync<Dictionary<string, int>>(_service, dictKey)!["a"], Is.EqualTo(2));
        await _service.RemoveSettingAsync(dictKey);
        Assert.That(ReadSync<Dictionary<string, int>>(_service, dictKey), Is.Null);
    }

    [Test]
    public async Task SaveSettingAsync_OverwritingExistingKey_UpsertsSingleRowWithLatestValue()
    {
        const string key = "cache_overwrite_single_row";
        await _service.SaveSettingAsync(key, 7);
        await _service.SaveSettingAsync(key, 8);

        _service.DisposeSettingDatabase();
        string dbPath = Path.Combine(_testDir, "Settings", LocalSettingsService.SettingDatabaseFileName);
        using LiteDB.LiteDatabase database = new(dbPath);
        LiteDB.ILiteCollection<LocalSettingsService.SettingItem> collection =
            database.GetCollection<LocalSettingsService.SettingItem>("settings");
        LocalSettingsService.SettingItem[] rows = collection.FindAll()
            .Where(item => item.Key == key)
            .ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(rows, Has.Length.EqualTo(1));
            Assert.That(rows[0].Value, Is.EqualTo("8"));
        });
    }

    [Test]
    public async Task SameKey_DifferentTargetTypes_AreIsolated()
    {
        const string intKey = "cache_cross_int";
        await _service.SaveSettingAsync(intKey, 5);
        Assert.That(ReadSync<int>(_service, intKey), Is.EqualTo(5));
        long longValue = ReadSync<long>(_service, intKey);
        Assert.That(longValue, Is.EqualTo(5L));
        Assert.That(longValue, Is.TypeOf<long>());
        Assert.That(ReadSync<int?>(_service, intKey), Is.EqualTo(5));
        long? nullableLong = ReadSync<long?>(_service, intKey);
        Assert.That(nullableLong, Is.EqualTo(5L));
        Assert.That(nullableLong.HasValue, Is.True);

        const string nullableKey = "cache_cross_nullable";
        await _service.SaveSettingAsync(nullableKey, (int?)6);
        Assert.That(ReadSync<int?>(_service, nullableKey), Is.EqualTo(6));
        Assert.That(ReadSync<int>(_service, nullableKey), Is.EqualTo(6));

        const string nullKey = "cache_cross_null";
        await _service.SaveSettingAsync<int?>(nullKey, null);
        Assert.That(ReadSync<int?>(_service, nullKey), Is.Null);
        Assert.That(ReadSync<string>(_service, nullKey), Is.Null);
        Assert.That(() => _service.ReadSettingAsync<int>(nullKey).GetAwaiter().GetResult(),
            Throws.InstanceOf<JsonException>());

        const string enumKey = "cache_cross_enum";
        await _service.SaveSettingAsync(enumKey, SortKeys.Developer);
        Assert.That(ReadSync<SortKeys>(_service, enumKey), Is.EqualTo(SortKeys.Developer));
        int enumAsInt = ReadSync<int>(_service, enumKey);
        Assert.That(enumAsInt, Is.EqualTo((int)SortKeys.Developer));
        Assert.That(enumAsInt, Is.TypeOf<int>());
        Assert.That(ReadSync<SortKeys?>(_service, enumKey), Is.EqualTo(SortKeys.Developer));

        const string intEnumKey = "cache_cross_int_enum";
        await _service.SaveSettingAsync(intEnumKey, (int)SortKeys.Name);
        Assert.That(ReadSync<SortKeys>(_service, intEnumKey), Is.EqualTo(SortKeys.Name));
        Assert.That(ReadSync<SortKeys?>(_service, intEnumKey), Is.EqualTo(SortKeys.Name));
    }

    [Test]
    public async Task ReadSetting_CompletesSynchronously()
    {
        const string boolKey = "cache_sync_bool";
        const string dictKey = "cache_sync_dict";
        const string missingKey = "cache_sync_missing";
        await _service.SaveSettingAsync(boolKey, true);
        await _service.SaveSettingAsync(dictKey, new Dictionary<string, int> { ["a"] = 1 });

        Task<bool> boolTask = _service.ReadSettingAsync<bool>(boolKey);
        Assert.That(boolTask.IsCompleted, Is.True);
        Assert.That(boolTask.Result, Is.True);
        Task<bool> cachedTask = _service.ReadSettingAsync<bool>(boolKey);
        Assert.That(cachedTask.IsCompleted, Is.True);
        Task<Dictionary<string, int>?> dictTask = _service.ReadSettingAsync<Dictionary<string, int>>(dictKey);
        Assert.That(dictTask.IsCompleted, Is.True);
        Task<int> missingTask = _service.ReadSettingAsync<int>(missingKey);
        Assert.That(missingTask.IsCompleted, Is.True);
        Assert.That(missingTask.Result, Is.EqualTo(0));
        Task<bool> bypassTask = _service.ReadSettingAsync<bool>(boolKey, converters: []);
        Assert.That(bypassTask.IsCompleted, Is.True);
    }

    [Test]
    public async Task CustomConverters_BypassCache()
    {
        const string key = "cache_converter";
        PrefixStringConverter converter = new();
        await _service.SaveSettingAsync(key, "plain");
        Assert.That(ReadSync<string>(_service, key), Is.EqualTo("plain"));
        await _service.SaveSettingAsync(key, "abc", converters: [converter]);
        Assert.That(ReadSync<string>(_service, key), Is.EqualTo("conv:abc"));
        Assert.That(_service.ReadSettingAsync<string>(key, converters: [converter]).Result, Is.EqualTo("abc"));
        Assert.That(ReadSync<string>(_service, key), Is.EqualTo("conv:abc"));
        await _service.SaveSettingAsync(key, "plain2");
        Assert.That(ReadSync<string>(_service, key), Is.EqualTo("plain2"));
    }

    [Test]
    public async Task TypeNameHandling_BypassesCache()
    {
        const string key = "cache_typename_int";
        await _service.SaveSettingAsync(key, 1);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(1));
        await _service.SaveSettingAsync(key, 7, typeNameHandling: true);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(7));
        Assert.That(_service.ReadSettingAsync<int>(key, typeNameHandling: true).Result, Is.EqualTo(7));

        const string graphKey = "cache_typename_graph";
        TnhPayload payload = new() { Name = "x", Number = 3 };
        await _service.SaveSettingAsync<object>(graphKey, payload, typeNameHandling: true);
        object? custom = _service.ReadSettingAsync<object>(graphKey, typeNameHandling: true).Result;
        Assert.That(custom, Is.InstanceOf<TnhPayload>());
        object? plain = ReadSync<object>(_service, graphKey);
        Assert.That(plain, Is.InstanceOf<JObject>());
        Assert.That(plain, Is.Not.InstanceOf<TnhPayload>());
    }

    [Test]
    public async Task AccountKeys_HydrateEveryReadAndBypassCache()
    {
        string expectedBgmAvatar = ManagedPathHelper.ResolveManagedPath("Images/avatar.png",
            AppStoragePaths.LocalDataPath)!;
        BgmAccount bgm = new() { Avatar = "Images/avatar.png", UserId = "u1", Name = "name" };
        await _service.SaveSettingAsync(KeyValues.BangumiAccount, bgm);
        BgmAccount? first = ReadSync<BgmAccount?>(_service, KeyValues.BangumiAccount);
        BgmAccount? second = ReadSync<BgmAccount?>(_service, KeyValues.BangumiAccount);
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.Not.Null);
        Assert.That(first, Is.Not.SameAs(second));
        Assert.That(first!.Avatar, Is.EqualTo(expectedBgmAvatar));
        Assert.That(second!.Avatar, Is.EqualTo(expectedBgmAvatar));

        await _service.SaveSettingAsync(KeyValues.BangumiOAuthState, bgm);
        BgmAccount? oauth = ReadSync<BgmAccount?>(_service, KeyValues.BangumiOAuthState);
        Assert.That(oauth, Is.Not.Null);
        Assert.That(oauth!.Avatar, Is.EqualTo(expectedBgmAvatar));

    }

    [Test]
    public async Task ConcurrentReadsAndWrites_DoNotThrow()
    {
        const string key = "cache_concurrent_int";
        const string dictKey = "cache_concurrent_dict";
        await _service.SaveSettingAsync(key, 0);
        await _service.SaveSettingAsync(dictKey, new Dictionary<string, int> { ["a"] = 1 });

        List<Task> tasks = [];
        for (var t = 0; t < 4; t++)
        {
            tasks.Add(Task.Run(() =>
            {
                for (var i = 0; i < 200; i++)
                {
                    int value = _service.ReadSettingAsync<int>(key).GetAwaiter().GetResult();
                    Assert.That(value, Is.InRange(0, 3));
                    Dictionary<string, int> dict = _service.ReadSettingAsync<Dictionary<string, int>>(dictKey)
                        .GetAwaiter().GetResult()!;
                    Assert.That(dict["a"], Is.EqualTo(1));
                    Assert.That(dict.ContainsKey("mutated"), Is.False);
                    dict["mutated"] = 1;
                }
            }));
        }
        for (var t = 0; t < 2; t++)
        {
            int offset = t;
            tasks.Add(Task.Run(async () =>
            {
                for (var i = 0; i < 100; i++)
                    await _service.SaveSettingAsync(key, (i + offset) % 4);
            }));
        }

        await Task.WhenAll(tasks);
        await _service.SaveSettingAsync(key, 42);
        Assert.That(ReadSync<int>(_service, key), Is.EqualTo(42));
    }

    [Test]
    public async Task ConcurrentSaveAndRemove_ConvergesToDatabaseState()
    {
        string[] keys = Enumerable.Range(0, 4)
            .Select(index => $"cache_concurrent_convergence_{index}")
            .ToArray();
        const int writerCount = 6;
        const int iterations = 200;
        List<Task> tasks = [];
        for (var writer = 0; writer < writerCount; writer++)
        {
            int writerId = writer;
            tasks.Add(Task.Run(async () =>
            {
                for (var i = 0; i < iterations; i++)
                {
                    string key = keys[(i + writerId) % keys.Length];
                    if ((i + writerId) % 3 == 0)
                        await _service.RemoveSettingAsync(key);
                    else
                        await _service.SaveSettingAsync(key, (writerId + 1) * 1_000 + i);
                }
            }));
        }
        await Task.WhenAll(tasks);

        Dictionary<string, int> serviceValues = keys.ToDictionary(key => key, key => ReadSync<int>(_service, key));
        _service.DisposeSettingDatabase();
        using LiteDB.LiteDatabase database = new(Path.Combine(_testDir, "Settings",
            LocalSettingsService.SettingDatabaseFileName));
        LiteDB.ILiteCollection<LocalSettingsService.SettingItem> collection =
            database.GetCollection<LocalSettingsService.SettingItem>("settings");
        foreach (string key in keys)
        {
            LocalSettingsService.SettingItem? item = collection.FindById(key);
            int databaseValue = item is null ? 0 : JsonConvert.DeserializeObject<int>(item.Value);
            Assert.That(serviceValues[key], Is.EqualTo(databaseValue),
                $"key '{key}' 的缓存读回值应与 LiteDB 实际记录一致");
        }
    }

    [Test]
    public async Task InitSettingDatabase_PreloadsExistingRowsIntoMemoryForZeroIoSyncReads()
    {
        const string persistedBoolKey = "preload_bool";
        const string persistedListKey = "preload_list";
        await _service.SaveSettingAsync(persistedBoolKey, true);
        await _service.SaveSettingAsync(persistedListKey, new List<string> { "alpha", "beta" });
        _service.DisposeSettingDatabase();

        Mock<IFileService> fileService = new();
        LocalSettingsService reloaded = new(fileService.Object, Options.Create(new LocalSettingsOptions()),
            registerLifecycle: false, settingsFolderPath: Path.Combine(_testDir, "Settings"));
        try
        {
            // 未初始化设置库前同步读应安全回退到默认值
            Assert.That(reloaded.ReadSetting<bool>(persistedBoolKey), Is.False);
            Assert.That(reloaded.ReadSetting<bool>(KeyValues.FixHorizontalPicture), Is.True);

            reloaded.InitSettingDatabase();

            Assert.Multiple(() =>
            {
                Assert.That(reloaded.ReadSetting<bool>(persistedBoolKey), Is.True);
                Assert.That(reloaded.ReadSetting<List<string>>(persistedListKey), Is.EqualTo(new[] { "alpha", "beta" }));
                Assert.That(reloaded.ReadSetting<bool>(KeyValues.FixHorizontalPicture), Is.True);
                Assert.That(reloaded.ReadSetting<string>("preload_missing_key"), Is.Null);
            });
        }
        finally
        {
            reloaded.DisposeSettingDatabase();
        }
    }

    [Test]
    public void ReadSetting_DirectSyncApi_HandlesDefaultsMutationsAndRemoves()
    {
        const string key = "direct_sync_key";
        Assert.That(_service.ReadSetting<int>(key), Is.EqualTo(0));
        Assert.That(_service.ReadSetting<int>(KeyValues.MinPlayTimeRecordThreshold), Is.EqualTo(5));

        _service.SaveSettingAsync(key, 123).GetAwaiter().GetResult();
        Assert.That(_service.ReadSetting<int>(key), Is.EqualTo(123));

        _service.RemoveSettingAsync(key).GetAwaiter().GetResult();
        Assert.That(_service.ReadSetting<int>(key), Is.EqualTo(0));
    }

    private static T? ReadSync<T>(LocalSettingsService service, string key)
    {
        Task<T?> task = service.ReadSettingAsync<T>(key);
        Assert.That(task.IsCompleted, Is.True, $"ReadSettingAsync<{typeof(T).Name}>('{key}') must complete synchronously");
        return task.Result;
    }

    private sealed class PrefixStringConverter : JsonConverter<string>
    {
        private const string Prefix = "conv:";

        public override string? ReadJson(JsonReader reader, Type objectType, string? existingValue,
            bool hasExistingValue, JsonSerializer serializer)
        {
            string? value = reader.Value as string;
            return value is not null && value.StartsWith(Prefix, StringComparison.Ordinal)
                ? value[Prefix.Length..]
                : value;
        }

        public override void WriteJson(JsonWriter writer, string? value, JsonSerializer serializer)
        {
            writer.WriteValue(value is null ? null : Prefix + value);
        }
    }

    private sealed class TnhPayload
    {
        public string Name { get; set; } = "x";
        public int Number { get; set; } = 3;
    }
}
