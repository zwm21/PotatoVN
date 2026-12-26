namespace GalgameManager.Models;

/// <summary>
/// 托管资源路径迁移哨兵：记录上次成功完成全表规范化时的数据根目录与迁移版本。
/// </summary>
public sealed class ImagePathRelocationState
{
    public string LastDataRoot { get; set; } = string.Empty;
    public int Version { get; set; }
}
