using System.IO.Compression;
using System.Text;
using GalgameManager.Helpers;
using Newtonsoft.Json.Linq;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ProducerDataHelperTest
{
    [Test]
    public void FindUniqueByName_PrimaryNameReturnsProducerWithDetails()
    {
        Producer? producer = ProducerDataHelper.FindUniqueByName("闇雲通信");

        Assert.That(producer, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(producer!.Id, Is.EqualTo("p1"));
            Assert.That(producer.Latin, Is.EqualTo("Yamikumo-Communications"));
            Assert.That(producer.Website, Is.Not.Empty);
            Assert.That(producer.Description, Is.Not.Empty);
        });
    }

    [Test]
    public void FindUniqueByName_AliasAndNormalizationReturnSameProducer()
    {
        Producer? producer = ProducerDataHelper.FindUniqueByName(" Ｙａｍｉｔｓｕ ");

        Assert.That(producer?.Id, Is.EqualTo("p1"));
    }

    [Test]
    public void FindUniqueByName_AmbiguousNameReturnsNull()
    {
        Assert.That(ProducerDataHelper.FindUniqueByName("flat"), Is.Null);
    }

    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("null")]
    [TestCase("不存在的制作公司")]
    public void FindUniqueByName_InvalidOrMissingNameReturnsNull(string? name)
    {
        Assert.That(ProducerDataHelper.FindUniqueByName(name), Is.Null);
    }

    [Test]
    public void Producer_LegacyConstructorIgnoresNullLiteralNames()
    {
        Producer producer = new("p0", "Name", "null", ["Alias"]);

        Assert.Multiple(() =>
        {
            Assert.That(producer.Names, Is.EqualTo(new[] { "Name", "Alias" }));
            Assert.That(producer.Website, Is.Empty);
            Assert.That(producer.Description, Is.Empty);
        });
    }

    [Test]
    public void StreamingLoader_MatchesLegacyJTokenPathForShippedData()
    {
        string gzPath = FindRepoFile("GalgameManager/Assets/Data/producers.json.gz");
        (List<Producer> legacyProducers, Dictionary<string, Producer?> legacyNames) = LoadLegacy(gzPath);
        ProducerDataHelper.ProducerIndex streaming = ProducerDataHelper.LoadFromPath(gzPath);

        AssertIndexesEqual(streaming, legacyProducers, legacyNames);
        Assert.That(streaming.ByNormalizedName.Values.Any(value => value is null), Is.True,
            "应保留重名冲突的 null 槽位");
    }

    [Test]
    public void LoadFromPath_NonStringValues_MatchLegacyJTokenSemantics()
    {
        string dir = Path.Combine(Path.GetTempPath(), "PotatoVN.Test", "ProducerDataHelper",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            string path = Path.Combine(dir, "producers.json.gz");
            string json = """
                [
                  {"id":123,"name":"NumberId","latin":null,"alias":" a \n null \n\n b ","website":false,"description":" null "},
                  {"id":"p2","name":"","alias":"ignored"},
                  {"id":"p3","name":"NullLiteralName","latin":"null","alias":"\n"},
                  {"id":"p4","name":"Shared","alias":"alias1"},
                  {"id":"p5","name":"alias1"},
                  {"id":"p6","name":"  Trimmed Name  ","latin":" Ｌａｔｉｎ ","alias":" x \n null \n y "}
                ]
                """;
            using (FileStream fs = File.Create(path))
            using (GZipStream gz = new(fs, CompressionLevel.Optimal))
            {
                byte[] bytes = Encoding.UTF8.GetBytes(json);
                gz.Write(bytes, 0, bytes.Length);
            }

            (List<Producer> legacyProducers, Dictionary<string, Producer?> legacyNames) = LoadLegacy(path);
            ProducerDataHelper.ProducerIndex streaming = ProducerDataHelper.LoadFromPath(path);

            AssertIndexesEqual(streaming, legacyProducers, legacyNames);
            Assert.Multiple(() =>
            {
                Producer first = streaming.Producers[0];
                Assert.That(first.Id, Is.EqualTo("123"));
                Assert.That(first.Latin, Is.Empty);
                Assert.That(first.Website, Is.EqualTo("False"));
                Assert.That(first.Description, Is.Empty);
                Assert.That(first.Alias, Is.EqualTo(new[] { "a", "b" }));
                Assert.That(streaming.Producers.Single(p => p.Id == "p6").Name,
                    Is.EqualTo("  Trimmed Name  "));
            });
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static void AssertIndexesEqual(ProducerDataHelper.ProducerIndex streaming,
        List<Producer> legacyProducers, Dictionary<string, Producer?> legacyNames)
    {
        Assert.Multiple(() =>
        {
            Assert.That(streaming.Producers, Has.Count.EqualTo(legacyProducers.Count));
            Assert.That(streaming.ByNormalizedName.Keys, Is.EquivalentTo(legacyNames.Keys));
        });
        for (var i = 0; i < legacyProducers.Count; i++)
        {
            Producer expected = legacyProducers[i];
            Producer actual = streaming.Producers[i];
            Assert.Multiple(() =>
            {
                Assert.That(actual.Id, Is.EqualTo(expected.Id), $"Id mismatch at {i}");
                Assert.That(actual.Name, Is.EqualTo(expected.Name), $"Name mismatch at {i}");
                Assert.That(actual.Latin, Is.EqualTo(expected.Latin), $"Latin mismatch at {i}");
                Assert.That(actual.Alias, Is.EqualTo(expected.Alias), $"Alias mismatch at {i}");
                Assert.That(actual.Names, Is.EqualTo(expected.Names), $"Names mismatch at {i}");
                Assert.That(actual.Website, Is.EqualTo(expected.Website), $"Website mismatch at {i}");
                Assert.That(actual.Description, Is.EqualTo(expected.Description), $"Description mismatch at {i}");
            });
        }
        foreach ((string key, Producer? expected) in legacyNames)
        {
            Producer? actual = streaming.ByNormalizedName[key];
            if (expected is null)
                Assert.That(actual, Is.Null, $"Normalized name '{key}' 应保持冲突 null");
            else
                Assert.That(actual?.Id, Is.EqualTo(expected.Id), $"Normalized name '{key}' 映射错误");
        }
    }

    private static string FindRepoFile(string relativePath)
    {
        DirectoryInfo? dir = new(AppContext.BaseDirectory);
        for (var i = 0; i < 12 && dir != null; i++, dir = dir.Parent)
        {
            string candidate = Path.Combine(dir.FullName, relativePath);
            if (File.Exists(candidate)) return candidate;
        }
        Assert.Fail($"未找到 {relativePath}");
        return string.Empty;
    }

    private static (List<Producer> Producers, Dictionary<string, Producer?> ByName) LoadLegacy(string path)
    {
        List<Producer> producers = [];
        Dictionary<string, Producer?> byNormalizedName = new(StringComparer.OrdinalIgnoreCase);
        JToken? json = GzipJsonFile.Parse(path);
        if (json is null) return (producers, byNormalizedName);

        List<JToken> producersJson = json.ToObject<List<JToken>>()!;
        foreach (JToken dev in producersJson)
        {
            if (string.IsNullOrEmpty(dev["name"]!.ToString())) continue;
            List<string> aliases = (ReadString(dev, "alias") ?? string.Empty)
                .Split('\n')
                .Select(alias => alias.Trim())
                .Where(alias => alias.Length > 0 && !IsNullLiteral(alias))
                .ToList();
            Producer producer = new(
                dev["id"]!.ToString(),
                dev["name"]!.ToString(),
                ReadString(dev, "latin") ?? string.Empty,
                aliases,
                ReadString(dev, "website") ?? string.Empty,
                ReadString(dev, "description") ?? string.Empty);
            producers.Add(producer);
            foreach (string producerName in producer.Names)
            {
                string? normalized = NormalizeName(producerName);
                if (normalized is null) continue;
                if (byNormalizedName.TryGetValue(normalized, out Producer? existing))
                {
                    if (existing is not null && !string.Equals(existing.Id, producer.Id, StringComparison.Ordinal))
                        byNormalizedName[normalized] = null;
                }
                else
                {
                    byNormalizedName[normalized] = producer;
                }
            }
        }
        return (producers, byNormalizedName);
    }

    private static string? ReadString(JToken token, string property)
    {
        string? value = token[property]?.ToString();
        if (string.IsNullOrWhiteSpace(value)) return null;
        value = value.Trim();
        return IsNullLiteral(value) ? null : value;
    }

    private static string? NormalizeName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = value.Trim().Normalize(NormalizationForm.FormKC);
        return IsNullLiteral(normalized) ? null : normalized;
    }

    private static bool IsNullLiteral(string value) =>
        string.Equals(value.Trim(), "null", StringComparison.OrdinalIgnoreCase);
}
