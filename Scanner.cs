using System.Collections.Concurrent;
using System.IO;
using System.Threading;

namespace DiskCleaner;

/// <summary>一个扫描目标的定义</summary>
public sealed class TargetDef
{
    public required string Category { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required RiskLevel Risk { get; init; }
    public string PathHint { get; init; } = "";
    public List<string> Roots { get; init; } = new();
    /// <summary>非空时只清理这些根目录下匹配的文件（不递归、不删目录）</summary>
    public string[] Patterns { get; init; } = Array.Empty<string>();
    /// <summary>自定义条目解析（用于动态查找安装器残留等）</summary>
    public Func<List<string>>? DynamicEntries { get; init; }
    public bool IsRecycleBin { get; init; }
    /// <summary>回收站所属磁盘根（如 "C:"），用于按盘查询与清空</summary>
    public string RecycleBinRoot { get; init; } = "";
    public bool RequiresAdmin { get; init; }
    /// <summary>所属档位</summary>
    public CleanTier Tier { get; init; } = CleanTier.Standard;
    /// <summary>显式指定所属磁盘（动态条目无法从路径推断时用）</summary>
    public string ExplicitDrive { get; init; } = "";
}

public sealed class ScanResult
{
    public List<CleanItem> Items { get; } = new();
    public long Skipped { get; set; }
}

public static class Scanner
{
    private static string LocalAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string RoamingAppData =>
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static string SystemRoot =>
        Environment.GetEnvironmentVariable("SystemRoot") ?? @"C:\Windows";
    private static string TempPath => Path.GetTempPath().TrimEnd('\\');
    private static string CommonData =>
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);

    /// <summary>构建扫描目标。drives 为可用盘符列表（如 ["C:","D:"]）</summary>
    public static List<TargetDef> BuildTargets(IReadOnlyList<string> drives, CleanTier tier = CleanTier.Standard)
    {
        var list = new List<TargetDef>();

        // ---------- 系统缓存（跟随用户配置目录所在磁盘） ----------
        list.Add(new TargetDef
        {
            Category = "系统缓存",
            Name = "用户临时文件",
            Description = "程序运行时留下的临时文件，绝大多数已经没用了",
            Risk = RiskLevel.Safe,
            PathHint = @"%TEMP%",
            Roots = { TempPath }
        });

        list.Add(new TargetDef
        {
            Category = "系统缓存",
            Name = "系统临时文件",
            Description = "Windows 自身的临时文件目录",
            Risk = RiskLevel.Safe,
            PathHint = @"C:\Windows\Temp",
            RequiresAdmin = true,
            Roots = { Path.Combine(SystemRoot, "Temp") }
        });

        list.Add(new TargetDef
        {
            Category = "系统缓存",
            Name = "Windows 更新缓存",
            Description = "已安装更新的安装包残留，删除不影响已完成的系统更新",
            Risk = RiskLevel.Caution,
            PathHint = @"C:\Windows\SoftwareDistribution\Download",
            RequiresAdmin = true,
            Roots = { Path.Combine(SystemRoot, @"SoftwareDistribution\Download") }
        });

        list.Add(new TargetDef
        {
            Category = "系统缓存",
            Name = "错误报告与崩溃转储",
            Description = "程序崩溃时生成的转储文件和错误报告存档",
            Risk = RiskLevel.Safe,
            PathHint = @"%LOCALAPPDATA%\CrashDumps",
            Roots =
            {
                Path.Combine(LocalAppData, "CrashDumps"),
                Path.Combine(LocalAppData, @"Microsoft\Windows\WER"),
                Path.Combine(CommonData, @"Microsoft\Windows\WER\ReportArchive"),
                Path.Combine(CommonData, @"Microsoft\Windows\WER\ReportQueue"),
                Path.Combine(SystemRoot, "Minidump")
            }
        });

        list.Add(new TargetDef
        {
            Category = "系统缓存",
            Name = "缩略图与图标缓存",
            Description = "资源管理器生成的图片缩略图缓存，删除后会自动重建",
            Risk = RiskLevel.Caution,
            PathHint = @"%LOCALAPPDATA%\Microsoft\Windows\Explorer\thumbcache_*.db",
            Roots = { Path.Combine(LocalAppData, @"Microsoft\Windows\Explorer") },
            Patterns = new[] { "thumbcache_*.db", "iconcache_*.db" }
        });

        // ---------- 回收站：每个盘一个条目 ----------
        foreach (var drive in drives)
        {
            list.Add(new TargetDef
            {
                Category = "回收站",
                Name = $"{drive} 回收站",
                Description = "该磁盘回收站中的文件，清空后不可恢复（默认不勾选）",
                Risk = RiskLevel.Safe,
                PathHint = $@"{drive}\$Recycle.Bin",
                IsRecycleBin = true,
                RecycleBinRoot = drive
            });
        }

        // ---------- 浏览器缓存 ----------
        AddBrowser(list, "Edge", Path.Combine(LocalAppData, @"Microsoft\Edge\User Data"));
        AddBrowser(list, "Chrome", Path.Combine(LocalAppData, @"Google\Chrome\User Data"));

        // ---------- 显卡与图形 ----------
        list.Add(new TargetDef
        {
            Category = "显卡与图形",
            Name = "NVIDIA 着色器缓存",
            Description = "显卡驱动编译的着色器缓存，删除后首次进游戏会重新编译（略慢一次）",
            Risk = RiskLevel.Safe,
            PathHint = @"%LOCALAPPDATA%\NVIDIA\DXCache",
            Roots =
            {
                Path.Combine(LocalAppData, @"NVIDIA\DXCache"),
                Path.Combine(LocalAppData, @"NVIDIA\GLCache")
            }
        });

        list.Add(new TargetDef
        {
            Category = "显卡与图形",
            Name = "DirectX 着色器缓存",
            Description = "DirectX 运行时缓存",
            Risk = RiskLevel.Safe,
            PathHint = @"%LOCALAPPDATA%\D3DSCache",
            Roots =
            {
                Path.Combine(LocalAppData, "D3DSCache"),
                Path.Combine(LocalAppData, @"AMD\DxCache"),
                Path.Combine(LocalAppData, @"AMD\DxcCache")
            }
        });

        // ---------- 软件残留 ----------
        list.Add(new TargetDef
        {
            Category = "软件残留",
            Name = "软件更新安装包残留",
            Description = "各软件自动更新后留下的旧安装包（installer.exe 等）",
            Risk = RiskLevel.Safe,
            PathHint = @"%LOCALAPPDATA%\*updater*\installer.exe",
            DynamicEntries = FindUpdaterLeftovers
        });

        list.Add(new TargetDef
        {
            Category = "软件残留",
            Name = "下载目录中的安装包",
            Description = "下载文件夹里的 exe/msi 安装程序（3 天内的不动）",
            Risk = RiskLevel.Caution,
            PathHint = "下载文件夹",
            DynamicEntries = FindDownloadedInstallers
        });

        // ---------- 各磁盘根目录的临时文件夹 ----------
        foreach (var drive in drives)
        {
            var found = new List<string>();
            foreach (var name in new[] { "Temp", "temp", "tmp", "Tmp" })
            {
                var p = Path.Combine(drive + "\\", name);
                if (Directory.Exists(p)) found.Add(p);
            }
            if (found.Count == 0) continue;

            list.Add(new TargetDef
            {
                Category = "磁盘临时文件",
                Name = $"{drive} 根目录临时文件夹",
                Description = "位于磁盘根目录的 Temp/tmp 文件夹，通常是安装程序或旧软件留下的",
                Risk = RiskLevel.Caution,
                PathHint = $@"{drive}\Temp",
                Roots = found
            });
        }

        // ---------- 仅提示 ----------
        var sysDrive = Path.GetPathRoot(SystemRoot)?.TrimEnd('\\') ?? "C:";
        list.Add(AdvisoryFile("虚拟内存文件 (pagefile.sys)", "系统虚拟内存，可在系统设置中迁移到其它磁盘",
            Path.Combine(sysDrive + "\\", "pagefile.sys")));
        list.Add(AdvisoryFile("休眠文件 (hiberfil.sys)", "休眠与快速启动依赖此文件，可用 powercfg /h off 关闭",
            Path.Combine(sysDrive + "\\", "hiberfil.sys")));

        if (tier == CleanTier.Deep)
            list.AddRange(BuildDeepTargets());

        return list;
    }

    // ================= 深度清理目标 =================
    private static List<TargetDef> BuildDeepTargets()
    {
        var list = new List<TargetDef>();
        var sysDrive = Path.GetPathRoot(SystemRoot)?.TrimEnd('\\') ?? "C:";

        // ---------- 应用缓存（每个应用一条，全部为"谨慎"，默认不勾） ----------
        foreach (var (name, root) in AppCacheRoots())
        {
            if (!Directory.Exists(root)) continue;
            var dirs = FindCacheDirs(root);
            if (dirs.Count == 0) continue;
            var captured = dirs;
            list.Add(new TargetDef
            {
                Category = "应用缓存（深度）",
                Name = $"{name} 缓存",
                Description = "该应用的缓存与日志目录，可能混有聊天图片等个人数据，清前请确认",
                Risk = RiskLevel.Caution,
                Tier = CleanTier.Deep,
                PathHint = root,
                ExplicitDrive = PathUtil.DriveOf(root),
                DynamicEntries = () => captured
            });
        }

        // ---------- Store / 系统应用缓存 ----------
        var pkgRoot = Path.Combine(LocalAppData, "Packages");
        if (Directory.Exists(pkgRoot))
        {
            list.Add(new TargetDef
            {
                Category = "应用缓存（深度）",
                Name = "应用商店与系统应用缓存",
                Description = "UWP 应用（应用商店、系统组件）的本地缓存",
                Risk = RiskLevel.Caution,
                Tier = CleanTier.Deep,
                PathHint = @"%LOCALAPPDATA%\Packages\*\LocalCache",
                ExplicitDrive = PathUtil.DriveOf(pkgRoot),
                DynamicEntries = () => FindStoreCaches(pkgRoot)
            });
        }

        // ---------- 系统日志与索引 ----------
        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "系统事件日志",
            Description = "Windows 事件查看器里的日志文件，删除后历史记录消失，排查故障时会用到",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            PathHint = @"C:\Windows\System32\winevt\Logs",
            ExplicitDrive = sysDrive,
            Roots = { Path.Combine(SystemRoot, @"System32\winevt\Logs"), Path.Combine(SystemRoot, "Logs") }
        });

        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "预读取文件 (Prefetch)",
            Description = "程序启动预读取记录，删除后常用软件首次启动会稍慢",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            RequiresAdmin = true,
            PathHint = @"C:\Windows\Prefetch",
            ExplicitDrive = sysDrive,
            Roots = { Path.Combine(SystemRoot, "Prefetch") }
        });

        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "搜索索引数据库",
            Description = "Windows 搜索索引，删除后需要重建，期间文件搜索会变慢；文件被占用时无法删除",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            RequiresAdmin = true,
            PathHint = @"C:\ProgramData\Microsoft\Search\Data\Applications\Windows",
            ExplicitDrive = sysDrive,
            Roots = { Path.Combine(CommonData, @"Microsoft\Search\Data\Applications\Windows") }
        });

        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "字体缓存",
            Description = "字体缓存文件，会由系统自动重建；需要先停止 FontCache 服务才能删除",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            RequiresAdmin = true,
            PathHint = @"...\LocalService\AppData\Local\FontCache",
            ExplicitDrive = sysDrive,
            Roots = { Path.Combine(SystemRoot, @"ServiceProfiles\LocalService\AppData\Local\FontCache") }
        });

        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "Defender 扫描历史",
            Description = "Windows 安全中心的扫描记录与隔离区历史",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            RequiresAdmin = true,
            PathHint = @"C:\ProgramData\Microsoft\Windows Defender\Scans\History",
            ExplicitDrive = sysDrive,
            Roots = { Path.Combine(CommonData, @"Microsoft\Windows Defender\Scans\History") }
        });

        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "传递优化缓存",
            Description = "Windows 更新分发缓存",
            Risk = RiskLevel.Safe,
            Tier = CleanTier.Deep,
            PathHint = @"C:\Windows\SoftwareDistribution\DeliveryOptimization",
            ExplicitDrive = sysDrive,
            Roots =
            {
                Path.Combine(SystemRoot, @"SoftwareDistribution\DeliveryOptimization"),
                Path.Combine(CommonData, @"Microsoft\Windows\DeliveryOptimization")
            }
        });

        list.Add(new TargetDef
        {
            Category = "系统日志与缓存（深度）",
            Name = "内存转储与内核报告",
            Description = "系统蓝屏 / 内核错误时生成的完整内存转储，单个文件可达数 GB",
            Risk = RiskLevel.Safe,
            Tier = CleanTier.Deep,
            RequiresAdmin = true,
            PathHint = @"C:\Windows\MEMORY.DMP",
            ExplicitDrive = sysDrive,
            Roots =
            {
                Path.Combine(SystemRoot, "Minidump"),
                Path.Combine(SystemRoot, "LiveKernelReports")
            },
            DynamicEntries = () =>
            {
                var r = new List<string>();
                foreach (var f in new[] { "MEMORY.DMP" })
                {
                    var p = Path.Combine(SystemRoot, f);
                    if (File.Exists(p)) r.Add(p);
                }
                foreach (var d in new[] { "Minidump", "LiveKernelReports" })
                {
                    var p = Path.Combine(SystemRoot, d);
                    if (Directory.Exists(p))
                        try { r.AddRange(Directory.EnumerateFileSystemEntries(p)); } catch { }
                }
                return r;
            }
        });

        // ---------- 安装包残留（扩展位置） ----------
        list.Add(new TargetDef
        {
            Category = "安装包残留（深度）",
            Name = "程序目录下的安装包",
            Description = "Program Files 里各软件留下的 installer / updates 安装包（如联想、浏览器组件）",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            PathHint = @"C:\Program Files*\*\installer\*.exe",
            ExplicitDrive = sysDrive,
            DynamicEntries = FindProgramFilesInstallers
        });

        list.Add(new TargetDef
        {
            Category = "安装包残留（深度）",
            Name = "网盘/工具更新包",
            Description = "网盘、下载工具客户端缓存的升级安装包",
            Risk = RiskLevel.Caution,
            Tier = CleanTier.Deep,
            PathHint = @"%LOCALAPPDATA%\*\updates\*.exe",
            ExplicitDrive = PathUtil.DriveOf(LocalAppData),
            DynamicEntries = FindLocalAppDataUpdatePackages
        });

        // ---------- 旧系统文件 ----------
        var oldDirs = new List<string>();
        foreach (var name in new[] { "Windows.old", "$Windows.~BT", "$Windows.~WS" })
        {
            var p = Path.Combine(sysDrive + "\\", name);
            if (Directory.Exists(p)) oldDirs.Add(p);
        }
        if (oldDirs.Count > 0)
        {
            list.Add(new TargetDef
            {
                Category = "旧系统文件（深度）",
                Name = "旧的 Windows 安装文件",
                Description = "系统升级后残留的旧版本文件，会导致无法回滚到上一版本",
                Risk = RiskLevel.Caution,
                Tier = CleanTier.Deep,
                ExplicitDrive = sysDrive,
                PathHint = @"C:\Windows.old",
                Roots = oldDirs
            });
        }

        return list;
    }

    private static readonly string[] CacheDirNames =
    {
        "Cache", "Code Cache", "GPUCache", "DawnCache", "GrShaderCache",
        "CacheStorage", "Cache_Data", "logs", "Logs", "log", "Crashpad", "crashpad",
        "Temp", "temp", "tmp"
    };

    private static (string Name, string Root)[] AppCacheRoots() => new[]
    {
        ("豆包", Path.Combine(LocalAppData, "Doubao")),
        ("kimi", Path.Combine(RoamingAppData, "kimi-desktop")),
        ("钉钉", Path.Combine(RoamingAppData, "DingTalk")),
        ("微信", Path.Combine(RoamingAppData, @"Tencent\xwechat")),
        ("QQ", Path.Combine(RoamingAppData, "QQ")),
        ("夸克网盘", Path.Combine(LocalAppData, "QuarkCloudDrive")),
        ("夸克网盘组件", Path.Combine(LocalAppData, "QuarkCloudDriveMini")),
        ("百度网盘", Path.Combine(RoamingAppData, "baidunetdisk")),
        ("网易云音乐", Path.Combine(RoamingAppData, "Netease")),
        ("Chrome 组件", Path.Combine(LocalAppData, @"Google\Chrome")),
    };

    /// <summary>在应用目录下按名称找缓存子目录（限深 4 层，命中后不再下钻）</summary>
    private static List<string> FindCacheDirs(string root)
    {
        var result = new List<string>();
        var queue = new Queue<(string path, int depth)>();
        queue.Enqueue((root, 0));

        while (queue.Count > 0 && result.Count < 400)
        {
            var (path, depth) = queue.Dequeue();
            if (depth >= 4) continue;

            string[] subs;
            try { subs = Directory.GetDirectories(path); }
            catch { continue; }

            foreach (var sub in subs)
            {
                var name = Path.GetFileName(sub);
                if (CacheDirNames.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    result.Add(sub);
                    continue;   // 命中缓存目录，不再往里钻
                }
                queue.Enqueue((sub, depth + 1));
            }
        }
        return result;
    }

    /// <summary>Store / UWP 应用缓存</summary>
    private static List<string> FindStoreCaches(string packagesRoot)
    {
        var result = new List<string>();
        string[] pkgs;
        try { pkgs = Directory.GetDirectories(packagesRoot); }
        catch { return result; }

        foreach (var pkg in pkgs)
        {
            foreach (var name in new[] { "LocalCache", "LocalState\\Cache", "TempState" })
            {
                var p = Path.Combine(pkg, name);
                if (Directory.Exists(p)) result.Add(p);
            }
        }
        return result;
    }

    /// <summary>Program Files 下各软件的 installer / updates 安装包</summary>
    private static List<string> FindProgramFilesInstallers()
    {
        var result = new List<string>();
        var bases = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)
        };
        foreach (var baseDir in bases.Where(Directory.Exists))
        {
            string[] vendors;
            try { vendors = Directory.GetDirectories(baseDir); } catch { continue; }
            foreach (var vendor in vendors)
            {
                string[] apps;
                try { apps = Directory.GetDirectories(vendor); } catch { continue; }
                foreach (var app in apps)
                {
                    foreach (var sub in new[] { "installer", "Installer", "installers", "updates", "Updates" })
                    {
                        var d = Path.Combine(app, sub);
                        if (!Directory.Exists(d)) continue;
                        try
                        {
                            foreach (var f in Directory.EnumerateFiles(d, "*.*", SearchOption.TopDirectoryOnly))
                            {
                                var ext = Path.GetExtension(f).ToLowerInvariant();
                                if (ext == ".exe" || ext == ".msi" || ext == ".zip") result.Add(f);
                            }
                        }
                        catch { }
                    }
                }
            }
        }
        return result;
    }

    /// <summary>%LOCALAPPDATA% 下各软件的 updates / download 更新包</summary>
    private static List<string> FindLocalAppDataUpdatePackages()
    {
        var result = new List<string>();
        string[] dirs;
        try { dirs = Directory.GetDirectories(LocalAppData); } catch { return result; }

        foreach (var dir in dirs)
        {
            foreach (var sub in new[] { "updates", "Updates", @"User Data\updates" })
            {
                var d = Path.Combine(dir, sub);
                if (!Directory.Exists(d)) continue;
                try
                {
                    foreach (var f in Directory.EnumerateFiles(d, "*.*", SearchOption.TopDirectoryOnly))
                    {
                        var ext = Path.GetExtension(f).ToLowerInvariant();
                        if (ext == ".exe" || ext == ".msi") result.Add(f);
                    }
                }
                catch { }
            }
        }
        return result;
    }

    private static TargetDef AdvisoryFile(string name, string desc, string path) => new()
    {
        Category = "系统级文件",
        Name = name,
        Description = desc,
        Risk = RiskLevel.Advisory,
        PathHint = path,
        DynamicEntries = () => File.Exists(path) ? new List<string> { path } : new List<string>()
    };

    private static void AddBrowser(List<TargetDef> list, string brand, string userData)
    {
        var roots = new List<string>();
        if (Directory.Exists(userData))
        {
            var profiles = new List<string> { "Default" };
            for (int i = 1; i <= 8; i++) profiles.Add($"Profile {i}");
            foreach (var p in profiles)
            {
                var baseDir = Path.Combine(userData, p);
                if (!Directory.Exists(baseDir)) continue;
                foreach (var sub in new[] { "Cache", "Code Cache", "GPUCache", "DawnCache", "GrShaderCache", @"Service Worker\CacheStorage" })
                {
                    var d = Path.Combine(baseDir, sub);
                    if (Directory.Exists(d)) roots.Add(d);
                }
            }
        }

        if (roots.Count == 0) return;

        list.Add(new TargetDef
        {
            Category = "浏览器缓存",
            Name = $"{brand} 浏览器缓存",
            Description = "网页图片、脚本的本地缓存，清理后网页首次加载略慢",
            Risk = RiskLevel.Safe,
            PathHint = $@"%LOCALAPPDATA%\...\{brand}\User Data\* \Cache",
            Roots = roots
        });
    }

    private static List<string> FindUpdaterLeftovers()
    {
        var result = new List<string>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(LocalAppData))
            {
                var name = Path.GetFileName(dir);
                if (!name.Contains("updater", StringComparison.OrdinalIgnoreCase)) continue;
                foreach (var f in Directory.EnumerateFiles(dir, "*.exe", SearchOption.TopDirectoryOnly))
                    result.Add(f);
                var pending = Path.Combine(dir, "pending");
                if (Directory.Exists(pending))
                    foreach (var e in Directory.EnumerateFileSystemEntries(pending))
                        result.Add(e);
            }
        }
        catch { /* 忽略不可访问目录 */ }
        return result;
    }

    private static List<string> FindDownloadedInstallers()
    {
        var result = new List<string>();
        var downloads = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        // 优先使用系统登记的"下载"文件夹（可能被用户挪到别的盘）
        try
        {
            var d = Path.Combine(downloads, "Downloads");
            downloads = Directory.Exists(d) ? d : downloads;
        }
        catch { }

        if (!Directory.Exists(downloads)) return result;
        try
        {
            foreach (var f in Directory.EnumerateFiles(downloads, "*.*", SearchOption.TopDirectoryOnly))
            {
                var ext = Path.GetExtension(f).ToLowerInvariant();
                if (ext != ".exe" && ext != ".msi") continue;
                try
                {
                    if ((DateTime.Now - File.GetLastWriteTime(f)).TotalDays < 3) continue;
                }
                catch { continue; }
                result.Add(f);
            }
        }
        catch { }
        return result;
    }

    /// <summary>扫描全部目标</summary>
    public static async Task<ScanResult> ScanAllAsync(
        IReadOnlyList<string> drives,
        CleanTier tier,
        IProgress<(int done, int total, string current)>? progress,
        CancellationToken ct)
    {
        var targets = BuildTargets(drives, tier);
        var result = new ScanResult();
        int done = 0;

        foreach (var def in targets)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Report((done, targets.Count, def.Name));
            var item = await Task.Run(() => ScanOne(def, ct), ct);
            result.Items.Add(item);
            result.Skipped += item.SkippedCount;
            done++;
        }

        progress?.Report((targets.Count, targets.Count, "完成"));
        return result;
    }

    private static CleanItem ScanOne(TargetDef def, CancellationToken ct)
    {
        var item = new CleanItem
        {
            Category = def.Category,
            Name = def.Name,
            Description = def.Description,
            Risk = def.Risk,
            PathHint = def.PathHint,
            IsRecycleBin = def.IsRecycleBin,
            RequiresAdmin = def.RequiresAdmin,
            Tier = def.Tier,
            DriveRoot = def.IsRecycleBin
                ? def.RecycleBinRoot
                : (!string.IsNullOrEmpty(def.ExplicitDrive)
                    ? def.ExplicitDrive
                    : PathUtil.DriveOf(def.DynamicEntries != null ? LocalAppData : def.Roots.FirstOrDefault() ?? ""))
        };

        if (def.IsRecycleBin)
        {
            item.SizeBytes = RecycleBin.QuerySize(def.RecycleBinRoot, out long count);
            item.FileCount = count;
            item.LocationHint = def.RecycleBinRoot + "\\";
            return item;
        }

        // 收集要清理的条目
        var entries = new List<string>();
        try
        {
            if (def.DynamicEntries != null)
            {
                entries.AddRange(def.DynamicEntries());
            }
            else
            {
                foreach (var root in def.Roots)
                {
                    ct.ThrowIfCancellationRequested();
                    if (!Directory.Exists(root)) continue;
                    try
                    {
                        if (def.Patterns.Length > 0)
                        {
                            foreach (var pattern in def.Patterns)
                                entries.AddRange(Directory.EnumerateFiles(root, pattern, SearchOption.TopDirectoryOnly));
                        }
                        else
                        {
                            entries.AddRange(Directory.EnumerateFileSystemEntries(root));
                        }
                    }
                    catch (UnauthorizedAccessException) { item.SkippedCount++; }
                    catch (Exception) { item.SkippedCount++; }
                }
            }
        }
        catch { item.SkippedCount++; }

        item.Entries.AddRange(entries);

        // 打开位置时用的目录：优先第一个存在的根
        item.LocationHint = def.Roots.FirstOrDefault(Directory.Exists)
                            ?? (entries.Count > 0 ? Path.GetDirectoryName(entries[0]) ?? "" : "");

        // 并行统计体积
        long totalBytes = 0, totalFiles = 0;
        var bag = entries.ToArray();
        Parallel.ForEach(bag, new ParallelOptions { CancellationToken = ct }, entry =>
        {
            long size = Measure(entry, out long files);
            Interlocked.Add(ref totalBytes, size);
            Interlocked.Add(ref totalFiles, files);
        });

        item.SizeBytes = totalBytes;
        item.FileCount = totalFiles;
        return item;
    }

    /// <summary>统计单个文件/目录的体积（迭代实现，遇到无权限目录跳过）</summary>
    public static long Measure(string path, out long fileCount)
    {
        long total = 0, count = 0;
        fileCount = 0;

        var fi = new FileInfo(path);
        if (fi.Exists) { fileCount = 1; return fi.Length; }
        if (!Directory.Exists(path)) return 0;

        // 用 DirectoryInfo 枚举，长度直接来自 FindData，比 new FileInfo(path).Length 快数倍
        var stack = new Stack<DirectoryInfo>();
        stack.Push(new DirectoryInfo(path));
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var f in dir.EnumerateFiles())
                {
                    total += f.Length;
                    count++;
                }
                foreach (var d in dir.EnumerateDirectories())
                {
                    try
                    {
                        if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                    }
                    catch { continue; }
                    stack.Push(d);
                }
            }
            catch { }
        }

        fileCount = count;
        return total;
    }

    /// <summary>查找大文件（多线程工作队列，避免大目录被单个线程拖死）</summary>
    public static List<BigFile> FindBigFiles(
        string root, long minSize, IProgress<int>? progress, CancellationToken ct)
    {
        var results = new List<BigFile>();
        var locker = new object();
        var queue = new ConcurrentQueue<string>();
        int pending = 0, scanned = 0;

        List<string> topDirs;
        try { topDirs = Directory.EnumerateDirectories(root).ToList(); }
        catch { return results; }

        foreach (var d in topDirs)
        {
            queue.Enqueue(d);
            pending++;
        }

        int workers = Math.Max(2, Environment.ProcessorCount);
        var tasks = new List<Task>();

        for (int i = 0; i < workers; i++)
        {
            tasks.Add(Task.Run(() =>
            {
                var spin = new SpinWait();
                while (true)
                {
                    ct.ThrowIfCancellationRequested();

                    if (queue.TryDequeue(out var dirPath))
                    {
                        try
                        {
                            // FileInfo 的长度/时间直接来自枚举结果，避免逐文件发起系统调用
                            var dir = new DirectoryInfo(dirPath);
                            foreach (var f in dir.EnumerateFiles())
                            {
                                if (f.Length >= minSize)
                                {
                                    var bf = new BigFile
                                    {
                                        Path = f.FullName,
                                        SizeBytes = f.Length,
                                        Modified = f.LastWriteTime
                                    };
                                    lock (locker) results.Add(bf);
                                }
                            }
                            foreach (var d in dir.EnumerateDirectories())
                            {
                                try
                                {
                                    if ((d.Attributes & FileAttributes.ReparsePoint) != 0) continue;
                                }
                                catch { continue; }
                                queue.Enqueue(d.FullName);
                                Interlocked.Increment(ref pending);
                            }
                        }
                        catch { }

                        int n = Interlocked.Increment(ref scanned);
                        if (n % 500 == 0) progress?.Report(n);

                        // pending 归零说明全部分支都处理完了
                        if (Interlocked.Decrement(ref pending) == 0) return;
                    }
                    else
                    {
                        if (Volatile.Read(ref pending) == 0) return;
                        spin.SpinOnce();
                    }
                }
            }, ct));
        }

        try { Task.WaitAll(tasks.ToArray()); }
        catch (AggregateException) { }

        return results.OrderByDescending(x => x.SizeBytes).Take(300).ToList();
    }

    /// <summary>分析一个目录下各子项的占用</summary>
    public static List<FolderEntry> AnalyzeFolder(string path, IProgress<(int done, int total)>? progress, CancellationToken ct)
    {
        var temp = new List<FolderEntry>();
        var locker = new object();
        int done = 0;

        string[] dirs, files;
        try
        {
            dirs = Directory.GetDirectories(path);
            files = Directory.GetFiles(path);
        }
        catch { return temp; }

        var all = dirs.Concat(files).ToList();
        int total = all.Count;
        progress?.Report((0, total));

        Parallel.ForEach(all,
            new ParallelOptions { MaxDegreeOfParallelism = Environment.ProcessorCount, CancellationToken = ct },
            p =>
            {
                try
                {
                    bool isDir = Directory.Exists(p);
                    long size = Measure(p, out _);
                    var fe = new FolderEntry
                    {
                        Name = Path.GetFileName(p),
                        FullPath = p,
                        SizeBytes = size,
                        IsFolder = isDir
                    };
                    lock (locker) temp.Add(fe);
                }
                catch { }
                int d = Interlocked.Increment(ref done);
                progress?.Report((d, total));
            });

        temp.Sort((a, b) => b.SizeBytes.CompareTo(a.SizeBytes));
        long max = temp.Count > 0 ? Math.Max(1, temp[0].SizeBytes) : 1;
        foreach (var t in temp) t.Ratio = (double)t.SizeBytes / max;
        return temp;
    }
}
