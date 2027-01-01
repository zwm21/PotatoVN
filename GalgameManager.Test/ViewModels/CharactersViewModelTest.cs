using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Messaging;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using GalgameManager.ViewModels;
using GalgameManager.WinApp.Base.Contracts.NavigationApi.NavigateParameters;
using Moq;

namespace GalgameManager.Test.ViewModels;

[TestFixture]
public class CharactersViewModelTest
{
    [Test]
    public void BuildAggregatedCharacters_DeduplicatesByBangumiIdPrefersPrimaryAndMergesBirthday()
    {
        Staff localActor = new() { JapaneseName = "小野涼子" };
        localActor.Ids[(int)RssType.Bangumi] = "1173";
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([localActor]);

        Galgame olderGame = new("FirstGame") { LastPlayTime = new DateTime(2025, 1, 1) };
        olderGame.Characters.Add(new GalgameCharacter
        {
            Name = "風魔ゆら",
            Relation = "配角",
            Ids = ExternalWebsiteHelper.SetId(new string?[Galgame.PhraserNumber], RssType.Bangumi, "49095"),
            BirthMon = 8,
            BirthDay = 15,
            Actors =
            [
                new CharacterActorRef { Name = "没有人", BangumiId = MetadataLinkHelper.BangumiNoVoicePersonId.ToString() },
                new CharacterActorRef { Name = "小野涼子", BangumiId = "1173" },
            ],
        });

        Galgame newerGame = new("SequelGame") { LastPlayTime = new DateTime(2026, 1, 1) };
        GalgameCharacter primaryChar = new()
        {
            Name = "風魔ゆら",
            Relation = "主角",
            Ids = ExternalWebsiteHelper.SetId(new string?[Galgame.PhraserNumber], RssType.Bangumi, "49095"),
        };
        newerGame.Characters.Add(primaryChar);

        List<AggregatedCharacterItem> items = CharacterAggregationHelper.BuildAggregatedCharacters(
            [olderGame, newerGame], staffService.Object);

        Assert.That(items, Has.Count.EqualTo(1));
        AggregatedCharacterItem item = items[0];
        Assert.Multiple(() =>
        {
            Assert.That(item.PrimaryCharacter, Is.SameAs(primaryChar));
            Assert.That(item.PrimaryGame, Is.SameAs(newerGame));
            Assert.That(item.AppearanceCount, Is.EqualTo(2));
            Assert.That(item.HasMultipleAppearances, Is.True);
            Assert.That(item.ExtraAppearancesLabel, Is.EqualTo("+1"));
            Assert.That(item.BirthMonth, Is.EqualTo(8));
            Assert.That(item.BirthDay, Is.EqualTo(15));
            Assert.That(item.Actors, Has.Count.EqualTo(1));
            Assert.That(item.PrimaryLocalActor, Is.SameAs(localActor));
            Assert.That(item.HasLocalActor, Is.True);
            Assert.That(item.HasOnlyExternalActor, Is.False);
        });
    }

    [Test]
    public void BuildAggregatedCharacters_KeepsUnlinkedCharactersSeparate()
    {
        Galgame g1 = new("Game1");
        g1.Characters.Add(new GalgameCharacter { Name = "主人公" });
        Galgame g2 = new("Game2");
        g2.Characters.Add(new GalgameCharacter { Name = "主人公" });

        List<AggregatedCharacterItem> items = CharacterAggregationHelper.BuildAggregatedCharacters([g1, g2], null);

        Assert.That(items, Has.Count.EqualTo(2));
    }

    [Test]
    public void ComputeDaysUntilBirthday_HandlesRolloverAndLeapDay()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CharacterAggregationHelper.ComputeDaysUntilBirthday(12, 29, new DateTime(2026, 12, 29)), Is.EqualTo(0));
            Assert.That(CharacterAggregationHelper.ComputeDaysUntilBirthday(1, 2, new DateTime(2026, 12, 29)), Is.EqualTo(4));
            Assert.That(CharacterAggregationHelper.ComputeDaysUntilBirthday(12, 28, new DateTime(2026, 12, 29)), Is.EqualTo(364));
            Assert.That(CharacterAggregationHelper.ComputeDaysUntilBirthday(2, 29, new DateTime(2026, 2, 27)), Is.EqualTo(1));
            Assert.That(CharacterAggregationHelper.ComputeDaysUntilBirthday(2, 29, new DateTime(2026, 2, 28)), Is.EqualTo(0));
            Assert.That(CharacterAggregationHelper.ComputeDaysUntilBirthday(2, 30, new DateTime(2026, 1, 1)), Is.Null);
        });
    }

    [Test]
    public void FilterAndSortCharacters_FiltersBySearchGenderFlagsAndSortsByBirthday()
    {
        Galgame g1 = new("Alpha");
        g1.Characters.Add(new GalgameCharacter
        {
            Name = "Alice",
            Gender = Gender.Female,
            Relation = "主角",
            BirthMon = 10,
            BirthDay = 3,
            Actors = [new CharacterActorRef { Name = "VoiceA", BangumiId = "1" }],
        });
        g1.Characters.Add(new GalgameCharacter
        {
            Name = "Bob",
            Gender = Gender.Male,
            Relation = "配角",
        });
        Galgame g2 = new("Beta");
        g2.Characters.Add(new GalgameCharacter
        {
            Name = "Carol",
            Gender = Gender.Female,
            Relation = "主要角色",
            BirthMon = 2,
            BirthDay = 14,
        });

        List<AggregatedCharacterItem> all = CharacterAggregationHelper.BuildAggregatedCharacters([g1, g2], null);

        List<AggregatedCharacterItem> byBirthday = CharacterAggregationHelper.FilterAndSortCharacters(
            all, null, CharacterGenderFilter.All, false, false, false, CharacterSortKey.Birthday);
        Assert.That(byBirthday.Select(c => c.DisplayName), Is.EqualTo(new[] { "Carol", "Alice", "Bob" }));

        List<AggregatedCharacterItem> byActor = CharacterAggregationHelper.FilterAndSortCharacters(
            all, "voicea", CharacterGenderFilter.Female, true, true, true, CharacterSortKey.Name);
        Assert.That(byActor.Select(c => c.DisplayName), Is.EqualTo(new[] { "Alice" }));

        List<AggregatedCharacterItem> byGame = CharacterAggregationHelper.FilterAndSortCharacters(
            all, "beta", CharacterGenderFilter.All, false, false, false, CharacterSortKey.Name);
        Assert.That(byGame.Select(c => c.DisplayName), Is.EqualTo(new[] { "Carol" }));
    }

    [Test]
    public void CharactersViewModel_BirthdaysIncludeCharactersAndStaffWithScopeToggle()
    {
        Galgame game = new("Strawberry Nauts");
        GalgameCharacter character = new()
        {
            Name = "読丸千代里",
            Relation = "主角",
            BirthMon = 1,
            BirthDay = 2,
        };
        game.Characters.Add(character);

        Staff staffToday = new()
        {
            JapaneseName = "TodayStaff",
            BirthDate = new DateTime(1990, 12, 29),
            Career = [Career.Seiyu],
        };
        Staff staffLater = new()
        {
            JapaneseName = "JuneStaff",
            BirthDate = new DateTime(1992, 6, 10),
            Career = [Career.Painter],
        };

        Mock<INavigationService> nav = new();
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame> { game });
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([staffToday, staffLater]);

        CharactersViewModel vm = new(nav.Object, gameService.Object, staffService.Object)
        {
            TodayProvider = () => new DateTime(2026, 12, 29),
        };
        vm.OnNavigatedTo(new object());

        Assert.Multiple(() =>
        {
            Assert.That(vm.FilteredCharacters, Has.Count.EqualTo(1));
            Assert.That(vm.UpcomingBirthdays.Select(e => e.DisplayName), Is.EqualTo(new[] { "TodayStaff", "読丸千代里" }));
            Assert.That(vm.UpcomingBirthdays[0].IsToday, Is.True);
            Assert.That(vm.BirthdayMonthGroups.Select(g => g.Month), Is.EqualTo(new[] { 1, 6, 12 }));
            Assert.That(vm.BirthdayMonthGroups.Single(g => g.Month == 12).IsCurrentMonth, Is.True);
        });

        vm.OpenBirthdayEntryCommand.Execute(vm.UpcomingBirthdays[0]);
        nav.Verify(x => x.NavigateTo(typeof(StaffViewModel).FullName!,
            It.Is<StaffPageNavParameter>(p => ReferenceEquals(p.Staff, staffToday)), false, ""), Times.Once);

        vm.OpenBirthdayEntryCommand.Execute(vm.UpcomingBirthdays[1]);
        nav.Verify(x => x.NavigateTo(typeof(GalgameCharacterViewModel).FullName!,
            It.Is<GalgameCharacterPageNavParameter>(p => ReferenceEquals(p.GalgameCharacter, character)), false, ""), Times.Once);

        vm.BirthdayScope = BirthdayScope.Characters;
        Assert.That(vm.BirthdayMonthGroups.Select(g => g.Month), Is.EqualTo(new[] { 1 }));

        vm.BirthdayScope = BirthdayScope.Staff;
        Assert.That(vm.BirthdayMonthGroups.Select(g => g.Month), Is.EqualTo(new[] { 6, 12 }));
    }

    [Test]
    public void CharactersViewModel_CharacterChangedMessage_RecomputesAggregationOnNextNavigation()
    {
        Galgame game = new("Game");
        GalgameCharacter character = new()
        {
            Name = "角色",
            BirthMon = 1,
            BirthDay = 2,
        };
        game.Characters.Add(character);

        Mock<INavigationService> nav = new();
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame> { game });
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([]);

        CharactersViewModel vm = new(nav.Object, gameService.Object, staffService.Object)
        {
            TodayProvider = () => new DateTime(2026, 3, 1),
        };
        vm.OnNavigatedTo(new object());
        Assert.That(vm.FilteredCharacters[0].BirthdayLabel, Is.EqualTo("1/2"));

        character.BirthMon = 5;
        character.BirthDay = 6;
        vm.OnNavigatedTo(new object());
        Assert.That(vm.FilteredCharacters[0].BirthdayLabel, Is.EqualTo("1/2"),
            "未收到通知时应跳过全量重算");

        WeakReferenceMessenger.Default.Send(new CharacterChangedMessage(character));
        vm.OnNavigatedTo(new object());
        Assert.That(vm.FilteredCharacters[0].BirthdayLabel, Is.EqualTo("5/6"));
    }

    [Test]
    public void BuildAggregatedCharacters_PrefersHighResImagePathOverPreviewAndFallsBack()
    {
        Galgame game = new("Game");
        game.Characters.Add(new GalgameCharacter
        {
            Name = "HasBoth",
            ImagePath = @"C:\images\char_large.png",
            PreviewImagePath = @"C:\images\char_preview.png",
        });
        game.Characters.Add(new GalgameCharacter
        {
            Name = "PreviewOnly",
            ImagePath = Galgame.DefaultCharacterImagePath,
            PreviewImagePath = @"C:\images\only_preview.png",
        });

        List<AggregatedCharacterItem> items = CharacterAggregationHelper.BuildAggregatedCharacters([game], null);

        Assert.Multiple(() =>
        {
            Assert.That(items.Single(i => i.DisplayName == "HasBoth").ImagePath, Is.EqualTo(@"C:\images\char_large.png"));
            Assert.That(items.Single(i => i.DisplayName == "PreviewOnly").ImagePath, Is.EqualTo(@"C:\images\only_preview.png"));
        });
    }

    [Test]
    public async Task CharactersViewModel_WatchedBirthdays_ShowsOnlySelectedSortedByDaysAndPersists()
    {
        Galgame game = new("TestGame");
        GalgameCharacter watchedChar = new()
        {
            Name = "WatchedChar",
            Ids = ExternalWebsiteHelper.SetId(new string?[Galgame.PhraserNumber], RssType.Bangumi, "1001"),
            BirthMon = 3,
            BirthDay = 10,
        };
        GalgameCharacter unwatchedChar = new()
        {
            Name = "UnwatchedChar",
            Ids = ExternalWebsiteHelper.SetId(new string?[Galgame.PhraserNumber], RssType.Bangumi, "1002"),
            BirthMon = 1,
            BirthDay = 2,
        };
        GalgameCharacter noBirthdayChar = new()
        {
            Name = "NoBirthdayChar",
        };
        game.Characters.Add(watchedChar);
        game.Characters.Add(unwatchedChar);
        game.Characters.Add(noBirthdayChar);

        Staff watchedStaff = new()
        {
            JapaneseName = "WatchedStaff",
            BirthDate = new DateTime(1990, 1, 5),
            Career = [Career.Seiyu],
        };
        Staff unwatchedStaff = new()
        {
            JapaneseName = "UnwatchedStaff",
            BirthDate = new DateTime(1991, 1, 3),
            Career = [Career.Painter],
        };

        Mock<INavigationService> nav = new();
        Mock<IGalgameCollectionService> gameService = new();
        gameService.SetupGet(x => x.Galgames).Returns(new ObservableCollection<Galgame> { game });
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([watchedStaff, unwatchedStaff]);

        List<string> persisted = [];
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<List<string>>(KeyValues.WatchedBirthdays, false, null, false))
            .ReturnsAsync(() => new List<string>(persisted));
        settings.Setup(x => x.SaveSettingAsync(KeyValues.WatchedBirthdays, It.IsAny<List<string>>(), false, false, null, false))
            .Callback<string, List<string>, bool, bool, List<Newtonsoft.Json.JsonConverter>?, bool>((_, v, _, _, _, _) =>
            {
                persisted = [.. v];
            })
            .Returns(Task.CompletedTask);

        CharactersViewModel vm = new(nav.Object, gameService.Object, staffService.Object, settings.Object)
        {
            TodayProvider = () => new DateTime(2027, 1, 1),
        };
        vm.OnNavigatedTo(new object());

        Assert.Multiple(() =>
        {
            Assert.That(vm.IsCountdownTab, Is.True);
            Assert.That(vm.HasWatchedBirthdays, Is.False);
            Assert.That(vm.NearestWatchedBirthday, Is.Null);
        });

        // 无生日角色不允许加入关注
        AggregatedCharacterItem noBdayItem = vm.FilteredCharacters.Single(c => c.DisplayName == "NoBirthdayChar");
        await vm.ToggleWatchCharacterCommand.ExecuteAsync(noBdayItem);
        Assert.That(vm.WatchedBirthdays, Is.Empty);

        // 选中 1 位角色（3/10）与 1 位人物（1/5）
        AggregatedCharacterItem watchedCharItem = vm.FilteredCharacters.Single(c => c.DisplayName == "WatchedChar");
        await vm.ToggleWatchCharacterCommand.ExecuteAsync(watchedCharItem);
        string staffKey = CharacterAggregationHelper.BuildWatchedStaffKey(watchedStaff);
        await vm.ApplyWatchedKeysAsync([watchedCharItem.WatchKey, staffKey]);

        Assert.Multiple(() =>
        {
            Assert.That(vm.HasWatchedBirthdays, Is.True);
            Assert.That(vm.WatchedBirthdays.Select(e => e.DisplayName),
                Is.EqualTo(new[] { "WatchedStaff", "WatchedChar" }));
            Assert.That(vm.NearestWatchedBirthday?.DisplayName, Is.EqualTo("WatchedStaff"));
            Assert.That(vm.NearestWatchedBirthday?.DaysUntil, Is.EqualTo(4));
            Assert.That(vm.OtherWatchedBirthdays.Select(e => e.DisplayName),
                Is.EqualTo(new[] { "WatchedChar" }));
            Assert.That(watchedCharItem.IsWatched, Is.True);
            Assert.That(persisted, Has.Count.EqualTo(2));
        });

        // 重建 ViewModel 应从持久化配置恢复选中列表
        CharactersViewModel restoredVm = new(nav.Object, gameService.Object, staffService.Object, settings.Object)
        {
            TodayProvider = () => new DateTime(2027, 1, 1),
        };
        restoredVm.OnNavigatedTo(new object());
        Assert.That(restoredVm.WatchedBirthdays.Select(e => e.DisplayName),
            Is.EqualTo(new[] { "WatchedStaff", "WatchedChar" }));

        // 移除最近的一位后，下一位自动晋升为焦点卡片
        await restoredVm.RemoveWatchedBirthdayCommand.ExecuteAsync(restoredVm.NearestWatchedBirthday);
        Assert.Multiple(() =>
        {
            Assert.That(restoredVm.NearestWatchedBirthday?.DisplayName, Is.EqualTo("WatchedChar"));
            Assert.That(restoredVm.OtherWatchedBirthdays, Is.Empty);
            Assert.That(persisted, Has.Count.EqualTo(1));
        });
    }
}
