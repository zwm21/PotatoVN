using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Models.Sources;
using GalgameManager.Services;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;
using TinyPinyin;

namespace GalgameManager.Test.Services;

[TestFixture]
public class HomeFilterSearchCompiledDifferentialTest
{
    private const int Seed = 20261225;
    private const int Rounds = 600;

    private static readonly string[] TextPool =
    [
        "标签", "校园", "魔法", "中文 名称", "タグ", "ゆずソフト", "サクラノ詩",
        "Tag_One", "A-B C", "Hello World", "A_B", "A-B", "AB", "a b",
        "!!!", "___", "---", "a b_c-d", "Σigma", "emoji😀", "123", "v1.2",
        "ASCII", "123456", "ｶﾀｶﾅ", "ひらがな", "漢字English123", "标签Tag123",
        "ゆずソフトHTML", "〇", "龥", "龦", "𠀀", "　", "！？", "「」", "〜", "\0",
    ];

    private static readonly string[] TagPool =
    [
        "标签", "校园", "魔法", "タグ", "ゆずソフト", "Tag_One", "A-B", "A_B",
        "!!!", "___", "ｶﾀｶﾅ", "ひらがな", "漢字English123", "〇", "龥", "𠀀", "　",
    ];

    [Test]
    public void CompiledFilterAndQuery_MatchOriginalFor600Rounds()
    {
        Random random = new(Seed);
        DifferentialDataset dataset = CreateDataset(random);
        SearchTextCache.Instance.Clear();

        for (var round = 0; round < Rounds; round++)
        {
            if (round % 20 == 0) MutateDataset(random, dataset);
            if (round % 50 == 0) SearchTextCache.Instance.Clear();

            dataset.FilterService.Filters.Clear();
            int activeCount = random.Next(9);
            for (var i = 0; i < activeCount; i++)
                dataset.FilterService.Filters.Add(CreateRandomFilter(random, dataset));

            string searchKey = CreateSearchKey(random, dataset.Games);
            bool[] expected = new bool[dataset.Games.Count];
            for (var i = 0; i < dataset.Games.Count; i++)
            {
                expected[i] = dataset.FilterService.ApplyFilters(dataset.Games[i]) &&
                              (string.IsNullOrEmpty(searchKey) ||
                               dataset.Games[i].ApplySearchKey(searchKey));
            }

            Func<Galgame, bool> compiled = dataset.FilterService.CompileFilterPredicate();
            using SearchTextCache.CompiledQuery? query = string.IsNullOrEmpty(searchKey)
                ? null
                : SearchTextCache.Instance.CompileQuery(searchKey);
            for (var i = 0; i < dataset.Games.Count; i++)
            {
                Galgame game = dataset.Games[i];
                bool actual = compiled(game) &&
                              (query is null || game.ApplySearchKey(query));
                Assert.That(actual, Is.EqualTo(expected[i]),
                    $"Compiled mismatch at seed={Seed}, round={round}, game={i}, query={searchKey}, " +
                    $"filters={string.Join(",", dataset.FilterService.Filters.Select(FilterSignature))}");
            }
        }

        TestContext.Progress.WriteLine($"HOME_FILTER_SEARCH_DIFF seed={Seed} rounds={Rounds} differences=0");
    }

    private static DifferentialDataset CreateDataset(Random random)
    {
        List<Galgame> games = [];
        for (var i = 0; i < 30; i++)
        {
            Galgame game = new(RandomText(random))
            {
                Developer = RandomText(random),
                ChineseName = RandomText(random),
                OriginalName = RandomText(random),
                ReleaseDate = CreateRandomReleaseDate(random),
                TotalPlayTime = CreateRandomPlayTime(random),
            };
            if (i % 15 == 14)
            {
                game.Tags = new LockableProperty<ObservableCollection<string>>(null!);
            }
            else
            {
                ObservableCollection<string> tags = [];
                int tagCount = random.Next(8);
                for (var j = 0; j < tagCount; j++)
                    tags.Add(RandomText(random));
                game.Tags = tags;
            }
            games.Add(game);
        }

        List<Category> categories = [];
        for (var i = 0; i < 6; i++)
        {
            Category category = new($"{TextPool[i]} Category");
            foreach (Galgame game in games.Where((_, index) => index % 6 == i || random.Next(4) == 0))
                category.Add(game);
            categories.Add(category);
        }

        LocalSource localA = new("Local A");
        LocalSource localB = new("Local B");
        NonLocalSource virtualSource = new("Virtual");
        List<GalgameSourceBase> sources = [localA, localB, virtualSource];
        foreach (Galgame game in games)
        {
            foreach (GalgameSourceBase source in sources)
            {
                if (random.Next(3) != 0) continue;
                AttachToSource(game, source);
            }
        }

        List<Staff> staffs = [];
        for (var i = 0; i < 5; i++)
        {
            Staff staff = new() { JapaneseName = $"{TextPool[i]} Staff" };
            foreach (Galgame game in games.Where((_, index) => index % 5 == i || random.Next(5) == 0))
                staff.Games.Add(new StaffGame { Game = game });
            staffs.Add(staff);
        }

        Mock<ILocalSettingsService> settings = new();
        Mock<IStaffService> staffService = new();
        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        Mock<IGalgameCollectionService> galgameService = new();
        FilterService filterService = new(settings.Object, () => staffService.Object,
            () => categoryService.Object, () => sourceService.Object, () => galgameService.Object);
        return new DifferentialDataset(games, categories, sources, staffs, filterService);
    }

    private static void MutateDataset(Random random, DifferentialDataset dataset)
    {
        Galgame game = dataset.Games[random.Next(dataset.Games.Count)];
        switch (random.Next(6))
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
            case 4:
                if (game.Tags.Value is null)
                    game.Tags = new ObservableCollection<string>();
                else if (game.Tags.Value.Count > 0 && random.Next(2) == 0)
                    game.Tags.Value.RemoveAt(random.Next(game.Tags.Value.Count));
                else
                    game.Tags.Value.Add(RandomText(random));
                break;
            default:
                if (random.Next(2) == 0)
                {
                    Category category = dataset.Categories[random.Next(dataset.Categories.Count)];
                    if (category.GalgamesX.Contains(game))
                        category.Remove(game);
                    else
                        category.Add(game);
                }
                else
                {
                    Staff staff = dataset.Staffs[random.Next(dataset.Staffs.Count)];
                    StaffGame? existing = staff.Games.FirstOrDefault(sg => ReferenceEquals(sg.Game, game));
                    if (existing is not null)
                        staff.Games.Remove(existing);
                    else
                        staff.Games.Add(new StaffGame { Game = game });
                }
                break;
        }

        if (random.Next(2) == 0)
        {
            GalgameSourceBase source = dataset.Sources[random.Next(dataset.Sources.Count)];
            GalgameAndPath? existing = source.Galgames.FirstOrDefault(entry => ReferenceEquals(entry.Galgame, game));
            if (existing is not null)
            {
                source.Galgames.Remove(existing);
                game.DetachSourceEntry(existing);
            }
            else
            {
                AttachToSource(game, source);
            }
        }

        if (random.Next(3) == 0)
            game.ReleaseDate = CreateRandomReleaseDate(random);
        if (random.Next(3) == 0)
            game.TotalPlayTime = CreateRandomPlayTime(random);
    }

    private static void AttachToSource(Galgame game, GalgameSourceBase source)
    {
        GalgameAndPath entry = new(game, $"{source.Name}/{game.Uuid:N}", source);
        source.Galgames.Add(entry);
        game.AttachSourceEntry(entry);
    }

    private static FilterBase CreateRandomFilter(Random random, DifferentialDataset dataset)
    {
        FilterBase filter;
        switch (random.Next(7))
        {
            case 0:
                filter = random.Next(6) == 0
                    ? new CategoryFilter()
                    : new CategoryFilter(dataset.Categories[random.Next(dataset.Categories.Count)]);
                break;
            case 1:
                filter = new SourceFilter(dataset.Sources[random.Next(dataset.Sources.Count)]);
                break;
            case 2:
                filter = new StaffFilter(dataset.Staffs[random.Next(dataset.Staffs.Count)]);
                break;
            case 3:
                filter = new TagFilter(TagPool[random.Next(TagPool.Length)]);
                break;
            case 4:
                filter = new ReleaseYearFilter(CreateRandomYear(random));
                break;
            case 5:
                filter = new PlayTimeFilter(CreateRandomBucket(random));
                break;
            default:
                filter = new VirtualGameFilter();
                break;
        }
        filter.Revert = random.Next(2) == 0;
        return filter;
    }

    private static string CreateSearchKey(Random random, List<Galgame> games)
    {
        List<string> sources = games.SelectMany(game => new[]
        {
            game.Name.Value, game.Developer.Value, game.ChineseName.Value, game.OriginalName.Value,
        }).Where(value => !string.IsNullOrEmpty(value)).Cast<string>().ToList();
        foreach (Galgame game in games)
        {
            if (game.Tags.Value is null) continue;
            sources.AddRange(game.Tags.Value.Where(tag => !string.IsNullOrEmpty(tag)));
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

    private static DateTime CreateRandomReleaseDate(Random random) => random.Next(5) switch
    {
        0 => DateTime.MinValue,
        1 => new DateTime(1900, 1, 1),
        2 => new DateTime(1, 5, 1),
        3 => new DateTime(2020 + random.Next(5), 1, 1),
        _ => new DateTime(2020 + random.Next(5), 6, 15),
    };

    private static int CreateRandomPlayTime(Random random) => random.Next(5) switch
    {
        0 => 0,
        1 => 30,
        2 => 200,
        3 => 900,
        _ => 2000,
    };

    private static int? CreateRandomYear(Random random) => random.Next(6) switch
    {
        0 => null,
        1 => 2020,
        2 => 2021,
        3 => 2022,
        4 => 2023,
        _ => 2024,
    };

    private static PlayTimeBucket CreateRandomBucket(Random random) => random.Next(5) switch
    {
        0 => PlayTimeBucket.Zero,
        1 => PlayTimeBucket.Under2Hours,
        2 => PlayTimeBucket.From2To10Hours,
        3 => PlayTimeBucket.From10To30Hours,
        _ => PlayTimeBucket.Over30Hours,
    };

    private static string RandomText(Random random) => TextPool[random.Next(TextPool.Length)];

    private static string FilterSignature(FilterBase filter) => filter switch
    {
        TagFilter tag => $"Tag|{tag.Name}|{tag.Revert}",
        CategoryFilter category => $"Category|{category.CategoryOrNull?.Id}|{category.Name}|{category.Revert}",
        SourceFilter source => $"Source|{source.Source.Id}|{source.Revert}",
        StaffFilter staff => $"Staff|{staff.Staff.Id}|{staff.Revert}",
        ReleaseYearFilter year => $"Year|{year.Year}|{year.Revert}",
        PlayTimeFilter playTime => $"PlayTime|{playTime.Bucket}|{playTime.Revert}",
        VirtualGameFilter => $"Virtual|{filter.Revert}",
        _ => $"{filter.GetType().FullName}|{filter.Revert}",
    };

    private sealed record DifferentialDataset(List<Galgame> Games, List<Category> Categories,
        List<GalgameSourceBase> Sources, List<Staff> Staffs, FilterService FilterService);

    private sealed class LocalSource : GalgameSourceBase, ILocalGalgameSource
    {
        public LocalSource(string name)
        {
            Name = name;
        }

        public override GalgameSourceType SourceType => GalgameSourceType.LocalFolder;
        public override bool CanChangeScanOnStart => true;
        public override bool CanChangeCheckOnStart => true;
        public override bool CanChangeDetect => true;
        public override bool CanChangeSaveMetaBackup => true;
        public override bool IsGameAddable => true;
        public override bool IsSourceScanable => true;
        public override bool IsDelectable => true;
        public override bool ApplySearchKey(string searchKey) => true;
    }

    private sealed class NonLocalSource : GalgameSourceBase
    {
        public NonLocalSource(string name)
        {
            Name = name;
        }

        public override GalgameSourceType SourceType => GalgameSourceType.Virtual;
        public override bool CanChangeScanOnStart => false;
        public override bool CanChangeCheckOnStart => false;
        public override bool CanChangeDetect => false;
        public override bool CanChangeSaveMetaBackup => false;
        public override bool IsGameAddable => false;
        public override bool IsSourceScanable => false;
        public override bool IsDelectable => false;
        public override bool ApplySearchKey(string searchKey) => true;
    }
}
