using System.IO;
using System.Text.RegularExpressions;

namespace DiskCleaner;

/// <summary>
/// 把遍历结果整理成"文件分析报告"：
/// 目录归属（是什么、属于哪个程序）→ 分类汇总 → 重要文件/存档 → 清理建议（只建议，不删除）。
/// 规则来自常见 Windows 目录 + 本机常见软件布局；未匹配的目录会标为"未识别"而不是猜。
/// </summary>
internal static class AnalysisBuilder
{
    public const string CatSystem = "系统与驱动";
    public const string CatGame = "游戏与平台";
    public const string CatPic = "图片 / 视频收藏";
    public const string CatSocial = "社交通讯";
    public const string CatStudy = "学习 / 项目 / 个人文件";
    public const string CatDev = "开发 / AI 工具";
    public const string CatApp = "应用与工具软件";
    public const string CatNet = "网盘与下载";
    public const string CatOther = "其他 / 未识别";

    private static readonly Dictionary<string, string> CatColor = new()
    {
        [CatSystem] = "#6B7280",
        [CatGame] = "#2563EB",
        [CatPic] = "#DB2777",
        [CatSocial] = "#0D9488",
        [CatStudy] = "#7C3AED",
        [CatDev] = "#D97706",
        [CatApp] = "#16A34A",
        [CatNet] = "#0284C7",
        [CatOther] = "#9CA3AF",
    };

    private static readonly string[] CatOrder =
        { CatGame, CatPic, CatSystem, CatSocial, CatApp, CatDev, CatStudy, CatNet, CatOther };

    private const long AppDataThreshold = 20L * 1024 * 1024;
    private const long ProfileThreshold = 20L * 1024 * 1024;
    private const long UnknownTopThreshold = 1L * 1024 * 1024;
    private const long CItemThreshold = 50L * 1024 * 1024;

    private sealed record Rule(string Cat, string Owner, string Desc, AnalysisTag Tag, int AutoN);

    /// <summary>按顶层目录名（不区分大小写）匹配的规则库</summary>
    private static readonly Dictionary<string, Rule> DriveRules = new(StringComparer.OrdinalIgnoreCase)
    {
        // ---- 通用系统 / 程序目录 ----
        ["windows"] = new(CatSystem, "Windows 系统本体", "System32、WinSxS 组件存储、assembly 等；WinSxS 只可用 DISM 清理", AnalysisTag.Keep, 6),
        ["program files"] = new(CatApp, "已安装软件（64 位）", "各软件的程序本体，卸载请走系统设置", AnalysisTag.Program, 7),
        ["program files (x86)"] = new(CatApp, "已安装软件（32 位）", "各软件的程序本体，卸载请走系统设置", AnalysisTag.Program, 6),
        ["programdata"] = new(CatSystem, "程序共享数据", "各软件的公共数据与驱动缓存，不要手删", AnalysisTag.Keep, 5),
        ["$recycle.bin"] = new(CatSystem, "回收站", "尚未清空的回收站内容", AnalysisTag.Ask, 0),
        ["$sysreset"] = new(CatSystem, "系统重置残留", "重置此电脑留下的日志", AnalysisTag.Ask, 0),
        ["system volume information"] = new(CatSystem, "系统还原信息", "系统保护与卷影副本，普通权限不可见", AnalysisTag.Keep, 0),
        ["recovery"] = new(CatSystem, "恢复数据", "系统恢复相关文件", AnalysisTag.Keep, 0),
        ["onedrivetemp"] = new(CatSystem, "OneDrive 临时目录", "", AnalysisTag.Ask, 0),
        ["$windows.~bt"] = new(CatSystem, "旧系统安装文件", "系统升级残留，可用磁盘清理处理", AnalysisTag.Ask, 2),
        ["$windows.~ws"] = new(CatSystem, "旧系统安装文件", "系统升级残留，可用磁盘清理处理", AnalysisTag.Ask, 2),
        ["windows.old"] = new(CatSystem, "旧系统文件", "系统升级后残留，会导致无法回滚到上一版本", AnalysisTag.Ask, 2),
        ["windowsapps"] = new(CatSystem, "应用商店程序目录", "Microsoft Store 应用本体，勿手删", AnalysisTag.Keep, 0),
        ["deliveryoptimization"] = new(CatSystem, "Windows 更新分发缓存", "系统更新下载缓存，可安全清理", AnalysisTag.Cache, 2),
        ["wpsystem"] = new(CatSystem, "Store 应用数据（WpSystem）", "应用商店应用的数据", AnalysisTag.Ask, 1),
        ["wudownloadcache"] = new(CatSystem, "Windows 更新下载缓存", "", AnalysisTag.Cache, 0),
        ["rail_user_data"] = new(CatSystem, "WeGame 相关数据", "", AnalysisTag.Ask, 0),
        ["flashcenter"] = new(CatSystem, "Lenovo 应用数据", "", AnalysisTag.Ask, 0),
        ["lestoredownload"] = new(CatSystem, "联想应用商店下载", "", AnalysisTag.Ask, 0),

        // ---- 游戏与平台 ----
        ["米游"] = new(CatGame, "米哈游启动器与游戏", "米哈游启动器及游戏本体（如绝区零）", AnalysisTag.Program, 4),
        ["vrchatcache"] = new(CatGame, "VRChat 客户端缓存", "场景 / 模型 / 纹理缓存，进游戏后按需重新下载", AnalysisTag.Cache, 2),
        ["yx"] = new(CatGame, "本地单机 / 同人游戏合集", "每个子目录是一款独立游戏", AnalysisTag.Program, 6),
        ["mc"] = new(CatGame, "Minecraft 启动器与整合包", "各整合包与存档；删整合包前先备份 saves", AnalysisTag.Data, 6),
        ["鼠标图案"] = new(CatGame, "Minecraft 鼠标指针素材", "美化素材与压缩包", AnalysisTag.Data, 2),
        ["change"] = new(CatGame, "Game Cheats Manager 修改器", "修改器程序与压缩包", AnalysisTag.Ask, 2),
        ["game change"] = new(CatGame, "Game Cheats Manager 修改器", "修改器（另一处安装）", AnalysisTag.Ask, 2),
        ["gamevideos"] = new(CatGame, "游戏录像", "", AnalysisTag.Data, 2),
        ["Pian"] = new(CatPic, "插画 / 图包 / 视频收藏", "个人图片、图包与视频收藏", AnalysisTag.Data, 5),

        // ---- 社交通讯 ----
        ["qq"] = new(CatSocial, "QQ", "聊天记录、聊天文件与客户端版本", AnalysisTag.Data, 3),
        ["微信"] = new(CatSocial, "微信", "聊天文件与客户端版本", AnalysisTag.Data, 3),
        ["dingding"] = new(CatSocial, "钉钉", "钉钉数据与旧版本缓存", AnalysisTag.Ask, 2),

        // ---- 网盘 / 学习 / 项目 ----
        ["网盘"] = new(CatNet, "网盘客户端与下载", "夸克 / 百度 / 迅雷 / 光鸭等网盘数据与下载", AnalysisTag.Ask, 5),
        ["迅雷下载"] = new(CatNet, "迅雷下载目录", "迅雷默认下载位置", AnalysisTag.Ask, 2),
        ["baidunetdiskdownload"] = new(CatStudy, "百度网盘下载的学习资料", "课程、四六级、开学资料等", AnalysisTag.Data, 4),
        ["c++"] = new(CatStudy, "C++ 学习 / Visual Studio 环境", "VS 本体副本（benti）、安装包缓存（huancun）与练习", AnalysisTag.Ask, 4),
        ["tiaozhanbei"] = new(CatStudy, "挑战杯等竞赛项目", "项目代码、素材、归档与提交包", AnalysisTag.Data, 5),
        ["wanganbisai"] = new(CatStudy, "网络安全竞赛资料", "各方向工具、题目附件、安装包与文档", AnalysisTag.Data, 5),
        ["xingkong"] = new(CatStudy, "旧备份", "旧电脑的 Documents / Pictures / Music 备份", AnalysisTag.Ask, 3),
        ["实验"] = new(CatStudy, "实验性小工具", "各种实验程序与素材包", AnalysisTag.Ask, 4),
        ["英语"] = new(CatStudy, "英语 / 四六级资料", "词汇书、作文预测等", AnalysisTag.Data, 3),
        ["大学证件密码等"] = new(CatStudy, "证件 / 密码等敏感资料", "极重要，请勿删除，建议离线备份", AnalysisTag.Data, 0),
        ["学校任务"] = new(CatStudy, "学校作业与任务", "", AnalysisTag.Data, 4),
        ["school"] = new(CatStudy, "学校相关文件", "", AnalysisTag.Data, 4),
        ["github"] = new(CatStudy, "代码练习小项目", "", AnalysisTag.Data, 4),

        // ---- 开发 / AI 工具 ----
        ["idea"] = new(CatDev, "IntelliJ IDEA", "IDEA 程序目录（可能含安装包）", AnalysisTag.Program, 4),
        ["visual studio code"] = new(CatDev, "VS Code", "VS Code 程序目录", AnalysisTag.Program, 3),
        ["windows kits"] = new(CatDev, "Windows SDK", "Windows SDK 与性能工具包", AnalysisTag.Program, 4),
        ["java17"] = new(CatDev, "旧 Java 运行时", "旧版 Java 17，确认没有依赖后可删", AnalysisTag.Ask, 2),
        ["ai"] = new(CatDev, "AI 工具", "WorkBuddy、DeepSeek Harness 等 AI 工具", AnalysisTag.Program, 5),
        ["deepseek harness"] = new(CatDev, "DeepSeek Harness", "DeepSeek Harness 程序与实验文件", AnalysisTag.Ask, 3),
        ["plugins"] = new(CatDev, "工具插件", "插件目录", AnalysisTag.Ask, 2),
        ["chatgpt"] = new(CatDev, "ChatGPT 相关实验文件", "", AnalysisTag.Ask, 2),
        ["javadocs"] = new(CatDev, "Java 离线文档", "", AnalysisTag.Ask, 2),

        // ---- 应用与工具 ----
        ["wps"] = new(CatApp, "WPS Office", "WPS 程序目录", AnalysisTag.Program, 2),
        ["工具软件"] = new(CatApp, "便携工具", "图吧工具箱、Snipaste、ImgPack 等", AnalysisTag.Ask, 4),
        ["++"] = new(CatApp, "加速器 / 网络工具合集", "雷神加速器、Steam++、网易 UU 等", AnalysisTag.Program, 5),
        ["vpn"] = new(CatApp, "VPN / 代理工具", "Clash Verge 等", AnalysisTag.Program, 2),
        ["输入法"] = new(CatApp, "输入法", "搜狗输入法等", AnalysisTag.Program, 2),
        ["bilibili"] = new(CatApp, "哔哩哔哩客户端", "", AnalysisTag.Program, 2),
        ["音乐"] = new(CatApp, "网易云音乐", "音乐缓存与下载", AnalysisTag.Ask, 2),
        ["cloudmusic"] = new(CatApp, "网易云音乐数据", "", AnalysisTag.Ask, 2),
        ["连点器"] = new(CatApp, "连点器（鼠大侠）", "自动点击工具", AnalysisTag.Ask, 2),
    };

    public static AnalysisReport Build(TreeScan scan) => new Builder(scan).Run();

    private sealed class Builder
    {
        private readonly TreeScan _s;
        private readonly AnalysisReport _r = new();
        private readonly List<AnalysisRow> _rows = new();
        private readonly Dictionary<string, List<string>> _children = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<(string Path, string Stem)> _deltaSaved = new();
        private readonly string _driveOfRoot;

        private readonly string _profile;
        private readonly string _localApp;
        private readonly string _roamApp;
        private readonly string _commonData;
        private readonly string _myDocs;

        public Builder(TreeScan scan)
        {
            _s = scan;
            _profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd('\\');
            _localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData).TrimEnd('\\');
            _roamApp = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).TrimEnd('\\');
            _commonData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData).TrimEnd('\\');
            _myDocs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments).TrimEnd('\\');
            _driveOfRoot = scan.Drives.FirstOrDefault() ?? "C:";
        }

        public AnalysisReport Run()
        {
            BuildChildIndex();

            foreach (var drive in _s.Drives) _r.Drives.Add(drive);

            // 1) 目录归属行
            foreach (var drive in _s.Drives) BuildDriveRows(drive);

            // 2) 可见总量 + 兜底残差（低于阈值的小目录 / 展开目录里的直属文件）
            long visible = 0, visibleFiles = 0;
            foreach (var drive in _s.Drives)
            {
                var root = RootOf(drive);
                if (_children.TryGetValue(root, out var kids))
                    foreach (var k in kids) { var st = _s.Stat(k); visible += st.Bytes; visibleFiles += st.Files; }
                foreach (var rf in _s.RootFiles)
                {
                    if (!string.Equals(PathUtil.DriveOf(rf), drive, StringComparison.OrdinalIgnoreCase)) continue;
                    var st = _s.Stat(rf); visible += st.Bytes; visibleFiles += st.Files;
                }
            }

            long rowsBytes = _rows.Sum(x => x.Bytes);
            long rowsFiles = _rows.Sum(x => x.Files);
            long residual = visible - rowsBytes;
            if (residual > 0)
            {
                _rows.Add(new AnalysisRow
                {
                    Path = RootOf(_driveOfRoot),
                    DisplayPath = "（零散小文件汇总）",
                    Owner = "零散小文件与未展示目录",
                    Detail = "低于展示阈值的目录和文件合计（AppData 小项、用户文件夹小项、展开目录里的直属文件等）",
                    Category = CatOther,
                    Bytes = residual,
                    Files = Math.Max(0, visibleFiles - rowsFiles),
                    Tag = AnalysisTag.Ask,
                    IsFolder = true
                });
            }

            _r.VisibleBytes = visible;
            _r.TotalFiles = visibleFiles;
            _r.AllRows.AddRange(_rows);

            // 3) 分类汇总 + 分组
            foreach (var cat in CatOrder)
            {
                var rs = _rows.Where(x => x.Category == cat).ToList();
                if (rs.Count == 0) continue;
                long cb = rs.Sum(x => x.Bytes);
                _r.Categories.Add(new AnalysisCategory
                {
                    Name = cat,
                    ColorHex = CatColor[cat],
                    Bytes = cb,
                    Files = rs.Sum(x => x.Files),
                    RowCount = rs.Count,
                    Percent = visible > 0 ? cb * 100.0 / visible : 0
                });
            }
            _r.Categories.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            foreach (var c in _r.Categories)
            {
                var g = new InsightGroup { Name = c.Name, ColorHex = c.ColorHex };
                g.Rows.AddRange(_rows.Where(x => x.Category == c.Name).OrderByDescending(x => x.Bytes));
                _r.Groups.Add(g);
            }

            // 4) 各磁盘概览
            BuildDriveSummaries(visible);

            // 5) 重要文件 / 存档
            BuildImportant();

            // 6) 清理建议（只建议）
            BuildSuggestions();

            // 7) 结论摘要
            BuildSummary();
            return _r;
        }

        // ==================== 基础工具 ====================

        private static string RootOf(string drive) => drive.EndsWith("\\") ? drive : drive + "\\";

        private void BuildChildIndex()
        {
            foreach (var key in _s.Stats.Keys)
            {
                if (_s.RootFiles.Contains(key)) continue;
                string? parent;
                try { parent = Path.GetDirectoryName(key); } catch { parent = null; }
                if (parent == null) continue;
                if (!_children.TryGetValue(parent, out var list))
                {
                    list = new List<string>();
                    _children[parent] = list;
                }
                list.Add(key);
            }
        }

        private string Short(string path)
        {
            if (path.StartsWith(_profile, StringComparison.OrdinalIgnoreCase)) return "%USERPROFILE%" + path[_profile.Length..];
            if (path.StartsWith(_localApp, StringComparison.OrdinalIgnoreCase)) return "%LOCALAPPDATA%" + path[_localApp.Length..];
            if (path.StartsWith(_roamApp, StringComparison.OrdinalIgnoreCase)) return "%APPDATA%" + path[_roamApp.Length..];
            if (path.StartsWith(_commonData, StringComparison.OrdinalIgnoreCase)) return "%PROGRAMDATA%" + path[_commonData.Length..];
            return path;
        }

        private static string Compact(string p)
        {
            if (p.Length <= 54) return p;
            int cut = p.LastIndexOf('\\', p.Length - 44);
            return cut > 0 ? "…" + p[cut..] : "…" + p[^48..];
        }

        /// <summary>直属子目录摘要：名字 + 体积，按体积从大到小</summary>
        private string AutoDetail(string path, int n, Func<string, string>? label = null)
        {
            if (n <= 0 || !_children.TryGetValue(path, out var kids)) return "";
            var list = new List<(long Bytes, string Name)>();
            foreach (var k in kids)
            {
                var st = _s.Stat(k);
                if (st.Bytes <= 0) continue;
                string name;
                try { name = label != null ? label(k) : Path.GetFileName(k); } catch { name = k; }
                list.Add((st.Bytes, name));
            }
            if (list.Count == 0) return "";
            list.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            var parts = list.Take(n).Select(x => $"{x.Name} {Format.Size(x.Bytes)}").ToList();
            return string.Join(" · ", parts) + (list.Count > n ? " 等" : "");
        }

        private static string Compose(string desc, string auto)
        {
            if (string.IsNullOrWhiteSpace(auto)) return desc;
            if (string.IsNullOrWhiteSpace(desc)) return auto;
            return desc + "：" + auto;
        }

        private AnalysisRow? AddRow(string path, string cat, string owner, string desc, AnalysisTag tag,
            int autoN = 5, string? displayOverride = null)
        {
            var st = _s.Stat(path);
            if (st.Bytes <= 0) return null;
            return AddRowEx(path, displayOverride ?? Compact(Short(path)), cat, owner, Compose(desc, AutoDetail(path, autoN)),
                tag, st.Bytes, st.Files, st.NewestUtc);
        }

        private AnalysisRow AddRowEx(string path, string displayPath, string cat, string owner, string detail,
            AnalysisTag tag, long bytes, long files, DateTime newestUtc, bool isFolder = true)
        {
            var row = new AnalysisRow
            {
                Path = path,
                DisplayPath = displayPath,
                Owner = owner,
                Detail = detail,
                Category = cat,
                Bytes = bytes,
                Files = files,
                Newest = newestUtc,
                Tag = tag,
                IsFolder = isFolder
            };
            _rows.Add(row);
            return row;
        }

        // ==================== 磁盘顶层行 ====================

        private void BuildDriveRows(string drive)
        {
            var root = RootOf(drive);

            if (_children.TryGetValue(root, out var tops))
            {
                foreach (var top in tops.OrderByDescending(p => _s.Stat(p).Bytes))
                {
                    if (_s.Stat(top).Bytes <= 0) continue;
                    ExpandTop(drive, top);
                }
            }

            // 根目录散文件（pagefile.sys / hiberfil.sys / swapfile.sys 等）
            var rfs = _s.RootFiles
                .Where(f => string.Equals(PathUtil.DriveOf(f), drive, StringComparison.OrdinalIgnoreCase))
                .Select(f => (path: f, st: _s.Stat(f)))
                .Where(x => x.st.Bytes > 0)
                .OrderByDescending(x => x.st.Bytes).ToList();
            if (rfs.Count > 0)
            {
                long sum = rfs.Sum(x => x.st.Bytes);
                DateTime newest = rfs.Max(x => x.st.NewestUtc);
                var names = rfs.Take(6).Select(x =>
                {
                    var n = Path.GetFileName(x.path);
                    if (n.Equals("pagefile.sys", StringComparison.OrdinalIgnoreCase)) n = "pagefile.sys（虚拟内存）";
                    else if (n.Equals("hiberfil.sys", StringComparison.OrdinalIgnoreCase)) n = "hiberfil.sys（休眠）";
                    return $"{n} {Format.Size(x.st.Bytes)}";
                });
                AddRowEx(drive + "\\", $"{drive}\\ 根目录文件", CatSystem, "Windows 虚拟内存 / 休眠等根目录文件",
                    string.Join(" · ", names) + " —— 系统托管，不要手删", AnalysisTag.Keep, sum, rfs.Count, newest, isFolder: false);
            }
        }

        private void ExpandTop(string drive, string path)
        {
            var name = Path.GetFileName(path);
            var lower = name.ToLowerInvariant();

            switch (lower)
            {
                case "users":
                    ExpandUsers(path);
                    return;
                case "steam":
                    ExpandSteam(drive, path);
                    return;
                case "wegameapps":
                    ExpandWeGame(path);
                    return;
            }

            // 某个盘的 Program Files (x86) 里只有 WeGame 时单独标注为游戏平台
            if (lower == "program files (x86)" && _children.TryGetValue(path, out var kids86) && kids86.Count == 1)
            {
                var only = Path.GetFileName(kids86[0]).ToLowerInvariant();
                if (only.Contains("wegame"))
                {
                    AddRow(path, CatGame, "WeGame 客户端", "腾讯 WeGame 平台的客户端程序", AnalysisTag.Program, 3);
                    return;
                }
            }

            if (DriveRules.TryGetValue(lower, out var rule))
            {
                AddRow(path, rule.Cat, rule.Owner, rule.Desc, rule.Tag, rule.AutoN);
                return;
            }

            var st = _s.Stat(path);
            if (st.Bytes >= UnknownTopThreshold)
                AddRow(path, CatOther, $"{name}（未识别目录）", "不在规则库中，建议打开确认用途后再决定去留", AnalysisTag.Ask, 4);
        }

        // ==================== Users ====================

        private void ExpandUsers(string usersPath)
        {
            if (!_children.TryGetValue(usersPath, out var profiles)) return;
            foreach (var prof in profiles.OrderByDescending(p => _s.Stat(p).Bytes))
            {
                var st = _s.Stat(prof);
                if (st.Bytes <= 0) continue;
                if (string.Equals(prof, _profile, StringComparison.OrdinalIgnoreCase))
                    ExpandProfile(prof);
                else
                    AddRowEx(prof, $"C:\\Users\\{Path.GetFileName(prof)}", CatSystem, "其他用户账户 / 公共目录",
                        "其他用户的配置或公共文件，一般无需处理", AnalysisTag.Keep, st.Bytes, st.Files, st.NewestUtc);
            }
        }

        private void ExpandProfile(string prof)
        {
            // ---- AppData：Local / Roaming / LocalLow ----
            var appData = Path.Combine(prof, "AppData");
            foreach (var kind in new[] { "Local", "Roaming", "LocalLow" })
            {
                var kdir = Path.Combine(appData, kind);
                if (!_children.TryGetValue(kdir, out var items)) continue;
                foreach (var item in items)
                {
                    var st = _s.Stat(item);
                    if (st.Bytes < AppDataThreshold) continue;
                    var name = Path.GetFileName(item);
                    var spec = AppDataRule(kind, name, item, st);
                    AddRow(item, spec.Cat, spec.Owner, spec.Desc, spec.Tag, spec.AutoN);
                }
            }

            // ---- 用户目录下的普通文件夹 ----
            if (_children.TryGetValue(prof, out var kids))
            {
                foreach (var k in kids)
                {
                    var name = Path.GetFileName(k);
                    if (name.Equals("AppData", StringComparison.OrdinalIgnoreCase)) continue;
                    var st = _s.Stat(k);
                    if (st.Bytes < ProfileThreshold) continue;
                    var spec = ProfileRule(name);
                    AddRow(k, spec.Cat, spec.Owner, spec.Desc, spec.Tag, spec.AutoN);
                }
            }
        }

        private Rule AppDataRule(string kind, string name, string path, DirStat st)
        {
            var lower = name.ToLowerInvariant();

            if (kind == "LocalLow")
            {
                if (lower == "nvidia") return new(CatSystem, "NVIDIA 驱动数据", "驱动日志与缓存", AnalysisTag.Ask, 2);
                if (lower == "sogouys") return new(CatApp, "搜狗输入法数据", "输入法皮肤与词库缓存", AnalysisTag.Ask, 2);
                if (lower == "webviewdata") return new(CatSystem, "WebView 运行时数据", "", AnalysisTag.Ask, 2);
                return new(CatGame, $"{name}（单机游戏本地数据）", "许多单机游戏把存档与配置放在这里", AnalysisTag.Data, 3);
            }

            switch (lower)
            {
                case "temp":
                    {
                        int vsN = 0; long vsB = 0;
                        if (_children.TryGetValue(path, out var tk))
                        {
                            foreach (var d in tk)
                            {
                                try
                                {
                                    if (File.Exists(Path.Combine(d, "InstallCleanup.exe")))
                                    {
                                        vsN++; vsB += _s.Stat(d).Bytes;
                                    }
                                }
                                catch { }
                            }
                        }
                        var desc = vsN > 0
                            ? $"程序运行留下的临时文件（其中 Visual Studio Installer 残留 {vsN} 个目录 ≈ {Format.Size(vsB)}）"
                            : "程序运行留下的临时文件，绝大多数已经没用了";
                        return new(CatSystem, "临时文件（各程序共用）", desc, AnalysisTag.Cache, 3);
                    }
                case "tencent":
                    return new(CatSocial, "微信 / WeGame 等腾讯应用数据", "xwechat（微信客户端数据）、WeGame 等", AnalysisTag.Data, 4);
                case "qq":
                    return new(CatSocial, "QQ 配置与缓存", "QQ NT 的配置与运行缓存", AnalysisTag.Data, 3);
                case "qqex":
                    return new(CatSocial, "QQ 扩展组件（QQEX）", "QQ 的附加组件数据", AnalysisTag.Data, 3);
                case "dingtalk":
                    return new(CatSocial, "钉钉", "钉钉客户端数据与缓存", AnalysisTag.Ask, 3);
                case "dingtalk_133":
                    return new(CatSocial, "钉钉（旧版运行数据）", "旧版本钉钉的目录，若已升级可清", AnalysisTag.Ask, 2);
                case "jetbrains":
                    return new(CatDev, "IntelliJ IDEA 系列", "索引、缓存与插件；清理请用 IDE 内的 Invalidate Caches", AnalysisTag.Ask, 3);
                case "openai":
                    return new(CatDev, "OpenAI Codex", "Codex 程序本体、运行时与缓存", AnalysisTag.Ask, 3);
                case "quickwork":
                    return new(CatDev, "QuickWork Agent", "AI 代理工具及其运行时", AnalysisTag.Ask, 3);
                case "npm":
                    return new(CatDev, "npm 缓存", "全局包与缓存，重装时自动重新下载", AnalysisTag.Cache, 2);
                case "uv":
                    return new(CatDev, "uv（Python）缓存", "包缓存，重装时自动重新下载", AnalysisTag.Cache, 2);
                case "pip":
                    return new(CatDev, "pip 缓存", "Python 包缓存", AnalysisTag.Cache, 2);
                case "nuget":
                    return new(CatDev, "NuGet 包缓存", ".NET 包缓存", AnalysisTag.Cache, 2);
                case "code":
                    return new(CatDev, "VS Code 用户数据", "扩展与工作区数据", AnalysisTag.Ask, 2);
                case ".minecraft":
                    return new(CatGame, "Minecraft 启动器缓存 / 运行时", "启动器缓存与 Java 运行时", AnalysisTag.Data, 3);
                case "steam":
                    return new(CatGame, "Steam 客户端缓存", "htmlcache 等内置浏览器缓存", AnalysisTag.Cache, 3);
                case "mihoyo":
                    return new(CatGame, "米哈游启动器 / HYP 数据", "启动器配置与缓存（游戏存档在服务器端）", AnalysisTag.Data, 2);
                case "lwjgl3ify":
                    return new(CatGame, "Minecraft Java 版运行组件", "", AnalysisTag.Data, 2);
                case "wand":
                    return new(CatGame, "WeMod 游戏修改器", "WeMod（Wand.exe）程序与安装包", AnalysisTag.Ask, 3);
                case "wemod":
                    return new(CatGame, "WeMod 游戏修改器数据", "WeMod 的配置与缓存", AnalysisTag.Ask, 2);
                case "shudaxia":
                    return new(CatApp, "鼠大侠连点器数据", "", AnalysisTag.Ask, 2);
                case "hmcl":
                case ".hmcl":
                    return new(CatGame, "HMCL 启动器数据", "HMCL 的配置、日志与依赖", AnalysisTag.Data, 3);
                case "godot":
                    return new(CatDev, "Godot 引擎数据", "", AnalysisTag.Ask, 2);
                case "package cache":
                    return new(CatSystem, "程序安装包缓存（Package Cache）", "Visual Studio 等安装器的缓存，删了可能影响修复安装", AnalysisTag.Ask, 3);
                case "comms":
                    return new(CatSystem, "Windows 通信数据（Unistore）", "", AnalysisTag.Ask, 2);
                case ".i18nupdatemod":
                    return new(CatGame, "Minecraft 汉化更新模组缓存", "", AnalysisTag.Ask, 2);
                case "dd-doc":
                    return new(CatApp, "钉钉文档（dd-doc）", "", AnalysisTag.Ask, 2);
                case "netease":
                case "neteaseneo":
                    return new(CatApp, "网易系应用数据", "UU 加速器等网易应用", AnalysisTag.Ask, 2);
                case "microsoft":
                    return new(CatSystem, "Edge / Office / Visual Studio / OneDrive 数据", "浏览器配置与缓存、Office 与 VS 组件、OneDrive", AnalysisTag.Data, 4);
                case "packages":
                    return new(CatSystem, "UWP / 应用商店数据", "系统应用与商店应用的本地数据", AnalysisTag.Ask, 3);
                case "crashdumps":
                    return new(CatSystem, "程序崩溃转储", "程序崩溃时生成的 dump 文件", AnalysisTag.Cache, 2);
                case "b1":
                    return new(CatSystem, "D3D 驱动字节码缓存", "残留的 Direct3D 着色器缓存，可重建", AnalysisTag.Cache, 2);
                case "nvidia":
                case "nvidia corporation":
                    return new(CatSystem, "NVIDIA 驱动数据 / 着色器缓存", "DXCache 等着色器缓存，驱动会自动重建", AnalysisTag.Cache, 3);
                case "quarkclouddrive":
                    return new(CatApp, "夸克网盘客户端", "客户端程序、更新包与缓存", AnalysisTag.Ask, 3);
                case "quarkclouddrivemini":
                    return new(CatApp, "夸克网盘组件（Mini）", "组件与安装包", AnalysisTag.Ask, 2);
                case "quarkclouddriveupdater":
                    return new(CatApp, "夸克网盘更新器", "更新程序", AnalysisTag.Ask, 2);
                case "baidunetdisk":
                    return new(CatApp, "百度网盘客户端", "配置、缓存与更新程序", AnalysisTag.Ask, 3);
                case "thunder":
                    return new(CatApp, "迅雷客户端数据", "", AnalysisTag.Ask, 2);
                case "thunder network":
                case "kingsoft":
                    return new(CatApp, "WPS / 金山办公数据", "WPS 组件与缓存", AnalysisTag.Ask, 2);
                case "todesk":
                    return new(CatApp, "ToDesk 远程控制", "配置、日志与安装包", AnalysisTag.Ask, 3);
                case "dreamina-desktop":
                    return new(CatApp, "即梦 AI 桌面端", "客户端资源与缓存", AnalysisTag.Ask, 2);
                case "bilibili":
                    return new(CatApp, "哔哩哔哩客户端", "网页缓存与资源", AnalysisTag.Cache, 3);
                case "dfaibox":
                    return new(CatApp, "三角洲 AI 盒子（dfAiBox）", "日志等运行数据", AnalysisTag.Cache, 2);
                case "leigod":
                    return new(CatApp, "雷神加速器", "配置与缓存", AnalysisTag.Ask, 2);
                case "io.github.clash-verge-rev.clash-verge-rev":
                    return new(CatApp, "Clash Verge", "配置、日志与 WebView 缓存", AnalysisTag.Ask, 2);
                case "lenovo":
                    return new(CatSystem, "联想电脑管家 / LegionZone", "驱动与管家数据", AnalysisTag.Ask, 2);
                case "programs":
                    return new(CatApp, "免安装 / 便携程序", "安装在用户目录下的程序本体", AnalysisTag.Ask, 3);
                case "webviewdata":
                    return new(CatSystem, "WebView2 数据", "", AnalysisTag.Ask, 2);
                case "sogouys":
                    return new(CatApp, "搜狗输入法数据", "", AnalysisTag.Ask, 2);
                case "easyanticheat":
                    return new(CatGame, "EasyAntiCheat 反作弊", "游戏反作弊组件", AnalysisTag.Ask, 2);
                default:
                    return new(CatOther, $"{name}（应用数据）", "未匹配到已知程序，建议自行打开确认", AnalysisTag.Ask, 3);
            }
        }

        private static Rule ProfileRule(string name)
        {
            var lower = name.ToLowerInvariant();
            switch (lower)
            {
                case "documents":
                    return new(CatStudy, "文档与游戏存档（Documents）", "My Games 等游戏存档与个人文档", AnalysisTag.Data, 5);
                case "desktop":
                    return new(CatStudy, "桌面", "桌面上的文件与文件夹", AnalysisTag.Data, 5);
                case "downloads":
                    return new(CatStudy, "下载文件夹", "浏览器与聊天软件下载的文件", AnalysisTag.Data, 5);
                case "videos":
                    return new(CatStudy, "视频", "", AnalysisTag.Data, 3);
                case "pictures":
                    return new(CatStudy, "图片", "", AnalysisTag.Data, 3);
                case "music":
                    return new(CatStudy, "音乐", "", AnalysisTag.Data, 3);
                case "saved games":
                    return new(CatStudy, "游戏存档（Saved Games）", "部分单机游戏把存档放在这里", AnalysisTag.Data, 3);
                case "workbuddy":
                    return new(CatStudy, "WorkBuddy 工作区（个人项目）", "工作区文件、笔记与生成物", AnalysisTag.Data, 5);
                case "onedrive":
                    return new(CatApp, "OneDrive 同步目录", "", AnalysisTag.Data, 2);
                case "wps cloud files":
                    return new(CatApp, "WPS 云文档缓存", "", AnalysisTag.Ask, 2);
                case "ideaprojects":
                    return new(CatDev, "IDEA 项目源码", "", AnalysisTag.Data, 3);
                case "source":
                    return new(CatDev, "源代码目录", "", AnalysisTag.Data, 3);
                case ".workbuddy":
                    return new(CatDev, "WorkBuddy 客户端数据", "内置运行时、插件、项目会话、日志与配置", AnalysisTag.Data, 5);
                case ".cache":
                    return new(CatDev, "AI / 开发运行时缓存", "可重新拉取的运行时与包缓存", AnalysisTag.Cache, 3);
                case ".qoder-cn":
                    return new(CatDev, "Qoder CN IDE", "IDE 程序与共享组件", AnalysisTag.Ask, 3);
                case ".dsh":
                    return new(CatDev, "DSH 终端 / Agent 工具", "profiles 与运行时", AnalysisTag.Ask, 3);
                case ".nuget":
                    return new(CatDev, ".NET NuGet 包缓存", "还原项目时自动重新下载", AnalysisTag.Cache, 2);
                case ".vscode":
                    return new(CatDev, "VS Code 用户数据", "扩展与配置", AnalysisTag.Ask, 2);
            }
            if (Lower(name).StartsWith("."))
                return new(CatDev, $"{name}（开发 / AI 工具数据）", "开发、命令行或 AI 工具的数据与缓存", AnalysisTag.Ask, 2);
            return new(CatOther, $"{name}（用户文件夹）", "未匹配到已知用途，建议自行确认", AnalysisTag.Ask, 3);
        }

        private static string Lower(string s) => s.ToLowerInvariant();

        // ==================== Steam / WeGame ====================

        private void ExpandSteam(string drive, string steam)
        {
            var steamapps = Path.Combine(steam, "steamapps");
            var common = Path.Combine(steamapps, "common");
            var workshop = Path.Combine(steamapps, "workshop");
            long total = _s.Stat(steam).Bytes;
            long commonB = _s.Stat(common).Bytes;
            long wsB = _s.Stat(workshop).Bytes;

            if (commonB > 0)
                AddRow(common, CatGame, "Steam 游戏本体", "已安装的 Steam 游戏（common 目录）", AnalysisTag.Program, 8);

            if (wsB > 0)
            {
                var detail = WorkshopDetail(Path.Combine(workshop, "content"), steamapps);
                var ws = _s.Stat(workshop);
                AddRowEx(workshop, Compact(Short(workshop)), CatGame, "Steam 创意工坊（已订阅内容）",
                    Compose("已订阅的工坊内容，在 Steam 里取消订阅会删除", detail), AnalysisTag.Ask, wsB, ws.Files, ws.NewestUtc);
            }

            long rest = total - commonB - wsB;
            if (rest > 0)
            {
                var st = _s.Stat(steam);
                var detail = AutoDetailExcept(steam, 6, "steamapps");
                AddRowEx(steam, steam + "（客户端与配置）", CatGame, "Steam 客户端与配置",
                    Compose("客户端程序、内置浏览器缓存、云存档与成就（userdata）等", detail),
                    AnalysisTag.Program, rest, Math.Max(0, st.Files - _s.Stat(common).Files - _s.Stat(workshop).Files), st.NewestUtc);
            }
        }

        private string AutoDetailExcept(string path, int n, params string[] exclude)
        {
            if (!_children.TryGetValue(path, out var kids)) return "";
            var list = kids.Where(k => !exclude.Contains(Path.GetFileName(k), StringComparer.OrdinalIgnoreCase))
                .Select(k => (st: _s.Stat(k), name: Path.GetFileName(k)))
                .Where(x => x.st.Bytes > 0)
                .OrderByDescending(x => x.st.Bytes).Take(n)
                .Select(x => $"{x.name} {Format.Size(x.st.Bytes)}").ToList();
            return string.Join(" · ", list);
        }

        private string WorkshopDetail(string contentDir, string steamappsDir)
        {
            if (!_children.TryGetValue(contentDir, out var apps)) return "";
            var parts = new List<(long Bytes, string Text)>();
            foreach (var app in apps)
            {
                var id = Path.GetFileName(app);
                var name = WorkshopAppName(id, steamappsDir);
                var st = _s.Stat(app);
                if (st.Bytes > 0) parts.Add((st.Bytes, $"{name} {Format.Size(st.Bytes)}"));
            }
            parts.Sort((a, b) => b.Bytes.CompareTo(a.Bytes));
            return string.Join(" · ", parts.Take(4).Select(x => x.Text)) + (parts.Count > 4 ? " 等" : "");
        }

        private static string WorkshopAppName(string appId, string steamappsDir)
        {
            var known = appId switch
            {
                "431960" => "Wallpaper Engine 订阅",
                "1281930" => "tModLoader 工坊模组",
                "105600" => "Terraria 工坊",
                _ => ""
            };
            if (known.Length > 0) return known;
            try
            {
                var acf = Path.Combine(steamappsDir, $"appmanifest_{appId}.acf");
                if (File.Exists(acf))
                {
                    var m = Regex.Match(File.ReadAllText(acf), "\"name\"\\s+\"([^\"]+)\"");
                    if (m.Success) return m.Groups[1].Value;
                }
            }
            catch { }
            return $"工坊内容（{appId}）";
        }

        private void ExpandWeGame(string path)
        {
            var rule = DriveRules.GetValueOrDefault("wegameapps");
            long savedSum = 0;
            var rail = Path.Combine(path, "rail_apps");

            if (_children.TryGetValue(rail, out var apps))
            {
                foreach (var app in apps)
                {
                    var appName = Path.GetFileName(app);
                    var stem = appName;
                    int paren = appName.IndexOf('(');
                    if (paren > 0) stem = appName[..paren];
                    var saved = Path.Combine(app, stem, "Saved");
                    if (!_s.TryStat(saved, out var st) || st.Bytes <= 0) continue;
                    savedSum += st.Bytes;
                    _deltaSaved.Add((saved, stem));
                    AddRow(saved, CatGame, $"{stem} · 运行数据（缓存 / 日志）", "PSOCache 等着色器缓存、日志与崩溃转储", AnalysisTag.Cache, 4);
                }
            }

            var total = _s.Stat(path);
            long bytes = total.Bytes - savedSum;
            if (bytes >= 0)
            {
                AddRowEx(path, path + "（游戏本体）", CatGame, "WeGame（腾讯游戏平台）",
                    "WeGame 游戏库（三角洲行动等）；运行数据 / 缓存已单独列在下一行",
                    AnalysisTag.Program, Math.Max(0, bytes), total.Files, total.NewestUtc);
            }
        }

        // ==================== 磁盘概览 ====================

        private void BuildDriveSummaries(long visibleTotal)
        {
            foreach (var drive in _s.Drives)
            {
                var root = RootOf(drive);
                long vis = 0;
                if (_children.TryGetValue(root, out var kids))
                    foreach (var k in kids) vis += _s.Stat(k).Bytes;
                foreach (var rf in _s.RootFiles)
                    if (string.Equals(PathUtil.DriveOf(rf), drive, StringComparison.OrdinalIgnoreCase))
                        vis += _s.Stat(rf).Bytes;

                long total = 0, used = 0;
                try
                {
                    var di = new DriveInfo(drive);
                    if (di.IsReady)
                    {
                        total = di.TotalSize;
                        used = di.TotalSize - di.TotalFreeSpace;
                    }
                }
                catch { }

                _r.DriveSummaries.Add(new DriveSummary
                {
                    Root = drive,
                    TotalBytes = total,
                    UsedBytes = used,
                    VisibleBytes = vis
                });
                _r.DriveUsedBytes += used;
                _r.DriveTotalBytes += total;
            }
        }

        // ==================== 重要文件 / 存档 ====================

        private readonly HashSet<string> _importantPaths = new(StringComparer.OrdinalIgnoreCase);

        private void BuildImportant()
        {
            // ---- 泰拉瑞亚 ----
            foreach (var terr in _s.TerrariaRoots.OrderByDescending(p => _s.Stat(p).Bytes))
            {
                if (_s.Stat(terr).Bytes <= 0) continue;
                _r.Important.Add(BuildTerrariaItem(terr));
                _importantPaths.Add(terr);
            }

            // ---- Minecraft ----
            int mcWorlds = 0;
            foreach (var saves in _s.SavesDirs.OrderByDescending(p => _s.Stat(p).Bytes))
            {
                var worlds = new List<(string dir, string name, DirStat st)>();
                try
                {
                    foreach (var w in Directory.GetDirectories(saves))
                    {
                        if (!File.Exists(Path.Combine(w, "level.dat"))) continue;
                        worlds.Add((w, Path.GetFileName(w), _s.Stat(w)));
                    }
                }
                catch { }
                if (worlds.Count == 0) continue;
                worlds.Sort((a, b) => b.st.Bytes.CompareTo(a.st.Bytes));
                mcWorlds += worlds.Count;

                var pack = Path.GetFileName(Path.GetDirectoryName(saves)) ?? "";
                var lines = worlds.Take(10).Select(w =>
                {
                    var date = w.st.NewestUtc == default ? "" : $"（{w.st.NewestUtc.ToLocalTime():yyyy-MM-dd}）";
                    return $"「{w.name}」{Format.Size(w.st.Bytes)}{date}";
                }).ToList();
                if (worlds.Count > 10) lines.Add($"… 另有 {worlds.Count - 10} 个世界");
                lines.Add("核心文件是每个世界文件夹里的 level.dat；备份整个世界文件夹即可");

                _r.Important.Add(new ImportantItem
                {
                    Kind = "游戏存档",
                    Title = $"Minecraft 存档 · {pack}（{worlds.Count} 个世界）",
                    Path = saves,
                    Detail = string.Join("\n", lines),
                    Bytes = worlds.Sum(w => w.st.Bytes),
                    Files = worlds.Sum(w => w.st.Files)
                });
            }

            // ---- 其他游戏存档：Documents\My Games 的非 Terraria 子目录 ----
            var docs = _myDocs;
            var myGames = Path.Combine(docs, "My Games");
            if (_children.TryGetValue(myGames, out var mgKids))
            {
                var others = mgKids.Where(k => !_s.TerrariaRoots.Contains(k) && _s.Stat(k).Bytes >= 512 * 1024)
                    .OrderByDescending(k => _s.Stat(k).Bytes).ToList();
                if (others.Count > 0)
                {
                    var st = _s.Stat(myGames);
                    AddImportant("游戏存档", "其他游戏存档（Documents\\My Games）", myGames,
                        string.Join(" · ", others.Take(8).Select(k => $"{Path.GetFileName(k)} {Format.Size(_s.Stat(k).Bytes)}")) +
                        " —— 各单机游戏的本地存档 / 配置", st.Bytes, st.Files);
                }
            }

            // Saved Games
            var savedGames = Path.Combine(_profile, "Saved Games");
            if (_s.Stat(savedGames).Bytes > 0)
            {
                var st = _s.Stat(savedGames);
                AddImportant("游戏存档", "Saved Games（部分单机游戏的存档）", savedGames,
                    AutoDetail(savedGames, 6), st.Bytes, st.Files);
            }

            // Steam userdata
            foreach (var ud in _s.SteamUserdataDirs.OrderByDescending(p => _s.Stat(p).Bytes))
            {
                if (_s.Stat(ud).Bytes <= 0) continue;
                var st = _s.Stat(ud);
                int accounts = 0;
                try { accounts = Directory.GetDirectories(ud).Length; } catch { }
                AddImportant("游戏存档", "Steam 云存档 / 成就 / 用户数据", ud,
                    $"{accounts} 个账号目录，包含支持 Steam 云的游戏存档、成就与本机配置", st.Bytes, st.Files);
            }

            // ---- 个人文件夹 ----
            var desktop = Path.Combine(_profile, "Desktop");
            if (_s.Stat(desktop).Bytes > 0) AddPersonalItem("桌面", desktop);
            var downloads = Path.Combine(_profile, "Downloads");
            if (_s.Stat(downloads).Bytes > 0) AddPersonalItem("下载文件夹", downloads);
            if (_s.Stat(docs).Bytes > 0) AddPersonalItem("文档（Documents）", docs);
            var workBuddy = Path.Combine(_profile, "WorkBuddy");
            if (_s.Stat(workBuddy).Bytes > 0) AddPersonalItem("WorkBuddy 工作区（个人项目与资料）", workBuddy);

            // ---- 目录归属中标为"数据·保留"的学习 / 收藏目录（排除个人文件夹下的，避免重复） ----
            foreach (var row in _rows.Where(x => x.Tag == AnalysisTag.Data &&
                         ((x.Category == CatStudy && x.Bytes >= 256 * 1024) || (x.Category == CatPic && x.Bytes >= CItemThreshold)))
                     .OrderByDescending(x => x.Bytes))
            {
                if (_importantPaths.Contains(row.Path)) continue;
                if (row.Path.StartsWith(_profile, StringComparison.OrdinalIgnoreCase)) continue;
                if (row.Path.StartsWith(docs, StringComparison.OrdinalIgnoreCase)) continue;
                if (_importantPaths.Add(row.Path))
                {
                    _r.Important.Add(new ImportantItem
                    {
                        Kind = row.Category == CatPic ? "个人收藏" : "个人文件",
                        Title = $"{row.Owner}（{row.DisplayPath}）",
                        Path = row.Path,
                        Detail = row.Detail,
                        Bytes = row.Bytes,
                        Files = row.Files
                    });
                }
            }
        }

        private void AddImportant(string kind, string title, string path, string detail, long bytes, long files)
        {
            if (!_importantPaths.Add(path)) return;
            _r.Important.Add(new ImportantItem
            {
                Kind = kind, Title = title, Path = path, Detail = detail, Bytes = bytes, Files = files
            });
        }

        private void AddPersonalItem(string title, string path)
        {
            var st = _s.Stat(path);
            if (st.Bytes <= 0) return;
            var detail = AutoDetail(path, 6);
            AddImportant("个人文件", title, path, string.IsNullOrEmpty(detail) ? "个人文件与文件夹" : detail, st.Bytes, st.Files);
        }

        private ImportantItem BuildTerrariaItem(string root)
        {
            var st = _s.Stat(root);
            var lines = new List<string>();

            var wDir = Path.Combine(root, "Worlds");
            var pDir = Path.Combine(root, "Players");
            var vw = ListNames(wDir, "*.wld");
            var vp = ListNames(pDir, "*.plr");
            lines.Add($"原版：世界 {vw.Count} 个 · 角色 {vp.Count} 个");
            if (vw.Count > 0) lines.Add("原版世界：" + string.Join("、", vw.Select(n => Path.GetFileNameWithoutExtension(n))));

            var tm = Path.Combine(root, "tModLoader");
            var tst = _s.Stat(tm);
            if (tst.Bytes > 0)
            {
                var tw = ListNames(Path.Combine(tm, "Worlds"), "*.wld");
                var tp = ListNames(Path.Combine(tm, "Players"), "*.plr");
                var modsDir = Path.Combine(tm, "Mods");
                long modsB = _s.Stat(modsDir).Bytes;
                var tmods = ListNames(modsDir, "*.tmod");
                lines.Add($"tModLoader：世界 {tw.Count} 个 · 角色 {tp.Count} 个 · 模组 {tmods.Count} 个（{Format.Size(modsB)}）");
                if (tw.Count > 0) lines.Add("tModLoader 世界：" + string.Join("、", tw.Select(n => Path.GetFileNameWithoutExtension(n))));
            }
            lines.Add("备份：把整个 Terraria 文件夹压缩即可（只需存档可排除 tModLoader\\Mods）；带 .bak 的是游戏自动备份");

            return new ImportantItem
            {
                Kind = "游戏存档",
                Title = "泰拉瑞亚存档（原版 + tModLoader）",
                Path = root,
                Detail = string.Join("\n", lines),
                Bytes = st.Bytes,
                Files = st.Files
            };
        }

        private static List<string> ListNames(string dir, string pattern)
        {
            try
            {
                if (!Directory.Exists(dir)) return new List<string>();
                return Directory.GetFiles(dir, pattern).Select(Path.GetFileName).Where(n => n != null).Select(n => n!).OrderBy(n => n).ToList();
            }
            catch { return new List<string>(); }
        }

        // ==================== 清理建议（仅建议，不删除） ====================

        private long S(string path) => _s.Stat(path).Bytes;

        private static long FileLen(string path)
        {
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; }
        }

        private void BuildSuggestions()
        {
            int aCode = 0, bCode = 0;

            void AddA(string full, string owner, string reason, long bytes, string? display = null)
            {
                if (bytes <= 0) return;
                aCode++;
                _r.Suggestions.Add(new CleanupSuggestion
                {
                    Code = "A" + aCode, Tier = "A", Path = display ?? Short(full), FullPath = full,
                    Owner = owner, Reason = reason, Bytes = bytes, Files = _s.Stat(full).Files
                });
                _r.TierABytes += bytes;
            }

            void AddB(string display, string full, string owner, string reason, long bytes)
            {
                if (bytes <= 0) return;
                bCode++;
                _r.Suggestions.Add(new CleanupSuggestion
                {
                    Code = "B" + bCode, Tier = "B", Path = display, FullPath = full,
                    Owner = owner, Reason = reason, Bytes = bytes
                });
                _r.TierBBytes += bytes;
            }

            // ---------- A 类：缓存 / 临时（自动重建） ----------
            var temp = Path.Combine(_localApp, "Temp");
            if (S(temp) > 0)
            {
                int vsN = 0; long vsB = 0;
                if (_children.TryGetValue(temp, out var tk))
                {
                    foreach (var d in tk)
                    {
                        try
                        {
                            if (File.Exists(Path.Combine(d, "InstallCleanup.exe")))
                            {
                                vsN++; vsB += _s.Stat(d).Bytes;
                            }
                        }
                        catch { }
                    }
                }
                AddA(temp, "临时文件（各程序）",
                    vsN > 0
                        ? $"其中 Visual Studio Installer 残留 {vsN} 个目录 ≈ {Format.Size(vsB)}，其余为各程序临时文件；被占用的会跳过"
                        : "各程序运行留下的临时文件；被占用的会跳过", S(temp));
            }

            foreach (var d in _s.Drives)
            {
                var vr = Path.Combine(RootOf(d), "VRChatCache");
                if (S(vr) > 0)
                    AddA(vr, "VRChat 客户端缓存", "场景 / 模型 / 纹理缓存，进游戏后按需重新下载", S(vr));

                var dop = Path.Combine(RootOf(d), "DeliveryOptimization");
                if (S(dop) > 0)
                    AddA(dop, "Windows 更新分发缓存", "系统更新下载缓存，可安全清理", S(dop));
            }

            foreach (var (saved, stem) in _deltaSaved)
            {
                long b = S(Path.Combine(saved, "PSOCache")) + S(Path.Combine(saved, "Logs")) + S(Path.Combine(saved, "Crashes"));
                if (b > 0)
                {
                    var parts = new List<string>();
                    if (S(Path.Combine(saved, "PSOCache")) > 0) parts.Add("PSO 着色器缓存（进游戏自动重建）");
                    if (S(Path.Combine(saved, "Logs")) > 0) parts.Add("日志");
                    if (S(Path.Combine(saved, "Crashes")) > 0) parts.Add("崩溃转储");
                    _r.Suggestions.Add(new CleanupSuggestion
                    {
                        Code = "A" + (++aCode), Tier = "A", Path = Short(saved) + "\\{PSOCache, Logs, Crashes}",
                        FullPath = saved, Owner = $"{stem} 运行缓存", Reason = string.Join(" + ", parts),
                        Bytes = b, Files = _s.Stat(saved).Files
                    });
                    _r.TierABytes += b;
                }
            }

            var codexRt = Path.Combine(_profile, ".cache", "codex-runtimes");
            if (S(codexRt) > 0) AddA(codexRt, "Codex AI 运行时缓存", "可重新拉取的运行时缓存", S(codexRt));

            var dx = Path.Combine(_localApp, "NVIDIA", "DXCache");
            if (S(dx) > 0) AddA(dx, "NVIDIA 着色器缓存", "DirectX 着色器缓存，驱动自动重建", S(dx));

            var htmlCache = Path.Combine(_localApp, "Steam", "htmlcache");
            if (S(htmlCache) > 0) AddA(htmlCache, "Steam 内嵌浏览器缓存", "自动重建", S(htmlCache));

            var b1 = Path.Combine(_localApp, "b1", "Saved");
            if (S(b1) > 0) AddA(b1, "D3D 驱动字节码缓存", "残留的 Direct3D 着色器缓存", S(b1));

            var bili = Path.Combine(_roamApp, "bilibili", "Cache");
            if (S(bili) > 0) AddA(bili, "哔哩哔哩网页缓存", "客户端网页缓存", S(bili));

            var crash = Path.Combine(_localApp, "CrashDumps");
            var aiBoxLog = Path.Combine(_roamApp, "dfAiBox", "log");
            if (S(crash) + S(aiBoxLog) > 0)
            {
                var full = S(crash) > 0 ? crash : aiBoxLog;
                AddA(full, "崩溃转储 / 应用日志", "程序崩溃转储与三角洲 AI 盒子日志", S(crash) + S(aiBoxLog),
                    Short(crash) + (S(aiBoxLog) > 0 ? " + " + Short(aiBoxLog) : ""));
            }

            var pkgDirs = new[]
            {
                Path.Combine(_roamApp, "npm"), Path.Combine(_roamApp, "uv"),
                Path.Combine(_localApp, "pip"), Path.Combine(_localApp, "NuGet")
            };
            var pkgs = pkgDirs.Where(p => S(p) > 0).ToList();
            if (pkgs.Count > 0)
                AddA(pkgs[0], "包管理器缓存（npm / uv / pip / NuGet）", "重装依赖时会自动重新下载",
                    pkgs.Sum(p => S(p)), string.Join(" + ", pkgs.Select(Short)));

            // ---------- B 类：旧安装包 / 旧版本目录 ----------
            foreach (var d in _s.Drives)
            {
                var root = RootOf(d);

                var wbVersions = Path.Combine(root, "ai", "WorkBuddy", "versions");
                if (S(wbVersions) > 0)
                    AddB(Short(wbVersions), wbVersions, "WorkBuddy 安装目录里的旧版本",
                        "保留当前正在使用的版本后，其余旧版本可删（建议先退出 WorkBuddy）", S(wbVersions));

                var ideaDir = Path.Combine(root, "Idea");
                if (Directory.Exists(ideaDir))
                {
                    long exeB = 0; var exes = new List<string>();
                    try
                    {
                        foreach (var f in Directory.GetFiles(ideaDir, "idea-*.exe"))
                        {
                            exes.Add(Path.GetFileName(f)); exeB += FileLen(f);
                        }
                    }
                    catch { }
                    if (exeB > 0)
                        AddB(string.Join(" + ", exes.Select(n => Path.Combine(ideaDir, n))), ideaDir, "IntelliJ IDEA 安装包",
                            "IDEA 已安装好，安装包可删", exeB);
                }

                var quark = Path.Combine(root, "网盘", "QuarkCloudDrive");
                if (Directory.Exists(quark))
                {
                    var vers = GetVersionDirs(quark);
                    if (vers.Count >= 2)
                    {
                        var newest = vers[0];
                        var oldOnes = vers.Skip(1).ToList();
                        long oldB = oldOnes.Sum(v => S(v.path));
                        AddB(string.Join(" + ", oldOnes.Select(v => Short(v.path))), quark, "夸克网盘旧版本目录",
                            $"只保留最新版 {newest.ver}，其余 {oldOnes.Count} 个旧版本目录可删（删前先退出夸克）", oldB);
                    }
                }

                var mihoyo = Path.Combine(root, "米游", "miHoYo Launcher");
                if (Directory.Exists(mihoyo))
                {
                    var vers = GetVersionDirs(mihoyo).Where(v => !v.name.Equals("games", StringComparison.OrdinalIgnoreCase)).ToList();
                    if (vers.Count >= 2)
                    {
                        var newest = vers[0];
                        var oldOnes = vers.Skip(1).ToList();
                        long oldB = oldOnes.Sum(v => S(v.path));
                        AddB(string.Join(" + ", oldOnes.Select(v => Short(v.path))), mihoyo, "米哈游启动器旧版本目录",
                            $"只保留最新版 {newest.ver}，旧版本目录可删", oldB);
                    }
                }
            }

            var wandPkg = Path.Combine(_localApp, "Wand", "packages");
            if (S(wandPkg) > 0)
                AddB(Short(wandPkg), wandPkg, "WeMod 安装包缓存", "已安装的 WeMod 更新包（*.nupkg）", S(wandPkg));

            var todeskSetup = Path.Combine(_localApp, "ToDesk", "ToDesk_Setup.exe");
            if (FileLen(todeskSetup) > 0)
                AddB(Short(todeskSetup), todeskSetup, "ToDesk 安装包", "ToDesk 已安装，安装包可删", FileLen(todeskSetup));

            // ---------- C 类：体积大，需自行决定 ----------
            void AddC(string full, string what, string advice)
            {
                long b = S(full);
                if (b <= 0) return;
                _r.Suggestions.Add(new CleanupSuggestion
                {
                    Code = "C" + (_r.Suggestions.Count(x => x.Tier == "C") + 1), Tier = "C",
                    Path = Short(full), FullPath = full, Owner = what, Reason = advice, Bytes = b, Files = _s.Stat(full).Files
                });
                _r.TierTBytes += b;
            }

            foreach (var d in _s.Drives)
            {
                var root = RootOf(d);
                AddC(Path.Combine(root, "Pian"), "插画 / 图包 / 视频收藏", "最大的一块个人收藏；是否保留或转存移动硬盘由你决定");
                AddC(Path.Combine(root, "yx"), "本地单机 / 同人游戏合集", "不玩的单机可以直接删对应子文件夹");
                AddC(Path.Combine(root, "mc"), "Minecraft 启动器与整合包", "不玩的整合包可删；删前先备份存档（saves）");
                AddC(Path.Combine(root, "c++"), "VS 本体副本 + 安装包缓存", "若这些 Visual Studio 不常用，可整体清理");
                AddC(Path.Combine(root, "网盘", "下载"), "网盘解压后的文件", "确认云端还有原文件再处理");
                AddC(Path.Combine(root, "DingDing"), "钉钉数据", "若已不用钉钉，可整个目录删除；还在用就在钉钉设置里清缓存");
                AddC(Path.Combine(root, "change"), "Game Cheats Manager 修改器（重复安装）", "另一处 D:\\game change 也有，保留一处即可");
                AddC(Path.Combine(root, "Java17"), "旧 Java 运行时", "确认没有老工具依赖后可删");
                AddC(Path.Combine(root, "xingkong"), "旧备份（旧文档 / 图片 / 音乐）", "确认内容已被现行文件覆盖后可删");
                AddC(Path.Combine(root, "steam", "steamapps", "workshop", "content", "431960"),
                    "Wallpaper Engine 工坊订阅", "在 Wallpaper Engine 里取消订阅会自动删除，直接删会被重新下载");
            }
        }

        private List<(string path, string name, Version ver)> GetVersionDirs(string root)
        {
            var res = new List<(string path, string name, Version ver)>();
            if (!_children.TryGetValue(root, out var kids)) return res;
            foreach (var k in kids)
            {
                var n = Path.GetFileName(k);
                if (Version.TryParse(n, out var v)) res.Add((k, n, v));
            }
            res.Sort((a, b) => b.ver.CompareTo(a.ver));
            return res;
        }

        // ==================== 摘要 ====================

        private void BuildSummary()
        {
            _r.SummaryLines.Add($"共扫描 {Format.Size(_r.VisibleBytes)} 可见数据、{_r.TotalFiles:N0} 个文件；系统报告已用 {Format.Size(_r.DriveUsedBytes)} / {Format.Size(_r.DriveTotalBytes)}。");

            if (_r.Categories.Count > 0)
            {
                var top = _r.Categories[0];
                var top3 = string.Join("、", _r.Categories.Take(3).Select(c => $"{c.Name} {c.SizeText}"));
                _r.SummaryLines.Add($"占比最高的是「{top.Name}」{top.SizeText}（{top.PercentText}）；前三大类：{top3}。");
            }

            var maxA = _r.Suggestions.Where(x => x.Tier == "A").OrderByDescending(x => x.Bytes).FirstOrDefault();
            _r.SummaryLines.Add($"清理建议：A 类缓存/临时 {Format.Size(_r.TierABytes)}（{_r.Suggestions.Count(x => x.Tier == "A")} 项）" +
                (maxA != null ? $"，最大一项是 {maxA.Owner} {maxA.SizeText}" : "") +
                $"；B 类旧包/旧版本 {Format.Size(_r.TierBBytes)}（{_r.Suggestions.Count(x => x.Tier == "B")} 项）。本页只做分析，不会删除任何文件。");

            var terr = _r.Important.FirstOrDefault(x => x.Title.StartsWith("泰拉瑞亚"));
            if (terr != null)
                _r.SummaryLines.Add($"已定位泰拉瑞亚存档：{terr.Path}（{terr.SizeText}）；清理时请避开该目录。");

            var mc = _r.Important.Where(x => x.Title.StartsWith("Minecraft")).ToList();
            if (mc.Count > 0)
                _r.SummaryLines.Add($"发现 {mc.Count} 处 Minecraft 存档（共 {mc.Sum(x => x.Bytes) / 1024 / 1024} MB），世界列表见「重要文件」页。");
        }
    }
}
