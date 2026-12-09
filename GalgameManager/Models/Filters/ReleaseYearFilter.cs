using GalgameManager.Helpers;
using GalgameManager.WinApp.Base.Models.Filters;

namespace GalgameManager.Models.Filters;

public class ReleaseYearFilter : FilterBase
{
    public int? Year { get; }

    public ReleaseYearFilter(int? year)
    {
        Year = year;
        Name = year?.ToString() ?? "CategoryService_UnknownYear".GetLocalized();
        SuggestName = $"{Name}/{"CategoryService_ReleaseYear".GetLocalized()}";
    }

    public override bool Apply(Galgame galgame) => CategoryDerivationHelper.TryGetReleaseYear(galgame) == Year;

    public override string Name { get; }

    protected override string SuggestName { get; }
}
