using GalgameManager.Helpers;
using GalgameManager.Models;
using LiteDB;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ManagedPathHelperTest
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "PotatoVN.Test", "ManagedPathHelper",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [TestCase(@"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Images\a.jpg", "Images/a.jpg")]
    [TestCase(@"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Plugins\StorePlugin", "Plugins/StorePlugin")]
    [TestCase(@"C:\Users\x\AppData\Local\Packages\37126GoldenPotato137.PotatoVN_x\LocalState\Images\a.jpg", "Images/a.jpg")]
    [TestCase(@"C:\Users\x\AppData\Local\Packages\37126GoldenPotato137.PotatoVN_x\LocalState\Plugins\StorePlugin", "Plugins/StorePlugin")]
    [TestCase(@"C:\Users\x\AppData\Local\PotatoVN\Images\a.jpg", "Images/a.jpg")]
    [TestCase("Images/a.jpg", "Images/a.jpg")]
    [TestCase("Plugins/StorePlugin", "Plugins/StorePlugin")]
    public void NormalizeForPersistence_RecognizesManagedLayouts(string path, string expected)
    {
        string target = Path.Combine(_root, expected.Replace('/', Path.DirectorySeparatorChar));
        if (expected.StartsWith("Plugins/", StringComparison.Ordinal))
            Directory.CreateDirectory(target);
        else
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, [1]);
        }

        Assert.That(ManagedPathHelper.NormalizeForPersistence(path, _root), Is.EqualTo(expected));
    }

    [Test]
    public void NormalizeForPersistence_CurrentRoot_BecomesRelativeEvenWhenTargetMissing()
    {
        string path = Path.Combine(_root, "Images", "missing.jpg");

        Assert.That(ManagedPathHelper.NormalizeForPersistence(path, _root), Is.EqualTo("Images/missing.jpg"));
    }

    [Test]
    public void NormalizeForPersistence_LegacyTargetMissing_StaysUnchanged()
    {
        const string legacy = @"E:\old\UserData\Images\missing.jpg";

        Assert.That(ManagedPathHelper.NormalizeForPersistence(legacy, _root), Is.EqualTo(legacy));
    }

    [Test]
    public void NormalizeForPersistence_RecognizedPortableRoot_TargetMissingStillMigrates()
    {
        const string legacy = @"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Images\missing.jpg";

        Assert.That(ManagedPathHelper.NormalizeForPersistence(legacy, _root), Is.EqualTo("Images/missing.jpg"));
    }

    [Test]
    public void NormalizeForPersistence_ExternalUserDataImage_WithSameNameTarget_StaysUnchanged()
    {
        string target = Path.Combine(_root, "Images", "collision.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, [1]);
        const string external = @"D:\MyPics\UserData\Images\collision.jpg";

        Assert.That(ManagedPathHelper.NormalizeForPersistence(external, _root), Is.EqualTo(external));
        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(external, _root), Is.EqualTo(external));
    }

    [Test]
    public void ResolveOrRelocateManagedPath_LegacyAbsolutePath_UsesCurrentRoot()
    {
        string target = Path.Combine(_root, "Images", "cover.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, [1]);
        const string legacy = @"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Images\cover.jpg";

        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(legacy, _root), Is.EqualTo(target));
    }

    [TestCase(@"D:\MyPics\Images\a.jpg")]
    [TestCase(@"D:\MyPics\UserData\Images\a.jpg")]
    [TestCase(@"\\server\share\UserData\Images\a.jpg")]
    [TestCase("ms-appx:///Assets/WindowIcon.ico")]
    [TestCase("https://example.com/a.jpg")]
    [TestCase(@".\a.jpg")]
    public void NormalizeForPersistence_ExternalOrNonManagedPath_StaysUnchanged(string path)
    {
        Assert.That(ManagedPathHelper.NormalizeForPersistence(path, _root), Is.EqualTo(path));
    }

    [TestCase(@"D:\MyPics\PotatoVN-backup-portable-copy\UserData\Images\collision.jpg")]
    [TestCase(@"D:\MyPics\Packages\OtherApp\LocalState\Images\collision.jpg")]
    [TestCase(@"D:\MyPics\AppData\Local\Packages\OtherApp\LocalState\Images\collision.jpg")]
    [TestCase(@"D:\MyPics\AppData\Local\Packages\37126GoldenPotato137.PotatoVN_x\LocalState\Images\collision.jpg")]
    [TestCase(@"C:\Users\x\AppData\Local\Packages\37126GoldenPotato137.PotatoVN_x\extra\LocalState\Images\collision.jpg")]
    public void NormalizeForPersistence_LayoutLookalike_StaysUnchanged(string path)
    {
        string target = Path.Combine(_root, "Images", "collision.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, [1]);

        Assert.That(ManagedPathHelper.NormalizeForPersistence(path, _root), Is.EqualTo(path));
        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path, _root), Is.EqualTo(path));
    }

    [Test]
    public void ResolveManagedPath_ManagedRelativePath_UsesCurrentRoot()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ManagedPathHelper.ResolveManagedPath("Images/a.jpg", _root),
                Is.EqualTo(Path.Combine(_root, "Images", "a.jpg")));
            Assert.That(ManagedPathHelper.ResolveManagedPath(@"Plugins\StorePlugin", _root),
                Is.EqualTo(Path.Combine(_root, "Plugins", "StorePlugin")));
        });
    }

    [TestCase("Images/../secret.jpg")]
    [TestCase("Images/a.jpg:stream")]
    [TestCase("Images/CON.txt")]
    [TestCase("Images/a.jpg/")]
    [TestCase("Other/a.jpg")]
    public void ResolveManagedPath_UnsafeOrUnknownRelativePath_StaysUnchanged(string path)
    {
        Assert.That(ManagedPathHelper.ResolveManagedPath(path, _root), Is.EqualTo(path));
    }

    [Test]
    public void ToStorageDocument_Galgame_NormalizesImagesAndPreservesBsonOnlyFields()
    {
        Galgame game = new("测试游戏")
        {
            Uuid = Guid.NewGuid(),
            PvnLastCharacterFetchTime = 12345
        };
        game.ImagePath = new LockableProperty<string>(Path.Combine(_root, "Images", "cover.jpg"));
        game.HeaderImagePath = new LockableProperty<string?>(Path.Combine(_root, "Images", "header.png"));
        game.Characters.Add(new GalgameCharacter
        {
            Name = "角色",
            ImagePath = Path.Combine(_root, "Images", "char.jpg"),
            PreviewImagePath = Path.Combine(_root, "Images", "char-preview.jpg")
        });

        BsonDocument document = ManagedPathHelper.ToStorageDocument(game, _root);

        Assert.Multiple(() =>
        {
            Assert.That(document["ImagePath"].AsDocument["Value"].AsString, Is.EqualTo("Images/cover.jpg"));
            Assert.That(document["HeaderImagePath"].AsDocument["Value"].AsString, Is.EqualTo("Images/header.png"));
            BsonDocument character = document["Characters"].AsArray[0].AsDocument;
            Assert.That(character["ImagePath"].AsString, Is.EqualTo("Images/char.jpg"));
            Assert.That(character["PreviewImagePath"].AsString, Is.EqualTo("Images/char-preview.jpg"));
            Assert.That(document["PvnLastCharacterFetchTime"].AsInt64, Is.EqualTo(12345));
        });
    }

    [Test]
    public void HydrateGalgame_RelativeImages_ResolveToAbsoluteRuntimePaths()
    {
        Galgame game = new("测试游戏");
        game.ImagePath = new LockableProperty<string>("Images/cover.jpg");
        game.HeaderImagePath = new LockableProperty<string?>("Images/header.png");
        game.Characters.Add(new GalgameCharacter
        {
            Name = "角色",
            ImagePath = "Images/char.jpg",
            PreviewImagePath = "Images/char-preview.jpg"
        });

        ManagedPathHelper.HydrateGalgame(game, _root);

        Assert.Multiple(() =>
        {
            Assert.That(game.ImagePath.Value, Is.EqualTo(Path.Combine(_root, "Images", "cover.jpg")));
            Assert.That(game.HeaderImagePath.Value, Is.EqualTo(Path.Combine(_root, "Images", "header.png")));
            Assert.That(game.Characters[0].ImagePath, Is.EqualTo(Path.Combine(_root, "Images", "char.jpg")));
            Assert.That(game.Characters[0].PreviewImagePath,
                Is.EqualTo(Path.Combine(_root, "Images", "char-preview.jpg")));
        });
    }

    [Test]
    public void HydrateGalgame_LegacyAbsolutePath_RebasesToCurrentRoot()
    {
        string target = Path.Combine(_root, "Images", "cover.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.WriteAllBytes(target, [1]);
        Galgame game = new("测试游戏");
        game.ImagePath = new LockableProperty<string>(@"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Images\cover.jpg");

        ManagedPathHelper.HydrateGalgame(game, _root);

        Assert.That(game.ImagePath.Value, Is.EqualTo(target));
    }

    [Test]
    public void HydratePlugin_RelativePath_ResolvesBeforeFileOperations()
    {
        PluginX plugin = JsonConvert.DeserializeObject<PluginX>(
            """{"Path":"Plugins/StorePlugin","IsDevMode":false}""")!;

        ManagedPathHelper.HydratePlugin(plugin, _root);

        Assert.That(plugin.Path, Is.EqualTo(Path.Combine(_root, "Plugins", "StorePlugin")));
    }

    [Test]
    public void NormalizeAccountJson_OnlyChangesAvatarAndPreservesUnknownFields()
    {
        string avatarTarget = Path.Combine(_root, "Images", "bgmAvatar.jpg");
        Directory.CreateDirectory(Path.GetDirectoryName(avatarTarget)!);
        File.WriteAllBytes(avatarTarget, [1]);
        JObject account = new()
        {
            ["BangumiAccessToken"] = "token",
            ["Avatar"] = @"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Images\bgmAvatar.jpg",
            ["Unknown"] = 42
        };

        string normalized = ManagedPathHelper.NormalizeAccountJson(account.ToString(Formatting.None), _root);
        JObject result = JObject.Parse(normalized);

        Assert.Multiple(() =>
        {
            Assert.That(result["Avatar"]!.Value<string>(), Is.EqualTo("Images/bgmAvatar.jpg"));
            Assert.That(result["BangumiAccessToken"]!.Value<string>(), Is.EqualTo("token"));
            Assert.That(result["Unknown"]!.Value<int>(), Is.EqualTo(42));
        });
    }

    [Test]
    public void ResolveOrRelocateManagedPath_AlreadyHydratedManagedPath_FastPathReturnsInput()
    {
        string path = Path.Combine(_root, "Images", "nested", "cover.jpg");

        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path, _root), Is.EqualTo(path));
    }

    [Test]
    public void ResolveOrRelocateManagedPath_CaseDifferenceUnderRoot_FastPathReturnsInput()
    {
        string path = Path.Combine(_root, "Images", "cover.jpg").ToUpperInvariant();

        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path, _root), Is.EqualTo(path));
    }

    [Test]
    public void ResolveOrRelocateManagedPath_DotDotTraversal_FallsBackToNormalization()
    {
        string path = Path.Combine(_root, "Images", "..", "Images", "cover.jpg");
        string expected = Path.Combine(_root, "Images", "cover.jpg");

        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path, _root), Is.EqualTo(expected));
    }

    [Test]
    public void ResolveOrRelocateManagedPath_DotDotEscape_StaysUnchanged()
    {
        string path = Path.Combine(_root, "Images", "..", "secret.jpg");

        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path, _root), Is.EqualTo(path));
    }

    [Test]
    public void ResolveOrRelocateManagedPath_SamePrefixDifferentDirectory_IsNotFastPathMatched()
    {
        string siblingRoot = _root + "2";
        Directory.CreateDirectory(siblingRoot);
        string path = Path.Combine(siblingRoot, "Images", "x.jpg");

        Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path, _root), Is.EqualTo(path));
    }

    [Test]
    public void ResolveOrRelocateManagedPath_InvalidCharOrReservedName_FallsBackAndStaysUnchanged()
    {
        string invalid = Path.Combine(_root, "Images", "a?.jpg");
        string reserved = Path.Combine(_root, "Images", "CON.txt");

        Assert.Multiple(() =>
        {
            Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(invalid, _root), Is.EqualTo(invalid));
            Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(reserved, _root), Is.EqualTo(reserved));
        });
    }

    [Test]
    public void ResolveOrRelocateManagedPath_SwitchingDataRoot_ResolvesAgainstCurrentRoot()
    {
        string root2 = Path.Combine(_root, "second");
        Directory.CreateDirectory(root2);
        string path1 = Path.Combine(_root, "Images", "a.jpg");
        string path2 = Path.Combine(root2, "Plugins", "StorePlugin", "plugin.dll");

        Assert.Multiple(() =>
        {
            Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path1, _root), Is.EqualTo(path1));
            Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path2, root2), Is.EqualTo(path2));
            Assert.That(ManagedPathHelper.ResolveOrRelocateManagedPath(path1, _root), Is.EqualTo(path1));
        });
    }

    [Test]
    public void HydrateAccount_BgmAvatar_ResolvesRelativePath()
    {
        BgmAccount account = new() { Avatar = "Images/bgmAvatar.jpg" };

        ManagedPathHelper.HydrateAccount(account, _root);

        Assert.That(account.Avatar, Is.EqualTo(Path.Combine(_root, "Images", "bgmAvatar.jpg")));
    }
}
