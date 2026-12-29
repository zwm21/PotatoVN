using System.Collections.ObjectModel;
using GalgameManager.Contracts.Services;
using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.Models;
using Moq;
using Newtonsoft.Json;

namespace GalgameManager.Test.Helpers;

[TestFixture]
public class CustomSortOrderHelperTest
{
    [Test]
    public void PutFirst_NullOrder_ReturnsSingleItem()
    {
        Guid uuid = Guid.NewGuid();

        List<string> result = CustomSortOrderHelper.PutFirst(null, uuid);

        Assert.That(result, Is.EqualTo(new[] { uuid.ToString() }));
    }

    [Test]
    public void PutFirst_EmptyOrder_ReturnsSingleItem()
    {
        Guid uuid = Guid.NewGuid();

        List<string> result = CustomSortOrderHelper.PutFirst([], uuid);

        Assert.That(result, Is.EqualTo(new[] { uuid.ToString() }));
    }

    [Test]
    public void PutFirst_NewUuid_InsertsAtFrontAndKeepsOtherOrder()
    {
        Guid uuid = Guid.NewGuid();
        List<string> order = ["a", "b", "c"];

        List<string> result = CustomSortOrderHelper.PutFirst(order, uuid);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new[] { uuid.ToString(), "a", "b", "c" }));
            Assert.That(order, Is.EqualTo(new[] { "a", "b", "c" }), "不应修改传入的列表");
        });
    }

    [Test]
    public void PutFirst_ExistingUuid_MovesToFrontWithoutDuplicate()
    {
        Guid uuid = Guid.NewGuid();
        string existing = uuid.ToString();
        List<string> order = ["a", existing, "b"];

        List<string> result = CustomSortOrderHelper.PutFirst(order, uuid);

        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(new[] { existing, "a", "b" }));
            Assert.That(result.Count(item => string.Equals(item, existing, StringComparison.OrdinalIgnoreCase)),
                Is.EqualTo(1));
        });
    }

    [Test]
    public void PutFirst_ExistingUuidWithDifferentCase_Deduplicates()
    {
        Guid uuid = Guid.NewGuid();
        List<string> order = [uuid.ToString().ToUpperInvariant(), "a"];

        List<string> result = CustomSortOrderHelper.PutFirst(order, uuid);

        Assert.That(result, Is.EqualTo(new[] { uuid.ToString(), "a" }));
    }

    [Test]
    public async Task MoveNewGameToTopIfEnabledAsync_Disabled_DoesNotChangeOrderOrSettings()
    {
        Galgame existing = new("Existing");
        Galgame added = new("Added");
        ObservableCollection<Galgame> galgames = [existing, added];
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<bool>(KeyValues.AddGameToTop, false, null, false))
            .ReturnsAsync(false);

        await CustomSortOrderHelper.MoveNewGameToTopIfEnabledAsync(settings.Object, galgames, added);

        Assert.That(galgames, Is.EqualTo(new[] { existing, added }));
        settings.Verify(x => x.SaveSettingAsync(KeyValues.CustomSortOrder, It.IsAny<List<string>>(), true, false,
            null, false), Times.Never);
    }

    [Test]
    public async Task MoveNewGameToTopIfEnabledAsync_CustomSort_UpdatesOrderAndMovesToFront()
    {
        Galgame existing = new("Existing");
        Galgame added = new("Added");
        ObservableCollection<Galgame> galgames = [existing, added];
        List<string>? savedOrder = null;
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<bool>(KeyValues.AddGameToTop, false, null, false))
            .ReturnsAsync(true);
        settings.Setup(x => x.ReadSettingAsync<List<string>>(KeyValues.CustomSortOrder, true, null, false))
            .ReturnsAsync([existing.Uuid.ToString()]);
        settings.Setup(x => x.ReadSettingAsync<int>(KeyValues.PrimarySortKey, false, null, false))
            .ReturnsAsync((int)SortKeys.Custom);
        settings.Setup(x => x.SaveSettingAsync(KeyValues.CustomSortOrder, It.IsAny<List<string>>(), true, false,
                null, false))
            .Callback<string, List<string>, bool, bool, List<JsonConverter>?, bool>(
                (_, value, _, _, _, _) => savedOrder = value)
            .Returns(Task.CompletedTask);

        await CustomSortOrderHelper.MoveNewGameToTopIfEnabledAsync(settings.Object, galgames, added);

        Assert.Multiple(() =>
        {
            Assert.That(galgames, Is.EqualTo(new[] { added, existing }));
            Assert.That(savedOrder, Is.EqualTo(new[] { added.Uuid.ToString(), existing.Uuid.ToString() }));
        });
    }

    [Test]
    public async Task MoveNewGameToTopIfEnabledAsync_NonCustomSort_SavesOrderWithoutMovingCollection()
    {
        Galgame existing = new("Existing");
        Galgame added = new("Added");
        ObservableCollection<Galgame> galgames = [existing, added];
        List<string>? savedOrder = null;
        Mock<ILocalSettingsService> settings = new();
        settings.Setup(x => x.ReadSettingAsync<bool>(KeyValues.AddGameToTop, false, null, false))
            .ReturnsAsync(true);
        settings.Setup(x => x.ReadSettingAsync<List<string>>(KeyValues.CustomSortOrder, true, null, false))
            .ReturnsAsync([existing.Uuid.ToString()]);
        settings.Setup(x => x.ReadSettingAsync<int>(KeyValues.PrimarySortKey, false, null, false))
            .ReturnsAsync((int)SortKeys.AddTime);
        settings.Setup(x => x.SaveSettingAsync(KeyValues.CustomSortOrder, It.IsAny<List<string>>(), true, false,
                null, false))
            .Callback<string, List<string>, bool, bool, List<JsonConverter>?, bool>(
                (_, value, _, _, _, _) => savedOrder = value)
            .Returns(Task.CompletedTask);

        await CustomSortOrderHelper.MoveNewGameToTopIfEnabledAsync(settings.Object, galgames, added);

        Assert.Multiple(() =>
        {
            Assert.That(galgames, Is.EqualTo(new[] { existing, added }));
            Assert.That(savedOrder, Is.EqualTo(new[] { added.Uuid.ToString(), existing.Uuid.ToString() }));
        });
    }
}
