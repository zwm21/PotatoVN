using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Sources;
using LiteDB;

namespace GalgameManager.Test.Helpers;

/// <summary>
/// 启动迁移：旧存档中的托管资源绝对路径应写成相对于 UserData 的路径，外部路径不动。
/// </summary>
[TestFixture]
public class ImagePathRelocatorTest
{
    private string _dataRoot = null!;

    [SetUp]
    public void SetUp()
    {
        _dataRoot = Path.Combine(Path.GetTempPath(), "PotatoVN.Test", "ImagePathRelocator",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dataRoot);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_dataRoot)) Directory.Delete(_dataRoot, true);
    }

    private LiteDatabase OpenDb(string name)
    {
        BsonMapper.Global.EnumAsInteger = true;
        return new LiteDatabase(Path.Combine(_dataRoot, name));
    }

    private static Galgame MakeGalgame(string legacyRoot)
    {
        Galgame game = new("测试游戏")
        {
            Uuid = Guid.NewGuid(),
        };
        game.ImagePath = new LockableProperty<string>(Path.Combine(legacyRoot, "cover.jpg"));
        game.HeaderImagePath = new LockableProperty<string?>(Path.Combine(legacyRoot, "header.png"));
        game.Characters.Add(new GalgameCharacter
        {
            Name = "角色甲",
            ImagePath = Path.Combine(legacyRoot, "char1.jpg"),
            PreviewImagePath = Path.Combine(legacyRoot, "char1_preview.jpg"),
        });
        return game;
    }

    private void TouchImage(string relativePath)
    {
        string full = Path.Combine(_dataRoot, "Images", relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllBytes(full, [1]);
    }

    private void TouchDirectory(string relativePath)
    {
        Directory.CreateDirectory(Path.Combine(_dataRoot, "Plugins", relativePath));
    }

    [Test]
    public void RelocatePath_WritesRelativePath_WhenLegacyTargetExists()
    {
        TouchImage("missing.jpg");
        string legacy = @"E:\old\PotatoVN-1.0.0-x64-portable\UserData\Images\missing.jpg";

        Assert.That(ImagePathRelocator.RelocatePath(legacy, _dataRoot), Is.EqualTo("Images/missing.jpg"));
    }

    [Test]
    public void RelocatePath_LegacyTargetMissing_KeepsOriginal()
    {
        const string legacy = @"E:\old\win-x64\UserData\Images\missing.jpg";

        Assert.That(ImagePathRelocator.RelocatePath(legacy, _dataRoot), Is.EqualTo(legacy));
    }

    [Test]
    public void Relocate_RealGalgameRoundTrip_RewritesAllFieldsAndPreservesIsLock()
    {
        string legacyRoot = Path.Combine(_dataRoot, "legacy", "PotatoVN-1.0.0-x64-portable", "UserData", "Images");
        TouchImage("cover.jpg");
        TouchImage("header.png");
        TouchImage("char1.jpg");
        TouchImage("char1_preview.jpg");
        Galgame game = MakeGalgame(legacyRoot);
        game.ImagePath.IsLock = true;

        using (LiteDatabase db = OpenDb("gal.db"))
        {
            ILiteCollection<Galgame> coll = db.GetCollection<Galgame>("galgame");
            coll.Insert(game);

            ImagePathRelocator.Relocate(db, _dataRoot);

            Galgame? read = coll.FindById(game.Uuid);
            Assert.That(read, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(read!.ImagePath.Value, Is.EqualTo("Images/cover.jpg"));
                Assert.That(read.ImagePath.IsLock, Is.True);
                Assert.That(read.HeaderImagePath.Value, Is.EqualTo("Images/header.png"));
                Assert.That(read.Characters[0].ImagePath, Is.EqualTo("Images/char1.jpg"));
                Assert.That(read.Characters[0].PreviewImagePath, Is.EqualTo("Images/char1_preview.jpg"));
            });

            ManagedPathHelper.HydrateGalgame(read, _dataRoot);
            Assert.Multiple(() =>
            {
                Assert.That(read.ImagePath.Value, Is.EqualTo(Path.Combine(_dataRoot, "Images", "cover.jpg")));
                Assert.That(read.HeaderImagePath.Value, Is.EqualTo(Path.Combine(_dataRoot, "Images", "header.png")));
                Assert.That(read.Characters[0].ImagePath, Is.EqualTo(Path.Combine(_dataRoot, "Images", "char1.jpg")));
                Assert.That(read.Characters[0].PreviewImagePath,
                    Is.EqualTo(Path.Combine(_dataRoot, "Images", "char1_preview.jpg")));
            });
        }
    }

    [Test]
    public void Relocate_RealStaffAndCategory_RewritesPlainStringFields()
    {
        string legacyRoot = Path.Combine(_dataRoot, "legacy", "PotatoVN-1.0.0-x64-portable", "UserData", "Images");
        TouchImage("staff.jpg");
        TouchImage("cat.jpg");
        Staff staff = new() { JapaneseName = "Staff 甲" };
        staff.ImagePath = Path.Combine(legacyRoot, "staff.jpg");
        Category category = new() { Name = "分类甲" };
        category.ImagePath = Path.Combine(legacyRoot, "cat.jpg");

        using (LiteDatabase db = OpenDb("sc.db"))
        {
            db.GetCollection<Staff>("staff").Insert(staff);
            db.GetCollection<Category>("category").Insert(category);

            ImagePathRelocator.Relocate(db, _dataRoot);

            Staff? readStaff = db.GetCollection<Staff>("staff").FindAll().FirstOrDefault();
            Category? readCat = db.GetCollection<Category>("category").FindById(category.Id);
            Assert.Multiple(() =>
            {
                Assert.That(readStaff!.ImagePath, Is.EqualTo("Images/staff.jpg"));
                Assert.That(readCat!.ImagePath, Is.EqualTo("Images/cat.jpg"));
            });
        }
    }

    [Test]
    public void Relocate_DoesNotTouchSourcePaths()
    {
        GalgameFolderSource source = new(Path.Combine(_dataRoot, "library"))
        {
            Path = Path.Combine(_dataRoot, "legacy", "PotatoVN-1.0.0-x64-portable", "UserData", "Images"),
        };
        source.DontScanPath.Add(Path.Combine(_dataRoot, "legacy", "UserData", "Images", "skip"));

        using (LiteDatabase db = OpenDb("src.db"))
        {
            db.GetCollection<GalgameSourceBase>("source").Insert(source);

            ImagePathRelocator.Relocate(db, _dataRoot);

            GalgameSourceBase? read = db.GetCollection<GalgameSourceBase>("source").FindById(source.Id);
            Assert.Multiple(() =>
            {
                Assert.That(read!.Path, Is.EqualTo(source.Path));
                Assert.That(read.DontScanPath, Is.EqualTo(source.DontScanPath));
            });
        }
    }

    [Test]
    public void Relocate_PluginPaths_OnlyMigratesNonDevManagedPlugins()
    {
        string legacyPluginRoot = Path.Combine(_dataRoot, "legacy", "PotatoVN-1.0.0-x64-portable", "UserData", "Plugins");
        TouchDirectory("StorePlugin");
        TouchDirectory("DevPlugin");
        string storePath = Path.Combine(legacyPluginRoot, "StorePlugin");
        string devPath = Path.Combine(legacyPluginRoot, "DevPlugin");
        Guid storeId = Guid.NewGuid();
        Guid devId = Guid.NewGuid();

        using (LiteDatabase db = OpenDb("plugin.db"))
        {
            ILiteCollection<BsonDocument> coll = db.GetCollection<BsonDocument>("plugin");
            coll.Insert(new BsonDocument { ["_id"] = storeId, ["Path"] = storePath, ["IsDevMode"] = false });
            coll.Insert(new BsonDocument { ["_id"] = devId, ["Path"] = devPath, ["IsDevMode"] = true });

            ImagePathRelocator.Relocate(db, _dataRoot);

            Assert.Multiple(() =>
            {
                Assert.That(coll.FindById(storeId)["Path"].AsString, Is.EqualTo("Plugins/StorePlugin"));
                Assert.That(coll.FindById(devId)["Path"].AsString, Is.EqualTo(devPath));
            });
        }
    }

    [Test]
    public void Relocate_ExternalImagePath_Untouched()
    {
        const string external = @"D:\MyPics\Images\cover.jpg";
        using (LiteDatabase db = OpenDb("external.db"))
        {
            Staff staff = new() { JapaneseName = "Staff" };
            staff.ImagePath = external;
            db.GetCollection<Staff>("staff").Insert(staff);

            ImagePathRelocator.Relocate(db, _dataRoot);

            Assert.That(db.GetCollection<Staff>("staff").FindAll().First().ImagePath, Is.EqualTo(external));
        }
    }

    [Test]
    public void Relocate_Idempotent_SecondRunKeepsRelativePaths()
    {
        string legacyRoot = Path.Combine(_dataRoot, "legacy", "PotatoVN-1.0.0-x64-portable", "UserData", "Images");
        TouchImage("cover.jpg");
        TouchImage("header.png");
        TouchImage("char1.jpg");
        TouchImage("char1_preview.jpg");
        Galgame game = MakeGalgame(legacyRoot);

        using (LiteDatabase db = OpenDb("idem.db"))
        {
            ILiteCollection<Galgame> coll = db.GetCollection<Galgame>("galgame");
            coll.Insert(game);

            ImagePathRelocator.Relocate(db, _dataRoot);
            Galgame afterFirst = coll.FindById(game.Uuid)!;
            ImagePathRelocator.Relocate(db, _dataRoot);
            Galgame afterSecond = coll.FindById(game.Uuid)!;

            Assert.Multiple(() =>
            {
                Assert.That(afterSecond.ImagePath.Value, Is.EqualTo("Images/cover.jpg"));
                Assert.That(afterSecond.ImagePath.Value, Is.EqualTo(afterFirst.ImagePath.Value));
                Assert.That(afterSecond.ImagePath.IsLock, Is.EqualTo(afterFirst.ImagePath.IsLock));
                Assert.That(afterSecond.HeaderImagePath.Value, Is.EqualTo(afterFirst.HeaderImagePath.Value));
                Assert.That(afterSecond.Characters.Count, Is.EqualTo(afterFirst.Characters.Count));
            });
        }
    }

    [Test]
    public void Relocate_MalformedDocuments_DoesNotThrow()
    {
        using (LiteDatabase db = OpenDb("bad.db"))
        {
            ILiteCollection<BsonDocument> coll = db.GetCollection<BsonDocument>("galgame");
            coll.Insert(new BsonDocument
            {
                ["_id"] = Guid.NewGuid(),
                ["ImagePath"] = "not-a-lockable-property",
                ["HeaderImagePath"] = new BsonDocument { ["Value"] = 123 },
                ["Characters"] = "not-an-array"
            });

            Assert.DoesNotThrow(() => ImagePathRelocator.Relocate(db, _dataRoot));
        }
    }
}
