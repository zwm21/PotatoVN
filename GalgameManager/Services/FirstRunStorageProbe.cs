namespace GalgameManager.Services;

internal static class FirstRunStorageProbe
{
    public static bool IsFirstRun(string localDataPath)
    {
        DirectoryInfo localFolder = new(localDataPath);
        DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(localFolder);
        return !ContainsFiles(localFolder.FullName) && !ContainsFiles(settingsFolder.FullName);
    }

    private static bool ContainsFiles(string folderPath)
    {
        if (!Directory.Exists(folderPath)) return false;
        try
        {
            return Directory.EnumerateFiles(folderPath, "*", SearchOption.AllDirectories).Any();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return true;
        }
    }
}
