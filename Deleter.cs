using System.IO;

namespace DiskCleaner;

/// <summary>永久删除（不经过回收站）。比 SHFileOperation 快，且逐文件容错。</summary>
public static class Deleter
{
    public sealed class Result
    {
        public int Deleted;
        public int Failed;
    }

    /// <summary>删除一批路径（文件或目录，目录递归删除），返回成功/失败计数</summary>
    public static Result DeletePermanently(IEnumerable<string> entries, CancellationToken ct = default)
    {
        var result = new Result();
        var list = entries.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();

        Parallel.ForEach(list,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct },
            entry =>
            {
                int ok = 0, bad = 0;
                try
                {
                    if (Directory.Exists(entry)) DeleteTree(entry, ref ok, ref bad);
                    else if (File.Exists(entry)) { if (TryDeleteFile(entry)) ok++; else bad++; }
                }
                catch { bad++; }

                Interlocked.Add(ref result.Deleted, ok);
                Interlocked.Add(ref result.Failed, bad);
            });

        return result;
    }

    private static void DeleteTree(string path, ref int ok, ref int bad)
    {
        // 优先整棵子树一次性删除：比逐文件调用少几个数量级的 API 往返
        try
        {
            Directory.Delete(path, recursive: true);
            ok++;
            return;
        }
        catch
        {
            // 有只读文件或被占用时退回逐项删除
        }

        // 关键：先把目录内容取成快照再逐个删除。
        // 边遍历边删会让枚举器反复重新读取目录，实测能慢几十倍。
        string[] files = Array.Empty<string>();
        string[] dirs = Array.Empty<string>();
        try { files = Directory.GetFiles(path); } catch { bad++; }
        try { dirs = Directory.GetDirectories(path); } catch { bad++; }

        foreach (var f in files)
        {
            if (TryDeleteFile(f)) ok++;
            else bad++;
        }

        foreach (var d in dirs)
        {
            bool isLink = false;
            try { isLink = (File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0; } catch { }

            if (isLink)
            {
                // 联接/符号链接只删链接本身，不跟随进去
                try { Directory.Delete(d, false); ok++; } catch { bad++; }
                continue;
            }
            DeleteTree(d, ref ok, ref bad);
        }

        try { Directory.Delete(path, false); ok++; } catch { bad++; }
    }

    private static bool TryDeleteFile(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
            return true;
        }
        catch { return false; }
    }
}
