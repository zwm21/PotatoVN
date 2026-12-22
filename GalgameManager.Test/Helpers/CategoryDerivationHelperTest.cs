using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class CategoryDerivationHelperTest
{
    [Test]
    public void TryGetReleaseYear_HandlesValidAndSentinelDates()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CategoryDerivationHelper.TryGetReleaseYear(null), Is.Null);
            Assert.That(CategoryDerivationHelper.TryGetReleaseYear(new Galgame { ReleaseDate = DateTime.MinValue }), Is.Null);
            Assert.That(CategoryDerivationHelper.TryGetReleaseYear(new Galgame { ReleaseDate = new DateTime(1, 5, 20) }), Is.Null);
            Assert.That(CategoryDerivationHelper.TryGetReleaseYear(new Galgame { ReleaseDate = new DateTime(1900, 1, 1) }), Is.Null);
            Assert.That(CategoryDerivationHelper.TryGetReleaseYear(new Galgame { ReleaseDate = new DateTime(1998, 3, 15) }),
                Is.EqualTo(1998));
            Assert.That(CategoryDerivationHelper.TryGetReleaseYear(new Galgame { ReleaseDate = new DateTime(2025, 12, 31) }),
                Is.EqualTo(2025));
        });
    }

    [TestCase(0, PlayTimeBucket.Zero)]
    [TestCase(-5, PlayTimeBucket.Zero)]
    [TestCase(1, PlayTimeBucket.Under2Hours)]
    [TestCase(119, PlayTimeBucket.Under2Hours)]
    [TestCase(120, PlayTimeBucket.From2To10Hours)]
    [TestCase(599, PlayTimeBucket.From2To10Hours)]
    [TestCase(600, PlayTimeBucket.From10To30Hours)]
    [TestCase(1799, PlayTimeBucket.From10To30Hours)]
    [TestCase(1800, PlayTimeBucket.Over30Hours)]
    public void GetPlayTimeBucket_ClassifiesBoundaries(int minutes, PlayTimeBucket expected)
    {
        Assert.That(CategoryDerivationHelper.GetPlayTimeBucket(minutes), Is.EqualTo(expected));
    }

    [Test]
    public void DeterministicGuids_AreStableAndDistinct()
    {
        Guid y2024A = CategoryDerivationHelper.GetReleaseYearCategoryId(2024);
        Guid y2024B = CategoryDerivationHelper.GetReleaseYearCategoryId(2024);
        Guid y2025 = CategoryDerivationHelper.GetReleaseYearCategoryId(2025);
        Guid yUnknown = CategoryDerivationHelper.GetReleaseYearCategoryId(null);

        Assert.Multiple(() =>
        {
            Assert.That(y2024A, Is.EqualTo(y2024B));
            Assert.That(y2024A, Is.Not.EqualTo(y2025));
            Assert.That(y2024A, Is.Not.EqualTo(yUnknown));
            Assert.That(yUnknown, Is.EqualTo(CategoryDerivationHelper.UnknownYearCategoryId));
        });
    }

    [Test]
    public void SortCategories_ReleaseYearDefault_OrdersNewestFirstAndUnknownLast()
    {
        Category cUnknown = new("未知年份") { Id = CategoryDerivationHelper.UnknownYearCategoryId };
        Category c2019 = new("2019") { Id = CategoryDerivationHelper.GetReleaseYearCategoryId(2019) };
        Category c2025 = new("2025") { Id = CategoryDerivationHelper.GetReleaseYearCategoryId(2025) };
        Category c2022 = new("2022") { Id = CategoryDerivationHelper.GetReleaseYearCategoryId(2022) };

        List<Category> sorted = CategoryDerivationHelper.SortCategories(
            [cUnknown, c2019, c2025, c2022],
            CategoryGroupType.ReleaseYear,
            CategorySortKey.Default,
            descending: false);

        Assert.That(sorted, Is.EqualTo(new[] { c2025, c2022, c2019, cUnknown }));
    }

    [Test]
    public void SortCategories_TagAndGameCount_RespectOrderAndDirection()
    {
        Category few = new("A") { LastPlayed = new DateTime(2024, 1, 1) };
        few.GalgamesX.Add(new Galgame("1"));
        Category many = new("B") { LastPlayed = new DateTime(2023, 1, 1) };
        many.GalgamesX.AddRange([new Galgame("2"), new Galgame("3")]);

        List<Category> tagDefault = CategoryDerivationHelper.SortCategories(
            [few, many], CategoryGroupType.Tag, CategorySortKey.Default, descending: false);
        List<Category> countAsc = CategoryDerivationHelper.SortCategories(
            [many, few], CategoryGroupType.ReleaseYear, CategorySortKey.GameCount, descending: false);
        List<Category> countDesc = CategoryDerivationHelper.SortCategories(
            [few, many], CategoryGroupType.ReleaseYear, CategorySortKey.GameCount, descending: true);
        List<Category> lastPlayedDesc = CategoryDerivationHelper.SortCategories(
            [many, few], CategoryGroupType.ReleaseYear, CategorySortKey.LastPlayed, descending: true);

        Assert.Multiple(() =>
        {
            Assert.That(tagDefault, Is.EqualTo(new[] { many, few }));
            Assert.That(countAsc, Is.EqualTo(new[] { few, many }));
            Assert.That(countDesc, Is.EqualTo(new[] { many, few }));
            Assert.That(lastPlayedDesc, Is.EqualTo(new[] { few, many }));
        });
    }

    [Test]
    public void SeiyuGroup_IsVirtualAndSortsLikeStaff()
    {
        Category few = new("A") { Id = Guid.NewGuid() };
        few.GalgamesX.Add(new Galgame("1"));
        Category many = new("B") { Id = Guid.NewGuid() };
        many.GalgamesX.AddRange([new Galgame("2"), new Galgame("3")]);

        List<Category> seiyuSorted = CategoryDerivationHelper.SortCategories(
            [few, many], CategoryGroupType.Seiyu, CategorySortKey.Default, descending: false);
        List<Category> staffSorted = CategoryDerivationHelper.SortCategories(
            [few, many], CategoryGroupType.Staff, CategorySortKey.Default, descending: false);

        Assert.Multiple(() =>
        {
            Assert.That(CategoryDerivationHelper.IsVirtualGroupType(CategoryGroupType.Seiyu), Is.True);
            Assert.That(CategoryDerivationHelper.IsVirtualGroupId(CategoryDerivationHelper.SeiyuGroupId), Is.True);
            Assert.That(seiyuSorted, Is.EqualTo(new[] { many, few }));
            Assert.That(seiyuSorted, Is.EqualTo(staffSorted));
        });
    }

    [Test]
    public void SortCategories_DeveloperDefault_UsesGameCountNameAndIdWithoutChangingOtherSortKeys()
    {
        Category many = new("Zulu") { Id = Guid.NewGuid(), LastPlayed = new DateTime(2020, 1, 1) };
        many.GalgamesX.AddRange([new Galgame("1"), new Galgame("2"), new Galgame("3")]);
        Category alpha = new("Alpha") { Id = Guid.NewGuid(), LastPlayed = new DateTime(2025, 1, 1) };
        alpha.GalgamesX.AddRange([new Galgame("4"), new Galgame("5")]);
        Category beta = new("beta") { Id = Guid.NewGuid(), LastPlayed = new DateTime(2023, 1, 1) };
        beta.GalgamesX.AddRange([new Galgame("6"), new Galgame("7")]);
        Category sameLarge = new("Same")
        {
            Id = new Guid("00000000-0000-0000-0000-000000000002"),
            LastPlayed = new DateTime(2024, 1, 1),
        };
        sameLarge.GalgamesX.Add(new Galgame("8"));
        Category sameSmall = new("Same")
        {
            Id = new Guid("00000000-0000-0000-0000-000000000001"),
            LastPlayed = new DateTime(2022, 1, 1),
        };
        sameSmall.GalgamesX.Add(new Galgame("9"));
        Category[] input = [sameLarge, beta, many, sameSmall, alpha];

        List<Category> byDefault = CategoryDerivationHelper.SortCategories(
            input, CategoryGroupType.Developer, CategorySortKey.Default, descending: false);
        List<Category> byName = CategoryDerivationHelper.SortCategories(
            input, CategoryGroupType.Developer, CategorySortKey.Name, descending: false);
        List<Category> byCountDescending = CategoryDerivationHelper.SortCategories(
            input, CategoryGroupType.Developer, CategorySortKey.GameCount, descending: true);
        List<Category> byCountAscending = CategoryDerivationHelper.SortCategories(
            input, CategoryGroupType.Developer, CategorySortKey.GameCount, descending: false);
        List<Category> byLastPlayed = CategoryDerivationHelper.SortCategories(
            input, CategoryGroupType.Developer, CategorySortKey.LastPlayed, descending: true);

        Assert.Multiple(() =>
        {
            Assert.That(byDefault, Is.EqualTo(new[] { many, alpha, beta, sameSmall, sameLarge }));
            Assert.That(byName, Is.EqualTo(new[] { alpha, beta, sameSmall, sameLarge, many }));
            Assert.That(byCountDescending, Is.EqualTo(new[] { many, alpha, beta, sameSmall, sameLarge }));
            Assert.That(byCountAscending, Is.EqualTo(new[] { sameSmall, sameLarge, alpha, beta, many }));
            Assert.That(byLastPlayed, Is.EqualTo(new[] { alpha, sameLarge, beta, sameSmall, many }));
        });
    }

    [Test]
    public void SelectRepresentativeImage_IgnoresDefaultAndPrefersRecentPlayed()
    {
        Galgame defaultOnly = new("Default") { ImagePath = Galgame.DefaultImagePath, LastPlayTime = new DateTime(2025, 1, 1) };
        Galgame older = new("Older") { ImagePath = @"C:\covers\older.png", LastPlayTime = new DateTime(2024, 1, 1) };
        Galgame newer = new("Newer") { ImagePath = @"C:\covers\newer.png", LastPlayTime = new DateTime(2024, 6, 1) };

        Assert.Multiple(() =>
        {
            Assert.That(CategoryDerivationHelper.SelectRepresentativeImage([defaultOnly]), Is.Empty);
            Assert.That(CategoryDerivationHelper.SelectRepresentativeImage([defaultOnly, older, newer]),
                Is.EqualTo(@"C:\covers\newer.png"));
        });
    }

    [Test]
    public void SelectRepresentativeImage_UsesRatingThenNameAndKeepsFirstOnFullTie()
    {
        DateTime lastPlayed = new(2025, 1, 1);
        Galgame lowerRated = new("A") { ImagePath = "lower", Rating = 4, LastPlayTime = lastPlayed };
        Galgame higherRated = new("Z") { ImagePath = "higher", Rating = 5, LastPlayTime = lastPlayed };
        Galgame nameFirst = new("A") { ImagePath = "name-first", Rating = 5, LastPlayTime = lastPlayed };
        Galgame fullTie = new("A") { ImagePath = "full-tie", Rating = 5, LastPlayTime = lastPlayed };

        Assert.Multiple(() =>
        {
            Assert.That(CategoryDerivationHelper.SelectRepresentativeImage([lowerRated, higherRated]),
                Is.EqualTo("higher"));
            Assert.That(CategoryDerivationHelper.SelectRepresentativeImage([higherRated, nameFirst]),
                Is.EqualTo("name-first"));
            Assert.That(CategoryDerivationHelper.SelectRepresentativeImage([nameFirst, fullTie]),
                Is.EqualTo("name-first"));
        });
    }

    [Test]
    public void ResolveDisplayImagePath_UsesCustomImageOrRepresentativeFallbackWithoutMutatingCategory()
    {
        Category custom = new("自定义图片") { ImagePath = @"C:\images\custom.png" };
        Category fallback = new("状态分类");
        Galgame older = new("旧游戏") { ImagePath = @"C:\images\older.png", LastPlayTime = new DateTime(2024, 1, 1) };
        Galgame newer = new("新游戏") { ImagePath = @"C:\images\newer.png", LastPlayTime = new DateTime(2025, 1, 1) };
        fallback.GalgamesX.AddRange([older, newer]);
        Category noCover = new("无封面分类");
        noCover.GalgamesX.Add(new Galgame("默认封面") { ImagePath = Galgame.DefaultImagePath });

        Assert.Multiple(() =>
        {
            Assert.That(CategoryDerivationHelper.ResolveDisplayImagePath(null, true), Is.Empty);
            Assert.That(CategoryDerivationHelper.ResolveDisplayImagePath(custom, true),
                Is.EqualTo(@"C:\images\custom.png"));
            Assert.That(CategoryDerivationHelper.ResolveDisplayImagePath(fallback, true),
                Is.EqualTo(@"C:\images\newer.png"));
            Assert.That(CategoryDerivationHelper.ResolveDisplayImagePath(fallback, false), Is.Empty);
            Assert.That(CategoryDerivationHelper.ResolveDisplayImagePath(noCover, true), Is.Empty);
            Assert.That(fallback.ImagePath, Is.Empty);
        });
    }

    [Test]
    public void Filters_ReleaseYearAndPlayTime_MatchCorrectGames()
    {
        Galgame g2024 = new("2024Game") { ReleaseDate = new DateTime(2024, 8, 1), TotalPlayTime = 300 };
        Galgame gUnknown = new("UnknownGame") { ReleaseDate = DateTime.MinValue, TotalPlayTime = 0 };

        ReleaseYearFilter year2024 = new(2024);
        ReleaseYearFilter yearUnknown = new(null);
        PlayTimeFilter bucket2To10 = new(PlayTimeBucket.From2To10Hours);

        Assert.Multiple(() =>
        {
            Assert.That(year2024.Apply(g2024), Is.True);
            Assert.That(year2024.Apply(gUnknown), Is.False);
            Assert.That(yearUnknown.Apply(gUnknown), Is.True);
            Assert.That(yearUnknown.Apply(g2024), Is.False);
            Assert.That(bucket2To10.Apply(g2024), Is.True);
            Assert.That(bucket2To10.Apply(gUnknown), Is.False);
        });
    }

    [Test]
    public void SortCategories_SameNameCategories_BreaksTiesDeterministicallyById()
    {
        Guid smallerId = new("00000000-0000-0000-0000-000000000001");
        Guid largerId = new("00000000-0000-0000-0000-000000000002");
        Category first = new("同名画师") { Id = smallerId, LastPlayed = new DateTime(2024, 1, 1) };
        Category second = new("同名画师") { Id = largerId, LastPlayed = new DateTime(2024, 1, 1) };
        first.GalgamesX.Add(new Galgame("G1"));
        second.GalgamesX.Add(new Galgame("G2"));

        List<Category> byName = CategoryDerivationHelper.SortCategories(
            [second, first], CategoryGroupType.Staff, CategorySortKey.Name, descending: false);
        List<Category> byCount = CategoryDerivationHelper.SortCategories(
            [second, first], CategoryGroupType.Staff, CategorySortKey.GameCount, descending: true);
        List<Category> byLastPlayed = CategoryDerivationHelper.SortCategories(
            [second, first], CategoryGroupType.Staff, CategorySortKey.LastPlayed, descending: true);
        List<Category> byDefault = CategoryDerivationHelper.SortCategories(
            [second, first], CategoryGroupType.Staff, CategorySortKey.Default, descending: false);

        Assert.Multiple(() =>
        {
            Assert.That(byName, Is.EqualTo(new[] { first, second }));
            Assert.That(byCount, Is.EqualTo(new[] { first, second }));
            Assert.That(byLastPlayed, Is.EqualTo(new[] { first, second }));
            Assert.That(byDefault, Is.EqualTo(new[] { first, second }));
        });
    }
}
