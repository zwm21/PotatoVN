using Microsoft.Windows.ApplicationModel.Resources;

namespace GalgameManager.Helpers;

public static class ResourceExtensions
{
    private static readonly ResourceLoader _resourceLoader = new();

    public static string GetLocalized(this string resourceKey)
    {
        try
        {
            return _resourceLoader.GetString(resourceKey);
        }
        catch (Exception)
        {
            return resourceKey;
        }
    }

    public static string GetLocalized(this string resourceKey, params object[] args)
    {
        try
        {
            return string.Format(resourceKey.GetLocalized(), args);
        }
        catch (Exception)
        {
            return resourceKey;
        }
    }
}
