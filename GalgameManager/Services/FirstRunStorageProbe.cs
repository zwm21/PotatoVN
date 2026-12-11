namespace GalgameManager.Services;

internal static class FirstRunStorageProbe
{
    public static bool IsFirstRun(string localDataPath)
    {
        DirectoryInfo localFolder = new(localDataPath);
        DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(localFolder);
        return !localFolder.Exists && !settingsFolder.Exists;
    }
}
