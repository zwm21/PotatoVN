using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using LiteDB;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class GalgameCharacterPersistenceTest
{
    private string _root = null!;

    [SetUp]
    public void SetUp()
    {
        LiteDbMapper.Initialize();
        _root = Path.Combine(Path.GetTempPath(), "PotatoVN.Test", "GalgameCharacterPersistence",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    [Test]
    public void LiteDbRoundTrip_PreservesCharacterIdsButNotImageUrls()
    {
        Galgame game = CreateGame();
        BsonDocument document = ManagedPathHelper.ToStorageDocument(game, _root);
        BsonDocument characterDocument = document["Characters"].AsArray[0].AsDocument;

        Assert.Multiple(() =>
        {
            Assert.That(characterDocument["Ids"], Is.Not.Null);
            Assert.That(characterDocument["Ids"].AsArray[(int)RssType.Bangumi].AsString, Is.EqualTo("7418"));
            Assert.That(characterDocument["Ids"].AsArray[(int)RssType.Vndb].AsString, Is.EqualTo("123"));
            Assert.That(characterDocument.ContainsKey("PreviewImageUrl"), Is.False);
            Assert.That(characterDocument.ContainsKey("ImageUrl"), Is.False);
        });

        string databasePath = Path.Combine(_root, "pvn_data.db");
        using (LiteDatabase database = new(databasePath))
        {
            ILiteCollection<BsonDocument> raw = database.GetCollection<BsonDocument>("galgame");
            raw.Upsert(document);
            BsonDocument storedCharacter = raw.FindById(game.Uuid)["Characters"].AsArray[0].AsDocument;
            Assert.Multiple(() =>
            {
                Assert.That(storedCharacter.ContainsKey("PreviewImageUrl"), Is.False);
                Assert.That(storedCharacter.ContainsKey("ImageUrl"), Is.False);
            });
        }

        using (LiteDatabase database = new(databasePath))
        {
            Galgame? stored = database.GetCollection<Galgame>("galgame").FindById(game.Uuid);
            Assert.That(stored, Is.Not.Null);
            GalgameCharacter character = stored!.Characters.Single();
            Assert.Multiple(() =>
            {
                Assert.That(character.Name, Is.EqualTo("角色"));
                Assert.That(character.Ids, Is.Not.Null);
                Assert.That(character.Ids[(int)RssType.Bangumi], Is.EqualTo("7418"));
                Assert.That(character.Ids[(int)RssType.Vndb], Is.EqualTo("123"));
                Assert.That(character.PreviewImageUrl, Is.Null);
                Assert.That(character.ImageUrl, Is.Null);
            });
        }
    }

    [Test]
    public void LiteDbRoundTrip_LegacyCharacterWithoutIdsUsesDefaultArray()
    {
        Galgame game = CreateGame();
        BsonDocument document = ManagedPathHelper.ToStorageDocument(game, _root);
        document["Characters"].AsArray[0].AsDocument.Remove("Ids");
        string databasePath = Path.Combine(_root, "pvn_data.db");
        using (LiteDatabase database = new(databasePath))
        {
            database.GetCollection<BsonDocument>("galgame").Upsert(document);
        }

        using (LiteDatabase database = new(databasePath))
        {
            Galgame? stored = database.GetCollection<Galgame>("galgame").FindById(game.Uuid);
            Assert.That(stored, Is.Not.Null);
            GalgameCharacter character = stored!.Characters.Single();
            Assert.Multiple(() =>
            {
                Assert.That(character.Name, Is.EqualTo("角色"));
                Assert.That(character.Ids, Is.Not.Null);
                Assert.That(character.Ids.Length, Is.EqualTo(Galgame.PhraserNumber));
                Assert.That(character.Ids[(int)RssType.Bangumi], Is.Null);
                Assert.That(character.Ids[(int)RssType.Vndb], Is.Null);
            });
        }
    }

    private static Galgame CreateGame()
    {
        GalgameCharacter character = new()
        {
            Name = "角色",
            PreviewImageUrl = "https://example.invalid/preview.jpg",
            ImageUrl = "https://example.invalid/image.jpg",
        };
        character.Ids[(int)RssType.Bangumi] = "7418";
        character.Ids[(int)RssType.Vndb] = "123";
        Galgame game = new("游戏") { Uuid = Guid.NewGuid() };
        game.Characters.Add(character);
        return game;
    }
}
