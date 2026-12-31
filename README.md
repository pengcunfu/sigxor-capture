<img src="SigxorCapture/Resources/icon-256.png" width="96" alt="SigxorCapture 图标" />

# SigxorCapture

[![Release](https://img.shields.io/github/v/release/pengcunfu/sigxor-capture?label=release)](https://github.com/pengcunfu/sigxor-capture/releases/latest)
[![License](https://img.shields.io/github/license/pengcunfu/sigxor-capture?label=license)](LICENSE)
[![Release workflow](https://img.shields.io/github/actions/workflow/status/pengcunfu/sigxor-capture/release.yml?label=release%20workflow)](https://github.com/pengcunfu/sigxor-capture/actions/workflows/release.yml)
![Platform](https://img.shields.io/badge/platform-Windows%2010%20%7C%2011%20x64-blue)

Windows 上的截屏工具（显示名「燧岚截屏」）：区域截图、OCR 文字识别与像素取色，支持复制到剪贴板与保存 PNG。从燧岚工具箱（DevEnv）内置截屏模块独立出来的纯 .NET 桌面应用：WinForms 托盘宿主 + 原生 WinForms / GDI+ 浮层，不使用 WPF / WebView2。

## 特性

- **区域截屏**：全局热键（默认 `Alt + \``，可改为 `Ctrl + \`` / `Ctrl + Shift + \`` / `Win + \`` 或无修饰 `` ` ``）或托盘菜单触发，拖选屏幕区域。
- **窗口 / 控件自动检测**：选区遮罩上悬停时自动高亮光标下的窗口或子控件（蓝色虚线边框 + 物理像素尺寸），单击直接截取该窗口 / 控件，拖动仍可自由框选；悬停时跟随光标显示像素放大镜与颜色卡片，`C` 复制颜色，`Shift` 切换 RGB / HEX。
- **截图预览与工具条**：选区确认后弹出 1:1 预览窗与深色胶囊工具条，可拖动预览并联动移动工具条。
- **复制 / 保存**：一键复制选区图片到剪贴板，或保存为 PNG 到数据目录 `Screenshots\`（默认文件名 `screenshot_yyyyMMdd_HHmmss.png`）。
- **OCR 文字识别**：对选区执行 OCR，结果浮窗展示并可一键复制；OCR 引擎随程序内置，模型（PP-OCRv6 / v5）首次使用时从 ModelScope 下载，可在「设置 → OCR 模型」管理。
- **像素取色**：在预览图上放大镜取色，`Shift` 切换 HEX / RGB，方向键 / WASD 微调，`C` / 左键复制，右键 / `Esc` 退出。
- **托盘常驻**：关闭设置窗只隐藏到托盘，截屏热键继续可用；托盘菜单提供区域截图 / 设置 / 检查更新 / 退出。
- **自动更新**：启动后静默检查 GitHub Releases 的 `latest.json` 清单，发现新版本提示确认后下载 exe、校验 SHA256 并由内嵌更新器替换重启；看门狗 30 秒内未就绪自动回滚到上一版本。

## 目录

| 目录 | 说明 |
|------|------|
| `SigxorCapture/` | WinForms 托盘宿主：`Program.cs`、`App.cs`、设置窗与更新进度框 |
| `SigxorCapture/Core/` | 纯逻辑：快捷键定义、屏幕几何、快捷键录制状态、设置模型 |
| `SigxorCapture/Services/` | 全局低级键盘钩子与路由、多屏几何、窗口定位、设置与迁移、自动更新 / 更新器 |
| `SigxorCapture/Toolkit/Capture/` | 选区遮罩、截图预览 / 取色、工具条、屏幕捕获与截图服务 |
| `SigxorCapture/Toolkit/Ocr/` | OCR 引擎、模型管理与识别结果窗 |
| `SigxorCapture/Infrastructure/` | 数据目录、托盘、单实例、开机自启、崩溃日志、UI 线程调度 |
| `SigxorCapture/Diagnostics/` | 窗口冒烟探针 |
| `SigxorCapture.Tests/` | xunit 单元测试（快捷键归一化、更新清单解析） |
| `installer/` | NSIS 安装包脚本 |
| `scripts/` | 版本校验、递增、发布、NSIS 打包、停止进程与图标生成脚本 |
| `design/` | 应用图标与设计说明 |

数据目录：`文档\FNSoftware\SigxorCapture\`（`settings.json`、`Models\Ocr\`、`Screenshots\`、`Logs\`、`crash.log`）。首次启动没有设置时，会依次只读导入上一轮改名前的 `文档\FNSoftware\SigXorCapture\settings.json`、更早的 `文档\FNSoftware\SigCapture\settings.json`，若仍没有则从旧 DevEnv 数据目录 `文档\FNSoftware\SigXor\` 只读导入设置与 OCR 模型；旧目录不修改、不删除。

## 安装

从 [Releases](https://github.com/pengcunfu/sigxor-capture/releases) 下载：

- **NSIS 安装包** `SigxorCapture-<版本>-win-x64-setup.exe`：双击安装，每用户安装无需管理员权限，开始菜单目录为 `SigxorCapture`，只含「燧岚截屏」一个启动快捷方式（不再创建英文搜索别名快捷方式，升级时自动清理旧别名）；桌面快捷方式为可选组件且默认不勾选；不创建卸载快捷方式，卸载走 Windows「设置 > 应用」。卸载不会删除 `文档\FNSoftware\SigxorCapture\` 中的用户数据。
- **单文件版** `SigxorCapture-<版本>-win-x64.exe`：框架依赖单文件，下载后直接运行即可。

两种方式都需要目标机器已安装 .NET 10 Desktop Runtime（x64）。

## 快速开始

运行程序后按全局热键（默认 `Alt + \``）拖选屏幕区域，或从托盘菜单选择「区域截屏」；预览窗可复制、保存或执行 OCR。

## 常用命令

```bash
make run          # Debug 编译并启动
make build        # Release 编译整个解决方案
make test         # 单元测试
make verify       # 校验 VERSION / csproj / CHANGELOG 一致
make publish-zip      # 单文件发布 -> publish/win-x64/
make publish    # 发布并用 NSIS 打安装包 -> publish/SigxorCapture-<版本>-win-x64-setup.exe
.\scripts\bump-version.ps1 # 递增补丁版本并同步 VERSION / csproj / CHANGELOG
make clean        # 清理构建产物
```

## 系统要求

- Windows 10 / 11 x64
- .NET 10 Desktop Runtime（框架依赖发布）

## 参与贡献

欢迎提交 [Issue](https://github.com/pengcunfu/sigxor-capture/issues) 与 Pull Request：

1. Fork 本仓库并创建特性分支。
2. 保持改动聚焦，并在 [CHANGELOG.md](CHANGELOG.md) 中记录用户可见变更（`COMMIT-06`）。
3. 提交前运行 `make verify` 与 `make test`，确保全部通过。
4. 提交 Pull Request，说明改动内容与验证方式；提交信息使用中文，格式为 `类型: 标题`（如 `功能: ...`、`修复: ...`、`重构: ...`）。

开发约定、常用命令与文档索引见 [AGENTS.md](AGENTS.md)。

## 安全

发现安全漏洞请勿在公开 Issue 中披露，请通过 [GitHub Security Advisories](https://github.com/pengcunfu/sigxor-capture/security/advisories/new) 私下报告，或邮件联系 <contact@fireneb.com>。

截图、OCR 结果与设置保存在本机 `文档\FNSoftware\SigxorCapture\`，程序不收集、不上传使用数据；联网仅用于检查更新与下载 OCR 模型。

## 许可证

本项目采用 [Apache License 2.0](LICENSE) 许可，随包附带 [NOTICE](NOTICE)。版权归属 pengcunfu，第三方依赖的许可证见各依赖项目。
