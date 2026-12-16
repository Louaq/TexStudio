<p align="center">
  <img src="Assets/logo.png" alt="TexStudio OCR logo" width="96" />
</p>

# TexStudio OCR

这是 TexStudio OCR 的 **WinUI 3 + C#** 版本，由原 Electron + React + TypeScript 版本重写而来。旧 TypeScript/Electron 源码已删除，本目录即当前项目唯一源码。

## 功能对照

| 功能 | 当前实现 |
|---|---|
| 全局快捷键（默认 Alt+A 截图 / Alt+S 上传） | `Services/HotkeyService.cs`（Win32 RegisterHotKey + 窗口子类化） |
| 原生截图 | `Services/ScreenshotService.cs`：BitBlt 捕获虚拟桌面，原生 Win32 弹窗 + 内存 DC 双缓冲绘制选区，支持多显示器、ESC/右键取消、单击截取光标所在显示器 |
| 图片上传（10MB 限制）与窗口拖拽图片 | `MainWindow.PickImageAsync / RootGrid_Drop / AcceptImageFileAsync` |
| SimpleTex OCR | `Services/OcrService.cs`：签名请求、30s 超时、429 重试 2 次、取消上一次请求、上传前缩放压缩 |
| LaTeX 编辑与实时预览 | `Pages/HomePage.xaml(.cs)` + `Services/FormulaService.cs`（WinUI WebView2 + MathJax） |
| 复制 5 种格式（原始 / $...$ / $$...$$ / equation / MathML） | `MainWindow.ShowCopyDialogAsync / CopyLatexAsync` |
| 导出 SVG / PNG / JPG 公式图片 | `MainWindow.ShowExportDialogAsync / ExportFormulaAsync`（SVG 经 MathJax，位图经 WebView2 捕获） |
| 历史记录、去重、点击复用、删除、清空、分页 | `Pages/HistoryPage.xaml(.cs)`（每页 5 条） |
| API 设置、快捷键、侧边栏显示/排序、主题、最小化到托盘 | `Pages/SettingsPage.xaml(.cs)`；API 保存/清除后弹出确认对话框 |
| 托盘与窗口置顶 | `Services/TrayService.cs`（原生 Win32 Shell_NotifyIcon）+ `MainWindow` |
| 备份/精简备份/恢复/缓存/重置/打开数据与日志目录 | `Services/DataService.cs` + `MainWindow` |
| 检查更新、下载更新、启动安装 | `Services/UpdateService.cs`（GitHub Releases API，仓库 Louaq/TexStudio；仅匹配含 WinUI 发布记录/资产的 Release，下载时弹窗显示进度，无更新时弹窗提示当前版本） |
| 临时文件清理（`simpletex-*`、`screenshot-*`） | 退出应用、重置数据、设置页清除缓存时清理 |
| 配置兼容旧版 | 读取 `%APPDATA%\TexStudio\config.json`；旧配置中已移除的侧边栏动作项会被自动过滤 |

## 界面行为

- 左侧导航栏只保留：**主页、历史记录、设置**；
- 主页顶部保留：**上传图片、截图识别、复制 LaTeX、导出图片**；
- 已移除底部状态栏和底部浮动提示，不再显示常驻状态文字；
- 需要用户感知的结果（API 保存/清除、检查更新、缺少 API 密钥提示、确认删除/清空/重置等）使用 MessageBox 风格的 `ContentDialog` 弹窗提示；
- 截图选区使用离屏双缓冲合成，顶部提示按鼠标所在显示器居中；
- 截图优先保存到 `%LOCALAPPDATA%\TexStudio\temp`，失败时回退到 `%TEMP%` 和程序目录下的 `temp`；
- 截图完成后自动切回主页、加载图片并触发识别；图片通过内存字节流加载，避免 `StorageFile` 临时文件权限问题。

## 目录结构

```
.
├─ TexStudio.WinUI.csproj      net8.0-windows / WinUI 3 / 自包含 win-x64
├─ app.manifest                PerMonitorV2 DPI 感知、UTF-8
├─ App.xaml(.cs)               应用入口、全局异常处理、主题与控件样式
├─ MainWindow.xaml(.cs)        主窗口、侧边栏、OCR/截图/数据/更新编排
├─ Models/Models.cs            配置、历史、OCR 响应、更新模型
├─ Services/
│  ├─ SettingsService.cs       配置读写（%APPDATA%\TexStudio\config.json，支持 TEXSTUDIO_DATA_DIR 覆盖）
│  ├─ OcrService.cs            SimpleTex 签名与上传
│  ├─ FormulaService.cs        公式渲染/导出（WebView2 + MathJax）
│  ├─ HotkeyService.cs         全局快捷键
│  ├─ ScreenshotService.cs     原生 Win32 截图（选区、双缓冲、单击选屏）
│  ├─ TrayService.cs           系统托盘
│  ├─ DataService.cs           备份/恢复/缓存/重置
│  ├─ UpdateService.cs         GitHub Releases 检查与下载
│  └─ Logger.cs                文件日志（%APPDATA%\TexStudio\logs\app.log）
├─ Pages/HomePage / HistoryPage / SettingsPage
├─ Assets/web/formula.html     MathJax 页面（本地优先，失败回退 CDN）
├─ Assets/logo.svg|png|ico     透明背景应用 Logo（窗口/托盘/安装包图标）
└─ publish/                    已发布的自包含 win-x64 目录
```

## 构建与运行

环境要求：

- Windows 10 1809 (17763) 及以上，x64
- **.NET 8 SDK**（本机已安装：`C:\Program Files\dotnet\sdk\8.0.428`）
- 可访问 NuGet 以还原 `Microsoft.WindowsAppSDK`、`Microsoft.Windows.SDK.BuildTools`、`Microsoft.Windows.SDK.BuildTools.MSIX`、`Microsoft.Web.WebView2`、`System.Drawing.Common`
- Windows App SDK 运行时随工程自包含发布；公式渲染需要系统安装 **WebView2 Runtime**（Win10/11 一般已内置）

命令：

```powershell
dotnet restore
dotnet build -c Release
# 本地运行
dotnet run -c Debug
# 发布自包含 win-x64 版本（输出到 publish/）
dotnet publish -c Release -r win-x64 --self-contained true -o publish
```

也可用 Visual Studio 2022 打开 `TexStudio.WinUI.csproj`（需安装 Windows 应用 SDK / 桌面开发工作负载）后直接 F5。

`publish/` 中是已构建发布的自包含 x64 可分发目录，运行 `publish/TexStudio.exe` 即可启动。项目内置 `CopyWinUIResourcesToPublish` 目标，发布时会自动把 `*.xbf` 与 `TexStudio.pri` 复制到发布目录。

## 自动发布（GitHub Actions）

仓库内置 `.github/workflows/release-winui.yml`，推送到 `main` 分支（或手动触发 workflow_dispatch）时会自动：

1. 读取现有 `v*` 版本标签与 `TexStudio.WinUI.csproj` 中的版本号，取最大版本并将补丁号加 1；
2. 以该版本号执行 `dotnet publish -c Release -r win-x64 --self-contained true -o publish`（通过 `-p:Version` 写入程序集版本）；
3. 使用 Inno Setup 编译 `installer\TexStudio.iss`，生成 `installer-out\TexStudio-WinUI-{version}-setup.exe`；
4. 以 `v{version}` 创建标签并发布 GitHub Release，上传 Windows 安装程序资产。

发布到：https://github.com/Louaq/TexStudio/releases

## 公式渲染离线化

`Assets/web/formula.html` 会优先加载 `Assets/web/mathjax/tex-svg.js`，不存在时回退到 CDN
`https://cdn.jsdelivr.net/npm/mathjax@3/es5/tex-svg.js`。离线分发时请把 MathJax 3 的
`es5/tex-svg.js` 放到 `Assets/web/mathjax/tex-svg.js`，构建时该目录会原样复制到输出目录。

## 说明与已知差异

- UI 由 React/styled-components 迁移为 WinUI 3 Fluent 控件；保留浅色/深色主题与蓝色强调色体系。
- 旧版“手写识别”只存在于主进程 IPC 与类型定义中，原界面未暴露入口，因此本重写未提供手写面板；OCR 管线与上传预处理保持一致。
- 自动更新沿用仓库 `Louaq/TexStudio` 的 GitHub Releases；后续发布 WinUI 安装包时请保持 Release 资产命名（setup exe / msi / msix），`UpdateService.PickInstallerAsset` 会按此选择并下载安装。
- `Microsoft.Windows.SDK.BuildTools.MSIX` 用于在仅安装 .NET SDK（无 Visual Studio）的环境下提供 WinUI MSIX/PRI 构建任务。
- `TEXSTUDIO_DATA_DIR` 环境变量可覆盖配置/日志目录，便于自动化测试。
