using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows.Media;

namespace DiskCleaner;

/// <summary>删除方式</summary>
public enum DeleteMode
{
    /// <summary>移入回收站，可还原（较慢：每个文件都要写回收站元数据）</summary>
    Recycle = 0,
    /// <summary>直接删除，不可恢复（快得多）</summary>
    Permanent = 1
}

/// <summary>清理档位</summary>
public enum CleanTier
{
    /// <summary>标准：只清确定是垃圾的已知缓存</summary>
    Standard = 0,
    /// <summary>深度：额外覆盖应用缓存、系统日志/索引、旧安装包等，默认不勾选</summary>
    Deep = 1
}

/// <summary>风险等级</summary>
public enum RiskLevel
{
    /// <summary>可安全清理</summary>
    Safe,
    /// <summary>清理前建议确认</summary>
    Caution,
    /// <summary>仅提示，不提供清理</summary>
    Advisory
}

/// <summary>磁盘与路径的通用工具</summary>
public static class PathUtil
{
    /// <summary>取路径所在的盘符根（如 "C:"），无盘符返回空串</summary>
    public static string DriveOf(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrEmpty(root)) return "";
            return root.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }
        catch { return ""; }
    }

    public static string DriveLabel(string? driveRoot)
        => string.IsNullOrWhiteSpace(driveRoot) ? "未知磁盘" : driveRoot.ToUpperInvariant();

    /// <summary>形如 "C:  148.3 GB / 250 GB 已用 · 可用 101.7 GB"</summary>
    public static string DescribeDrive(string? driveRoot)
    {
        var label = DriveLabel(driveRoot);
        if (string.IsNullOrWhiteSpace(driveRoot)) return label;
        try
        {
            var d = new DriveInfo(driveRoot);
            if (!d.IsReady) return $"{label}（未就绪）";
            long total = d.TotalSize, free = d.TotalFreeSpace, used = total - free;
            return $"{label}  已用 {Format.Size(used)} / 共 {Format.Size(total)} · 可用 {Format.Size(free)}";
        }
        catch { return label; }
    }

    /// <summary>枚举所有可用磁盘（固定盘、可移动盘；跳过光驱和未就绪的）</summary>
    public static List<DriveInfo> ReadyDrives()
    {
        var list = new List<DriveInfo>();
        try
        {
            foreach (var d in DriveInfo.GetDrives())
            {
                try
                {
                    if (!d.IsReady) continue;
                    if (d.DriveType != DriveType.Fixed && d.DriveType != DriveType.Removable) continue;
                    if (d.TotalSize <= 0) continue;
                }
                catch { continue; }
                list.Add(d);
            }
        }
        catch { }
        return list.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>在资源管理器中打开位置：文件夹直接打开，文件则选中它</summary>
    public static void OpenLocation(string path, bool isFolder)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path)) return;

            if (Directory.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
                return;
            }
            if (File.Exists(path))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true });
                return;
            }
            var parent = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                Process.Start(new ProcessStartInfo("explorer.exe", $"\"{parent}\"") { UseShellExecute = true });
        }
        catch { }
    }
}

/// <summary>侧边栏的磁盘卡片</summary>
public sealed class DriveCard : INotifyPropertyChanged
{
    /// <summary>盘符根，如 "C:"；特殊值 "*" 表示"全部磁盘"</summary>
    public required string Root { get; init; }
    public required string Label { get; init; }

    private string _summary = "";
    public string Summary { get => _summary; set { if (_summary == value) return; _summary = value; OnPropertyChanged(); } }

    private double _percent;
    public double Percent { get => _percent; set { if (Math.Abs(_percent - value) < 0.01) return; _percent = value; OnPropertyChanged(); } }

    private bool _isSelected;
    public bool IsSelected { get => _isSelected; set { if (_isSelected == value) return; _isSelected = value; OnPropertyChanged(); } }

    private string _percentText = "";
    public string PercentText { get => _percentText; set { if (_percentText == value) return; _percentText = value; OnPropertyChanged(); } }

    public bool IsAll => Root == "*";

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>右键"查看详细信息"用的数据</summary>
public sealed class PathDetail
{
    public string Title { get; init; } = "";
    public string KindText { get; init; } = "";
    public string DriveText { get; init; } = "";
    public string FullPath { get; init; } = "";
    public string SizeText { get; init; } = "";
    public string ExtraText { get; init; } = "";
    public string Note { get; init; } = "";
    /// <summary>点"打开所在位置"时实际打开的路径</summary>
    public string OpenPath { get; init; } = "";
    public bool IsFolder { get; init; }
    /// <summary>清理类条目（可能包含多个实际路径）</summary>
    public bool IsCleanupItem { get; init; }
    public int EntryCount { get; init; }
}

/// <summary>一条可清理项（对应界面一行）</summary>
public sealed class CleanItem : INotifyPropertyChanged
{
    private bool _isSelected;

    public required string Category { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required RiskLevel Risk { get; init; }

    /// <summary>界面显示的路径提示（可能含通配符）</summary>
    public string PathHint { get; init; } = "";

    /// <summary>所属磁盘根，如 "C:"</summary>
    public string DriveRoot { get; init; } = "";

    /// <summary>打开"所在位置"时使用的目录</summary>
    public string LocationHint { get; set; } = "";

    /// <summary>扫描到的待删除条目（文件或目录的绝对路径）</summary>
    public List<string> Entries { get; init; } = new();

    /// <summary>回收站专用：使用 SHEmptyRecycleBin</summary>
    public bool IsRecycleBin { get; init; }

    /// <summary>需要管理员权限才能读取/清理</summary>
    public bool RequiresAdmin { get; init; }

    /// <summary>扫描时因权限不足而跳过的条目数</summary>
    public long SkippedCount { get; set; }

    public long SizeBytes { get; set; }
    public long FileCount { get; set; }

    public bool IsSelectable => Risk != RiskLevel.Advisory;

    public bool IsSelected
    {
        get => _isSelected;
        set
        {
            if (_isSelected == value) return;
            _isSelected = value;
            OnPropertyChanged();
        }
    }

    public string SizeText => Format.Size(SizeBytes);

    public string CountText => FileCount > 0 ? $"{FileCount:N0} 个文件" : "—";

    public string DriveBadge => DriveRoot;

    public CleanTier Tier { get; init; } = CleanTier.Standard;

    public string TierBadge => Tier == CleanTier.Deep ? "深度" : "";

    public string RiskText => Risk switch
    {
        RiskLevel.Safe => "可安全清理",
        RiskLevel.Caution => "谨慎清理",
        _ => "仅提示"
    };

    public Brush RiskBrush => Risk switch
    {
        RiskLevel.Safe => new SolidColorBrush(Color.FromRgb(0x15, 0x80, 0x3D)),
        RiskLevel.Caution => new SolidColorBrush(Color.FromRgb(0xB4, 0x53, 0x09)),
        _ => new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80))
    };

    public Brush RiskBackground => Risk switch
    {
        RiskLevel.Safe => new SolidColorBrush(Color.FromRgb(0xDC, 0xFC, 0xE7)),
        RiskLevel.Caution => new SolidColorBrush(Color.FromRgb(0xFE, 0xF3, 0xC7)),
        _ => new SolidColorBrush(Color.FromRgb(0xF3, 0xF4, 0xF6))
    };

    public string AdminBadge => RequiresAdmin ? "需管理员" : "";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>按分类分组</summary>
public sealed class CleanGroup
{
    public required string Name { get; init; }
    public string Icon { get; init; } = "•";
    public ObservableCollection<CleanItem> Items { get; } = new();
}

/// <summary>大文件条目</summary>
public sealed class BigFile
{
    public required string Path { get; init; }
    public long SizeBytes { get; init; }
    public DateTime Modified { get; init; }
    public string SizeText => Format.Size(SizeBytes);
    public string ModifiedText => Modified.ToString("yyyy-MM-dd");
    public string Name => System.IO.Path.GetFileName(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path) ?? "";
    public string DriveRoot => PathUtil.DriveOf(Path);
    public string DriveBadge => DriveRoot;
}

/// <summary>目录体积条目</summary>
public sealed class FolderEntry
{
    public required string Name { get; init; }
    public required string FullPath { get; init; }
    public long SizeBytes { get; init; }
    public bool IsFolder { get; init; }
    public string SizeText => Format.Size(SizeBytes);
    public string DriveRoot => PathUtil.DriveOf(FullPath);
    public string DriveBadge => DriveRoot;
    public string ParentPath => System.IO.Path.GetDirectoryName(FullPath) ?? "";
    /// <summary>占比 0~1，用于条形图</summary>
    public double Ratio { get; set; }
}

public static class Format
{
    public static string Size(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = { "B", "KB", "MB", "GB", "TB" };
        double v = bytes;
        int i = 0;
        while (v >= 1024 && i < units.Length - 1)
        {
            v /= 1024;
            i++;
        }
        return i switch
        {
            0 => $"{v:0} B",
            1 => $"{v:0} KB",
            2 => $"{v:0.0} MB",
            _ => $"{v:0.00} GB"
        };
    }
}
