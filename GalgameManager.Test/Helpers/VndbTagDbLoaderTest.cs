using GalgameManager.Helpers;
using GalgameManager.Helpers.Phrase;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class VndbTagDbLoaderTest
{
    [TestCase(false)]
    [TestCase(true)]
    public void StreamingLoader_MatchesLegacyJTokenPath(bool translate)
    {
        Dictionary<int, (string Name, string Category)> legacy = LoadLegacy(translate);
        Dictionary<int, VndbTagEntry>? actual = VndbTagDbLoader.Load(translate);

        Assert.That(actual, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(actual!.Count, Is.EqualTo(legacy.Count));
            Assert.That(actual.Keys, Is.EquivalentTo(legacy.Keys));
            foreach ((int id, (string name, string category)) in legacy)
            {
                Assert.That(actual[id].Name, Is.EqualTo(name), $"name mismatch id={id}");
                Assert.That(actual[id].Category, Is.EqualTo(category), $"category mismatch id={id}");
            }
        });
        if (translate)
            Assert.That(actual![1].Name, Is.EqualTo("主题"));
        else
            Assert.That(actual![1].Name, Is.EqualTo("Theme"));
    }

    private static Dictionary<int, (string Name, string Category)> LoadLegacy(bool translate)
    {
        Dictionary<int, JToken> tagDb = new();
        JToken? json = GzipJsonFile.Parse(@"Assets\Data\vndb-tags-latest.json.gz");
        Assert.That(json, Is.Not.Null);
        List<JToken> tags = json!.ToObject<List<JToken>>()!;
        foreach (JToken tag in tags)
            tagDb.Add(int.Parse(tag["id"]!.ToString()), tag);

        if (translate)
        {
            JToken? translationJson = GzipJsonFile.Parse(@"Assets\Data\vndb-tags-translation.json.gz");
            Assert.That(translationJson, Is.Not.Null);
            try
            {
                foreach (JToken tag in tagDb.Values)
                {
                    string? originalName = tag["name"]?.ToString();
                    if (originalName != null && translationJson![originalName] != null)
                        tag["name"] = translationJson[originalName]!.ToString();
                }
            }
            catch (Exception)
            {
                // 与原实现一致
            }
        }

        return tagDb.ToDictionary(pair => pair.Key,
            pair => (pair.Value["name"]!.ToString(), pair.Value["cat"]?.ToString() ?? string.Empty));
    }
}
