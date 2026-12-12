using GalgameManager.Models;
using LiteDB;
using Serilog;

namespace GalgameManager.Helpers;

/// <summary>
/// 启动时把旧存档中的托管资源绝对路径规范化为相对于 UserData 的路径。
/// 只处理游戏/角色/Staff/分类图片与非 Dev 商店插件；外部用户路径保持不变。
/// </summary>
public static class ImagePathRelocator
{
    public static string? RelocatePath(string? path, string currentDataRoot) =>
        ManagedPathHelper.NormalizeForPersistence(path, currentDataRoot);

    /// <summary>
    /// 遍历数据库中的托管路径并规范化；仅对实际发生变更的文档写回（幂等）。
    /// 单个集合失败只跳过该集合，不能阻塞启动或触发数据库重建。
    /// </summary>
    public static void Relocate(LiteDatabase db, string currentDataRoot)
    {
        RelocateCollection(db, "galgame", coll => RelocateGalgames(coll, currentDataRoot));
        RelocateCollection(db, "staff", coll => RelocatePlainStringField(coll, "ImagePath", currentDataRoot));
        RelocateCollection(db, "category", coll => RelocatePlainStringField(coll, "ImagePath", currentDataRoot));
        RelocateCollection(db, "plugin", coll => RelocatePlugins(coll, currentDataRoot));
    }

    private static void RelocateCollection(LiteDatabase db, string name, Action<ILiteCollection<BsonDocument>> action)
    {
        if (!db.GetCollectionNames().Contains(name)) return;
        try
        {
            action(db.GetCollection<BsonDocument>(name));
        }
        catch (Exception e)
        {
            Serilog.Log.Warning("ImagePathRelocator: 跳过集合 {Collection} 的托管路径迁移：{Error}", name, e.Message);
        }
    }

    private static void RelocateGalgames(ILiteCollection<BsonDocument> coll, string currentDataRoot)
    {
        List<BsonDocument> changed = [];
        foreach (BsonDocument doc in coll.FindAll())
        {
            bool dirty = false;
            dirty |= RelocateNestedValue(doc, "ImagePath", currentDataRoot);
            dirty |= RelocateNestedValue(doc, "HeaderImagePath", currentDataRoot);

            if (doc.TryGetValue("Characters", out BsonValue? characters) &&
                characters is { IsArray: true })
            {
                foreach (BsonValue item in characters.AsArray)
                {
                    if (item is not { IsDocument: true }) continue;
                    BsonDocument character = item.AsDocument;
                    dirty |= RelocatePlainString(character, "ImagePath", currentDataRoot);
                    dirty |= RelocatePlainString(character, "PreviewImagePath", currentDataRoot);
                }
            }

            if (dirty) changed.Add(doc);
        }

        if (changed.Count > 0) coll.Update(changed);
    }

    private static void RelocatePlugins(ILiteCollection<BsonDocument> coll, string currentDataRoot)
    {
        List<BsonDocument> changed = [];
        foreach (BsonDocument doc in coll.FindAll())
        {
            if (doc.TryGetValue("IsDevMode", out BsonValue? isDevMode) == false ||
                isDevMode is not { IsBoolean: true } || isDevMode.AsBoolean) continue;

            bool dirty = RelocatePlainString(doc, "Path", currentDataRoot);
            dirty |= RelocatePlainString(doc, "LogoPath", currentDataRoot);
            if (dirty) changed.Add(doc);
        }

        if (changed.Count > 0) coll.Update(changed);
    }

    private static bool RelocateNestedValue(BsonDocument doc, string fieldName, string currentDataRoot)
    {
        if (!doc.TryGetValue(fieldName, out BsonValue? raw) || raw is not { IsDocument: true }) return false;
        BsonDocument nested = raw.AsDocument;
        if (!nested.TryGetValue("Value", out BsonValue? value) || value is not { IsString: true }) return false;

        string? normalized = RelocatePath(value.AsString, currentDataRoot);
        if (string.Equals(value.AsString, normalized, StringComparison.Ordinal)) return false;

        nested["Value"] = normalized;
        doc[fieldName] = nested;
        return true;
    }

    private static void RelocatePlainStringField(ILiteCollection<BsonDocument> coll, string fieldName,
        string currentDataRoot)
    {
        List<BsonDocument> changed = [];
        foreach (BsonDocument doc in coll.FindAll())
        {
            if (RelocatePlainString(doc, fieldName, currentDataRoot)) changed.Add(doc);
        }
        if (changed.Count > 0) coll.Update(changed);
    }

    private static bool RelocatePlainString(BsonDocument doc, string fieldName, string currentDataRoot)
    {
        if (!doc.TryGetValue(fieldName, out BsonValue? raw) || raw is not { IsString: true }) return false;

        string? normalized = RelocatePath(raw.AsString, currentDataRoot);
        if (string.Equals(raw.AsString, normalized, StringComparison.Ordinal)) return false;

        doc[fieldName] = normalized;
        return true;
    }
}
