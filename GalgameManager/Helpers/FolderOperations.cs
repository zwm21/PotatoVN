using System.ComponentModel;
using System.Runtime.InteropServices;

namespace GalgameManager.Helpers;

public static class FolderOperations
{
    /// <summary>
    /// 复制文件夹
    /// </summary>
    /// <param name="sourcePath">源</param>
    /// <param name="targetPath">目的地</param>
    /// <param name="onCopy">复制文件前触发</param>
    public static void Copy(string sourcePath, string targetPath, Action<FileInfo>? onCopy = null)
    {
        if(!Directory.Exists(targetPath))
            Directory.CreateDirectory(targetPath);
        foreach(var file in Directory.GetFiles(sourcePath))
        {
            onCopy?.Invoke(new FileInfo(file));
            File.Copy(file, Path.Combine(targetPath, Path.GetFileName(file)), true);
        }
        foreach(var subDir in Directory.GetDirectories(sourcePath))
            Copy(subDir, Path.Combine(targetPath, Path.GetFileName(subDir)), onCopy);
    }

    /// <summary>
    /// 删除文件夹，其中的符号链接将被删除（但不删除符号链接指向的文件）
    /// </summary>
    /// <param name="path"></param>
    /// <param name="onDelete"></param>
    /// <exception cref="DirectoryNotFoundException">path不存在</exception>
    public static void Delete(string path, Action<FileInfo>? onDelete = null)
    {
        if (IsSymbolicLink(path)) // 放在存在性检查前：目标已不存在的失效链接也只删除链接本身
        {
            Directory.Delete(path); // 只删除链接本身，不进入链接指向的文件夹
            return;
        }
        if(!Directory.Exists(path)) throw new DirectoryNotFoundException();
        foreach (var file in Directory.GetFiles(path))
        {
            FileInfo info = new(file);
            onDelete?.Invoke(info);
            if (info.IsReadOnly && info.LinkTarget is null) info.IsReadOnly = false; // 只读文件无法直接删除
            info.Delete();
        }
        // 先自底向上删完子文件夹，最后删除自身（非递归的Directory.Delete要求文件夹已为空）
        foreach (var dir in Directory.GetDirectories(path))
            Delete(dir, onDelete);
        Directory.Delete(path);
    }
    
    /// <summary>
    /// 判断文件夹是否为符号链接
    /// </summary>
    public static bool IsSymbolicLink(string path)
    {
        return new DirectoryInfo(path).LinkTarget is not null;
    }

    #region COPY_EX

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CopyFileEx(
        string lpExistingFileName,
        string lpNewFileName,
        IntPtr lpProgressRoutine,   // 进度回调，用不上可填 0
        IntPtr lpData,              // 传给回调的数据
        ref bool pbCancel,          // 复制过程中可以设为 true 来取消
        CopyFileFlags dwCopyFlags);
    
    [Flags]
    private enum CopyFileFlags : uint
    {
        NONE                                    = 0x00000000,
        COPY_FILE_FAIL_IF_EXISTS                = 0x00000001, // 不覆盖
        COPY_FILE_RESTARTABLE                   = 0x00000002,
        COPY_FILE_OPEN_SOURCE_FOR_WRITE         = 0x00000004,
        COPY_FILE_ALLOW_DECRYPTED_DESTINATION   = 0x00000008  // 允许非加密目标
        // 其余标志见 MSDN
    }
    
    /// <summary>
    /// 复制文件，支持：
    /// 1. 选择是否覆盖已存在目标文件
    /// 2. 源文件为 EFS 加密时，可选择让目标以“非加密”形式保存
    /// </summary>
    /// <param name="src">源文件完整路径</param>
    /// <param name="dst">目标文件完整路径</param>
    /// <param name="overwrite">true = 覆盖；false = 若目标已存在则抛异常</param>
    /// <param name="allowDecrypted">
    /// true  = 若源文件加密，允许目标写成“未加密”；  
    /// false = 保持与源一致（默认）
    /// </param>
    public static void CopyEx(
        string src,
        string dst,
        bool overwrite = true,
        bool allowDecrypted = false)
    {
        src = AsExtendedPath(src);
        dst = AsExtendedPath(dst);
        CopyFileFlags flags = CopyFileFlags.NONE;
        if (!overwrite) flags |= CopyFileFlags.COPY_FILE_FAIL_IF_EXISTS;
        if (allowDecrypted) flags |= CopyFileFlags.COPY_FILE_ALLOW_DECRYPTED_DESTINATION;
        var cancel = false;
        if (!CopyFileEx(src, dst, IntPtr.Zero, IntPtr.Zero, ref cancel, flags))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }

    private static string AsExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\")) return path;          // 已经是扩展路径  
        if (path.StartsWith(@"\\"))
            return @"\\?\UNC\" + path.Substring(2);         // UNC → \\?\UNC\Server\Share\...
        return @"\\?\" + path;                              // 本地盘符 → \\?\C:\...
    }
    
    #endregion
    
}