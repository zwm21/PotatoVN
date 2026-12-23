using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Services;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;
using TinyPinyin;

namespace GalgameManager.Test.Services;

[TestFixture]
public class SearchFilterRandomizedDifferentialTest : ServiceTestBase
{
    private const int Seed = 20261223;
    private const int Rounds = 600;

    private static readonly string[] TextPool =
    [
        "标签", "校园", "魔法", "中文 名称", "タグ", "ゆずソフト", "サクラノ詩",
        "Tag_One", "A-B C", "Hello World", "A_B", "A-B", "AB", "a b",
        "!!!", "___", "---", "a b_c-d", "Σigma", "emoji😀", "123", "v1.2",
        "ASCII", "123456", "ｶﾀｶﾅ", "ひらがな", "漢字English123", "标签Tag123",
        "ゆずソフトHTML", "〇", "龥", "龦", "𠀀", "　", "！？", "「」", "〜", "\0",
    ];

    [Test]
    public async Task SearchSuggestions_MatchOriginalReferenceFor600Rounds()
    {
        Random random = new(Seed);
        GalgameCollectionService service = CreateGameService();
        List<Galgame> games = CreateRandomGames(random, 60);
        foreach (Galgame game in games)
            service.Galgames.Add(game);
        SearchTextCache.Instance.Clear();

        for (var round = 0; round < Rounds; round++)
        {
            if (round % 25 == 0)
                MutateGame(random, games);
            if (round % 50 == 0)
                SearchTextCache.Instance.Clear();
            string query = CreateQuery(random, games);
            bool searchName = random.Next(2) == 0;
            bool searchDeveloper = random.Next(2) == 0;
            bool searchTag = random.Next(2) == 0;
            bool searchChineseName = random.Next(2) == 0;
            bool searchOriginalName = random.Next(2) == 0;

            List<string> expected = ReferenceSuggestions(games, query, searchName, searchDeveloper,
                searchTag, searchChineseName, searchOriginalName);
            List<string> actual = await service.GetSearchSuggestions(query, searchName, searchDeveloper,
                searchTag, searchChineseName, searchOriginalName);

            Assert.That(actual, Is.EqualTo(expected),
                $"Suggestion mismatch at seed={Seed}, round={round}, query={query}");
        }

        TestContext.Progress.WriteLine($"SEARCH_DIFF seed={Seed} rounds={Rounds} differences=0");
    }

    [Test]
    public async Task SearchSuggestions_PreservesCompareKeyCollisionOrder()
    {
        GalgameCollectionService service = CreateGameService();
        Galgame first = new("___") { Developer = "---", ChineseName = "!!!", OriginalName = "AB" };
        first.Tags.Value!.Add("A-B");
        first.Tags.Value!.Add("a b");
        Galgame second = new("___") { Developer = "A-B C", ChineseName = "AB", OriginalName = "a b_c-d" };
        second.Tags.Value!.Add("---");
        service.Galgames.Add(first);
        service.Galgames.Add(second);
        SearchTextCache.Instance.Clear();

        foreach (string query in new[] { "", "a", "___" })
        {
            List<string> expected = ReferenceSuggestions(service.Galgames.ToList(), query, true, true, true, true, true);
            List<string> actual = await service.GetSearchSuggestions(query);
            Assert.That(actual, Is.EqualTo(expected), $"Collision mismatch for query={query}");
        }
    }

    [Test]
    [NonParallelizable]
    public async Task SearchSuggestions_RebindsIndexWhenCultureChanges()
    {
        CultureInfo originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("en-US");
            GalgameCollectionService service = CreateGameService();
            service.Galgames.Add(new Galgame("I") { Developer = "I", ChineseName = "I", OriginalName = "I" });
            SearchTextCache.Instance.Clear();
            Assert.That(await service.GetSearchSuggestions("i"), Is.EqualTo(new[] { "I" }));

            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
            List<string> expected = ReferenceSuggestions(service.Galgames.ToList(), "i",
                true, true, true, true, true);
            List<string> actual = await service.GetSearchSuggestions("i");
            Assert.That(actual, Is.EqualTo(expected));
            Assert.That(actual, Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
            SearchTextCache.Instance.Clear();
        }
    }

    [Test]
    public async Task FilterSearch_MatchOriginalReferenceFor600Rounds()
    {
        Random random = new(Seed + 1);
        List<Galgame> games = CreateRandomGames(random, 40);
        FilterDataset dataset = CreateFilterDataset(games);
        await dataset.Service.InitAsync();
        SearchTextCache.Instance.Clear();

        for (var round = 0; round < Rounds; round++)
        {
            if (round % 20 == 0)
                MutateGame(random, games);
            if (round % 50 == 0)
                SearchTextCache.Instance.Clear();
            dataset.Service.Filters.Clear();
            int activeCount = random.Next(10);
            for (var i = 0; i < activeCount; i++)
                dataset.Service.Filters.Add(CreateRandomFilter(random, dataset));
            string query = CreateQuery(random, games);

            List<FilterBase> expected = ReferenceFilterSearch(games, dataset.Groups, dataset.StaffMap,
                dataset.Service.Filters.ToList(), query);
            List<FilterBase> actual = await dataset.Service.SearchFilters(query);

            Assert.That(actual.Select(FilterSignature), Is.EqualTo(expected.Select(FilterSignature)),
                $"Filter mismatch at seed={Seed + 1}, round={round}, query={query}\n" +
                $"Expected: {string.Join(", ", expected.Select(FilterSignature))}\n" +
                $"Actual:   {string.Join(", ", actual.Select(FilterSignature))}");
        }

        TestContext.Progress.WriteLine($"FILTER_DIFF seed={Seed + 1} rounds={Rounds} differences=0");
    }

    private GalgameCollectionService CreateGameService()
    {
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IJumpListService> jumpListService = new();
        Mock<IInfoService> infoService = new();
        Mock<IBgTaskService> bgTaskService = new();
        return new GalgameCollectionService(Settings, jumpListService.Object, sourceService.Object,
            infoService.Object, bgTaskService.Object, new WeakReferenceMessenger());
    }

    private static List<Galgame> CreateRandomGames(Random random, int count)
    {
        List<Galgame> games = [];
        for (var i = 0; i < count; i++)
        {
            Galgame game = new(RandomText(random))
            {
                Developer = RandomText(random),
                ChineseName = RandomText(random),
                OriginalName = RandomText(random),
            };
            int tagCount = random.Next(9);
            for (var j = 0; j < tagCount; j++)
                game.Tags.Value!.Add(RandomText(random));
            games.Add(game);
        }
        return games;
    }

    private static void MutateGame(Random random, List<Galgame> games)
    {
        Galgame game = games[random.Next(games.Count)];
        switch (random.Next(5))
        {
            case 0:
                game.Name.Value = RandomText(random);
                break;
            case 1:
                game.Developer.Value = RandomText(random);
                break;
            case 2:
                game.ChineseName.Value = RandomText(random);
                break;
            case 3:
                game.OriginalName.Value = RandomText(random);
                break;
            default:
                if (game.Tags.Value!.Count > 0 && random.Next(2) == 0)
                    game.Tags.Value.RemoveAt(random.Next(game.Tags.Value.Count));
                else
                    game.Tags.Value.Add(RandomText(random));
                break;
        }
    }

    private FilterDataset CreateFilterDataset(List<Galgame> games)
    {
        List<CategoryGroup> groups = [];
        Dictionary<Guid, Staff> staffMap = [];
        CategoryGroup developer = new("Developer", CategoryGroupType.Developer);
        AddCategories(random: new Random(Seed + 2), games, developer, 6, "Developer");
        groups.Add(developer);
        CategoryGroup engine = new("Engine", CategoryGroupType.Engine);
        AddCategories(new Random(Seed + 3), games, engine, 4, "Engine");
        groups.Add(engine);
        CategoryGroup custom = new("Custom", CategoryGroupType.Custom);
        AddCategories(new Random(Seed + 4), games, custom, 5, "Custom");
        groups.Add(custom);
        CategoryGroup status = new("Status", CategoryGroupType.Status);
        AddCategories(new Random(Seed + 5), games, status, 3, "Status");
        groups.Add(status);
        CategoryGroup years = new("Years", CategoryGroupType.ReleaseYear);
        for (var i = 0; i < 3; i++)
        {
            int year = 2020 + i;
            Category category = new(year.ToString())
            {
                Id = CategoryDerivationHelper.GetReleaseYearCategoryId(year),
            };
            foreach (Galgame game in games.Where((_, index) => index % 3 == i))
                category.Add(game);
            years.Categories.Add(category);
        }
        groups.Add(years);
        CategoryGroup playTimes = new("PlayTimes", CategoryGroupType.PlayTime);
        PlayTimeBucket[] buckets =
        [
            PlayTimeBucket.From2To10Hours,
            PlayTimeBucket.From10To30Hours,
            PlayTimeBucket.Over30Hours,
        ];
        for (var i = 0; i < buckets.Length; i++)
        {
            Category category = new(buckets[i].GetLocalized())
            {
                Id = CategoryDerivationHelper.GetPlayTimeBucketCategoryId(buckets[i]),
            };
            foreach (Galgame game in games.Where((_, index) => index % 3 == i))
                category.Add(game);
            playTimes.Categories.Add(category);
        }
        groups.Add(playTimes);
        CategoryGroup staffGroup = new("Staff", CategoryGroupType.Staff);
        CategoryGroup seiyuGroup = new("Seiyu", CategoryGroupType.Seiyu);
        for (var i = 0; i < 4; i++)
        {
            Staff staff = new() { JapaneseName = RandomText(new Random(Seed + 10 + i)) };
            staffMap[staff.Id] = staff;
            staffGroup.Categories.Add(new Category(staff.Name!) { Id = staff.Id });
            if (i % 2 == 0)
                seiyuGroup.Categories.Add(new Category(staff.Name!) { Id = staff.Id });
        }
        groups.Add(staffGroup);
        groups.Add(seiyuGroup);

        Mock<IStaffService> staffService = new();
        staffService.Setup(service => service.GetStaff(It.IsAny<Guid?>()))
            .Returns((Guid? id) => id is null ? null : staffMap.GetValueOrDefault(id.Value));
        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(service => service.GetCategoryGroupsAsync())
            .ReturnsAsync(new ObservableCollection<CategoryGroup>(groups));
        Mock<IGalgameSourceCollectionService> sourceService = new();
        GalgameCollectionService galgameService = new(Settings, new Mock<IJumpListService>().Object,
            sourceService.Object, new Mock<IInfoService>().Object, new Mock<IBgTaskService>().Object,
            new WeakReferenceMessenger());
        ObservableCollection<Galgame> gameCollection = new(games);
        galgameService.Galgames.Clear();
        foreach (Galgame game in gameCollection)
            galgameService.Galgames.Add(game);
        FilterService filterService = new(Settings, () => staffService.Object, () => categoryService.Object,
            () => sourceService.Object, () => galgameService);
        return new FilterDataset(filterService, groups, staffMap, galgameService);
    }

    private static void AddCategories(Random random, List<Galgame> games, CategoryGroup group, int count,
        string prefix)
    {
        for (var i = 0; i < count; i++)
        {
            Category category = new($"{prefix} {RandomText(random)}");
            foreach (Galgame game in games.Where((_, index) => index % count == i))
                category.Add(game);
            group.Categories.Add(category);
        }
    }

    private static FilterBase CreateRandomFilter(Random random, FilterDataset dataset)
    {
        List<FilterBase> candidates = dataset.Groups.SelectMany(group => group.Categories)
            .Select(category => (FilterBase)new CategoryFilter(category)).ToList();
        candidates.AddRange(dataset.StaffMap.Values.Select(staff => new StaffFilter(staff)));
        foreach (Galgame game in dataset.GameService.Galgames)
        {
            if (game.Tags.Value is null) continue;
            foreach (string tag in game.Tags.Value)
                candidates.Add(new TagFilter(tag));
        }
        candidates.Add(new ReleaseYearFilter(2020 + random.Next(3)));
        candidates.Add(new PlayTimeFilter(PlayTimeBucket.From2To10Hours));
        candidates.Add(new VirtualGameFilter());
        return candidates[random.Next(candidates.Count)];
    }

    private static string CreateQuery(Random random, List<Galgame> games)
    {
        List<string> sources = games.SelectMany(game => new[]
        {
            game.Name.Value, game.Developer.Value, game.ChineseName.Value, game.OriginalName.Value,
        }).Where(value => value is not null).Cast<string>().ToList();
        foreach (Galgame game in games)
        {
            if (game.Tags.Value is not null)
                sources.AddRange(game.Tags.Value);
        }
        sources.AddRange(TextPool);
        string source = sources[random.Next(sources.Count)];
        switch (random.Next(7))
        {
            case 0:
                return string.Empty;
            case 1:
                return source;
            case 2:
            {
                int start = random.Next(source.Length);
                int length = random.Next(1, source.Length - start + 1);
                return source.Substring(start, length);
            }
            case 3:
                return PinyinHelper.GetPinyinInitials(source).ToLower();
            case 4:
                return PinyinHelper.GetPinyin(source, string.Empty).ToLower();
            case 5:
                return WanaKanaShaapu.WanaKana.ToRomaji(source).ToLower();
            default:
                return $"missing-{random.Next(1_000_000)}";
        }
    }

    private static string RandomText(Random random) => TextPool[random.Next(TextPool.Length)];

    private static bool ReferenceContainX(string? self, string? target)
    {
        if (self == null || target == null) return false;
        self = self.ToLower().Replace(" ", string.Empty);
        target = target.ToLower().Replace(" ", string.Empty);
        if (self.Contains(target)) return true;
        if (!target.All(c => c <= 127)) return false;
        try
        {
            if (PinyinHelper.GetPinyinInitials(self).ToLower().Contains(target)) return true;
            if (PinyinHelper.GetPinyin(self, string.Empty).ToLower().Contains(target)) return true;
        }
        catch (Exception)
        {
        }
        try
        {
            if (WanaKanaShaapu.WanaKana.ToRomaji(self).ToLower().Contains(target)) return true;
        }
        catch (Exception)
        {
        }
        return false;
    }

    private static int ReferenceCompareX(string self, string target)
    {
        self = self.ToLower().Replace("_", string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        target = target.ToLower().Replace("_", string.Empty).Replace(" ", string.Empty).Replace("-", string.Empty);
        return string.Compare(self, target, StringComparison.Ordinal);
    }

    private static List<string> ReferenceSuggestions(List<Galgame> games, string current, bool searchName,
        bool searchDeveloper, bool searchTag, bool searchChineseName, bool searchOriginalName)
    {
        List<string> tmp = [];
        if (searchName)
            tmp.AddRange(from galgame in games
                where galgame.Name.Value is not null && ReferenceContainX(galgame.Name.Value, current)
                select galgame.Name.Value);
        if (searchDeveloper)
            tmp.AddRange(from galgame in games
                where galgame.Developer.Value is not null && ReferenceContainX(galgame.Developer.Value, current)
                select galgame.Developer.Value);
        if (searchTag)
            tmp.AddRange(from galgame in games
                from tag in galgame.Tags.Value ?? new ObservableCollection<string>()
                where ReferenceContainX(tag, current)
                select tag);
        if (searchChineseName)
            tmp.AddRange(from galgame in games
                where galgame.ChineseName.Value is not null && ReferenceContainX(galgame.ChineseName.Value, current)
                select galgame.ChineseName.Value);
        if (searchOriginalName)
            tmp.AddRange(from galgame in games
                where galgame.OriginalName.Value is not null && ReferenceContainX(galgame.OriginalName.Value, current)
                select galgame.OriginalName.Value);
        tmp.Sort((left, right) => ReferenceCompareX(left, right));
        return tmp.Where((value, index) => index == 0 || ReferenceCompareX(value, tmp[index - 1]) != 0).ToList();
    }

    private static List<FilterBase> ReferenceFilterSearch(List<Galgame> games, List<CategoryGroup> groups,
        Dictionary<Guid, Staff> staffMap, List<FilterBase> activeFilters, string str)
    {
        List<FilterBase> result = [];
        if (str.Contains('/'))
            str = str[..(str.LastIndexOf('/') - 1)];
        List<string> allTags = [];
        foreach (Galgame game in games)
        {
            if (game.Tags.Value is null) continue;
            allTags.AddRange(game.Tags.Value);
        }
        HashSet<string> addedCategories = [];
        HashSet<Guid> addedStaffs = [];
        foreach (CategoryGroup group in groups)
        {
            if (group.Type == CategoryGroupType.Tag) continue;
            foreach (Category category in group.Categories)
            {
                if (!ReferenceContainX(category.Name, str)) continue;
                switch (group.Type)
                {
                    case CategoryGroupType.ReleaseYear:
                        int? year = CategoryDerivationHelper.ParseReleaseYearFromCategory(category);
                        if (activeFilters.All(filter => filter is not ReleaseYearFilter releaseYear ||
                                                       releaseYear.Year != year))
                            result.Add(new ReleaseYearFilter(year));
                        break;
                    case CategoryGroupType.PlayTime:
                        if (CategoryDerivationHelper.GetPlayTimeBucketFromId(category.Id) is { } bucket &&
                            activeFilters.All(filter => filter is not PlayTimeFilter playTime ||
                                                       playTime.Bucket != bucket))
                            result.Add(new PlayTimeFilter(bucket));
                        break;
                    case CategoryGroupType.Staff:
                    case CategoryGroupType.Seiyu:
                        if (addedStaffs.Add(category.Id) && staffMap.TryGetValue(category.Id, out Staff? staff) &&
                            activeFilters.All(filter => filter is not StaffFilter staffFilter ||
                                                       staffFilter.Staff.Id != staff.Id))
                            result.Add(new StaffFilter(staff));
                        break;
                    default:
                        if (addedCategories.Add(category.Name) &&
                            activeFilters.All(filter => filter is not CategoryFilter ||
                                                       filter.Name != category.Name))
                            result.Add(new CategoryFilter(category));
                        break;
                }
            }
        }
        HashSet<string> addedTags = [];
        result.AddRange(from tag in allTags
            where ReferenceContainX(tag, str)
            where addedTags.Add(tag)
            select new TagFilter(tag));
        result.RemoveAll(filter => activeFilters.Any(active =>
            active is TagFilter && active.Name == filter.Name));
        if (activeFilters.All(filter => filter is not VirtualGameFilter))
            result.Add(new VirtualGameFilter());
        return result;
    }

    private static string FilterSignature(FilterBase filter) => filter switch
    {
        TagFilter tag => $"Tag|{tag.Name}",
        CategoryFilter category => $"Category|{category.Category.Id}|{category.Name}",
        StaffFilter staff => $"Staff|{staff.Staff.Id}",
        ReleaseYearFilter year => $"Year|{year.Year}",
        PlayTimeFilter playTime => $"PlayTime|{playTime.Bucket}",
        VirtualGameFilter => "Virtual",
        _ => filter.GetType().FullName!,
    };

    private sealed record FilterDataset(FilterService Service, List<CategoryGroup> Groups,
        Dictionary<Guid, Staff> StaffMap, GalgameCollectionService GameService);
}
