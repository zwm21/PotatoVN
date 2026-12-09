using GalgameManager.Contracts.Phrase;
using GalgameManager.Enums;
using GalgameManager.Helpers.Phrase;
using GalgameManager.Models;

namespace GalgameManager.Test.Helpers.Phraser;

[TestFixture]
public class MixedPhraserTimeoutTest
{
    [Test]
    public async Task GetGalgameInfo_FastSourceSucceeds_SlowSourceTimedOut_ReturnsMergedResult()
    {
        TaskCompletionSource<Galgame?> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MixedPhraser phraser = CreateMixedPhraser(1,
            new InMemoryPhraser(RssType.Bangumi, Metadata(RssType.Bangumi, "bgm-1")),
            new InMemoryPhraser(RssType.Vndb, _ => slow.Task));
        try
        {
            Galgame? result = await phraser.GetGalgameInfo(new Galgame("TestGame")).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.That(result, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(result.Ids[(int)RssType.Bangumi], Is.EqualTo("bgm-1"));
                Assert.That(result.Ids[(int)RssType.Vndb], Is.Null);
                Assert.That(result.Name.Value, Is.EqualTo("TestGame"));
                Assert.That(result.Description.Value, Is.EqualTo("Bangumi-desc"));
            });
        }
        finally
        {
            slow.TrySetResult(Metadata(RssType.Vndb, "vndb-1"));
        }
    }

    [Test]
    public async Task GetGalgameInfo_TimeoutZero_WaitsForSlowSource()
    {
        TaskCompletionSource<Galgame?> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);
        TaskCompletionSource called = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MixedPhraser phraser = CreateMixedPhraser(0,
            new InMemoryPhraser(RssType.Bangumi, Metadata(RssType.Bangumi, "bgm-1")),
            new InMemoryPhraser(RssType.Vndb, _ =>
            {
                called.SetResult();
                return slow.Task;
            }));
        Task<Galgame?> parsing = phraser.GetGalgameInfo(new Galgame("TestGame"));
        try
        {
            await called.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.That(parsing.IsCompleted, Is.False);
            slow.SetResult(Metadata(RssType.Vndb, "vndb-1"));

            Galgame? result = await parsing.WaitAsync(TimeSpan.FromSeconds(10));

            Assert.That(result, Is.Not.Null);
            Assert.Multiple(() =>
            {
                Assert.That(result.Ids[(int)RssType.Bangumi], Is.EqualTo("bgm-1"));
                Assert.That(result.Ids[(int)RssType.Vndb], Is.EqualTo("vndb-1"));
                Assert.That(result.Description.Value, Is.EqualTo("Bangumi-desc"));
            });
        }
        finally
        {
            slow.TrySetResult(null);
        }
    }

    [Test]
    public async Task GetGalgameInfo_AllSourcesTimedOut_ReturnsNull()
    {
        TaskCompletionSource<Galgame?> pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        MixedPhraser phraser = CreateMixedPhraser(1,
            new InMemoryPhraser(RssType.Bangumi, _ => pending.Task),
            new InMemoryPhraser(RssType.Vndb, _ => pending.Task));
        try
        {
            Galgame? result = await phraser.GetGalgameInfo(new Galgame("TestGame")).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.That(result, Is.Null);
        }
        finally
        {
            pending.TrySetResult(null);
        }
    }

    [Test]
    public async Task GetGalgameInfo_JapaneseVndbAndChineseSteamTitle_KeepsSteamIdViaCandidateTitles()
    {
        InMemoryPhraser vndb = new(RssType.Vndb, new Galgame
        {
            RssType = RssType.Vndb,
            Id = "999999",
            Name = "架空の新作タイトル",
            CnName = "架空新作中文名",
        });
        InMemoryPhraser steam = new(RssType.Steam, new Galgame
        {
            RssType = RssType.Steam,
            Id = "888888",
            Name = "架空新作中文名",
        });
        MixedPhraser phraser = CreateVndbAndSteamMixedPhraser(vndb, steam);

        Galgame? result = await phraser.GetGalgameInfo(new Galgame("架空新作中文名"));

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Ids[(int)RssType.Vndb], Is.EqualTo("999999"));
        Assert.That(result.Ids[(int)RssType.Steam], Is.EqualTo("888888"));
    }

    [Test]
    public async Task GetGalgameInfo_MappedVndb32811AndEnglishSteamTitle_KeepsSteamIdViaMapper()
    {
        InMemoryPhraser vndb = new(RssType.Vndb, new Galgame
        {
            RssType = RssType.Vndb,
            Id = "32811",
            Name = "フタマタ恋愛",
        });
        InMemoryPhraser steam = new(RssType.Steam, new Galgame
        {
            RssType = RssType.Steam,
            Id = "3113990",
            Name = "Futamata Ren'ai: Two Times the Trouble",
        });
        MixedPhraser phraser = CreateVndbAndSteamMixedPhraser(vndb, steam);

        Galgame? result = await phraser.GetGalgameInfo(new Galgame { Name = { Value = null }, Ids = { [(int)RssType.Vndb] = "32811" } });

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Ids[(int)RssType.Vndb], Is.EqualTo("32811"));
        Assert.That(result.Ids[(int)RssType.Steam], Is.EqualTo("3113990"));
    }

    [Test]
    public async Task GetGalgameInfo_MismatchedUnrelatedSteamResult_StillDropsSteamId()
    {
        InMemoryPhraser vndb = new(RssType.Vndb, new Galgame
        {
            RssType = RssType.Vndb,
            Id = "32811",
            Name = "フタマタ恋愛",
            CnName = "恋爱成双",
        });
        InMemoryPhraser steam = new(RssType.Steam, new Galgame
        {
            RssType = RssType.Steam,
            Id = "730",
            Name = "Counter-Strike 2",
        });
        MixedPhraser phraser = CreateVndbAndSteamMixedPhraser(vndb, steam);

        Galgame? result = await phraser.GetGalgameInfo(new Galgame("恋爱成双"));

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Ids[(int)RssType.Vndb], Is.EqualTo("32811"));
        Assert.That(result.Ids[(int)RssType.Steam], Is.Null);
    }

    private static MixedPhraser CreateVndbAndSteamMixedPhraser(IGalInfoPhraser vndb, IGalInfoPhraser steam) =>
        new(new InMemoryPhraser(RssType.Bangumi, (Galgame?)null),
            vndb,
            new InMemoryPhraser(RssType.Ymgal, (Galgame?)null),
            steam,
            new InMemoryPhraser(RssType.Hikarinagi, (Galgame?)null),
            new MixedPhraserData
            {
                Order = new MixedPhraserOrder().SetToDefault(),
                Enabled = new MixedPhraserEnabled
                {
                    BangumiEnabled = false,
                    VndbEnabled = true,
                    YmgalEnabled = false,
                    SteamEnabled = true,
                    HikarinagiEnabled = false,
                },
                TimeoutSeconds = 5,
            });

    private static Galgame Metadata(RssType type, string id) => new("TestGame")
    {
        RssType = type,
        Id = id,
        Description = $"{type}-desc",
    };

    private static MixedPhraser CreateMixedPhraser(int timeoutSeconds, IGalInfoPhraser bangumi, IGalInfoPhraser vndb) =>
        new(bangumi, vndb,
            new InMemoryPhraser(RssType.Ymgal, (Galgame?)null),
            new InMemoryPhraser(RssType.Steam, (Galgame?)null),
            new InMemoryPhraser(RssType.Hikarinagi, (Galgame?)null),
            new MixedPhraserData
            {
                Order = new MixedPhraserOrder().SetToDefault(),
                Enabled = new MixedPhraserEnabled
                {
                    BangumiEnabled = true,
                    YmgalEnabled = false,
                    SteamEnabled = false,
                    HikarinagiEnabled = false,
                },
                TimeoutSeconds = timeoutSeconds,
            });
}
