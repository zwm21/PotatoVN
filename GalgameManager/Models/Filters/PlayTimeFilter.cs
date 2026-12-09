using GalgameManager.Enums;
using GalgameManager.Helpers;
using GalgameManager.WinApp.Base.Models.Filters;

namespace GalgameManager.Models.Filters;

public class PlayTimeFilter : FilterBase
{
    public PlayTimeBucket Bucket { get; }

    public PlayTimeFilter(PlayTimeBucket bucket)
    {
        Bucket = bucket;
        Name = bucket.GetLocalized();
        SuggestName = $"{Name}/{"CategoryService_PlayTime".GetLocalized()}";
    }

    public override bool Apply(Galgame galgame) => CategoryDerivationHelper.GetPlayTimeBucket(galgame.TotalPlayTime) == Bucket;

    public override string Name { get; }

    protected override string SuggestName { get; }
}
