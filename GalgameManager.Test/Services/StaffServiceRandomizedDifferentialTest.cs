using System.Collections.ObjectModel;
using GalgameManager.Contracts.Phrase;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.Services;
using LiteDB;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class StaffServiceRandomizedDifferentialTest : ServiceTestBase
{
    private const int Seed = 20261222;
    private const int Steps = 1_000;
    private const int MergeIterations = 500;

    [Test]
    public async Task GetStaff_AllFieldsAndTie_PreservesScoreAndFirstHitOrder()
    {
        StaffService service = await CreateInitializedServiceAsync();
        Staff first = CreateFullMatchStaff("Full Match");
        Staff second = CreateFullMatchStaff("Full Match");
        Staff lower = CreateFullMatchStaff("Full Match");
        lower.ChineseName = "Different";
        service.Save(first, false);
        service.Save(second, false);
        service.Save(lower, false);
        StaffIdentifier identifier = first.GetIdentifier();

        Staff? actual = service.GetStaff(identifier);

        List<Staff> staffs = service.GetStaffs();
        int maxScore = staffs.Max(staff => identifier.Match(staff));
        Staff expected = staffs.First(staff => identifier.Match(staff) == maxScore);

        Assert.Multiple(() =>
        {
            Assert.That(actual, Is.SameAs(expected));
            Assert.That(actual, Is.Not.SameAs(lower));
        });
    }

    [Test]
    public async Task SameIdReplacement_RemovesOldIndexesAndSubscriptions()
    {
        StaffService service = await CreateInitializedServiceAsync();
        Galgame oldGame = new("Old Game") { Uuid = DeterministicGuid(20_001) };
        Galgame newGame = new("New Game") { Uuid = DeterministicGuid(20_002) };
        Galgame lateGame = new("Late Game") { Uuid = DeterministicGuid(20_003) };
        Staff original = new()
        {
            JapaneseName = "Original",
            Ids = CreateRandomIds(new Random(1)),
        };
        original.Ids[(int)RssType.Bangumi] = "old-id";
        original.AddGame(oldGame, []);
        service.Save(original, false);
        Staff replacement = new()
        {
            Id = original.Id,
            JapaneseName = "Replacement",
            Ids = CreateRandomIds(new Random(2)),
        };
        replacement.Ids[(int)RssType.Bangumi] = "new-id";
        replacement.AddGame(newGame, []);
        service.Save(replacement, false);

        StaffIdentifier originalIdentifier = new();
        originalIdentifier.Ids[(int)RssType.Bangumi] = "old-id";
        StaffIdentifier mutatedOriginalIdentifier = new() { JapaneseName = "Original After Replacement" };
        StaffIdentifier replacementIdentifier = new() { JapaneseName = "Replacement" };
        original.JapaneseName = "Original After Replacement";
        original.Games.Add(new StaffGame { Game = lateGame, Relation = [] });

        Assert.Multiple(() =>
        {
            Assert.That(service.GetStaff(originalIdentifier), Is.Null);
            Assert.That(service.GetStaff(mutatedOriginalIdentifier), Is.Null);
            Assert.That(service.GetStaff(replacementIdentifier), Is.SameAs(replacement));
            Assert.That(service.GetStaffs(oldGame), Is.Empty);
            Assert.That(service.GetStaffs(lateGame), Is.Empty);
            Assert.That(service.GetStaffs(newGame), Is.EqualTo(new[] { replacement }));
        });
    }

    [Test]
    public async Task RandomizedQueries_MatchIndependentFullScanReference()
    {
        Random random = new(Seed);
        List<Galgame> games = CreateGames(24);
        Dictionary<Guid, Galgame> gameIndex = games.ToDictionary(game => game.Uuid);
        GalgameCollectionService.Setup(service => service.GetGalgameFromUuid(It.IsAny<Guid?>()))
            .Returns((Guid? id) => id is null ? null : gameIndex.GetValueOrDefault(id.Value));
        GalgameCollectionService.SetupGet(service => service.PhraserList)
            .Returns(new Dictionary<int, IGalInfoPhraser>());

        List<Staff> seededStaff = [];
        for (var i = 0; i < 30; i++)
            seededStaff.Add(CreateRandomStaff(random, games));
        Settings.Database.GetCollection<BsonDocument>("staff").Upsert(seededStaff
            .Select(staff => ManagedPathHelper.ToStorageDocument(staff, AppStoragePaths.LocalDataPath))
            .ToList());
        await Settings.SaveSettingAsync(KeyValues.DataStatus, new LocalSettingStatus
        {
            ImportStaff = true,
        }, true);

        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings,
            InfoService.Object);
        await service.InitAsync();

        for (var step = 0; step < Steps; step++)
        {
            List<Staff> before = service.GetStaffs();
            try
            {
                switch (random.Next(10))
                {
                    case 0:
                        service.Save(CreateRandomStaff(random, games), false);
                        break;
                    case 1 when before.Count > 0:
                        service.Delete(before[random.Next(before.Count)], false);
                        break;
                    case 2 when before.Count > 0:
                        Staff renamed = before[random.Next(before.Count)];
                        renamed.JapaneseName = RandomName(random, "日");
                        renamed.EnglishName = RandomName(random, "En");
                        renamed.ChineseName = RandomName(random, "中");
                        break;
                    case 3 when before.Count > 0:
                        Staff idEdited = before[random.Next(before.Count)];
                        idEdited.Ids[random.Next(Galgame.PhraserNumber)] = RandomId(random);
                        service.Save(idEdited, false);
                        break;
                    case 4 when before.Count > 0:
                        Staff arrayReplaced = before[random.Next(before.Count)];
                        arrayReplaced.Ids = CreateRandomIds(random);
                        service.Save(arrayReplaced, false);
                        break;
                    case 5 when before.Count > 0:
                        Staff gameAdded = before[random.Next(before.Count)];
                        gameAdded.Games.Add(new StaffGame
                        {
                            Game = games[random.Next(games.Count)],
                            Relation = [RandomCareer(random)],
                        });
                        break;
                    case 6 when before.Count > 0:
                        Staff gameRemoved = before[random.Next(before.Count)];
                        if (gameRemoved.Games.Count > 0)
                            gameRemoved.Games.RemoveAt(random.Next(gameRemoved.Games.Count));
                        break;
                    case 7 when before.Count > 0:
                        Staff original = before[random.Next(before.Count)];
                        Staff replacement = CreateRandomStaff(random, games, original.Id);
                        service.Save(replacement, false);
                        break;
                    case 8 when before.Count > 0:
                        Staff gamesReplaced = before[random.Next(before.Count)];
                        gamesReplaced.Games = new ObservableCollection<StaffGame>(CreateRandomGames(random, games));
                        service.Save(gamesReplaced, false);
                        break;
                    case 9:
                        Galgame deletedGame = games[random.Next(games.Count)];
                        GalgameCollectionService.Raise(service => service.GalgameDeletedEvent += null, deletedGame);
                        break;
                }

                List<Staff> snapshot = service.GetStaffs();
                for (var query = 0; query < 3; query++)
                {
                    StaffIdentifier identifier = CreateRandomIdentifier(random, snapshot);
                    Staff? expected = FullScanStaff(snapshot, identifier);
                    Staff? actual = service.GetStaff(identifier);
                    Assert.That(actual, Is.SameAs(expected),
                        $"GetStaff mismatch at seed={Seed}, step={step}, query={query}");
                }

                Galgame queriedGame = games[random.Next(games.Count)];
                List<Staff> expectedStaffs = snapshot
                    .Where(staff => staff.Games.Any(staffGame => staffGame.Game?.Uuid == queriedGame.Uuid))
                    .ToList();
                List<Staff> actualStaffs = service.GetStaffs(queriedGame);
                Assert.That(actualStaffs.Count, Is.EqualTo(expectedStaffs.Count),
                    $"GetStaffs count mismatch at seed={Seed}, step={step}");
                for (var i = 0; i < expectedStaffs.Count; i++)
                    Assert.That(actualStaffs[i], Is.SameAs(expectedStaffs[i]),
                        $"GetStaffs order mismatch at seed={Seed}, step={step}, index={i}");
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException($"Random differential failed at seed={Seed}, step={step}",
                    exception);
            }
        }

        TestContext.Progress.WriteLine($"STAFF_DIFF seed={Seed} steps={Steps} differences=0");
    }

    [Test]
    public void RandomizedRelationMerge_MatchesLinearReference()
    {
        Random random = new(Seed + 1);
        for (var iteration = 0; iteration < MergeIterations; iteration++)
        {
            int count = random.Next(MergeStaffCount + 1);
            List<StaffRelation> actual = [];
            for (var i = 0; i < count; i++)
                actual.Add(CreateRandomRelation(random));
            List<StaffRelation> originalActual = actual.ToList();
            List<StaffRelation> expected = originalActual.Select(CloneRelation).ToList();
            List<StaffRelation> originalExpected = expected.ToList();
            MergeRelationsLinear(expected);
            StaffService.MergeStaffRelations(actual);

            HashSet<StaffRelation> remainingActual = new(actual, ReferenceEqualityComparer.Instance);
            HashSet<StaffRelation> remainingExpected = new(expected, ReferenceEqualityComparer.Instance);
            int[] actualRemaining = Enumerable.Range(0, originalActual.Count)
                .Where(index => remainingActual.Contains(originalActual[index]))
                .ToArray();
            int[] expectedRemaining = Enumerable.Range(0, originalExpected.Count)
                .Where(index => remainingExpected.Contains(originalExpected[index]))
                .ToArray();

            Assert.That(actualRemaining, Is.EqualTo(expectedRemaining),
                $"Merge result mismatch at seed={Seed + 1}, iteration={iteration}");
            for (var i = 0; i < actualRemaining.Length; i++)
            {
                StaffRelation actualStaff = originalActual[actualRemaining[i]];
                StaffRelation expectedStaff = originalExpected[expectedRemaining[i]];
                Assert.That(actualStaff.Career, Is.EqualTo(expectedStaff.Career),
                    $"Career mismatch at seed={Seed + 1}, iteration={iteration}, index={i}");
                Assert.That(actualStaff.Relation, Is.EqualTo(expectedStaff.Relation),
                    $"Relation mismatch at seed={Seed + 1}, iteration={iteration}, index={i}");
            }
        }

        TestContext.Progress.WriteLine($"STAFF_MERGE_DIFF seed={Seed + 1} iterations={MergeIterations} differences=0");
    }

    private const int MergeStaffCount = 60;

    private async Task<StaffService> CreateInitializedServiceAsync()
    {
        await Settings.SaveSettingAsync(KeyValues.DataStatus, new LocalSettingStatus
        {
            ImportStaff = true,
        }, true);
        StaffService service = new(GalgameCollectionService.Object, BgTaskService.Object, Settings,
            InfoService.Object);
        await service.InitAsync();
        return service;
    }

    private static Staff CreateFullMatchStaff(string name)
    {
        Staff staff = new()
        {
            JapaneseName = name,
            EnglishName = name,
            ChineseName = name,
            Ids = Enumerable.Range(0, Galgame.PhraserNumber)
                .Select(index => $"full-{index}")
                .ToArray(),
        };
        return staff;
    }

    private static List<Galgame> CreateGames(int count)
    {
        List<Galgame> games = [];
        for (var i = 0; i < count; i++)
        {
            games.Add(new Galgame($"Game {i:D2}")
            {
                Uuid = DeterministicGuid(10_000 + i),
            });
        }
        return games;
    }

    private static Staff CreateRandomStaff(Random random, List<Galgame> games, Guid? id = null)
    {
        Staff staff = new()
        {
            Id = id ?? Guid.NewGuid(),
            JapaneseName = RandomName(random, "日"),
            EnglishName = RandomName(random, "En"),
            ChineseName = RandomName(random, "中"),
            Ids = CreateRandomIds(random),
        };
        foreach (StaffGame staffGame in CreateRandomGames(random, games))
            staff.Games.Add(staffGame);
        return staff;
    }

    private static IEnumerable<StaffGame> CreateRandomGames(Random random, List<Galgame> games)
    {
        int count = random.Next(5);
        for (var i = 0; i < count; i++)
        {
            yield return new StaffGame
            {
                Game = games[random.Next(games.Count)],
                Relation = [RandomCareer(random), RandomCareer(random)],
            };
        }
    }

    private static StaffRelation CreateRandomRelation(Random random)
    {
        StaffRelation staff = new()
        {
            JapaneseName = RandomName(random, "日"),
            EnglishName = RandomName(random, "En"),
            ChineseName = RandomName(random, "中"),
            Ids = CreateRandomIds(random),
        };
        int careerCount = random.Next(5);
        int relationCount = random.Next(5);
        for (var i = 0; i < careerCount; i++)
            staff.Career.Add(RandomCareer(random));
        for (var i = 0; i < relationCount; i++)
            staff.Relation.Add(RandomCareer(random));
        return staff;
    }

    private static StaffRelation CloneRelation(StaffRelation staff) => new()
    {
        Id = staff.Id,
        JapaneseName = staff.JapaneseName,
        EnglishName = staff.EnglishName,
        ChineseName = staff.ChineseName,
        Ids = (string?[])staff.Ids.Clone(),
        Career = new ObservableCollection<Career>(staff.Career),
        Relation = staff.Relation.ToList(),
    };

    private static StaffIdentifier CreateRandomIdentifier(Random random, List<Staff> staffs)
    {
        StaffIdentifier identifier = new();
        if (staffs.Count == 0) return identifier;
        Staff selected = staffs[random.Next(staffs.Count)];
        switch (random.Next(6))
        {
            case 0:
                identifier.Ids[(int)RssType.Bangumi] = selected.Ids[(int)RssType.Bangumi];
                break;
            case 1:
                identifier.JapaneseName = selected.JapaneseName;
                break;
            case 2:
                identifier.EnglishName = selected.EnglishName;
                identifier.ChineseName = selected.ChineseName;
                identifier.Ids[(int)RssType.Vndb] = selected.Ids[(int)RssType.Vndb];
                break;
            case 3:
                identifier.Ids[random.Next(Galgame.PhraserNumber)] = RandomId(random);
                identifier.JapaneseName = RandomName(random, "Missing");
                break;
            case 4:
                Staff other = staffs[random.Next(staffs.Count)];
                identifier.JapaneseName = selected.JapaneseName;
                identifier.EnglishName = other.EnglishName;
                identifier.Ids[(int)RssType.Bangumi] = other.Ids[(int)RssType.Bangumi];
                break;
            default:
                identifier.JapaneseName = RandomName(random, "Miss");
                identifier.Ids[(int)RssType.Vndb] = RandomId(random);
                break;
        }
        return identifier;
    }

    private static Staff? FullScanStaff(IEnumerable<Staff> staffs, StaffIdentifier identifier)
    {
        Staff? result = null;
        var maxScore = 0;
        foreach (Staff staff in staffs)
        {
            int score = identifier.Match(staff);
            if (score <= maxScore) continue;
            result = staff;
            maxScore = score;
        }
        return result;
    }

    private static void MergeRelationsLinear(List<StaffRelation> staffs)
    {
        List<StaffRelation> toRemove = [];
        foreach (StaffRelation staff in staffs)
        {
            if (toRemove.Contains(staff)) continue;
            foreach (StaffRelation staff2 in staffs)
            {
                if (staff == staff2 || staff.GetIdentifier().Match(staff2) == 0) continue;
                foreach (Career career in staff2.Career.Where(c => !staff.Career.Contains(c)))
                    staff.Career.Add(career);
                foreach (Career career in staff2.Relation.Where(c => !staff.Relation.Contains(c)))
                    staff.Relation.Add(career);
                toRemove.Add(staff2);
            }
        }
        foreach (StaffRelation staff in toRemove)
            staffs.Remove(staff);
    }

    private static string?[] CreateRandomIds(Random random)
    {
        string?[] ids = new string?[Galgame.PhraserNumber];
        for (var i = 0; i < ids.Length; i++)
        {
            if (random.Next(3) != 0)
                ids[i] = RandomId(random);
        }
        return ids;
    }

    private static string RandomId(Random random) => $"id-{random.Next(40):D2}";

    private static string RandomName(Random random, string prefix) => $"{prefix}-{random.Next(24):D2}";

    private static Career RandomCareer(Random random) => (Career)(random.Next(6) + 1);

    private static Guid DeterministicGuid(int seed) =>
        Guid.Parse($"00000000-0000-0000-0000-{seed:D12}");
}
