using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Security.Principal;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DiskCleaner;

public partial class MainWindow : Window, INotifyPropertyChanged
{
    // ================= 数据 =================
    public ObservableCollection<CleanGroup> Groups { get; } = new();
    public ObservableCollection<FolderEntry> FolderEntries { get; } = new();
    public ObservableCollection<BigFile> BigFiles { get; } = new();
    public ObservableCollection<DriveCard> DriveCards { get; } = new();
    public ObservableCollection<string> DriveRoots { get; } = new();

    private static readonly string[] CategoryOrder =
        { "系统缓存", "回收站", "浏览器缓存", "显卡与图形", "软件残留", "磁盘临时文件",
          "应用缓存（深度）", "系统日志与缓存（深度）", "安装包残留（深度）", "旧系统文件（深度）",
          "系统级文件" };

    private readonly List<CleanItem> _allItems = new();
    private readonly List<string> _drives = new();
    private string _selectedDrive = "*";
    private CleanTier _tier = CleanTier.Standard;
    private DeleteMode _deleteMode = DeleteMode.Recycle;
    private bool _busy;
    private bool _isAdmin;
    private string _currentFolder = "";
    private bool _folderLoaded;

    // ===== 文件分析 =====
    private AnalysisReport? _insightReport;
    private bool _insightBusy;
    private bool _insightScopeInit;

    private long TotalBytes, SelectedBytes;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = this;
        Loaded += MainWindow_Loaded;
        InitInsightPlaceholder();
    }

    // ================= 绑定属性 =================
    private string _statusText = "准备就绪";
    public string StatusText { get => _statusText; set => Set(ref _statusText, value); }

    private string _scopeLabel = "可清理总量";
    public string ScopeLabel { get => _scopeLabel; set => Set(ref _scopeLabel, value); }

    private string _totalText = "—";
    public string TotalText { get => _totalText; set => Set(ref _totalText, value); }

    private string _itemCountText = "";
    public string ItemCountText { get => _itemCountText; set => Set(ref _itemCountText, value); }

    private string _selectedText = "—";
    public string SelectedText { get => _selectedText; set => Set(ref _selectedText, value); }

    private string _selectedCountText = "";
    public string SelectedCountText { get => _selectedCountText; set => Set(ref _selectedCountText, value); }

    private string _progressText = "—";
    public string ProgressText { get => _progressText; set => Set(ref _progressText, value); }

    private double _progressValue;
    public double ProgressValue { get => _progressValue; set => Set(ref _progressValue, value); }

    private string _selectedSummary = "请勾选要清理的项目";
    public string SelectedSummary { get => _selectedSummary; set => Set(ref _selectedSummary, value); }

    // ================= 启动 =================
    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        _isAdmin = IsAdministrator();
        if (!_isAdmin)
        {
            BtnAdmin.Visibility = Visibility.Visible;
            AdminHint.Visibility = Visibility.Visible;
        }

        LoadDrives();

        if (Environment.GetCommandLineArgs().Contains("--deep"))
        {
            _tier = CleanTier.Deep;
            TierDeep.IsChecked = true;
        }

        _currentFolder = CurrentAnalyzeRoot + "\\";
        await RunScanAsync();
        await MaybeDumpAsync();
        await MaybeShotAsync();
    }

    /// <summary>开发用：--dump &lt;path&gt; 导出台账，便于和其它工具逐项比对</summary>
    private async Task MaybeDumpAsync()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--dump");
        if (i < 0 || i + 1 >= args.Length) return;

        var sb = new StringBuilder();
        sb.AppendLine($"扫描范围: {string.Join(", ", _drives)}");
        sb.AppendLine($"合计: {Format.Size(TotalBytes)} / {_allItems.Count} 项");
        sb.AppendLine(new string('-', 78));
        foreach (var item in _allItems.OrderByDescending(x => x.SizeBytes))
        {
            sb.AppendLine($"{item.SizeBytes,14}  {Format.Size(item.SizeBytes),10}  [{item.DriveRoot}]  " +
                          $"{item.Category} · {item.Name}  ({item.FileCount} files / {item.Entries.Count} entries)");
        }
        File.WriteAllText(args[i + 1], sb.ToString(), Encoding.UTF8);
        Application.Current.Shutdown();
        await Task.CompletedTask;
    }

    private static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch { return false; }
    }

    // ================= 磁盘 =================
    private void LoadDrives()
    {
        _drives.Clear();
        DriveCards.Clear();

        DriveCards.Add(new DriveCard { Root = "*", Label = "全部磁盘" });

        foreach (var d in PathUtil.ReadyDrives())
        {
            var root = d.Name.TrimEnd('\\');
            _drives.Add(root);
            DriveCards.Add(new DriveCard { Root = root, Label = root });
        }
        if (_drives.Count == 0) _drives.Add("C:");

        DriveRoots.Clear();
        foreach (var r in _drives) DriveRoots.Add(r);
        CmbDrive.ItemsSource = DriveRoots;
        if (DriveRoots.Count > 0) CmbDrive.SelectedIndex = 0;

        // 文件分析的范围下拉框：全部磁盘 + 各盘符
        var scopes = new List<string> { "全部磁盘" };
        scopes.AddRange(_drives);
        _insightScopeInit = true;
        CmbInsightScope.ItemsSource = scopes;
        CmbInsightScope.SelectedIndex = 0;
        _insightScopeInit = false;

        _selectedDrive = "*";
        SelectDriveCard("*");
        UpdateDriveCards();
        UpdateScopeLabel();
    }

    private void UpdateDriveCards()
    {
        long totalSize = 0, totalFree = 0;
        foreach (var root in _drives)
        {
            try
            {
                var d = new DriveInfo(root);
                totalSize += d.TotalSize;
                totalFree += d.TotalFreeSpace;
            }
            catch { }
        }

        foreach (var card in DriveCards)
        {
            if (card.IsAll)
            {
                long used = totalSize - totalFree;
                card.Percent = totalSize > 0 ? used * 100.0 / totalSize : 0;
                card.PercentText = totalSize > 0 ? $"{card.Percent:0}%" : "—";
                card.Summary = $"{_drives.Count} 个磁盘 · 可用 {Format.Size(totalFree)}";
            }
            else
            {
                try
                {
                    var d = new DriveInfo(card.Root);
                    long used = d.TotalSize - d.TotalFreeSpace;
                    card.Percent = d.TotalSize > 0 ? used * 100.0 / d.TotalSize : 0;
                    card.PercentText = $"{card.Percent:0}%";
                    card.Summary = $"{Format.Size(used)} / {Format.Size(d.TotalSize)}";
                }
                catch
                {
                    card.Percent = 0;
                    card.PercentText = "—";
                    card.Summary = "不可用";
                }
            }
        }
    }

    private void SelectDriveCard(string root)
    {
        foreach (var c in DriveCards) c.IsSelected = c.Root == root;
    }

    private void DriveCard_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement fe && fe.Tag is string root) SetDrive(root);
    }

    private void SetDrive(string root)
    {
        if (_selectedDrive == root) return;
        _selectedDrive = root;
        SelectDriveCard(root);
        ApplyDriveFilter();
        Recalc();
        UpdateScopeLabel();

        if (root != "*")
        {
            CmbDrive.SelectedItem = root;
            if (PageAnalyze.Visibility == Visibility.Visible)
            {
                _folderLoaded = true;
                _ = AnalyzeAsync(root + "\\");
            }
        }
    }

    private void UpdateScopeLabel()
        => ScopeLabel = _selectedDrive == "*" ? "可清理总量（全部磁盘）" : $"可清理总量（{_selectedDrive}）";

    private bool MatchesDrive(CleanItem item)
        => _selectedDrive == "*" ||
           string.Equals(item.DriveRoot, _selectedDrive, StringComparison.OrdinalIgnoreCase);

    private string CurrentAnalyzeRoot
        => _selectedDrive == "*" ? (_drives.FirstOrDefault() ?? "C:") : _selectedDrive;

    // ================= 扫描 =================
    private async void BtnScan_Click(object sender, RoutedEventArgs e) => await RunScanAsync();

    private async void Tier_Checked(object sender, RoutedEventArgs e)
    {
        if (TierStandard == null || TierDeep == null) return;   // 初始化期间
        var tier = TierDeep.IsChecked == true ? CleanTier.Deep : CleanTier.Standard;
        if (tier == _tier) return;
        _tier = tier;
        await RunScanAsync();
    }

    private async Task RunScanAsync()
    {
        if (_busy) return;
        _busy = true;

        _allItems.Clear();
        Groups.Clear();
        Recalc();
        ProgressValue = 0;
        ProgressText = "0%";
        string mode = _tier == CleanTier.Deep ? "深度模式" : "标准模式";
        StatusText = $"{mode} · 正在扫描 {_drives.Count} 个磁盘，请稍候…";

        try
        {
            var progress = new Progress<(int done, int total, string current)>(p =>
            {
                ProgressValue = p.total == 0 ? 0 : (double)p.done / p.total * 100;
                ProgressText = $"{ProgressValue:0}%";
                if (p.done < p.total) StatusText = $"正在扫描：{p.current}";
            });

            var result = await Scanner.ScanAllAsync(_drives, _tier, progress, CancellationToken.None);
            Fill(result);
            StatusText = $"{mode} · {_drives.Count} 个磁盘共发现 {Format.Size(TotalBytes)}";
            ProgressValue = 100;
            ProgressText = "100%";
            if (!_isAdmin && _tier == CleanTier.Deep)
                StatusText += "（部分系统目录需管理员权限）";
            else if (result.Skipped > 0)
                StatusText += $"（{result.Skipped} 个目录权限不足已跳过）";
        }
        catch (Exception ex)
        {
            StatusText = "扫描出错：" + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private void Fill(ScanResult result)
    {
        foreach (var item in result.Items)
        {
            if (item.SizeBytes <= 0) continue;   // 空的就不展示了
            _allItems.Add(item);
            item.PropertyChanged += Item_PropertyChanged;

            // 默认只勾选"可安全清理"的项；回收站清空不可恢复，默认不勾
            if (item.Risk == RiskLevel.Safe && !item.IsRecycleBin) item.IsSelected = true;
        }

        ApplyDriveFilter();
        Recalc();
        UpdateDriveCards();
    }

    private void ApplyDriveFilter()
    {
        Groups.Clear();
        foreach (var item in _allItems.Where(MatchesDrive))
        {
            var group = Groups.FirstOrDefault(g => g.Name == item.Category);
            if (group == null)
            {
                group = new CleanGroup { Name = item.Category, Icon = CategoryIcon(item.Category) };
                Groups.Add(group);
            }
            group.Items.Add(item);
        }

        var sorted = Groups.OrderBy(g =>
        {
            int idx = Array.IndexOf(CategoryOrder, g.Name);
            return idx < 0 ? 99 : idx;
        }).ToList();
        Groups.Clear();
        foreach (var g in sorted) Groups.Add(g);
    }

    private static string CategoryIcon(string category) => category switch
    {
        "系统缓存" => "◍",
        "回收站" => "▤",
        "浏览器缓存" => "◉",
        "显卡与图形" => "◆",
        "软件残留" => "▣",
        _ => "●"
    };

    private void Item_PropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CleanItem.IsSelected)) Recalc();
    }

    private List<CleanItem> VisibleItems() => _allItems.Where(MatchesDrive).ToList();

    private void Recalc()
    {
        var items = VisibleItems().Where(i => i.IsSelectable).ToList();
        TotalBytes = items.Sum(i => i.SizeBytes);
        var sel = items.Where(i => i.IsSelected && i.SizeBytes > 0).ToList();
        SelectedBytes = sel.Sum(i => i.SizeBytes);

        TotalText = Format.Size(TotalBytes);
        ItemCountText = $"{items.Count(i => i.SizeBytes > 0)} 项可清理";
        SelectedText = Format.Size(SelectedBytes);
        SelectedCountText = sel.Count > 0 ? $"已选 {sel.Count} 项" : "尚未选择";
        SelectedSummary = sel.Count > 0
            ? $"已选 {sel.Count} 项，预计释放 {Format.Size(SelectedBytes)}"
            : "请勾选要清理的项目";
    }

    private void BtnSelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in VisibleItems().Where(x => x.IsSelectable && x.SizeBytes > 0)) i.IsSelected = true;
        Recalc();
    }

    private void BtnSelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in VisibleItems()) i.IsSelected = false;
        Recalc();
    }

    // ================= 清理 =================
    private void DeleteMode_Checked(object sender, RoutedEventArgs e)
    {
        if (ModeRecycle == null || ModePermanent == null) return;
        var mode = ModePermanent.IsChecked == true ? DeleteMode.Permanent : DeleteMode.Recycle;
        if (mode == _deleteMode) return;

        if (mode == DeleteMode.Permanent)
        {
            var ans = MessageBox.Show(this,
                "直接删除会跳过回收站，删掉的文件无法恢复。\n\n" +
                "好处是不必为每个文件写入回收站元数据，清理几万个临时文件时会快很多。\n" +
                "同理，误删也无法还原。\n\n" +
                "确定切换到「直接删除」吗？",
                "确认删除方式", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);

            if (ans != MessageBoxResult.Yes)
            {
                ModeRecycle.IsChecked = true;   // 回退，会在本处理器里因模式相同而早退
                return;
            }
        }

        _deleteMode = mode;
    }

    private async void BtnClean_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;

        var sel = VisibleItems().Where(i => i.IsSelected && i.SizeBytes > 0).ToList();
        if (sel.Count == 0)
        {
            MessageBox.Show(this, "还没有勾选任何要清理的项目。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        long total = sel.Sum(i => i.SizeBytes);
        bool hasRecycleBin = sel.Any(i => i.IsRecycleBin);
        bool permanent = _deleteMode == DeleteMode.Permanent;
        var drives = sel.Select(i => i.DriveRoot).Where(x => !string.IsNullOrEmpty(x))
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();

        var sb = new StringBuilder();
        sb.AppendLine($"即将清理 {sel.Count} 项，合计 {Format.Size(total)}。");
        sb.AppendLine($"涉及磁盘：{string.Join("、", drives)}");
        sb.AppendLine();

        if (permanent)
        {
            sb.AppendLine("⚠ 当前为「直接删除」：文件不进入回收站，删除后无法恢复。");
            if (hasRecycleBin)
                sb.AppendLine("⚠ 勾选中的回收站会被清空。");
        }
        else
        {
            if (hasRecycleBin)
                sb.AppendLine("⚠ 勾选中的回收站会被清空，其中的文件无法恢复。");
            sb.AppendLine("其余文件会先移入各自磁盘的回收站（可以还原），");
            sb.AppendLine("清空回收站之后才真正释放磁盘空间。");
        }

        sb.AppendLine();
        sb.Append("确定继续吗？");

        var ans = MessageBox.Show(this, sb.ToString(), "确认清理",
            MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (ans != MessageBoxResult.Yes) return;

        _busy = true;
        StatusText = "正在清理…";

        int failed = 0, moved = 0, deleted = 0, binsCleared = 0;

        try
        {
            await Task.Run(() =>
            {
                foreach (var item in sel)
                {
                    if (item.IsRecycleBin)
                    {
                        RecycleBin.Empty(IntPtr.Zero, item.DriveRoot, out _);
                        binsCleared++;
                        continue;
                    }

                    if (permanent)
                    {
                        var r = Deleter.DeletePermanently(item.Entries);
                        deleted += r.Deleted;
                        failed += r.Failed;
                        continue;
                    }

                    foreach (var chunk in item.Entries.Chunk(200))
                    {
                        RecycleBin.MoveToRecycleBin(chunk, out _);
                        foreach (var path in chunk)
                        {
                            if (File.Exists(path) || Directory.Exists(path)) failed++;
                            else moved++;
                        }
                    }
                }
            });

            WriteLog(sel, total, failed, _deleteMode);
            UpdateDriveCards();

            await RunScanAsync();

            var msg = new StringBuilder();
            msg.AppendLine("清理完成。");
            msg.AppendLine();
            if (deleted > 0) msg.AppendLine($"已永久删除：{deleted} 个条目");
            if (moved > 0) msg.AppendLine($"已移入回收站：{moved} 个条目");
            if (binsCleared > 0) msg.AppendLine($"已清空 {binsCleared} 个磁盘的回收站（永久删除）");
            if (failed > 0) msg.AppendLine($"跳过（正在使用或无权限）：{failed} 个");

            if (moved > 0)
            {
                msg.AppendLine();
                msg.AppendLine("移入回收站的文件仍然占着磁盘。");
                msg.Append("要现在清空回收站、真正腾出空间吗？（清空后无法恢复）");

                var rst = MessageBox.Show(this, msg.ToString(), "清理完成",
                    MessageBoxButton.YesNo, MessageBoxImage.Information, MessageBoxResult.No);

                if (rst == MessageBoxResult.Yes)
                {
                    var hwnd = new System.Windows.Interop.WindowInteropHelper(this).Handle;
                    // 只清空本次涉及的磁盘，避免误伤其它盘
                    foreach (var dr in drives)
                        RecycleBin.Empty(hwnd, dr, out _);
                    UpdateDriveCards();
                    await RunScanAsync();
                    MessageBox.Show(this, "回收站已清空。", "完成",
                        MessageBoxButton.OK, MessageBoxImage.Information);
                }
            }
            else
            {
                MessageBox.Show(this, msg.ToString(), "清理完成",
                    MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "清理过程中出现问题：" + ex.Message, "出错了",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            _busy = false;
        }
    }

    private static void WriteLog(List<CleanItem> items, long total, int failed, DeleteMode mode)
    {
        try
        {
            var dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DiskCleaner", "logs");
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"clean-{DateTime.Now:yyyyMMdd}.log");
            var sb = new StringBuilder();
            var modeText = mode == DeleteMode.Permanent ? "直接删除" : "移到回收站";
            sb.AppendLine($"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] [{modeText}] 预计清理 {Format.Size(total)}，失败 {failed} 项");
            foreach (var i in items)
                sb.AppendLine($"    - [{i.DriveRoot}] {i.Name} ({Format.Size(i.SizeBytes)}) {i.PathHint}");
            File.AppendAllText(file, sb.ToString(), Encoding.UTF8);
        }
        catch { }
    }

    // ================= 导航 =================
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (PageClean == null || PageInsight == null || PageAnalyze == null || PageBig == null) return;

        bool clean = NavClean.IsChecked == true;
        bool insight = NavInsight.IsChecked == true;
        bool analyze = NavAnalyze.IsChecked == true;
        bool big = NavBig.IsChecked == true;

        PageClean.Visibility = clean ? Visibility.Visible : Visibility.Collapsed;
        PageInsight.Visibility = insight ? Visibility.Visible : Visibility.Collapsed;
        PageAnalyze.Visibility = analyze ? Visibility.Visible : Visibility.Collapsed;
        PageBig.Visibility = big ? Visibility.Visible : Visibility.Collapsed;

        // 第一次进入「文件分析」时自动开始一次只读分析
        if (insight && _insightReport == null && !_insightBusy)
            _ = StartInsightAsync();

        if (analyze && !_folderLoaded)
        {
            _folderLoaded = true;
            _ = AnalyzeAsync(CurrentAnalyzeRoot + "\\");
        }
    }

    // ================= 文件分析 =================
    private void InitInsightPlaceholder()
    {
        IcInsSummary.ItemsSource = new[]
        {
            "点击右上角「开始分析」，会只读扫描所选磁盘，按「分类占比 → 目录归属 → 重要文件 → 清理建议」生成报告。",
            "只分析、不删除：本页不会修改、移动或删除任何文件。",
            "想清缓存请到「垃圾清理」页勾选；重要存档位置会列在「重要文件」里，清理时请避开。"
        };
    }

    private async void BtnInsightScan_Click(object sender, RoutedEventArgs e) => await StartInsightAsync();

    private async void CmbInsightScope_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_insightScopeInit || PageInsight == null) return;
        if (PageInsight.Visibility == Visibility.Visible && !_insightBusy && _insightReport != null)
            await StartInsightAsync();
    }

    private async Task StartInsightAsync()
    {
        if (_insightBusy) return;
        _insightBusy = true;

        var drives = new List<string>();
        var scope = CmbInsightScope.SelectedItem as string ?? "全部磁盘";
        if (scope == "全部磁盘") drives.AddRange(_drives);
        else drives.Add(scope);
        if (drives.Count == 0) drives.Add("C:");

        BtnInsightScan.IsEnabled = false;
        BtnInsightExport.Visibility = Visibility.Collapsed;
        BarInsight.Visibility = Visibility.Visible;
        BarInsight.Value = 0;
        TxtInsightStatus.Text = "正在分析…";
        TxtInsightStatus.ToolTip = null;

        try
        {
            var progress = new Progress<AnalysisProgress>(p =>
            {
                BarInsight.Value = p.Percent;
                string cur = p.Current.Length > 34 ? "…" + p.Current[^32..] : p.Current;
                TxtInsightStatus.Text = $"{p.Percent:0}% · {p.Done}/{p.Total} 个顶层目录 · {cur}";
            });

            var report = await FileAnalysisScanner.AnalyzeAsync(drives, progress, CancellationToken.None);
            _insightReport = report;
            RenderInsight(report);

            BarInsight.Value = 100;
            TxtInsightStatus.Text = $"分析完成 · {report.ScopeText} · {report.VisibleText} · {report.TotalFiles:N0} 个文件";
            TxtInsightStatus.ToolTip = TxtInsightStatus.Text;
            BtnInsightExport.Visibility = report.HasResult ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            TxtInsightStatus.Text = "分析失败：" + ex.Message;
            TxtInsightStatus.ToolTip = ex.Message;
        }
        finally
        {
            _insightBusy = false;
            BtnInsightScan.IsEnabled = true;
            BarInsight.Visibility = Visibility.Collapsed;
        }
    }

    private void RenderInsight(AnalysisReport r)
    {
        // ---- 顶部卡片 ----
        TxtInsUsed.Text = r.UsedText;
        TxtInsUsedSub.Text = $"{r.ScopeText} · 系统报告已用";
        TxtInsVisible.Text = r.VisibleText;
        TxtInsVisibleSub.Text = r.SkippedDirs > 0 ? $"{r.SkippedDirs} 个目录未计入" : "只读遍历统计";
        TxtInsFiles.Text = r.TotalFiles.ToString("N0");
        TxtInsFilesSub.Text = "含系统与隐藏文件";
        TxtInsClean.Text = Format.Size(r.TierABytes + r.TierBBytes);
        TxtInsCleanSub.Text = $"A 类 {Format.Size(r.TierABytes)} + B 类 {Format.Size(r.TierBBytes)}";

        // ---- 总览 ----
        IcInsDrives.ItemsSource = r.DriveSummaries;
        IcInsCategories.ItemsSource = r.Categories;
        IcInsSummary.ItemsSource = r.SummaryLines;

        // ---- 目录归属 ----
        IcInsGroups.ItemsSource = r.Groups;

        // ---- 重要文件 ----
        IcInsImportant.ItemsSource = r.Important;
        TxtNoImportant.Visibility = r.Important.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        // ---- 清理建议 ----
        var a = r.Suggestions.Where(x => x.Tier == "A").ToList();
        var b = r.Suggestions.Where(x => x.Tier == "B").ToList();
        var c = r.Suggestions.Where(x => x.Tier == "C").ToList();
        IcCleanA.ItemsSource = a;
        IcCleanB.ItemsSource = b;
        IcCleanC.ItemsSource = c;
        TxtCleanASum.Text = $"{Format.Size(a.Sum(x => x.Bytes))}（{a.Count} 项）";
        TxtCleanBSum.Text = $"{Format.Size(b.Sum(x => x.Bytes))}（{b.Count} 项）";
        TxtCleanCSum.Text = $"{Format.Size(c.Sum(x => x.Bytes))}（{c.Count} 项）";
    }

    private void InsightTab_Checked(object sender, RoutedEventArgs e)
    {
        if (InsOverview == null || InsFolders == null || InsImportant == null || InsCleanup == null) return;
        InsOverview.Visibility = InsTabOverview.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        InsFolders.Visibility = InsTabFolders.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        InsImportant.Visibility = InsTabImportant.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        InsCleanup.Visibility = InsTabCleanup.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void InsightRow_Details(object sender, RoutedEventArgs e)
    {
        var row = DataOf<AnalysisRow>(sender);
        if (row == null) return;

        var name = "";
        try { name = System.IO.Path.GetFileName(row.Path.TrimEnd('\\')); } catch { }
        if (string.IsNullOrEmpty(name)) name = row.DisplayPath;

        ShowDetail(new PathDetail
        {
            Title = name,
            KindText = row.IsFolder ? "目录" : "文件",
            DriveText = PathUtil.DescribeDrive(PathUtil.DriveOf(row.Path)),
            FullPath = row.Path,
            OpenPath = row.Path,
            SizeText = row.SizeText + (row.Files > 0 ? $"（{row.Files:N0} 个文件）" : ""),
            ExtraText = $"归属：{row.Owner}\n建议：{row.TagText}\n最近写入：{row.NewestText}",
            Note = string.IsNullOrEmpty(row.Detail) ? "—" : row.Detail,
            IsFolder = row.IsFolder
        });
    }

    private void InsightRow_OpenLocation(object sender, RoutedEventArgs e)
    {
        var row = DataOf<AnalysisRow>(sender);
        if (row != null) PathUtil.OpenLocation(row.Path, row.IsFolder);
    }

    private void InsightRow_CopyPath(object sender, RoutedEventArgs e)
        => CopyText(DataOf<AnalysisRow>(sender)?.Path);

    private void Important_OpenLocation(object sender, RoutedEventArgs e)
    {
        var item = DataOf<ImportantItem>(sender);
        if (item != null) PathUtil.OpenLocation(item.Path, item.IsFolder);
    }

    private void Important_CopyPath(object sender, RoutedEventArgs e)
        => CopyText(DataOf<ImportantItem>(sender)?.Path);

    private void BtnInsightExport_Click(object sender, RoutedEventArgs e)
    {
        if (_insightReport == null || !_insightReport.HasResult)
        {
            MessageBox.Show(this, "请先完成一次文件分析，再导出报告。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出文件分析报告",
            Filter = "HTML 报告 (*.html)|*.html",
            FileName = $"磁盘文件分析报告-{DateTime.Now:yyyyMMdd-HHmm}.html",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory)
        };
        if (dlg.ShowDialog(this) != true) return;

        try
        {
            AnalysisExport.Export(_insightReport, dlg.FileName);
            TxtInsightStatus.Text = "报告已导出：" + dlg.FileName;
            TxtInsightStatus.ToolTip = dlg.FileName;
            PathUtil.OpenLocation(dlg.FileName, false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "导出失败：" + ex.Message, "出错了",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    // ================= 空间分析 =================
    private async Task AnalyzeAsync(string path)
    {
        _currentFolder = path;
        TxtPath.Text = path + "   统计中…";
        FolderEntries.Clear();

        try
        {
            var progress = new Progress<(int done, int total)>(p =>
            {
                if (p.total > 0) TxtPath.Text = $"{path}    统计中… {p.done}/{p.total}";
            });

            var list = await Task.Run(() => Scanner.AnalyzeFolder(path, progress, CancellationToken.None));
            foreach (var f in list) FolderEntries.Add(f);
            long total = list.Sum(f => f.SizeBytes);
            TxtPath.Text = $"{path}    合计 {Format.Size(total)}";
        }
        catch (Exception ex)
        {
            TxtPath.Text = path;
            MessageBox.Show(this, "读取该目录失败：" + ex.Message, "提示",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private async void BtnRefreshFolder_Click(object sender, RoutedEventArgs e)
        => await AnalyzeAsync(_currentFolder);

    private async void BtnUp_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var parent = Directory.GetParent(_currentFolder)?.FullName;
            if (parent != null) await AnalyzeAsync(parent);
        }
        catch { }
    }

    private async void FolderRow_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount != 2) return;
        if (sender is FrameworkElement fe && fe.Tag is string p && Directory.Exists(p))
            await AnalyzeAsync(p);
    }

    // ================= 大文件 =================
    private async void BtnBigScan_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        _busy = true;

        string drive = CmbDrive.SelectedItem as string ?? "C:";

        long minSize = 500L * 1024 * 1024;
        if (CmbSize.SelectedItem is ComboBoxItem si && si.Content is string ss)
        {
            minSize = ss switch
            {
                "100 MB" => 100L * 1024 * 1024,
                "500 MB" => 500L * 1024 * 1024,
                "1 GB" => 1024L * 1024 * 1024,
                _ => 5L * 1024 * 1024 * 1024
            };
        }

        BigFiles.Clear();
        TxtBigStatus.Text = "正在扫描…";

        try
        {
            var progress = new Progress<int>(n => TxtBigStatus.Text = $"已扫描 {n:N0} 个目录…");

            var files = await Task.Run(() =>
                Scanner.FindBigFiles(drive + "\\", minSize, progress, CancellationToken.None));

            foreach (var f in files) BigFiles.Add(f);
            TxtBigStatus.Text = files.Count == 0
                ? $"{drive} 上没有找到大于 {Format.Size(minSize)} 的文件"
                : $"{drive} 共 {files.Count} 个，合计 {Format.Size(files.Sum(x => x.SizeBytes))}";
        }
        catch (Exception ex)
        {
            TxtBigStatus.Text = "扫描失败：" + ex.Message;
        }
        finally
        {
            _busy = false;
        }
    }

    private void LvBig_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (LvBig.SelectedItem is not BigFile bf) return;
        PathUtil.OpenLocation(bf.Path, false);
    }

    private void LvBig_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 右键时先选中鼠标下的那一行，保证菜单作用于正确的文件
        if (e.OriginalSource is DependencyObject dep &&
            ItemsControl.ContainerFromElement(LvBig, dep) is ListViewItem row)
            row.IsSelected = true;
    }

    // ================= 右键菜单 =================
    private static T? DataOf<T>(object sender) where T : class
        => (sender as FrameworkElement)?.DataContext as T;

    private void CleanItem_Details(object sender, RoutedEventArgs e)
    {
        var item = DataOf<CleanItem>(sender);
        if (item != null) ShowDetail(BuildDetail(item));
    }

    private void CleanItem_OpenLocation(object sender, RoutedEventArgs e)
    {
        var item = DataOf<CleanItem>(sender);
        if (item == null) return;
        var target = item.IsRecycleBin
            ? item.DriveRoot + "\\"
            : (item.Entries.Count == 1 ? item.Entries[0] : item.LocationHint);
        PathUtil.OpenLocation(target, true);
    }

    private void CleanItem_CopyPath(object sender, RoutedEventArgs e)
    {
        var item = DataOf<CleanItem>(sender);
        if (item == null) return;
        CopyText(item.Entries.Count == 1 ? item.Entries[0] : item.LocationHint);
    }

    private void Folder_Details(object sender, RoutedEventArgs e)
    {
        var entry = DataOf<FolderEntry>(sender);
        if (entry == null) return;
        ShowDetail(new PathDetail
        {
            Title = entry.Name,
            KindText = entry.IsFolder ? "文件夹" : "文件",
            DriveText = PathUtil.DescribeDrive(entry.DriveRoot),
            FullPath = entry.FullPath,
            OpenPath = entry.FullPath,
            SizeText = entry.SizeText,
            ExtraText = $"所在目录：{entry.ParentPath}",
            Note = entry.IsFolder
                ? "双击该行可以继续查看文件夹内部的占用分布。"
                : "这是当前目录下的一个文件。",
            IsFolder = entry.IsFolder
        });
    }

    private void Folder_OpenLocation(object sender, RoutedEventArgs e)
    {
        var entry = DataOf<FolderEntry>(sender);
        if (entry != null) PathUtil.OpenLocation(entry.FullPath, entry.IsFolder);
    }

    private void Folder_CopyPath(object sender, RoutedEventArgs e)
        => CopyText(DataOf<FolderEntry>(sender)?.FullPath);

    private void BigFile_Details(object sender, RoutedEventArgs e)
    {
        if (LvBig.SelectedItem is not BigFile bf) return;
        ShowDetail(new PathDetail
        {
            Title = bf.Name,
            KindText = "文件",
            DriveText = PathUtil.DescribeDrive(bf.DriveRoot),
            FullPath = bf.Path,
            OpenPath = bf.Path,
            SizeText = bf.SizeText,
            ExtraText = $"修改时间：{bf.ModifiedText}\n所在目录：{bf.Folder}",
            Note = "双击该行可在资源管理器中直接定位到这个文件。",
            IsFolder = false
        });
    }

    private void BigFile_OpenLocation(object sender, RoutedEventArgs e)
    {
        if (LvBig.SelectedItem is BigFile bf) PathUtil.OpenLocation(bf.Path, false);
    }

    private void BigFile_CopyPath(object sender, RoutedEventArgs e)
    {
        if (LvBig.SelectedItem is BigFile bf) CopyText(bf.Path);
    }

    private PathDetail BuildDetail(CleanItem item)
    {
        var path = item.Entries.Count == 1
            ? item.Entries[0]
            : (string.IsNullOrEmpty(item.LocationHint) ? item.PathHint : item.LocationHint);

        var extra = new StringBuilder();
        if (item.Entries.Count > 0)
            extra.Append($"匹配 {item.Entries.Count:N0} 个待清理条目");
        if (item.SkippedCount > 0)
        {
            if (extra.Length > 0) extra.Append('\n');
            extra.Append($"{item.SkippedCount} 个目录因权限不足被跳过");
        }
        if (item.RequiresAdmin)
        {
            if (extra.Length > 0) extra.Append('\n');
            extra.Append("清理此项需要管理员权限");
        }

        return new PathDetail
        {
            Title = item.Name,
            KindText = item.IsRecycleBin ? "回收站" : item.IsSelectable ? "可清理项" : "系统文件",
            DriveText = PathUtil.DescribeDrive(item.DriveRoot),
            FullPath = path,
            OpenPath = item.IsRecycleBin ? item.DriveRoot + "\\" : path,
            SizeText = $"{item.SizeText}" + (item.FileCount > 0 ? $"（{item.FileCount:N0} 个文件）" : ""),
            ExtraText = extra.Length > 0 ? extra.ToString() : "—",
            Note = item.Description,
            IsFolder = true,
            IsCleanupItem = true,
            EntryCount = item.Entries.Count
        };
    }

    private void ShowDetail(PathDetail detail)
    {
        var dlg = new DetailDialog(detail) { Owner = this };
        dlg.ShowDialog();
    }

    private static void CopyText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try { Clipboard.SetText(text); } catch { }
    }

    // ================= 管理员 =================
    private void BtnAdmin_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return;
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, Verb = "runas" });
            Application.Current.Shutdown();
        }
        catch
        {
            MessageBox.Show(this, "已取消以管理员身份重启。", "提示",
                MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    // ================= 开发自截图 =================
    /// <summary>--shot &lt;path&gt; [--tab 1|2|3] [--drive D:] [--detail]</summary>
    private async Task MaybeShotAsync()
    {
        var args = Environment.GetCommandLineArgs();
        int idx = Array.IndexOf(args, "--shot");
        if (idx < 0 || idx + 1 >= args.Length) return;
        string outPath = args[idx + 1];

        int driveIdx = Array.IndexOf(args, "--drive");
        if (driveIdx >= 0 && driveIdx + 1 < args.Length) SetDrive(args[driveIdx + 1]);

        if (args.Contains("--detail"))
        {
            var item = _allItems.FirstOrDefault(i => i.Risk == RiskLevel.Safe && i.Entries.Count > 0)
                       ?? _allItems.FirstOrDefault();
            if (item != null)
            {
                var dlg = new DetailDialog(BuildDetail(item)) { Owner = this };
                dlg.Show();
                await Task.Delay(1000);
                Render(dlg, outPath);
                dlg.Close();
                Application.Current.Shutdown();
                return;
            }
        }

        int tabIdx = Array.IndexOf(args, "--tab");
        if (tabIdx >= 0 && tabIdx + 1 < args.Length && int.TryParse(args[tabIdx + 1], out int tab))
        {
            if (tab == 2) { NavAnalyze.IsChecked = true; await Task.Delay(45000); }
            else if (tab == 3)
            {
                NavBig.IsChecked = true;
                CmbSize.SelectedIndex = 0;
                BtnBigScan_Click(this, new RoutedEventArgs());
                await Task.Delay(30000);
            }
            else if (tab == 4)
            {
                // 文件分析：等待自动分析完成（最多 180 秒），再用 --insight-tab 1..4 切到指定子页
                NavInsight.IsChecked = true;
                var sw = System.Diagnostics.Stopwatch.StartNew();
                while ((_insightReport == null || _insightBusy) && sw.Elapsed < TimeSpan.FromSeconds(180))
                    await Task.Delay(400);

                int subIdx = Array.IndexOf(args, "--insight-tab");
                if (subIdx >= 0 && subIdx + 1 < args.Length && int.TryParse(args[subIdx + 1], out int sub))
                {
                    if (sub == 1) InsTabOverview.IsChecked = true;
                    else if (sub == 2) InsTabFolders.IsChecked = true;
                    else if (sub == 3) InsTabImportant.IsChecked = true;
                    else if (sub == 4) InsTabCleanup.IsChecked = true;
                }
                await Task.Delay(900);
            }
        }

        await Task.Delay(1200);
        Render(this, outPath);
        Application.Current.Shutdown();
    }

    private static void Render(FrameworkElement element, string outPath)
    {
        try
        {
            var dpi = VisualTreeHelper.GetDpi(element);
            var rtb = new RenderTargetBitmap(
                (int)(element.ActualWidth * dpi.DpiScaleX), (int)(element.ActualHeight * dpi.DpiScaleY),
                96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32);
            rtb.Render(element);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(rtb));
            using var fs = File.Create(outPath);
            enc.Save(fs);
        }
        catch { }
    }

    // ================= INotifyPropertyChanged =================
    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
