using GalgameManager.Helpers;
using GalgameManager.Helpers.API.Bgm;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class BgmDeveloperMatchingTest
{
    [Test]
    public void MatchDeveloperPersonId_SingleDeveloperMatchesEvenWithTranslatedName()
    {
        Category category = new("ゆずソフト");
        Producer producer = new("p98", "ゆずソフト", "Yuzusoft", []);
        HashSet<string> candidates = BgmPhraser.BuildDeveloperCandidateNames(category, producer);
        List<RelatedPersonDto> persons =
        [
            new() { id = 7175, name = "柚子软件", type = PersonTypeDto.company, career = [], relation = "开发" },
            new() { id = 1001, name = "某画师", type = PersonTypeDto.person, career = [], relation = "原画" },
        ];

        Assert.Multiple(() =>
        {
            Assert.That(BgmPhraser.MatchDeveloperPersonId(persons, candidates, allowSingleDeveloperFallback: true),
                Is.EqualTo(7175));
            Assert.That(BgmPhraser.MatchDeveloperPersonId(persons, candidates, allowSingleDeveloperFallback: false),
                Is.Null);
        });
    }

    [Test]
    public void MatchDeveloperPersonId_CoProductionRequiresNameMatch()
    {
        Category category = new("SMEE");
        Producer producer = new("p328", "SMEE", "SMEE", []);
        HashSet<string> candidates = BgmPhraser.BuildDeveloperCandidateNames(category, producer);
        List<RelatedPersonDto> persons =
        [
            new() { id = 7418, name = "ｓｍｅｅ", type = PersonTypeDto.company, career = [], relation = "开发" },
            new() { id = 7417, name = "HOOKSOFT", type = PersonTypeDto.company, career = [], relation = "开发" },
        ];
        HashSet<string> unrelated = BgmPhraser.BuildDeveloperCandidateNames(new Category("UnknownCo"), null);

        Assert.Multiple(() =>
        {
            Assert.That(BgmPhraser.MatchDeveloperPersonId(persons, candidates), Is.EqualTo(7418));
            Assert.That(BgmPhraser.MatchDeveloperPersonId(persons, unrelated), Is.Null);
        });
    }

    [Test]
    public void MatchSearchedDeveloperId_FiltersToUniqueCompanyOrCombination()
    {
        HashSet<string> candidates = BgmPhraser.BuildDeveloperCandidateNames(new Category("SMEE"), null);
        List<PersonDto> results =
        [
            new() { id = 999, name = "SMEE", type = PersonTypeDto.person, career = [], short_summary = "" },
            new() { id = 7418, name = "SMEE", type = PersonTypeDto.company, career = [], short_summary = "" },
        ];
        List<PersonDto> ambiguous =
        [
            new() { id = 1, name = "SMEE", type = PersonTypeDto.company, career = [], short_summary = "" },
            new() { id = 2, name = "SMEE", type = PersonTypeDto.combination, career = [], short_summary = "" },
        ];

        Assert.Multiple(() =>
        {
            Assert.That(BgmPhraser.MatchSearchedDeveloperId(results, candidates), Is.EqualTo(7418));
            Assert.That(BgmPhraser.MatchSearchedDeveloperId(ambiguous, candidates), Is.Null);
        });
    }

    [TestCase(PersonTypeDto.company, "开发", true)]
    [TestCase(PersonTypeDto.company, "发行", true)]
    [TestCase(PersonTypeDto.company, "音乐", true)]
    [TestCase(PersonTypeDto.combination, "开发", true)]
    [TestCase(PersonTypeDto.combination, "发行", true)]
    [TestCase(PersonTypeDto.combination, "音乐", false)]
    [TestCase(PersonTypeDto.combination, "主题歌演出", false)]
    [TestCase(PersonTypeDto.combination, "", false)]
    [TestCase(PersonTypeDto.person, "开发", false)]
    [TestCase(PersonTypeDto.person, "剧本", false)]
    public void IsCompanyStaffEntry_FiltersCompaniesWithoutDroppingGroupsOrPeople(
        PersonTypeDto type, string relation, bool expected)
    {
        RelatedPersonDto dto = new()
        {
            id = 1,
            name = "Test",
            type = type,
            career = [PersonCareerDto.producer],
            relation = relation,
        };

        Assert.That(BgmPhraser.IsCompanyStaffEntry(dto), Is.EqualTo(expected));
    }
}
