using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using GalgameManager.ViewModels;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
[NonParallelizable]
public class CategoryServiceRandomizedDifferentialTest : ServiceTestBase
{
    private const int StepCount = 500;

    [TestCase(20261222, false)]
    [TestCase(1, false)]
    [TestCase(42, false)]
    [TestCase(2026, false)]
    [TestCase(20261222, true)]
    public async Task RandomizedVirtualCategories_MatchIndependentFullRebuildReference(int seed, bool background)
    {
        Random random = new(seed);
        BatchObservableCollection<Galgame> games = [];
        List<Staff> staffs = [];
        List<string> history = [];
        var nextGameId = 1;
        var nextStaffId = 10_000;
        Mock<IStaffService> staffService = new();
        staffService.Setup(service => service.GetStaffs()).Returns(() => staffs.ToList());
        staffService.Setup(service => service.GetStaff(It.IsAny<Guid?>()))
            .Returns((Guid? id) => id is null ? null : staffs.FirstOrDefault(staff => staff.Id == id));
        staffService.Setup(service => service.GetStaffs(It.IsAny<Galgame>()))
            .Returns((Galgame game) => staffs.Where(staff => staff.Games.Any(item => item.Game == game)).ToList());
        GalgameCollectionService.SetupGet(service => service.Galgames).Returns(games);
        CategoryService service = new(Settings, GalgameCollectionService.Object, InfoService.Object,
            new WeakReferenceMessenger(), BgTaskService.Object, staffService.Object)
        {
            IsOnUiThreadCheck = () => !background
        };

        for (var index = 0; index < 24; index++)
            games.Add(CreateGame(random, nextGameId++));
        for (var index = 0; index < 10; index++)
            staffs.Add(CreateStaff(random, games, nextStaffId++));
        await service.Init();

        for (var step = 0; step < StepCount; step++)
        {
            int mutationCount = random.Next(1, 6);
            string lastDescription = "batch";
            for (var mutation = 0; mutation < mutationCount; mutation++)
            {
                int operation = random.Next(16);
                lastDescription = ApplyOperation(random, operation, games, staffs, staffService,
                    ref nextGameId, ref nextStaffId);
                history.Add($"step={step}.{mutation} op={operation} {lastDescription}");
            }
            await service.GetCategoryGroupsAsync();
            try
            {
                AssertMatchesReference(service, games, staffs, seed, step, lastDescription);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    $"ORACLE_FAIL seed={seed} background={background} step={step} op={lastDescription}\n{string.Join('\n', history.TakeLast(30))}",
                    exception);
            }
        }
    }

    private static string ApplyOperation(Random random, int operation, BatchObservableCollection<Galgame> games,
        List<Staff> staffs, Mock<IStaffService> staffService, ref int nextGameId, ref int nextStaffId)
    {
        switch (operation)
        {
            case 0:
            {
                Galgame game = CreateGame(random, nextGameId++);
                games.Add(game);
                return $"add-game {game.Uuid}";
            }
            case 1:
            {
                if (games.Count == 0) return "remove-game skipped";
                Galgame game = games[random.Next(games.Count)];
                games.Remove(game);
                foreach (Staff staff in staffs.Where(staff => staff.Games.Any(item => item.Game == game)).ToList())
                {
                    staff.RemoveGame(game);
                    staffService.Raise(service => service.OnStaffSaved += null!, staff);
                }
                return $"remove-game {game.Uuid}";
            }
            case 2:
            {
                if (games.Count == 0) return "release-date skipped";
                Galgame game = games[random.Next(games.Count)];
                DateTime value = random.Next(4) switch
                {
                    0 => DateTime.MinValue,
                    1 => new DateTime(1900, 1, 1),
                    _ => new DateTime(random.Next(1990, 2031), random.Next(1, 13), random.Next(1, 28))
                };
                game.ReleaseDate.Value = value;
                return $"release-date {game.Uuid} {value:O}";
            }
            case 3:
            {
                if (games.Count == 0) return "tags skipped";
                Galgame game = games[random.Next(games.Count)];
                ObservableCollection<string> tags = game.Tags.Value!;
                string[] choices = ["纯爱", "校园", "悬疑", "Common", "", "  ", null!];
                switch (random.Next(5))
                {
                    case 0:
                        tags.Add(choices[random.Next(choices.Length)]);
                        break;
                    case 1 when tags.Count > 0:
                        tags.RemoveAt(random.Next(tags.Count));
                        break;
                    case 2:
                        tags.Clear();
                        break;
                    case 3:
                        tags.Add(choices[random.Next(choices.Length)]);
                        tags.Add(choices[random.Next(choices.Length)]);
                        break;
                    default:
                        game.Tags.Value = new ObservableCollection<string>
                        {
                            choices[random.Next(choices.Length)],
                            choices[random.Next(choices.Length)]
                        };
                        break;
                }
                return $"tags {game.Uuid} [{string.Join('|', game.Tags.Value!)}]";
            }
            case 4:
            {
                if (games.Count == 0) return "play-time skipped";
                Galgame game = games[random.Next(games.Count)];
                int value = random.Next(0, 4000);
                game.TotalPlayTime = value;
                return $"play-time {game.Uuid} {value}";
            }
            case 5:
            {
                if (games.Count == 0) return "last-play skipped";
                Galgame game = games[random.Next(games.Count)];
                DateTime value = new DateTime(2024, 1, 1).AddMinutes(random.Next(0, 30));
                game.LastPlayTime = value;
                return $"last-play {game.Uuid} {value:O}";
            }
            case 6:
            {
                if (games.Count == 0) return "image skipped";
                Galgame game = games[random.Next(games.Count)];
                string value = random.Next(4) switch
                {
                    0 => string.Empty,
                    1 => Galgame.DefaultImagePath,
                    _ => $"cover-{random.Next(0, 5)}"
                };
                game.ImagePath.Value = value;
                return $"image {game.Uuid} {value}";
            }
            case 7:
            {
                if (games.Count == 0) return "rating skipped";
                Galgame game = games[random.Next(games.Count)];
                float value = random.Next(0, 6);
                game.Rating.Value = value;
                return $"rating {game.Uuid} {value}";
            }
            case 8:
            {
                if (games.Count == 0) return "name skipped";
                Galgame game = games[random.Next(games.Count)];
                string value = random.Next(4) switch
                {
                    0 => "Same",
                    1 => "same",
                    2 => $"Game {random.Next(0, 8)}",
                    _ => $"Unique {game.Uuid:N}"
                };
                game.Name.Value = value;
                return $"name {game.Uuid} {value}";
            }
            case 9:
            {
                Staff staff = CreateStaff(random, games, nextStaffId++);
                staffs.Add(staff);
                staffService.Raise(service => service.OnStaffSaved += null!, staff);
                return $"add-staff {staff.Id}";
            }
            case 10:
            {
                if (staffs.Count == 0) return "remove-staff skipped";
                Staff staff = staffs[random.Next(staffs.Count)];
                staffs.Remove(staff);
                staffService.Raise(service => service.OnStaffDeleted += null!, staff);
                return $"remove-staff {staff.Id}";
            }
            case 11:
            {
                if (staffs.Count == 0 || games.Count == 0) return "staff-relation skipped";
                Staff staff = staffs[random.Next(staffs.Count)];
                Galgame game = games[random.Next(games.Count)];
                switch (random.Next(5))
                {
                    case 0:
                        staff.AddGame(game, [Career.Seiyu]);
                        break;
                    case 1:
                        staff.AddGame(game, [Career.Writer]);
                        break;
                    case 2:
                        staff.AddGame(game, [Career.Seiyu, Career.Writer]);
                        break;
                    case 3:
                        staff.AddGame(game, []);
                        break;
                    default:
                        staff.AddGame(game, null!);
                        break;
                }
                if (random.Next(3) == 0) staff.ImagePath = random.Next(2) == 0 ? null : $"staff-{random.Next(4)}";
                if (random.Next(3) == 0) staff.JapaneseName = random.Next(4) == 0 ? " " : $"Staff {random.Next(0, 8)}";
                staffService.Raise(service => service.OnStaffSaved += null!, staff);
                return $"staff-relation {staff.Id} {game.Uuid}";
            }
            case 12:
            {
                List<Galgame> target = games.OrderBy(_ => random.Next()).ToList();
                HomeViewModel.ReorderCollection(games, target);
                return $"reorder {string.Join(',', target.Select(game => game.Uuid.ToString("N")))}";
            }
            case 14:
            {
                if (staffs.Count == 0) return "game-staff-changed skipped";
                Staff staff = staffs[random.Next(staffs.Count)];
                StaffGame? link = staff.Games.FirstOrDefault();
                if (link?.Game is null) return "game-staff-changed skipped";
                Galgame changedGame = link.Game;
                staff.Games = new ObservableCollection<StaffGame>(staff.Games.Where(item => item != link));
                staffService.Raise(service => service.OnGameStaffChanged += null!, changedGame);
                return $"game-staff-changed {staff.Id} {changedGame.Uuid}";
            }
            case 15:
            {
                if (staffs.Count == 0) return "replace-staff skipped";
                int index = random.Next(staffs.Count);
                Staff previous = staffs[index];
                Staff replacement = new()
                {
                    Id = previous.Id,
                    JapaneseName = $"Replacement {random.Next(0, 8)}",
                    ImagePath = random.Next(2) == 0 ? null : $"staff-{random.Next(0, 4)}",
                    Games = new ObservableCollection<StaffGame>(previous.Games)
                };
                staffs[index] = replacement;
                staffService.Raise(service => service.OnStaffSaved += null!, replacement);
                previous.JapaneseName = "STALE INSTANCE";
                return $"replace-staff {previous.Id}";
            }
            default:
            {
                if (games.Count == 0) return "query deferred skipped";
                Galgame game = games[random.Next(games.Count)];
                return $"query deferred {game.Uuid}";
            }
        }
    }

    private static Galgame CreateGame(Random random, int id)
    {
        string[] names = ["Same", "same", "Game A", "Game B", "Game C", "Game D"];
        string[] tags = ["纯爱", "校园", "悬疑", "Common", "", "  "];
        ObservableCollection<string> gameTags = new();
        for (var index = 0; index < random.Next(0, 7); index++)
            gameTags.Add(tags[random.Next(tags.Length)]);
        return new Galgame(names[random.Next(names.Length)])
        {
            Uuid = DeterministicGuid(id),
            ReleaseDate = random.Next(5) switch
            {
                0 => DateTime.MinValue,
                1 => new DateTime(1900, 1, 1),
                _ => new DateTime(random.Next(1990, 2031), random.Next(1, 13), random.Next(1, 28))
            },
            TotalPlayTime = random.Next(0, 4000),
            LastPlayTime = new DateTime(2024, 1, 1).AddMinutes(random.Next(0, 30)),
            ImagePath = random.Next(4) switch
            {
                0 => string.Empty,
                1 => Galgame.DefaultImagePath,
                _ => $"cover-{random.Next(0, 5)}"
            },
            Rating = random.Next(0, 6),
            Tags = gameTags
        };
    }

    private static Staff CreateStaff(Random random, IReadOnlyList<Galgame> games, int id)
    {
        Staff staff = new()
        {
            Id = DeterministicGuid(id),
            JapaneseName = random.Next(6) == 0 ? " " : $"Staff {random.Next(0, 8)}",
            ImagePath = random.Next(3) == 0 ? null : $"staff-{random.Next(0, 4)}"
        };
        int gameCount = games.Count == 0 ? 0 : random.Next(0, 5);
        for (var index = 0; index < gameCount; index++)
        {
            Galgame game = games[random.Next(games.Count)];
            List<Career>? relation = random.Next(5) switch
            {
                0 => [Career.Seiyu],
                1 => [Career.Writer],
                2 => [Career.Seiyu, Career.Writer],
                3 => [],
                _ => null
            };
            staff.Games.Add(new StaffGame { Game = game, Relation = relation! });
        }
        return staff;
    }

    private static void AssertMatchesReference(CategoryService service, IReadOnlyList<Galgame> games,
        IReadOnlyList<Staff> staffs, int seed, int step, string operation)
    {
        Dictionary<CategoryGroupType, Dictionary<Guid, ReferenceCategory>> expected = BuildReference(games, staffs);
        foreach (CategoryGroupType groupType in expected.Keys)
        {
            CategoryGroup group = GetGroup(service, groupType);
            Dictionary<Guid, ReferenceCategory> expectedCategories = expected[groupType];
            string context = $"seed={seed} step={step} op={operation} group={groupType}";
            Assert.That(group.Categories.Select(category => category.Id), Is.EquivalentTo(expectedCategories.Keys),
                $"{context} ids");
            foreach ((Guid id, ReferenceCategory reference) in expectedCategories)
            {
                Category? actual = group.Categories.FirstOrDefault(category => category.Id == id);
                Assert.That(actual, Is.Not.Null, $"{context} missing {id}");
                Assert.Multiple(() =>
                {
                    Assert.That(actual!.Name, Is.EqualTo(reference.Name), $"{context} name {id}");
                    Assert.That(actual.ImagePath, Is.EqualTo(reference.ImagePath), $"{context} image {id}");
                    Assert.That(actual.LastPlayed, Is.EqualTo(reference.LastPlayed), $"{context} last-played {id}");
                    if (groupType is CategoryGroupType.Staff or CategoryGroupType.Seiyu)
                        Assert.That(actual.GalgamesX, Is.EquivalentTo(reference.Games), $"{context} games {id}");
                    else
                    {
                        string actualOrder = string.Join(',', actual.GalgamesX.Select(game => game.Uuid.ToString("N")));
                        string expectedOrder = string.Join(',', reference.OrderedGames.Select(game => game.Uuid.ToString("N")));
                        Assert.That(actual.GalgamesX, Is.EqualTo(reference.OrderedGames),
                            $"{context} game-order {id}\nexpected={expectedOrder}\nactual={actualOrder}");
                    }
                    Assert.That(actual.IsVirtual, Is.True, $"{context} virtual {id}");
                    Assert.That(service.IsVirtualCategory(actual!), Is.True, $"{context} virtual-lookup {id}");
                    Assert.That(service.GetCategory(id), Is.Not.Null, $"{context} lookup {id}");
                });
            }
        }
    }

    private static Dictionary<CategoryGroupType, Dictionary<Guid, ReferenceCategory>> BuildReference(
        IReadOnlyList<Galgame> games, IReadOnlyList<Staff> staffs)
    {
        Dictionary<CategoryGroupType, Dictionary<Guid, ReferenceCategory>> result = new()
        {
            [CategoryGroupType.ReleaseYear] = new(),
            [CategoryGroupType.Tag] = new(),
            [CategoryGroupType.PlayTime] = new(),
            [CategoryGroupType.Staff] = new(),
            [CategoryGroupType.Seiyu] = new()
        };

        Dictionary<int, List<Galgame>> years = new();
        List<Galgame> unknownYear = [];
        Dictionary<string, List<Galgame>> tags = new(StringComparer.Ordinal);
        Dictionary<PlayTimeBucket, List<Galgame>> playTimes = Enum.GetValues<PlayTimeBucket>()
            .ToDictionary(bucket => bucket, _ => new List<Galgame>());
        foreach (Galgame game in games)
        {
            int? year = CategoryDerivationHelper.TryGetReleaseYear(game);
            if (year is null) unknownYear.Add(game);
            else
            {
                if (!years.TryGetValue(year.Value, out List<Galgame>? bucket)) years[year.Value] = bucket = [];
                bucket.Add(game);
            }
            playTimes[CategoryDerivationHelper.GetPlayTimeBucket(game.TotalPlayTime)].Add(game);
            if (game.Tags.Value is null) continue;
            foreach (string rawTag in game.Tags.Value)
            {
                if (string.IsNullOrWhiteSpace(rawTag)) continue;
                if (!tags.TryGetValue(rawTag, out List<Galgame>? bucket)) tags[rawTag] = bucket = [];
                if (!bucket.Contains(game)) bucket.Add(game);
            }
        }

        foreach ((int year, List<Galgame> bucket) in years)
            AddReference(result[CategoryGroupType.ReleaseYear], CategoryDerivationHelper.GetReleaseYearCategoryId(year),
                year.ToString(), bucket);
        if (unknownYear.Count > 0)
            AddReference(result[CategoryGroupType.ReleaseYear], CategoryDerivationHelper.UnknownYearCategoryId,
                ResourceExtensions.GetLocalized("CategoryService_UnknownYear"), unknownYear);
        foreach ((string tag, List<Galgame> bucket) in tags)
            AddReference(result[CategoryGroupType.Tag], CategoryDerivationHelper.GetTagCategoryId(tag), tag, bucket);
        foreach ((PlayTimeBucket bucketType, List<Galgame> bucket) in playTimes)
            AddReference(result[CategoryGroupType.PlayTime], CategoryDerivationHelper.GetPlayTimeBucketCategoryId(bucketType),
                bucketType.GetLocalized(), bucket);

        const string defaultStaffAvatar = "ms-appx:///Assets/Pictures/Akkarin.webp";
        foreach (Staff staff in staffs)
        {
            List<Galgame> staffGames = staff.Games.Select(item => item?.Game).OfType<Galgame>().Distinct().ToList();
            bool hasSeiyu = false;
            bool hasOther = false;
            foreach (StaffGame? item in staff.Games)
            {
                if (item?.Game is null) continue;
                if (item.Relation is null || item.Relation.Count == 0)
                {
                    hasOther = true;
                    continue;
                }
                foreach (Career career in item.Relation)
                {
                    if (career == Career.Seiyu) hasSeiyu = true;
                    else hasOther = true;
                }
            }
            if (string.IsNullOrWhiteSpace(staff.Name) || staffGames.Count == 0 || (!hasSeiyu && !hasOther)) continue;
            string imagePath = string.IsNullOrEmpty(staff.ImagePath) ? defaultStaffAvatar : staff.ImagePath;
            if (hasOther) AddReference(result[CategoryGroupType.Staff], staff.Id, staff.Name!, staffGames, imagePath);
            if (hasSeiyu) AddReference(result[CategoryGroupType.Seiyu], staff.Id, staff.Name!, staffGames, imagePath);
        }
        return result;
    }

    private static void AddReference(Dictionary<Guid, ReferenceCategory> target, Guid id, string name,
        List<Galgame> games, string? imagePath = null)
    {
        target[id] = new ReferenceCategory(id, name, imagePath ?? SelectRepresentativeImage(games),
            games.Count == 0 ? DateTime.MinValue : games.Max(game => game.LastPlayTime), games.ToHashSet(),
            games.ToList());
    }

    private static string SelectRepresentativeImage(IEnumerable<Galgame> games) =>
        games
            .Where(game => !string.IsNullOrEmpty(game.ImagePath.Value) &&
                           game.ImagePath.Value != Galgame.DefaultImagePath)
            .OrderByDescending(game => game.LastPlayTime)
            .ThenByDescending(game => game.Rating.Value)
            .ThenBy(game => game.Name.Value, StringComparer.CurrentCultureIgnoreCase)
            .FirstOrDefault()?.ImagePath.Value ?? string.Empty;

    private static CategoryGroup GetGroup(CategoryService service, CategoryGroupType groupType) => groupType switch
    {
        CategoryGroupType.ReleaseYear => service.ReleaseYearGroup,
        CategoryGroupType.Tag => service.TagGroup,
        CategoryGroupType.PlayTime => service.PlayTimeGroup,
        CategoryGroupType.Staff => service.StaffGroup,
        CategoryGroupType.Seiyu => service.SeiyuGroup,
        _ => throw new ArgumentOutOfRangeException(nameof(groupType))
    };

    private static Guid DeterministicGuid(int seed) => Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");

    private sealed record ReferenceCategory(Guid Id, string Name, string ImagePath, DateTime LastPlayed,
        HashSet<Galgame> Games, List<Galgame> OrderedGames);
}
