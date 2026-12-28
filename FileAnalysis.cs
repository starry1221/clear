using System.Collections.Concurrent;
using System.IO;
using System.Windows.Media;

namespace DiskCleaner;

/// <summary>文件分析条目上的建议标签</summary>
public enum AnalysisTag
{
    /// <summary>系统或运行必需，不要删</summary>
    Keep,
    /// <summary>已安装程序本体，卸载请走系统设置</summary>
    Program,
    /// <summary>个人数据 / 存档 / 重要资料</summary>
    Data,
    /// <summary>缓存、临时文件、旧安装包等可清理候选</summary>
    Cache,
    /// <summary>有用但需要自己判断</summary>
    Ask
}

public static class AnalysisUi
{
    public static string Label(AnalysisTag t) => t switch
    {
        AnalysisTag.Keep => "核心·勿删",
        AnalysisTag.Program => "程序本体",
        AnalysisTag.Data => "数据·保留",
        AnalysisTag.Cache => "可清理候选",
        _ => "需确认"
    };

    public static Brush Foreground(AnalysisTag t) => t switch
    {
        AnalysisTag.Keep => Hex("#A32D2D"),
        AnalysisTag.Program => Hex("#185FA5"),
        AnalysisTag.Data => Hex("#4B3FB5"),
        AnalysisTag.Cache => Hex("#3B6D11"),
        _ => Hex("#854F0B")
    };

    public static Brush Background(AnalysisTag t) => t switch
    {
        AnalysisTag.Keep => Hex("#FCEBEB"),
        AnalysisTag.Program => Hex("#E6F1FB"),
        AnalysisTag.Data => Hex("#EEECFB"),
        AnalysisTag.Cache => Hex("#EAF3DE"),
        _ => Hex("#FAEEDA")
    };

    public static SolidColorBrush Hex(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

/// <summary>分类汇总（首页总览的占比条）</summary>
public sealed class AnalysisCategory
{
    public required string Name { get; init; }
    public string ColorHex { get; init; } = "#9CA3AF";
    public long Bytes { get; set; }
    public long Files { get; set; }
    public long RowCount { get; set; }
    /// <summary>0~100</summary>
    public double Percent { get; set; }
    public string SizeText => Format.Size(Bytes);
    public string PercentText => $"{Percent:0.0}%";
    public string InfoText => $"{RowCount} 个目录 · {Files:N0} 个文件";
    public Brush BarBrush => AnalysisUi.Hex(ColorHex);
}

/// <summary>目录归属表中的一行</summary>
public sealed class AnalysisRow
{
    /// <summary>真实路径（用于打开位置 / 复制 / 详情）</summary>
    public required string Path { get; init; }
    /// <summary>表格里显示的路径（用户目录等会缩写成 %USERPROFILE%）</summary>
    public string DisplayPath { get; init; } = "";
    public required string Owner { get; init; }
    public string Detail { get; init; } = "";
    public string Category { get; init; } = "";
    public long Bytes { get; init; }
    public long Files { get; init; }
    public DateTime Newest { get; init; }
    public AnalysisTag Tag { get; init; } = AnalysisTag.Ask;
    public bool IsFolder { get; init; } = true;

    public string SizeText => Format.Size(Bytes);
    public string FilesText => Files > 0 ? $"{Files:N0} 个文件" : "";
    public string NewestText => Newest == default ? "—" : Newest.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string TagText => AnalysisUi.Label(Tag);
    public Brush TagForeground => AnalysisUi.Foreground(Tag);
    public Brush TagBackground => AnalysisUi.Background(Tag);
    public bool HasDetail => !string.IsNullOrWhiteSpace(Detail);
}

/// <summary>按分类分组后的目录行</summary>
public sealed class InsightGroup
{
    public required string Name { get; init; }
    public string ColorHex { get; init; } = "#9CA3AF";
    public List<AnalysisRow> Rows { get; } = new();
    public long TotalBytes => Rows.Sum(r => r.Bytes);
    public string TotalText => Format.Size(TotalBytes);
    public string CountText => $"{Rows.Count} 个项目";
    public Brush BarBrush => AnalysisUi.Hex(ColorHex);
}

/// <summary>单个磁盘的概览</summary>
public sealed class DriveSummary
{
    public string Root { get; init; } = "";
    public long TotalBytes { get; init; }
    public long UsedBytes { get; init; }
    public long VisibleBytes { get; init; }
    public long GapBytes => Math.Max(0, UsedBytes - VisibleBytes);
    public double Percent => TotalBytes > 0 ? UsedBytes * 100.0 / TotalBytes : 0;
    public string PercentText => $"{Percent:0.0}%";
    public string Title => Root;
    public string UsedText => $"{Format.Size(UsedBytes)} / {Format.Size(TotalBytes)}";
    public string VisibleText => Format.Size(VisibleBytes);
    public string GapText => GapBytes >= 32 * 1024 * 1024 ? Format.Size(GapBytes) : "—";
    public string GapNote => GapBytes >= 1024L * 1024 * 1024
        ? "多为系统还原点 / 卷影副本、拒绝访问目录"
        : (GapBytes >= 32 * 1024 * 1024 ? "少量拒绝访问目录" : "基本无隐藏占用");
}

/// <summary>重要文件 / 存档条目</summary>
public sealed class ImportantItem
{
    public required string Kind { get; init; }
    public required string Title { get; init; }
    public string Path { get; init; } = "";
    public string Detail { get; init; } = "";
    public long Bytes { get; init; }
    public long Files { get; init; }
    public bool IsFolder { get; init; } = true;
    public string SizeText => Bytes > 0 ? Format.Size(Bytes) : "";
    public string FilesText => Files > 0 ? $"{Files:N0} 个文件" : "";
    public string KindColor => Kind switch
    {
        "游戏存档" => "#4B3FB5",
        "个人文件" => "#185FA5",
        "敏感资料" => "#A32D2D",
        _ => "#854F0B"
    };
    public Brush KindBackground => AnalysisUi.Hex(Kind switch
    {
        "游戏存档" => "#EEECFB",
        "个人文件" => "#E6F1FB",
        "敏感资料" => "#FCEBEB",
        _ => "#FAEEDA"
    });
    public Brush KindForeground => AnalysisUi.Hex(KindColor);
}

/// <summary>清理建议条目（只做展示，本页不执行删除）</summary>
public sealed class CleanupSuggestion
{
    public string Code { get; init; } = "";
    /// <summary>A=缓存/临时，B=旧安装包/旧版本，C=体积大需自行决定</summary>
    public string Tier { get; init; } = "A";
    /// <summary>界面显示的路径（环境变量目录会缩写）</summary>
    public string Path { get; init; } = "";
    /// <summary>完整路径（导出报告用）</summary>
    public string FullPath { get; init; } = "";
    public string Owner { get; init; } = "";
    public string Reason { get; init; } = "";
    public long Bytes { get; init; }
    public long Files { get; init; }
    public string SizeText => Bytes > 0 ? Format.Size(Bytes) : "—";
    public string TierText => Tier switch { "A" => "A 类 · 缓存", "B" => "B 类 · 旧包", _ => "C 类 · 需决定" };
    public Brush TierForeground => AnalysisUi.Hex(Tier switch { "A" => "#3B6D11", "B" => "#854F0B", _ => "#4B3FB5" });
    public Brush TierBackground => AnalysisUi.Hex(Tier switch { "A" => "#EAF3DE", "B" => "#FAEEDA", _ => "#EEECFB" });
}

public sealed class AnalysisProgress
{
    public int Done { get; init; }
    public int Total { get; init; }
    public double Percent => Total > 0 ? Done * 100.0 / Total : 0;
    public string Current { get; init; } = "";
}

/// <summary>一次文件分析的完整结果</summary>
public sealed class AnalysisReport
{
    public DateTime Time { get; init; } = DateTime.Now;
    public List<string> Drives { get; init; } = new();
    public long VisibleBytes { get; set; }
    public long TotalFiles { get; set; }
    public long DriveUsedBytes { get; set; }
    public long DriveTotalBytes { get; set; }
    public long TierABytes { get; set; }
    public long TierBBytes { get; set; }
    public long TierTBytes { get; set; }
    public int SkippedDirs { get; set; }

    public List<DriveSummary> DriveSummaries { get; } = new();
    public List<AnalysisCategory> Categories { get; } = new();
    public List<InsightGroup> Groups { get; } = new();
    public List<AnalysisRow> AllRows { get; } = new();
    public List<ImportantItem> Important { get; } = new();
    public List<CleanupSuggestion> Suggestions { get; } = new();
    public List<string> SummaryLines { get; } = new();

    public string VisibleText => Format.Size(VisibleBytes);
    public string FilesText => $"{TotalFiles:N0}";
    public string UsedText => $"{Format.Size(DriveUsedBytes)} / {Format.Size(DriveTotalBytes)}";

    public string ScopeText => Drives.Count == 0 ? "未扫描"
        : (Drives.Count <= 2 ? string.Join("、", Drives) : $"{Drives.Count} 个磁盘");

    public bool HasResult => AllRows.Count > 0;
}

/// <summary>目录统计（体积 / 文件数 / 最新写入时间）</summary>
public readonly record struct DirStat(long Bytes, long Files, DateTime NewestUtc);

/// <summary>全盘遍历的原始结果（供规则层构建报告）</summary>
public sealed class TreeScan
{
    public List<string> Drives { get; } = new();
    public Dictionary<string, DirStat> Stats { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>根目录下的独立文件（pagefile.sys 等）</summary>
    public HashSet<string> RootFiles { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Documents\My Games\Terraria 这类目录</summary>
    public HashSet<string> TerrariaRoots { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>名字叫 saves 的目录（后续再确认是否含 level.dat）</summary>
    public HashSet<string> SavesDirs { get; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>steam\userdata</summary>
    public HashSet<string> SteamUserdataDirs { get; } = new(StringComparer.OrdinalIgnoreCase);
    public int SkippedDirs { get; set; }

    public bool TryStat(string path, out DirStat stat) => Stats.TryGetValue(path, out stat);

    public DirStat Stat(string path)
        => Stats.TryGetValue(path, out var s) ? s : new DirStat(0, 0, default);
}

/// <summary>文件分析引擎：多线程只读遍历（不修改任何文件）</summary>
public static class FileAnalysisScanner
{
    public static async Task<AnalysisReport> AnalyzeAsync(
        IReadOnlyList<string> drives, IProgress<AnalysisProgress>? progress, CancellationToken ct)
    {
        var scan = await Task.Run(() => ScanTree(drives, progress, ct), ct).ConfigureAwait(false);
        return await Task.Run(() => AnalysisBuilder.Build(scan), ct).ConfigureAwait(false);
    }

    private static TreeScan ScanTree(IReadOnlyList<string> drives, IProgress<AnalysisProgress>? progress, CancellationToken ct)
    {
        var scan = new TreeScan();
        var units = new List<(string Path, bool IsDir, string Drive)>();

        foreach (var drive in drives)
        {
            var root = drive.EndsWith("\\") ? drive : drive + "\\";
            scan.Drives.Add(drive);
            try
            {
                var di = new DirectoryInfo(root);
                foreach (var d in di.EnumerateDirectories())
                {
                    try
                    {
                        if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;   // 跳过联接 / 符号链接
                    }
                    catch { continue; }
                    units.Add((d.FullName, true, drive));
                }
                foreach (var f in di.EnumerateFiles())
                    units.Add((f.FullName, false, drive));
            }
            catch { }
        }

        int total = units.Count, done = 0;
        if (total == 0)
        {
            progress?.Report(new AnalysisProgress { Done = 0, Total = 0, Current = "没有可扫描的磁盘" });
            return scan;
        }

        int workers = Math.Min(8, Math.Max(2, Environment.ProcessorCount));
        int skipped = 0;

        Parallel.ForEach(units, new ParallelOptions { MaxDegreeOfParallelism = workers, CancellationToken = ct }, unit =>
        {
            ct.ThrowIfCancellationRequested();
            if (!unit.IsDir)
            {
                try
                {
                    var fi = new FileInfo(unit.Path);
                    if (fi.Exists)
                    {
                        lock (scan)
                        {
                            scan.Stats[unit.Path] = new DirStat(fi.Length, 1, fi.LastWriteTimeUtc);
                            scan.RootFiles.Add(unit.Path);
                        }
                    }
                }
                catch { Interlocked.Increment(ref skipped); }
            }
            else
            {
                var (local, specials, bad) = WalkTop(unit.Path, ct);
                if (bad > 0) Interlocked.Add(ref skipped, bad);
                lock (scan)
                {
                    foreach (var kv in local) scan.Stats[kv.Key] = kv.Value;
                    foreach (var t in specials.Terraria) scan.TerrariaRoots.Add(t);
                    foreach (var s in specials.Saves) scan.SavesDirs.Add(s);
                    foreach (var u in specials.Userdata) scan.SteamUserdataDirs.Add(u);
                }
            }

            int d = Interlocked.Increment(ref done);
            progress?.Report(new AnalysisProgress { Done = d, Total = total, Current = unit.Path });
        });

        scan.SkippedDirs = skipped;
        return scan;
    }

    private sealed class Specials
    {
        public List<string> Terraria { get; } = new();
        public List<string> Saves { get; } = new();
        public List<string> Userdata { get; } = new();
    }

    /// <summary>遍历一个顶层目录：先收集每个目录的"直接文件"合计，再自底向上汇总子树。</summary>
    private static (Dictionary<string, DirStat> Local, Specials Specials, int Bad) WalkTop(string top, CancellationToken ct)
    {
        var local = new Dictionary<string, DirStat>(StringComparer.OrdinalIgnoreCase);
        var order = new List<string>();
        var stack = new Stack<string>();
        var specials = new Specials();
        int bad = 0;

        stack.Push(top);
        while (stack.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var p = stack.Pop();
            order.Add(p);

            long bytes = 0, files = 0;
            DateTime newest = default;
            try
            {
                var di = new DirectoryInfo(p);
                foreach (var f in di.EnumerateFiles())
                {
                    bytes += f.Length;
                    files++;
                    var t = f.LastWriteTimeUtc;
                    if (t > newest) newest = t;
                }

                // 顺手记下值得关注的目录（只记路径，不重复遍历）
                string name = di.Name;
                string? parentName = null;
                try { parentName = Path.GetFileName(Path.GetDirectoryName(p)); } catch { }
                if (name.Equals("Terraria", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(parentName, "My Games", StringComparison.OrdinalIgnoreCase))
                    specials.Terraria.Add(p);
                else if (name.Equals("saves", StringComparison.OrdinalIgnoreCase))
                    specials.Saves.Add(p);
                else if (name.Equals("userdata", StringComparison.OrdinalIgnoreCase) &&
                         string.Equals(parentName, "steam", StringComparison.OrdinalIgnoreCase))
                    specials.Userdata.Add(p);

                foreach (var sd in di.EnumerateDirectories())
                {
                    try
                    {
                        if ((sd.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }
                    stack.Push(sd.FullName);
                }
            }
            catch
            {
                bad++;
            }
            local[p] = new DirStat(bytes, files, newest);
        }

        // 逆序回滚：子目录先于父目录处理
        for (int i = order.Count - 1; i > 0; i--)
        {
            var p = order[i];
            string? parent;
            try { parent = Path.GetDirectoryName(p); } catch { parent = null; }
            if (parent != null && local.TryGetValue(parent, out var ps) && local.TryGetValue(p, out var cs))
            {
                local[parent] = new DirStat(
                    ps.Bytes + cs.Bytes,
                    ps.Files + cs.Files,
                    cs.NewestUtc > ps.NewestUtc ? cs.NewestUtc : ps.NewestUtc);
            }
        }

        return (local, specials, bad);
    }
}
