using GalgameManager.Helpers;
using GalgameManager.Models.Sources;

namespace GalgameManager.Models;

public static class GalgameExtension
{
    /// <summary>
    /// 试图从游戏根目录中找到存档位置（仅能找到已同步到服务器的存档）
    /// </summary>
    /// <param name="game">目标逻辑游戏</param>
    /// <param name="installation">目标安装实例；为null时使用首选实例</param>
    public static void FindSaveInPath(this Galgame game, GalgameAndPath? installation = null)
    {
        installation ??= game.PreferredLocalInstallation;
        if (installation is null || !Directory.Exists(installation.Path)) return;
        string path = installation.Path;
        try
        {
            var cnt = 0;
            string? result = null;
            foreach (var subDir in Directory.GetDirectories(path))
                if (FolderOperations.IsSymbolicLink(subDir))
                {
                    cnt++;
                    result = subDir;
                }
            if (cnt == 1)
            {
                installation.LocalConfig ??= new LocalInstallationConfig();
                installation.LocalConfig.SavePath = result;
            }
        }
        catch (Exception e)
        {
            game.ErrorOccurred?.Invoke(e);
        }
    }

    public static bool ApplySearchKey(this Galgame game, string searchKey)
    {
        return Contain(game.Name.Value) ||
               Contain(game.ChineseName.Value) ||
               Contain(game.OriginalName.Value) ||
               Contain(game.Developer.Value) ||
               (game.Tags.Value??[]).Any(Contain);

        bool Contain(string? str)
        {
            try
            {
                return str is not null && str.ContainX(searchKey);
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    internal static bool ApplySearchKey(this Galgame game, SearchTextCache.CompiledQuery query)
    {
        if (ContainsQuery(query, game.Name.Value)) return true;
        if (ContainsQuery(query, game.ChineseName.Value)) return true;
        if (ContainsQuery(query, game.OriginalName.Value)) return true;
        if (ContainsQuery(query, game.Developer.Value)) return true;
        var tags = game.Tags.Value;
        if (tags is null) return false;
        for (var i = 0; i < tags.Count; i++)
            if (ContainsQuery(query, tags[i])) return true;
        return false;
    }

    private static bool ContainsQuery(SearchTextCache.CompiledQuery query, string? value)
    {
        try
        {
            return value is not null && query.Contains(value);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
