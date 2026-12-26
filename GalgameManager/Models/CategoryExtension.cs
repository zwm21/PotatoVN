using GalgameManager.Helpers;

namespace GalgameManager.Models;

public static class CategoryExtension
{
    public static bool ApplySearchKey(this Category category, string searchKey)
    {
        return category.Name.ContainX(searchKey);
    }

    internal static bool ApplySearchKey(this Category category, SearchTextCache.CompiledQuery query)
    {
        try
        {
            return category.Name is not null && query.Contains(category.Name);
        }
        catch (Exception)
        {
            return false;
        }
    }
}