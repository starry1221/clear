# 磁盘清理助手 · DiskCleaner

[![Release](https://img.shields.io/github/v/release/starry1221/clear?color=2f81f7)](https://github.com/starry1221/clear/releases/latest)
[![Platform](https://img.shields.io/badge/platform-Windows%2010%20%2F%2011-0078d4)](#运行要求与权限)
[![.NET](https://img.shields.io/badge/.NET-10-512bd4)](#技术栈)
[![Downloads](https://img.shields.io/github/downloads/starry1221/clear/total)](https://github.com/starry1221/clear/releases)

> **⬇️ [下载最新版](https://github.com/starry1221/clear/releases/latest)**
> 选 `DiskCleaner-v1.4.0-win-x64.exe`（59 MB），双击即用，**不需要装任何运行环境**。

一个 WPF 写的 Windows 磁盘清理工具。免安装、不联网、不驻留后台，带应用图标。

> 各版本的完整更新内容见 [CHANGELOG.md](CHANGELOG.md)。

设计上只做两件事：清理**确定是垃圾**的东西；**不删文件地**把每个目录"是什么、属于哪个程序、哪些不能删"讲清楚。不猜、不诱导、不默认帮你删掉可能有用的内容。

![清理界面](docs/screenshot-clean.png)

## 为什么又造一个清理工具

市面上不少清理工具倾向于把数字做大：把应用数据、聊天记录、系统日志统统算进"可清理"，用户看着很爽，删完才发现某个软件要重新登录、某个游戏要重新编译着色器。

这个工具的做法相反——**每个项目都标明风险等级，默认只勾选确定安全的部分**，剩下的交给你自己判断。

## 功能

### 垃圾清理

- **标准 / 深度双档**：标准档只碰公认的缓存位置；深度档才纳入应用缓存、系统日志、旧安装包等，并且默认一个都不勾
- **多磁盘**：自动枚举所有可用盘符，侧边栏点一下即可按盘筛选，清理时也只清理选中的盘
- **风险分级**：`可安全清理` / `谨慎清理` / `仅提示`，每项都写明"删了会怎样"
- **删除方式可选**：默认移入回收站（可还原）；也可以切换成直接删除（更快，但不可恢复，切换时会二次确认）

![深度清理](docs/screenshot-deep.png)

### 文件分析（独立页面，只读不删）

和「垃圾清理」完全分开的第二个导航页：不勾选、不清理，只把一个磁盘（或全部磁盘）翻一遍，输出一份"这是什么、属于哪个程序、哪些不能删"的报告，适合清理前先摸清家底。

- **总览**：各磁盘已用 / 总容量 / 使用率 / 可见数据 / 差额（系统还原点等不可见占用），分类占比条形图，以及几句结论摘要
- **目录归属**：按「游戏与平台 / 系统与驱动 / 应用与工具软件 / 社交通讯 / 开发与 AI 工具 / 学习与项目 / 网盘与下载 / 图片与视频收藏 / 其他」分组，逐行列明 `路径 · 归属程序 · 里面是什么 · 大小 · 建议`，标签分 `核心·勿删 / 程序本体 / 数据·保留 / 可清理候选 / 需确认` 五档；右键可看详情、打开位置、复制路径
- **重要文件**：自动定位并解释存档位置，例如**泰拉瑞亚**（原版 + tModLoader 的世界 / 角色 / 模组数量）、**Minecraft** 每个整合包的世界列表、`Documents\My Games`、Saved Games、Steam userdata，以及桌面 / 下载 / 工作区等个人目录
- **清理建议**：按风险分三档——`A 类` 缓存 / 临时文件（自动重建）、`B 类` 旧安装包 / 旧版本目录、`C 类` 体积大但属于个人内容（只列不催）。**只是建议，本页不会删除任何文件**
- **导出报告**：一键导出成自包含 HTML 报告（含上述全部内容），可直接用浏览器打开或存档、分享
- 扫描是只读的：跳过目录联接 / 符号链接，拒绝访问的目录会跳过并计数，不修改任何文件

![文件分析 · 总览](docs/screenshot-insight.png)
![文件分析 · 目录归属](docs/screenshot-insight-folders.png)
![文件分析 · 重要文件](docs/screenshot-insight-important.png)
![文件分析 · 清理建议](docs/screenshot-insight-cleanup.png)

### 空间分析

按体积排序查看每个目录的实际占用，双击逐层下钻，一眼看出是谁在吃硬盘。

### 大文件

按阈值（100 MB ~ 5 GB）扫描指定磁盘，双击直接在资源管理器里定位该文件。

### 右键菜单

三个列表都支持右键：**查看详细信息**（所在磁盘容量、完整路径、大小、文件数、匹配条目数）、打开位置、复制完整路径。

![详细信息](docs/screenshot-detail.png)

## 清理范围

**标准档（6 类 + 2 项仅提示）**

| 类别 | 内容 |
|---|---|
| 系统缓存 | 用户临时文件、系统临时文件、Windows 更新缓存、错误报告与崩溃转储、缩略图与图标缓存 |
| 回收站 | 每个磁盘单独一项，可分别查看与清空 |
| 浏览器缓存 | Edge、Chrome 的 Cache / Code Cache / GPUCache / Service Worker 缓存 |
| 显卡与图形 | NVIDIA DXCache、GLCache，DirectX / AMD 着色器缓存 |
| 软件残留 | 各软件 `*updater*` 目录里的旧安装包，下载目录中 3 天前的 exe/msi |
| 磁盘临时文件 | 各盘根目录下的 `Temp` / `tmp` 目录 |
| 仅提示 | `pagefile.sys`、`hiberfil.sys`（只显示大小和建议，不提供删除按钮） |

**深度档额外增加（4 类，全部默认不勾选）**

| 类别 | 内容 |
|---|---|
| 应用缓存 | 豆包、kimi、钉钉、微信、QQ、夸克网盘、百度网盘、网易云、Chrome 组件、UWP 应用商店缓存 |
| 系统日志与缓存 | 事件日志、Prefetch、搜索索引、字体缓存、Defender 扫描历史、传递优化、内存转储 |
| 安装包残留 | Program Files 下各软件的 `installer` / `updates` 目录、`%LOCALAPPDATA%` 下的更新包 |
| 旧系统文件 | `Windows.old`、`$Windows.~BT`、`$Windows.~WS` |

> 应用缓存只匹配 `Cache`、`Code Cache`、`GPUCache`、`logs`、`Temp` 这类缓存目录，**不会动应用的数据目录**。所以豆包 2.7 GB 的用户数据里，只有 664 MB 会被识别为可清理。

## 安全设计

1. **默认移入回收站**，不是直接删除。清空回收站前会单独问一次——因为文件进回收站并不会释放空间，这一点很多工具含糊其辞
2. **深度项默认全不勾**，勾了才删
3. **只删白名单里的已知位置**，不会去猜"这个文件夹是不是垃圾"，更不会碰个人文档
4. **删除前二次确认**，明确列出项数、总大小、涉及哪些磁盘
5. **操作日志**写入 `%LOCALAPPDATA%\DiskCleaner\logs\`，记录每次清理的模式与明细
6. **不驻留后台**，没有任何自动清理行为
7. **文件分析只读**：它只统计和打标签，不提供删除按钮；要清理仍需回到「垃圾清理」页勾选并二次确认。清理前可先用它确认存档位置、避开「数据·保留」目录

## 怎么获取

三种方式，按场景选一个就行。

### 方式一：从 Releases 下载（推荐，公开分享用）

1. 打开 [Releases](https://github.com/starry1221/clear/releases) 页面
2. 在最新版本 `v1.4.0` 的 **Assets** 里挑一个：

   | 文件 | 大小 | 说明 |
   |---|---|---|
   | `DiskCleaner-v1.4.0-win-x64.exe` | 59 MB | **免安装运行环境**，双击即用。选这个 |
   | `DiskCleaner-v1.4.0-lite.exe` | 约 460 KB | 体积小，但需要先装 [.NET 10 桌面运行时](https://dotnet.microsoft.com/download/dotnet/10.0) |

3. 双击运行。首次打开如果出现 SmartScreen 蓝色提示（程序未签名），点「更多信息 → 仍要运行」。

两个版本的界面和功能完全一样，区别只在 59 MB 那个自带了 .NET 运行时——**对方电脑没装 .NET 10 的话，必须用这个版本**。

### 方式二：直接发文件（发给身边人最快）

下载上面任意一个 exe，用微信 / QQ / 网盘发给对方，对方双击就能用。不需要对方装 Git、SDK 或运行时，也不需要联网。

两个小提醒：

- 聊天软件有时会把 `.exe` 拦截或改名，必要时压缩成 zip 再发
- 如果对方电脑没装 .NET 10，**发 59 MB 那个**，否则会报「缺少 .NET 运行时」

### 方式三：从源码自己编译（开发者用）

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)：

```bash
git clone https://github.com/starry1221/clear.git
cd clear

# A. 免运行时版本，约 59 MB（发给别人用这个，产物可重命名为 DiskCleaner-v1.4.0-win-x64.exe）
dotnet publish -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -p:EnableCompressionInSingleFile=true -o dist

# B. 精简版本，约 460 KB（目标机器需已装 .NET 10 桌面运行时）
dotnet publish -c Release -r win-x64 --self-contained false \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist-lite
```

只改代码调试的话，`dotnet run` 就够了。

### 三种方式对比

| | 对方需要准备 | 上手难度 | 适合 |
|---|---|---|---|
| Releases 下载 | 无 | 点一下 | 公开分享、发到群里 |
| 直接发文件 | 无 | 收到就能用 | 发给一两个朋友 |
| 自己编译 | .NET 10 SDK | 要敲命令 | 想改代码、自己维护 |

## 运行要求与权限

- **系统**：Windows 10 / 11（x64）
- **运行时**：59 MB 版本无需任何依赖；约 460 KB 版本需要 .NET 10 桌面运行时
- **权限**：普通权限即可运行。以管理员身份运行可以多扫到系统目录（`C:\Windows\Temp`、`Prefetch`、搜索索引、Defender 历史等），否则这些项会显示为 0 并在界面标注
- **联网**：不需要。程序不联网、不上传任何数据、不驻留后台

## 技术栈

- C# / WPF，目标框架 `net10.0-windows`
- 扫描引擎：多线程工作队列遍历，`DirectoryInfo` 枚举直接读取 FindData，避免逐文件系统调用
- 删除：回收站走 `SHFileOperation`（`FOF_ALLOWUNDO`）；直接删除优先 `Directory.Delete(recursive)`，失败退回逐项删除
- 回收站容量查询：`SHQueryRecycleBin` / `SHEmptyRecycleBin`，支持按盘符分别处理
- 文件分析：多线程工作队列遍历（`DirectoryInfo` 枚举读 FindData）+ 目录树自底向上汇总，得到每个目录的体积 / 文件数 / 最新写入时间；规则层把目录映射成「分类 + 归属程序 + 说明 + 建议标签」，并自动识别泰拉瑞亚 / Minecraft 等存档、生成三档清理建议；导出报告是纯字符串拼装的 UTF-8 单文件 HTML
- 应用图标：`Assets/app.ico`（多尺寸 16–256），由 `tools/make_icon.py`（Pillow 超采样绘制）生成，通过 `ApplicationIcon` 与 WPF 窗口 `Icon` 接入

## 已知限制

- 精简版依赖 .NET 10 运行时；免运行时版本体积是 59 MB，两者不能兼得
- 部分系统目录需要管理员权限，普通权限下会被跳过并在界面标注
- 搜索结果按预设类别组织，不做语义判断
- 文件分析的归属规则库覆盖常见 Windows 目录与常见软件；规则库以外的目录会明确标成「未识别目录 / 需确认」，不会硬猜
- 目前只针对 Windows x64

## 免责声明

清理操作会改变你的文件。虽然默认走回收站且有多重确认，**请在使用前自行确认勾选内容**。因误删造成的数据丢失，作者不承担责任。
