using System.IO;
using System.Text;

namespace DiskCleaner;

/// <summary>把文件分析结果导出成自包含的 HTML 报告（与本机浏览器直接打开）。</summary>
public static class AnalysisExport
{
    /// <summary>只转义 HTML 特殊字符，保留中文原样，导出的文件本身可直接阅读。</summary>
    private static string E(string? s)
        => (s ?? "").Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    public static string BuildHtml(AnalysisReport r)
    {
        var sb = new StringBuilder(64 * 1024);
        sb.Append($@"<!DOCTYPE html>
<html lang=""zh-CN"">
<head>
<meta charset=""UTF-8"">
<meta name=""viewport"" content=""width=device-width, initial-scale=1.0"">
<title>磁盘文件分析报告 - {E(string.Join("、", r.Drives))}</title>
<style>
* {{ box-sizing: border-box; }}
body {{ margin: 0; padding: 36px 22px; background: #f4f5f7; color: #111827; font: 14px/1.65 -apple-system, ""Segoe UI"", ""Microsoft YaHei"", sans-serif; }}
.wrap {{ max-width: 1120px; margin: 0 auto; }}
h1 {{ font-size: 24px; margin: 0 0 6px; font-weight: 650; }}
.sub {{ color: #6B7280; font-size: 12.5px; margin-bottom: 24px; }}
h2 {{ font-size: 17px; margin: 34px 0 12px; padding-bottom: 8px; border-bottom: 1px solid #e5e7eb; }}
h3 {{ font-size: 13.5px; margin: 20px 0 8px; color: #374151; }}
.cards {{ display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 12px; margin-bottom: 14px; }}
.card {{ background: #fff; border: 1px solid #e8eaee; border-radius: 10px; padding: 14px 16px; }}
.card .l {{ font-size: 11.5px; color: #6B7280; }}
.card .v {{ font-size: 21px; font-weight: 650; margin-top: 3px; }}
.card .s {{ font-size: 11px; color: #9CA3AF; }}
table {{ width: 100%; border-collapse: collapse; background: #fff; border: 1px solid #e8eaee; border-radius: 10px; overflow: hidden; margin-bottom: 14px; }}
th {{ background: #fafafa; text-align: left; font-size: 11.5px; color: #6B7280; padding: 9px 11px; border-bottom: 1px solid #e8eaee; white-space: nowrap; }}
td {{ padding: 8px 11px; border-bottom: 1px solid #f1f2f4; font-size: 12.5px; vertical-align: top; }}
tr:last-child td {{ border-bottom: 0; }}
.num {{ text-align: right; white-space: nowrap; font-variant-numeric: tabular-nums; }}
.mono {{ font-family: Consolas, ""Cascadia Mono"", monospace; font-size: 11.5px; color: #4B5563; word-break: break-all; }}
.desc {{ color: #4B5563; font-size: 12px; }}
.grp td {{ background: #f3f4f6; font-weight: 600; font-size: 12px; color: #374151; }}
.sum td {{ background: #fafafa; font-weight: 600; }}
.tag {{ display: inline-block; padding: 1px 7px; border-radius: 4px; font-size: 10.5px; font-weight: 600; white-space: nowrap; }}
.bar {{ height: 8px; background: #eef0f3; border-radius: 4px; min-width: 110px; overflow: hidden; }}
.bar i {{ display: block; height: 100%; border-radius: 4px; }}
.note {{ background: #fff; border-left: 3px solid #2563EB; border-radius: 0 8px 8px 0; padding: 12px 16px; margin: 12px 0; font-size: 12.5px; }}
.note.warn {{ border-left-color: #DC2626; }}
.note ul {{ margin: 4px 0 0; padding-left: 18px; }}
.note li {{ margin-bottom: 3px; }}
.imp {{ background: #fff; border: 1px solid #e8eaee; border-radius: 10px; padding: 12px 16px; margin-bottom: 10px; }}
.imp .t {{ font-weight: 650; font-size: 13.5px; }}
.imp .p {{ font-family: Consolas, ""Cascadia Mono"", monospace; font-size: 11.5px; color: #2563EB; word-break: break-all; margin: 2px 0 4px; }}
.imp .d {{ white-space: pre-line; color: #4B5563; font-size: 12px; }}
.imp .m {{ color: #9CA3AF; font-size: 11.5px; margin-left: 8px; }}
footer {{ margin-top: 36px; padding-top: 14px; border-top: 1px solid #e5e7eb; color: #9CA3AF; font-size: 11.5px; }}
</style>
</head>
<body><div class=""wrap"">
<h1>磁盘文件分析报告</h1>
<div class=""sub"">生成时间：{r.Time:yyyy-MM-dd HH:mm} · 分析范围：{E(string.Join("、", r.Drives))} · 只读分析，未删除、移动或修改任何文件</div>
");
        // 卡片
        sb.Append($@"<div class=""cards"">
<div class=""card""><div class=""l"">系统报告已用 / 总容量</div><div class=""v"">{r.UsedText}</div><div class=""s"">{E(r.ScopeText)}</div></div>
<div class=""card""><div class=""l"">扫描到的可见数据</div><div class=""v"">{r.VisibleText}</div><div class=""s"">{r.TotalFiles:N0} 个文件</div></div>
<div class=""card""><div class=""l"">A 类缓存 · 可自动重建</div><div class=""v"" style=""color:#15803D"">{Format.Size(r.TierABytes)}</div><div class=""s"">{r.Suggestions.Count(x => x.Tier == "A")} 项</div></div>
<div class=""card""><div class=""l"">B 类旧包 · 较安全</div><div class=""v"" style=""color:#B45309"">{Format.Size(r.TierBBytes)}</div><div class=""s"">{r.Suggestions.Count(x => x.Tier == "B")} 项</div></div>
</div>
");

        // 摘要
        if (r.SummaryLines.Count > 0)
        {
            sb.Append("<div class=\"note\"><b>结论先行</b><ul>");
            foreach (var line in r.SummaryLines) sb.Append($"<li>{E(line)}</li>");
            sb.Append("</ul></div>");
        }

        // 磁盘概览
        sb.Append(@"<h2>一、磁盘概览</h2><table><tr><th>磁盘</th><th class=""num"">已用 / 总容量</th><th class=""num"">使用率</th><th class=""num"">扫描可见</th><th class=""num"">差额</th><th>说明</th></tr>");
        foreach (var d in r.DriveSummaries)
            sb.Append($@"<tr><td class=""mono"">{E(d.Title)}</td><td class=""num"">{E(d.UsedText)}</td><td class=""num"">{E(d.PercentText)}</td><td class=""num"">{E(d.VisibleText)}</td><td class=""num"">{E(d.GapText)}</td><td class=""desc"">{E(d.GapNote)}</td></tr>");
        sb.Append("</table>");

        // 分类汇总
        sb.Append(@"<h2>二、分类汇总</h2><table><tr><th>分类</th><th class=""num"">体积</th><th class=""num"">占比</th><th style=""width:32%"">分布</th><th>构成</th></tr>");
        foreach (var c in r.Categories)
            sb.Append($@"<tr><td><span style=""display:inline-block;width:8px;height:8px;border-radius:2px;background:{c.ColorHex};margin-right:7px""></span>{E(c.Name)}</td><td class=""num"">{c.SizeText}</td><td class=""num"">{c.PercentText}</td><td><div class=""bar""><i style=""width:{c.Percent:0.0}%;background:{c.ColorHex}""></i></div></td><td class=""desc"">{E(c.InfoText)}</td></tr>");
        sb.Append($@"<tr class=""sum""><td>合计</td><td class=""num"">{r.VisibleText}</td><td class=""num"">100%</td><td></td><td></td></tr></table>");

        // 目录归属
        sb.Append("<h2>三、目录归属：是什么、属于哪个程序</h2>");
        sb.Append("<div class=\"note\">标签：<span class=\"tag\" style=\"background:#FCEBEB;color:#A32D2D\">核心·勿删</span> 系统或运行必需 · <span class=\"tag\" style=\"background:#E6F1FB;color:#185FA5\">程序本体</span> 已装软件 · <span class=\"tag\" style=\"background:#EEECFB;color:#4B3FB5\">数据·保留</span> 个人数据/存档 · <span class=\"tag\" style=\"background:#EAF3DE;color:#3B6D11\">可清理候选</span> 缓存/旧包 · <span class=\"tag\" style=\"background:#FAEEDA;color:#854F0B\">需确认</span></div>");
        foreach (var g in r.Groups)
        {
            sb.Append($@"<h3>{E(g.Name)} <span style=""color:#9CA3AF;font-weight:400"">· {g.TotalText} · {g.Rows.Count} 项</span></h3>");
            sb.Append(@"<table><tr><th style=""width:19%"">路径</th><th style=""width:15%"">归属程序 / 来源</th><th>里面是什么</th><th class=""num"" style=""width:8%"">大小</th><th style=""width:9%"">建议</th></tr>");
            foreach (var row in g.Rows)
            {
                var (fg, bg) = TagColors(row.Tag);
                sb.Append($@"<tr><td class=""mono"">{E(row.DisplayPath)}</td><td>{E(row.Owner)}</td><td class=""desc"">{E(row.Detail)}</td><td class=""num"">{row.SizeText}</td><td><span class=""tag"" style=""background:{bg};color:{fg}"">{E(row.TagText)}</span></td></tr>");
            }
            sb.Append("</table>");
        }

        // 重要文件
        sb.Append("<h2>四、重要文件 / 存档（不要删）</h2><div class=\"note warn\">以下为个人数据、游戏存档与项目资料，清理任何目录前请避开这些位置。</div>");
        if (r.Important.Count == 0)
            sb.Append("<div class=\"desc\">本次未发现可自动识别的存档或重要个人目录。</div>");
        foreach (var it in r.Important)
        {
            sb.Append($"<div class=\"imp\"><div class=\"t\">{E(it.Title)}<span class=\"m\">{E(it.Kind)} · {E(it.SizeText)}{(it.Files > 0 ? " · " + it.Files.ToString("N0") + " 个文件" : "")}</span></div>");
            sb.Append($"<div class=\"p\">{E(it.Path)}</div><div class=\"d\">{E(it.Detail)}</div></div>");
        }

        // 清理建议
        sb.Append("<h2>五、清理建议（仅建议，本报告不执行删除）</h2>");
        sb.Append("<div class=\"note warn\"><b>本报告没有删除、移动或重命名任何文件。</b>请按 A / B / C 三档自行判断；A 类为程序自动重建的缓存，B 类为旧安装包/旧版本，C 类体积较大属于个人内容。</div>");
        AppendTier(sb, r, "A", "A 类 · 缓存 / 临时文件（零风险，删后自动重建）");
        AppendTier(sb, r, "B", "B 类 · 旧安装包 / 旧版本目录（较安全，逐项确认）");
        AppendTier(sb, r, "C", "C 类 · 体积大，需要你决定（不点不删）");

        sb.Append($@"
<footer>
数据来源：本地只读遍历（目录体积 / 文件数 / 最近写入）+ 规则库归属判断 · 报告生成于 {r.Time:yyyy-MM-dd HH:mm} · DiskCleaner 文件分析<br>
{(r.SkippedDirs > 0 ? $"{r.SkippedDirs} 个目录因权限或路径问题未计入。" : "")}
</footer>
</div></body></html>");
        return sb.ToString();
    }

    private static (string Fg, string Bg) TagColors(AnalysisTag tag) => tag switch
    {
        AnalysisTag.Keep => ("#A32D2D", "#FCEBEB"),
        AnalysisTag.Program => ("#185FA5", "#E6F1FB"),
        AnalysisTag.Data => ("#4B3FB5", "#EEECFB"),
        AnalysisTag.Cache => ("#3B6D11", "#EAF3DE"),
        _ => ("#854F0B", "#FAEEDA")
    };

    private static void AppendTier(StringBuilder sb, AnalysisReport r, string tier, string title)
    {
        var items = r.Suggestions.Where(x => x.Tier == tier).ToList();
        if (items.Count == 0) return;
        sb.Append($"<h3>{E(title)}</h3><table><tr><th style=\"width:44px\">编号</th><th style=\"width:26%\">路径</th><th style=\"width:15%\">属于</th><th class=\"num\" style=\"width:8%\">大小</th><th>说明</th></tr>");
        foreach (var s in items)
        {
            var p = string.IsNullOrEmpty(s.FullPath) ? s.Path : s.FullPath;
            sb.Append($"<tr><td><b>{E(s.Code)}</b></td><td class=\"mono\">{E(p)}</td><td>{E(s.Owner)}</td><td class=\"num\">{s.SizeText}</td><td class=\"desc\">{E(s.Reason)}</td></tr>");
        }
        sb.Append("</table>");
    }

    /// <summary>导出到指定路径并返回实际写入的文件路径。</summary>
    public static string Export(AnalysisReport r, string path)
    {
        File.WriteAllText(path, BuildHtml(r), new UTF8Encoding(true));
        return path;
    }
}
