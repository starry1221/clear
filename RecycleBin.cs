using System.IO;
using System.Runtime.InteropServices;

namespace DiskCleaner;

/// <summary>回收站相关操作（全部走 Windows 原生 API）</summary>
public static class RecycleBin
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHQUERYRBINFO
    {
        public int cbSize;
        public long i64Size;
        public long i64NumItems;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)] public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)] public string? pTo;
        public ushort fFlags;
        public int fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpszProgressTitle;
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    private const uint SHERB_NOCONFIRMATION = 0x00000001;
    private const uint SHERB_NOPROGRESSUI = 0x00000002;
    private const uint SHERB_NOSOUND = 0x00000004;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int SHQueryRecycleBin(string? pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT lpFileOp);

    /// <summary>查询指定磁盘的回收站占用（root 为 "C:" 形式；传 null 表示全部磁盘）</summary>
    public static long QuerySize(string? root, out long itemCount)
    {
        itemCount = 0;
        try
        {
            var info = new SHQUERYRBINFO { cbSize = Marshal.SizeOf<SHQUERYRBINFO>() };
            int hr = SHQueryRecycleBin(NormalizeRoot(root), ref info);
            if (hr != 0) return 0;
            itemCount = info.i64NumItems;
            return info.i64Size;
        }
        catch { return 0; }
    }

    /// <summary>清空指定磁盘的回收站（root 为 "C:" 形式；传 null 表示全部磁盘）</summary>
    public static bool Empty(IntPtr hwnd, string? root, out int errorCode)
    {
        errorCode = SHEmptyRecycleBin(hwnd, NormalizeRoot(root),
            SHERB_NOCONFIRMATION | SHERB_NOPROGRESSUI | SHERB_NOSOUND);
        return errorCode == 0;
    }

    private static string? NormalizeRoot(string? root)
    {
        if (string.IsNullOrWhiteSpace(root)) return null;
        return root.EndsWith('\\') ? root : root + "\\";
    }

    /// <summary>把一批路径移入回收站（可恢复）</summary>
    public static bool MoveToRecycleBin(IEnumerable<string> paths, out int errorCode)
    {
        errorCode = 0;
        var list = paths.Where(p => !string.IsNullOrWhiteSpace(p)).Distinct().ToList();
        if (list.Count == 0) return true;

        try
        {
            // 长路径用短路径回退
            for (int i = 0; i < list.Count; i++)
                list[i] = Normalize(list[i]);

            var op = new SHFILEOPSTRUCT
            {
                hwnd = IntPtr.Zero,
                wFunc = FO_DELETE,
                // 多路径以 \0 分隔，末尾再补一个 \0 形成双 NUL 结尾
                pFrom = string.Join("\0", list) + "\0",
                pTo = null,
                fFlags = (ushort)(FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI)
            };

            errorCode = SHFileOperation(ref op);

            // 实测部分系统上即使成功也可能返回非 0，因此以"是否还留在原位置"作为真实判据
            bool anyLeft = list.Any(p => File.Exists(p) || Directory.Exists(p));
            return !anyLeft;
        }
        catch
        {
            errorCode = -1;
            return false;
        }
    }

    private static string Normalize(string path)
    {
        if (path.StartsWith(@"\\?\")) return path;
        if (path.Length > 240 && !path.StartsWith(@"\\"))
            return @"\\?\" + path;
        return path;
    }
}
