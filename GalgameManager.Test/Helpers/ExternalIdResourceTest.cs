using System.Xml.Linq;
using NUnit.Framework;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class ExternalIdResourceTest
{
    private static readonly XNamespace XamlNamespace = "http://schemas.microsoft.com/winfx/2006/xaml";
    private static readonly string[] ExpectedUids =
    [
        "ExternalId_SectionTitle",
        "ExternalId_Help",
        "ExternalId_Bangumi",
        "ExternalId_Vndb",
    ];

    [TestCase("GalgameCharacterPage.xaml")]
    [TestCase("ProducerPage.xaml")]
    [TestCase("StaffPage.xaml")]
    public void ExternalIdTextBlocks_UseTextSuffixAndExistInAllLanguages(string xamlFileName)
    {
        string repoRoot = FindRepositoryRoot();
        XDocument xaml = XDocument.Load(Path.Combine(repoRoot, "GalgameManager", "Views", xamlFileName));
        string[] textKeys = xaml.Descendants()
            .Where(element => element.Name.LocalName == "TextBlock")
            .Select(element => (string?)element.Attribute(XamlNamespace + "Uid"))
            .Where(key => key?.StartsWith("ExternalId_", StringComparison.Ordinal) == true)
            .Select(key => key!)
            .Distinct()
            .ToArray();

        Assert.That(textKeys, Is.EquivalentTo(ExpectedUids));
        string[] expectedResourceKeys = ExpectedUids.Select(key => key + ".Text").ToArray();

        foreach (string language in new[] { "zh-CN", "en-US", "ja-JP" })
        {
            XDocument resources = XDocument.Load(Path.Combine(repoRoot, "GalgameManager", "Strings", language,
                "Resources.resw"));
            HashSet<string> resourceKeys = resources.Descendants("data")
                .Select(element => (string?)element.Attribute("name"))
                .Where(key => key is not null)
                .Select(key => key!)
                .ToHashSet(StringComparer.Ordinal);

            Assert.Multiple(() =>
            {
                Assert.That(resourceKeys, Is.SupersetOf(expectedResourceKeys), language);
                foreach (string uid in ExpectedUids)
                    Assert.That(resourceKeys, Does.Not.Contain(uid), language);
            });
        }
    }

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GalgameManager", "Views", "StaffPage.xaml")))
                return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("无法定位 PotatoVN 仓库根目录");
    }
}
