# SigCapture

Windows 上的截屏工具（显示名「燧岚截屏」）：区域截图、OCR 文字识别与像素取色，支持复制到剪贴板与保存 PNG。从燧岚工具箱（DevEnv）内置截屏模块独立出来的纯 .NET 桌面应用：WinForms 托盘宿主 + 原生 WinForms / GDI+ 浮层，不使用 WPF / WebView2。

## 特性

- **区域截屏**：全局热键（默认 `Alt + \``，可改为 `Ctrl + \`` / `Ctrl + Shift + \`` / `Win + \`` 或无修饰 `` ` ``）或托盘菜单触发，拖选屏幕区域。
- **截图预览与工具条**：选区确认后弹出 1:1 预览窗与深色胶囊工具条，可拖动预览并联动移动工具条。
- **复制 / 保存**：一键复制选区图片到剪贴板，或保存为 PNG 到数据目录 `Screenshots\`（默认文件名 `screenshot_yyyyMMdd_HHmmss.png`）。
- **OCR 文字识别**：对选区执行 OCR，结果浮窗展示并可一键复制；OCR 引擎随程序内置，模型（PP-OCRv6 / v5）首次使用时从 ModelScope 下载，可在「设置 → OCR 模型」管理。
- **像素取色**：在预览图上放大镜取色，`Shift` 切换 HEX / RGB，方向键 / WASD 微调，`C` / 左键复制，右键 / `Esc` 退出。
- **托盘常驻**：关闭设置窗只隐藏到托盘，截屏热键继续可用；托盘菜单提供区域截图 / 设置 / 检查更新 / 退出。
- **自动更新**：启动后静默检查 GitHub Releases 的 `latest.json` 清单，发现新版本提示确认后下载 exe、校验 SHA256 并由内嵌更新器替换重启；看门狗 30 秒内未就绪自动回滚到上一版本。

## 目录

| 目录 | 说明 |
|------|------|
| `SigCapture/` | WinForms 托盘宿主：`Program.cs`、`App.cs`、设置窗与更新进度框 |
| `SigCapture/Core/` | 纯逻辑：快捷键定义、屏幕几何、快捷键录制状态、设置模型 |
| `SigCapture/Services/` | 全局低级键盘钩子与路由、多屏几何、窗口定位、设置与迁移、自动更新 / 更新器 |
| `SigCapture/Toolkit/Capture/` | 选区遮罩、截图预览 / 取色、工具条、屏幕捕获与截图服务 |
| `SigCapture/Toolkit/Ocr/` | OCR 引擎、模型管理与识别结果窗 |
| `SigCapture/Infrastructure/` | 数据目录、托盘、单实例、开机自启、崩溃日志、UI 线程调度 |
| `SigCapture/Diagnostics/` | 窗口冒烟探针 |
| `SigCapture.Tests/` | xunit 单元测试（快捷键归一化、更新清单解析） |
| `installer/` | NSIS 安装包脚本 |
| `scripts/` | 版本校验、递增、发布、NSIS 打包、停止进程与图标生成脚本 |
| `design/` | 应用图标与设计说明 |

数据目录：`文档\FNSoftware\SigCapture\`（`settings.json`、`Models\Ocr\`、`Screenshots\`、`Logs\`、`crash.log`）。首次启动会从旧 DevEnv 数据目录 `文档\FNSoftware\SigXor\` 只读导入设置与 OCR 模型。

## 安装

从 [Releases](https://github.com/pengcunfu/sigcapture/releases) 下载：

- **NSIS 安装包** `SigCapture-<版本>-win-x64-setup.exe`：双击安装，每用户安装无需管理员权限，创建开始菜单快捷方式与可选桌面快捷方式，并提供卸载程序。卸载不会删除 `文档\FNSoftware\SigCapture\` 中的用户数据。
- **单文件版** `SigCapture-<版本>-win-x64.exe`：框架依赖单文件，下载后直接运行即可。

两种方式都需要目标机器已安装 .NET 10 Desktop Runtime（x64）。

## 常用命令

```bash
make run          # Debug 编译并启动
make build        # Release 编译整个解决方案
make test         # 单元测试
make verify       # 校验 VERSION / csproj / CHANGELOG 一致
make publish      # 单文件发布 -> publish/win-x64/
make installer    # 发布并用 NSIS 打安装包 -> publish/SigCapture-<版本>-win-x64-setup.exe
make bump-version # 递增补丁版本并同步 VERSION / csproj / CHANGELOG
make clean        # 清理构建产物
```

## 系统要求

- Windows 10 / 11 x64
- .NET 10 Desktop Runtime（框架依赖发布）

## 许可

Apache-2.0，见 [LICENSE](LICENSE) 与 [NOTICE](NOTICE)。
