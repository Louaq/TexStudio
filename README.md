# TexStudio OCR

<img src="Assets/icon.png" alt="TexStudio OCR" width="64" />

TexStudio OCR 是一款面向 Windows 的数学公式识别工具。通过截图或上传图片调用 SimpleTex OCR，将公式转换为可编辑的 LaTeX 代码，并在本地实时预览，适用于论文写作、数学笔记和公式录入。

[下载安装包](https://github.com/Louaq/TexStudio/releases/latest) · [问题反馈](https://github.com/Louaq/TexStudio/issues) · [SimpleTex](https://simpletex.cn/)

## 功能特性

- **公式识别** — 支持区域截图和本地图片上传，识别结果自动填入 LaTeX 编辑器。
- **实时预览** — 使用 CSharpMath 和 SkiaSharp 原生渲染，支持离线预览、实时编辑和长公式缩放。
- **公式复制** — 支持原始 LaTeX、行内公式、独立公式、`equation` 环境和 MathML 五种格式。
- **历史记录** — 自动保存成功识别的公式并去重，支持预览、复制、复用及删除。
- **桌面集成** — 支持全局快捷键、多显示器截图、窗口置顶和系统托盘。
- **个性化设置** — 支持浅色和深色主题、自定义快捷键以及侧边栏排序。
- **数据管理** — 支持配置与历史记录备份、恢复、缓存清理及软件更新检查。

## 安装与使用

### 安装

1. 前往 [GitHub Releases](https://github.com/Louaq/TexStudio/releases) 下载 `TexStudio-WinUI-*-setup.exe`。
2. 运行安装程序并启动 TexStudio OCR。

软件适用于 Windows 10（1809）及更高版本的 x64 系统，发布包包含所需的 .NET 和 Windows App SDK 运行时。

### 配置 API

1. 登录 [SimpleTex](https://simpletex.cn/)，在 API 管理中获取 APP ID 和 APP Secret。
2. 打开 TexStudio OCR 的设置页面，填写两个字段并点击「保存 API 设置」。
3. 返回主页，上传图片或截图识别。

公式识别需要联网并使用有效的 SimpleTex API 凭据。HTTP 402 表示账户没有可用的识别资源，请检查资源包和账户余额。

### 使用公式

识别完成后，可在左侧编辑 LaTeX，右侧会实时预览公式。点击「复制 LaTeX」即可选择所需格式，将公式复制到剪贴板。

| 默认快捷键 | 功能 |
| --- | --- |
| `Alt+A` | 截图识别 |
| `Alt+S` | 上传图片 |
| `Esc` | 取消截图 |

支持 PNG、JPG、JPEG、BMP、GIF 和 WebP 图片，单个上传文件最大为 10 MB。快捷键可在设置中修改。

## 技术栈

| 模块 | 技术 |
| --- | --- |
| 桌面应用 | C#、.NET 8、WinUI 3 |
| 公式识别 | SimpleTex OCR API |
| 公式预览 | CSharpMath、SkiaSharp |
| MathML 转换 | WebView2、MathJax 3 |
| 屏幕截图与快捷键 | Win32 API |
| 安装与发布 | Inno Setup、GitHub Actions |

公式预览在本地完成。复制 MathML 时需要 WebView2 Runtime，并按需加载 MathJax。可将 MathJax 3 的 `es5/tex-svg.js` 放入 `Assets/web/mathjax/`，使 MathML 转换也能从本地加载引擎。

## 从源码构建

需要 Windows x64、.NET 8 SDK 以及可访问 NuGet 的网络环境。

```powershell
git clone https://github.com/Louaq/TexStudio.git
cd TexStudio
dotnet restore TexStudio.WinUI.csproj
dotnet publish TexStudio.WinUI.csproj -c Release -r win-x64 --self-contained true -o publish
```

编译发布完成后，运行 `publish/TexStudio.exe`。也可使用 Visual Studio 2022 打开 `TexStudio.WinUI.csproj` 进行开发。

仓库通过 [GitHub Actions](.github/workflows/release-winui.yml) 自动构建 Windows x64 发布包、生成 Inno Setup 安装程序，并递增版本号发布到 GitHub Releases。

## 本地数据

| 内容 | 默认路径 |
| --- | --- |
| 配置及历史记录 | `%APPDATA%/TexStudio/config.json` |
| 应用日志 | `%APPDATA%/TexStudio/logs/app.log` |

配置文件和备份可能包含 API 凭据，请妥善保管。可在设置页面打开数据目录和日志目录，执行备份、恢复及缓存清理。

## 开源许可

本项目采用 [MIT License](LICENSE)。
