using GalgameManager.Views.Control;

namespace GalgameManager.Test;

[TestFixture]
public class FlexibleHotkeyInputBoxTest
{
    [Test]
    public void FindDropdownIndex_MatchesKeyCodeAndSkipsSeparators()
    {
        IList<object> items =
        [
            new HotkeyOption("Separator", 65, isSeparator: true),
            new HotkeyOption("Other", 66),
            new HotkeyOption("A", 65),
        ];

        Assert.That(FlexibleHotkeyInputBox.FindDropdownIndex(items, 65), Is.EqualTo(2));
    }

    [Test]
    public void FindDropdownIndex_NewOptionInstancesStillMatchByKeyCode()
    {
        IList<object> first = [new HotkeyOption("A", 65)];
        IList<object> second = [new HotkeyOption("A copy", 65)];

        Assert.Multiple(() =>
        {
            Assert.That(FlexibleHotkeyInputBox.FindDropdownIndex(first, 65), Is.Zero);
            Assert.That(FlexibleHotkeyInputBox.FindDropdownIndex(second, 65), Is.Zero);
        });
    }

    [Test]
    public void FindDropdownIndex_MissingOrEmptyReturnsMinusOne()
    {
        IList<object> items = [new HotkeyOption("A", 65)];

        Assert.Multiple(() =>
        {
            Assert.That(FlexibleHotkeyInputBox.FindDropdownIndex(items, 66), Is.EqualTo(-1));
            Assert.That(FlexibleHotkeyInputBox.FindDropdownIndex(Array.Empty<object>(), 65), Is.EqualTo(-1));
        });
    }
}
