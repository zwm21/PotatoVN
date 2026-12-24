using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Services;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class GalgameLookupRandomizedDifferentialTest : ServiceTestBase
{
    private const int Seed = 20261226;
    private const int Steps = 1_000;

    private static readonly string?[] IdPool =
    [
        null, "", "bgm-1", "bgm-2", "vndb-1", "vndb-2", "ym-1", "pvn-1", "steam-1", "same-id",
    ];

    private static readonly string?[] NamePool =
    [
        null, "", "Game A", "Game B", "同名游戏", "Game C",
    ];

    [Test]
    public async Task LookupQueries_MatchFullScanReferenceFor1000Steps()
    {
        Random random = new(Seed);
        GalgameCollectionService service = await CreateInitializedServiceAsync();
        for (var step = 0; step < Steps; step++)
        {
            await ApplyRandomMutationAsync(random, service);
            AssertQueriesMatchReference(random, service, step);
        }
        TestContext.Progress.WriteLine($"GAME_LOOKUP_DIFF seed={Seed} steps={Steps} differences=0");
    }

    [Test]
    public async Task EdgeCases_ShortIdsAndInvalidRssType_MatchReference()
    {
        GalgameCollectionService service = await CreateInitializedServiceAsync();
        Assert.That(service.GetGalgameFromId("x", (RssType)99), Is.Null);

        Galgame shortGame = new("Short");
        shortGame.Ids = new string?[2];
        shortGame.Ids[(int)RssType.Vndb] = "v-short";
        service.Galgames.Add(shortGame);

        Assert.That(ReferenceEquals(service.GetGalgameFromId("v-short", RssType.Vndb), shortGame), Is.True);
        Assert.That(service.GetGalgameFromId(null, RssType.Vndb), Is.Null);
        Assert.Throws<IndexOutOfRangeException>(() =>
            service.GetGalgameFromId("v-short", RssType.PotatoVn));

        GalgameUid uid = new() { VndbId = "v-short" };
        Assert.That(ReferenceEquals(service.GetGalgameFromUid(uid), shortGame), Is.True);
        Assert.That(shortGame.Ids.Length, Is.EqualTo(Galgame.PhraserNumber));
    }

    [Test]
    public async Task UnnotifiedIdMutation_IsReindexedAfterStaleCandidate()
    {
        GalgameCollectionService service = await CreateInitializedServiceAsync();
        Galgame game = new("Game");
        game.Ids[(int)RssType.Bangumi] = "bgm-old";
        service.Galgames.Add(game);

        game.Ids[(int)RssType.Bangumi] = "bgm-new";
        Assert.That(service.GetGalgameFromId("bgm-old", RssType.Bangumi), Is.Null);
        Assert.That(ReferenceEquals(service.GetGalgameFromId("bgm-new", RssType.Bangumi), game), Is.True);
    }

    private static async Task ApplyRandomMutationAsync(Random random, GalgameCollectionService service)
    {
        ObservableCollection<Galgame> games = service.Galgames;
        switch (random.Next(12))
        {
            case 0:
            case 1:
                games.Add(CreateRandomGame(random));
                break;
            case 2 when games.Count > 0:
                games.RemoveAt(random.Next(games.Count));
                break;
            case 3 when games.Count > 1:
            {
                int from = random.Next(games.Count);
                int to = random.Next(games.Count);
                games.Move(from, to);
                break;
            }
            case 4 when games.Count > 0:
                games[random.Next(games.Count)] = CreateRandomGame(random);
                break;
            case 5 when games.Count > 0:
            {
                Galgame game = games[random.Next(games.Count)];
                game.Ids[random.Next(Galgame.PhraserNumber)] = IdPool[random.Next(IdPool.Length)];
                await service.SaveGalgameAsync(game);
                break;
            }
            case 6 when games.Count > 0:
            {
                Galgame game = games[random.Next(games.Count)];
                game.Ids = CreateRandomIds(random);
                break;
            }
            case 7 when games.Count > 0:
            {
                Galgame game = games[random.Next(games.Count)];
                game.Name.Value = NamePool[random.Next(NamePool.Length)]!;
                break;
            }
            case 8 when games.Count > 0:
            {
                Galgame game = games[random.Next(games.Count)];
                game.Name = new LockableProperty<string>(NamePool[random.Next(NamePool.Length)]!);
                break;
            }
            case 9 when games.Count > 0:
            {
                Galgame game = games[random.Next(games.Count)];
                game.Ids[random.Next(Galgame.PhraserNumber)] = IdPool[random.Next(IdPool.Length)];
                game.RaisePropertyChanged(nameof(Galgame.Ids));
                break;
            }
            case 10:
                games.Clear();
                break;
            default:
                if (games.Count < 40)
                    games.Add(CreateRandomGame(random));
                else if (games.Count > 0)
                    games.RemoveAt(random.Next(games.Count));
                break;
        }
    }

    private static void AssertQueriesMatchReference(Random random, GalgameCollectionService service, int step)
    {
        List<Galgame> snapshot = service.Galgames.ToList();
        for (var queryIndex = 0; queryIndex < 5; queryIndex++)
        {
            RssType rssType = (RssType)random.Next(Galgame.PhraserNumber);
            string? id = CreateRandomQueryId(random, snapshot, rssType);
            Galgame? expectedId = ReferenceFromId(snapshot, id, rssType);
            Galgame? actualId = service.GetGalgameFromId(id, rssType);
            Assert.That(ReferenceEquals(actualId, expectedId), Is.True,
                $"GetGalgameFromId mismatch at seed={Seed}, step={step}, id={id}, rssType={rssType}");

            string? name = CreateRandomQueryName(random, snapshot);
            Galgame? expectedName = ReferenceFromName(snapshot, name);
            Galgame? actualName = service.GetGalgameFromName(name);
            Assert.That(ReferenceEquals(actualName, expectedName), Is.True,
                $"GetGalgameFromName mismatch at seed={Seed}, step={step}, name={name}");

            GalgameUid uid = CreateRandomQueryUid(random, snapshot);
            Galgame? expectedUid = ReferenceFromUid(snapshot, uid);
            Galgame? actualUid = service.GetGalgameFromUid(uid);
            Assert.That(ReferenceEquals(actualUid, expectedUid), Is.True,
                $"GetGalgameFromUid mismatch at seed={Seed}, step={step}, uid={uid}");
        }
    }

    private static string? CreateRandomQueryId(Random random, List<Galgame> games, RssType rssType)
    {
        if (random.Next(4) == 0) return IdPool[random.Next(IdPool.Length)];
        if (games.Count == 0) return "missing-id";
        Galgame game = games[random.Next(games.Count)];
        return game.Ids[(int)rssType];
    }

    private static string? CreateRandomQueryName(Random random, List<Galgame> games)
    {
        if (random.Next(4) == 0) return NamePool[random.Next(NamePool.Length)];
        if (games.Count == 0) return "missing-name";
        return games[random.Next(games.Count)].Name.Value;
    }

    private static GalgameUid CreateRandomQueryUid(Random random, List<Galgame> games)
    {
        switch (random.Next(6))
        {
            case 0 when games.Count > 0:
                return games[random.Next(games.Count)].Uid;
            case 1 when games.Count > 0:
            {
                Galgame game = games[random.Next(games.Count)];
                return new GalgameUid
                {
                    BangumiId = game.Ids[(int)RssType.Bangumi],
                    Name = random.Next(2) == 0 ? game.Name.Value! : null!,
                };
            }
            case 2 when games.Count > 0:
            {
                Galgame first = games[random.Next(games.Count)];
                Galgame second = games[random.Next(games.Count)];
                return new GalgameUid
                {
                    BangumiId = first.Ids[(int)RssType.Bangumi],
                    VndbId = second.Ids[(int)RssType.Vndb],
                    Name = first.Name.Value!,
                };
            }
            case 3 when games.Count > 0:
                return new GalgameUid { Name = games[random.Next(games.Count)].Name.Value! };
            case 4:
                return new GalgameUid { Name = NamePool[random.Next(NamePool.Length)]! };
            default:
                return new GalgameUid
                {
                    BangumiId = IdPool[random.Next(IdPool.Length)],
                    VndbId = IdPool[random.Next(IdPool.Length)],
                    YmgalId = IdPool[random.Next(IdPool.Length)],
                    PvnId = IdPool[random.Next(IdPool.Length)],
                    SteamAppId = IdPool[random.Next(IdPool.Length)],
                    Name = NamePool[random.Next(NamePool.Length)]!,
                };
        }
    }

    private static Galgame? ReferenceFromId(List<Galgame> games, string? id, RssType rssType)
    {
        if (id is null) return null;
        foreach (Galgame game in games)
            if (game.Ids[(int)rssType] == id) return game;
        return null;
    }

    private static Galgame? ReferenceFromName(List<Galgame> games, string? name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        foreach (Galgame game in games)
            if (game.Name.Value == name) return game;
        return null;
    }

    private static Galgame? ReferenceFromUid(List<Galgame> games, GalgameUid uid)
    {
        foreach (Galgame game in games)
            if (game.Uid.IsSame(uid)) return game;
        return null;
    }

    private static Galgame CreateRandomGame(Random random)
    {
        Galgame game = new(NamePool[random.Next(NamePool.Length)] ?? string.Empty);
        game.Ids = CreateRandomIds(random);
        return game;
    }

    private static string?[] CreateRandomIds(Random random)
    {
        string?[] ids = new string?[Galgame.PhraserNumber];
        for (var i = 0; i < ids.Length; i++)
            ids[i] = IdPool[random.Next(IdPool.Length)];
        return ids;
    }

    private async Task<GalgameCollectionService> CreateInitializedServiceAsync()
    {
        Mock<IJumpListService> jumpListService = new();
        jumpListService.Setup(x => x.CheckJumpListAsync(It.IsAny<IList<Galgame>>()))
            .Returns(Task.CompletedTask);
        Mock<IGalgameSourceCollectionService> sourceService = new();
        GalgameCollectionService service = new(Settings, jumpListService.Object, sourceService.Object,
            InfoService.Object, BgTaskService.Object, new WeakReferenceMessenger());
        await service.InitAsync();
        return service;
    }
}
