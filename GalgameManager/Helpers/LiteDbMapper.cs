using GalgameManager.Models;
using LiteDB;

namespace GalgameManager.Helpers;

public static class LiteDbMapper
{
    private static readonly object SyncRoot = new();
    private static bool _initialized;

    public static void Initialize()
    {
        lock (SyncRoot)
        {
            if (_initialized) return;
            BsonMapper.Global.EnumAsInteger = true;
            BsonMapper.Global.RegisterType<Version>(
                serialize: value => value.ToString(),
                deserialize: value => Version.Parse(value.AsString));
            // GalgameCharacter.Ids 是插件兼容面上的公共字段；仅显式读取该字段，避免全局 IncludeFields。
            BsonMapper.Global.Entity<GalgameCharacter>().Ctor(document =>
            {
                GalgameCharacter character = new();
                if (document.TryGetValue("Ids", out BsonValue? ids) && ids.IsArray)
                {
                    string?[] values = ids.AsArray
                        .Select(value => value.IsString ? value.AsString : null)
                        .ToArray();
                    if (values.Length < Galgame.PhraserNumber)
                        Array.Resize(ref values, Galgame.PhraserNumber);
                    character.Ids = values;
                }
                return character;
            });
            _initialized = true;
        }
    }
}
