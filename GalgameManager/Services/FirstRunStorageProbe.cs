namespace GalgameManager.Services;

internal static class FirstRunStorageProbe
{
    private const string MarkerFileName = ".PotatoVN.firstrun";

    public static bool IsFirstRun(string localDataPath)
    {
        if (File.Exists(GetMarkerPath(localDataPath)))
        {
            if (HasCompleteData(localDataPath))
            {
                ClearMarker(localDataPath);
                return false;
            }

            return true;
        }

        DirectoryInfo localFolder = new(localDataPath);
        DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(localFolder);
        return !ContainsFiles(localFolder.FullName) && !ContainsFiles(settingsFolder.FullName);
    }

    public static void CreateMarker(string localDataPath)
    {
        string markerPath = GetMarkerPath(localDataPath);
        Directory.CreateDirectory(Path.GetDirectoryName(markerPath)!);
        File.WriteAllText(markerPath, "1");
    }

    public static void ClearMarker(string localDataPath)
    {
        try
        {
            File.Delete(GetMarkerPath(localDataPath));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // marker 清除失败时，下次启动会按数据完整性重新判定。
        }
    }

    public static void PrepareDirectStart(string localDataPath)
    {
        string markerPath = GetMarkerPath(localDataPath);
        if (!File.Exists(markerPath)) return;
        if (HasCompleteData(localDataPath))
        {
            ClearMarker(localDataPath);
            return;
        }

        DirectoryInfo localFolder = new(localDataPath);
        DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(localFolder);
        foreach (DirectoryInfo root in new[] { localFolder, settingsFolder })
        {
            if (!Directory.Exists(root.FullName)) continue;
            string failedRoot = Path.Combine(root.Parent!.FullName, $".{root.Name}.failed-{Guid.NewGuid():N}");
            Directory.Move(root.FullName, failedRoot);
        }

        File.Delete(markerPath);
    }

    private static string GetMarkerPath(string localDataPath)
    {
        string fullPath = Path.GetFullPath(localDataPath);
        return Path.Combine(Path.GetDirectoryName(fullPath)!, MarkerFileName);
    }

    private static bool HasCompleteData(string localDataPath)
    {
        DirectoryInfo localFolder = new(localDataPath);
        DirectoryInfo settingsFolder = LocalSettingsService.GetSettingsFolder(localFolder);
        return File.Exists(Path.Combine(localFolder.FullName, LocalSettingsService.DatabaseFileName)) &&
               File.Exists(Path.Combine(settingsFolder.FullName, LocalSettingsService.SettingDatabaseFileName));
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
