using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Models;
using GalgameManager.Models.Filters;
using GalgameManager.Services;
using GalgameManager.WinApp.Base.Models.Filters;
using Moq;

namespace GalgameManager.Test.Services;

[TestFixture]
public class FilterServiceTest : ServiceTestBase
{
    [Test]
    public async Task SameNameStaffFilters_CanCoexistSearchPersistAndRestoreById()
    {
        await Settings.SaveSettingAsync(KeyValues.KeepFilters, true);
        await Settings.SaveSettingAsync(KeyValues.DisplayVirtualGame, true);

        Galgame gameA = new("游戏A");
        Galgame gameB = new("游戏B");
        Staff staffA = new() { JapaneseName = "同名画师" };
        staffA.AddGame(gameA, [Career.Painter]);
        Staff staffB = new() { JapaneseName = "同名画师" };
        staffB.AddGame(gameB, [Career.Painter]);

        CategoryGroup staffGroup = new("Staff", CategoryGroupType.Staff)
        {
            Categories =
            [
                new Category("同名画师") { Id = staffA.Id },
                new Category("同名画师") { Id = staffB.Id },
            ]
        };

        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([staffA, staffB]);
        staffService.Setup(x => x.GetStaff(staffA.Id)).Returns(staffA);
        staffService.Setup(x => x.GetStaff(staffB.Id)).Returns(staffB);

        Mock<ICategoryService> categoryService = new();
        categoryService.Setup(x => x.GetCategoryGroupsAsync())
            .ReturnsAsync(new ObservableCollection<CategoryGroup> { staffGroup });

        Mock<IGalgameSourceCollectionService> sourceService = new();
        GalgameCollectionService.SetupGet(x => x.Galgames).Returns([gameA, gameB]);

        FilterService first = CreateFilterService(staffService.Object, categoryService.Object, sourceService.Object);
        await first.InitAsync();

        List<FilterBase> searchResults = await first.SearchFilters("同名画师");
        Assert.That(searchResults.OfType<StaffFilter>().Select(f => f.Staff.Id),
            Is.EquivalentTo(new[] { staffA.Id, staffB.Id }));

        StaffFilter filterA = new(staffA);
        StaffFilter filterB = new(staffB);
        first.AddFilter(filterA);
        first.AddFilter(filterB);

        await WaitUntilAsync(async () =>
        {
            var raw = await Settings.ReadSettingAsync<List<Dictionary<string, object>>>(KeyValues.Filters);
            return raw is { Count: 2 };
        }, "等待筛选器持久化完成超时");

        Assert.Multiple(() =>
        {
            Assert.That(first.GetFilters().OfType<StaffFilter>().Select(f => f.Staff.Id),
                Is.EquivalentTo(new[] { staffA.Id, staffB.Id }));
            Assert.That(filterA.Apply(gameA), Is.True);
            Assert.That(filterA.Apply(gameB), Is.False);
            Assert.That(filterB.Apply(gameB), Is.True);
        });

        FilterService restarted = CreateFilterService(staffService.Object, categoryService.Object, sourceService.Object);
        await restarted.InitAsync();

        StaffFilter[] restored = restarted.GetFilters().OfType<StaffFilter>().ToArray();
        Assert.That(restored.Select(f => f.Staff.Id), Is.EquivalentTo(new[] { staffA.Id, staffB.Id }));
    }

    [Test]
    public async Task RestoreFilters_LegacyStaffFilterUsesNameFallback_WhileExplicitMissingIdDoesNotFallback()
    {
        await Settings.SaveSettingAsync(KeyValues.KeepFilters, true);
        await Settings.SaveSettingAsync(KeyValues.DisplayVirtualGame, true);

        Staff staffA = new() { JapaneseName = "同名画师" };
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([staffA]);
        staffService.Setup(x => x.GetStaff(staffA.Id)).Returns(staffA);
        staffService.Setup(x => x.GetStaff(It.Is<Guid?>(id => id != staffA.Id))).Returns((Staff?)null);

        // 1. 旧版无 Id 记录应按 Name 回退恢复到 staffA；
        // 2. 带明确 Id 但该人员已删除时，不应误恢复成同名人员 staffA
        var rawFilters = new[]
        {
            new { Type = "Staff", Name = "同名画师", Id = (Guid?)null, Extra = (string?)null, Revert = false },
            new { Type = "Staff", Name = "同名画师", Id = (Guid?)Guid.NewGuid(), Extra = (string?)null, Revert = false },
        };
        await Settings.SaveSettingAsync(KeyValues.Filters, rawFilters);

        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        FilterService service = CreateFilterService(staffService.Object, categoryService.Object, sourceService.Object);
        await service.InitAsync();

        StaffFilter[] restored = service.GetFilters().OfType<StaffFilter>().ToArray();
        Assert.Multiple(() =>
        {
            Assert.That(restored, Has.Length.EqualTo(1));
            Assert.That(restored[0].Staff.Id, Is.EqualTo(staffA.Id));
        });
    }

    [Test]
    public async Task RestoreFilters_LegacyStaffFilterWithAmbiguousSameNameStaffs_DoesNotGuessOrPersistWrongId()
    {
        await Settings.SaveSettingAsync(KeyValues.KeepFilters, true);
        await Settings.SaveSettingAsync(KeyValues.DisplayVirtualGame, true);

        Staff staffA = new() { JapaneseName = "同名画师" };
        Staff staffB = new() { JapaneseName = "同名画师" };
        Mock<IStaffService> staffService = new();
        staffService.Setup(x => x.GetStaffs()).Returns([staffA, staffB]);
        staffService.Setup(x => x.GetStaff(staffA.Id)).Returns(staffA);
        staffService.Setup(x => x.GetStaff(staffB.Id)).Returns(staffB);

        var rawFilters = new[]
        {
            new { Type = "Staff", Name = "同名画师", Id = (Guid?)null, Extra = (string?)null, Revert = false },
        };
        await Settings.SaveSettingAsync(KeyValues.Filters, rawFilters);

        Mock<ICategoryService> categoryService = new();
        Mock<IGalgameSourceCollectionService> sourceService = new();
        FilterService service = CreateFilterService(staffService.Object, categoryService.Object, sourceService.Object);
        await service.InitAsync();

        List<Dictionary<string, object>>? persistedAfterInit =
            await Settings.ReadSettingAsync<List<Dictionary<string, object>>>(KeyValues.Filters);
        Assert.Multiple(() =>
        {
            Assert.That(service.GetFilters().OfType<StaffFilter>(), Is.Empty);
            Assert.That(persistedAfterInit, Is.Empty);
        });
    }

    private FilterService CreateFilterService(
        IStaffService staffService,
        ICategoryService categoryService,
        IGalgameSourceCollectionService sourceService) =>
        new(
            Settings,
            () => staffService,
            () => categoryService,
            () => sourceService,
            () => GalgameCollectionService.Object);

    private static async Task WaitUntilAsync(Func<Task<bool>> condition, string failMessage)
    {
        for (var i = 0; i < 50; i++)
        {
            if (await condition()) return;
            await Task.Delay(50);
        }
        Assert.Fail(failMessage);
    }
}
