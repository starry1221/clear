using System.Diagnostics;
using System.IO;
using System.Windows;

namespace DiskCleaner;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        // 开发自检：--insight-export <html路径>  不开窗口，直接跑一次文件分析并导出 HTML 报告
        int ie = Array.IndexOf(e.Args, "--insight-export");
        if (ie >= 0 && ie + 1 < e.Args.Length)
        {
            string outHtml = e.Args[ie + 1];
            try
            {
                var drives = PathUtil.ReadyDrives().Select(d => d.Name.TrimEnd('\\')).ToList();
                var report = Task.Run(() => FileAnalysisScanner.AnalyzeAsync(drives, null, CancellationToken.None))
                    .GetAwaiter().GetResult();
                AnalysisExport.Export(report, outHtml);
            }
            catch (Exception ex)
            {
                try { File.WriteAllText(outHtml + ".err.txt", ex.ToString()); } catch { }
            }
            Environment.Exit(0);
            return;
        }

        // 开发自检：--time-delete <路径> recycle|permanent <输出文件>  对比两种删除方式的耗时
        int t = Array.IndexOf(e.Args, "--time-delete");
        if (t >= 0 && t + 2 < e.Args.Length)
        {
            string target = e.Args[t + 1];
            string mode = e.Args[t + 2];
            string outFile = t + 3 < e.Args.Length
                ? e.Args[t + 3]
                : Path.Combine(Path.GetTempPath(), "dc_time.txt");

            var sw = Stopwatch.StartNew();
            int ok = 0, bad = 0;

            // *-children 模式：把目标的子项逐个处理，复现真实清理场景（如 Temp 下几十万个小目录）
            bool children = mode.EndsWith("-children", StringComparison.Ordinal);
            string baseMode = children ? mode.Replace("-children", "") : mode;

            if (baseMode == "permanent")
            {
                var entries = children
                    ? Directory.GetFileSystemEntries(target)
                    : new[] { target };
                var r = Deleter.DeletePermanently(entries);
                ok = r.Deleted; bad = r.Failed;
            }
            else
            {
                var entries = children
                    ? Directory.GetFileSystemEntries(target)
                    : new[] { target };
                foreach (var chunk in entries.Chunk(200))
                    RecycleBin.MoveToRecycleBin(chunk, out _);

                int gone = entries.Count(e => !Directory.Exists(e) && !File.Exists(e));
                ok = gone;
                bad = entries.Length - gone;
            }

            sw.Stop();
            File.WriteAllText(outFile,
                $"mode={mode}{Environment.NewLine}ms={sw.ElapsedMilliseconds}{Environment.NewLine}ok={ok}{Environment.NewLine}failed={bad}");
            Environment.Exit(0);
            return;
        }

        // 开发自检：--selftest <路径> [输出文件]  验证回收站调用是否真的生效
        int i = Array.IndexOf(e.Args, "--selftest");
        if (i >= 0 && i + 1 < e.Args.Length)
        {
            string target = e.Args[i + 1];
            string outFile = i + 2 < e.Args.Length
                ? e.Args[i + 2]
                : Path.Combine(Path.GetTempPath(), "dc_selftest.txt");

            bool ok = RecycleBin.MoveToRecycleBin(new[] { target }, out int err);
            bool stillExists = File.Exists(target) || Directory.Exists(target);

            File.WriteAllText(outFile,
                $"ok={ok}{Environment.NewLine}err={err}{Environment.NewLine}stillExists={stillExists}");
            Environment.Exit(0);
            return;
        }

        base.OnStartup(e);
    }
}
