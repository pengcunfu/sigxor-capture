# AGENTS.md

给在本仓库工作的 AI 编码助手（Claude Code / Cursor / Codex 等）的说明，人类贡献者同样适用。
写代码前先读本页；与 `Makefile`、`scripts/verify-version.ps1` 冲突时以脚本实际校验为准。

## 项目

**SigxorCapture**（显示名「燧岚截屏」）：从燧岚工具箱（DevEnv）独立出来的 Windows 截屏工具，纯 .NET 桌面应用：WinForms 托盘宿主 + 原生 WinForms / GDI+ 浮层（`net10.0-windows`），不使用 WPF / WebView2。解决方案是 `SigxorCapture.slnx`。

- `SigxorCapture/`：WinForms 宿主
  - `Program.cs` / `App.cs`：入口（先分发 `--updater` 与 `--capture-check`）与应用上下文（托盘、热键、截屏服务、设置窗、自动更新）
  - `Core/`：纯逻辑（`ShortcutDefinition` 快捷键定义、`PixelRect` 屏幕几何、`HotkeyCaptureState`、`AppSettings` / `CaptureSettings` / `UiSettings`）
  - `Services/`：`GlobalHotkeyService` / `GlobalHotkeyRouter`（低级键盘钩子）、`ScreenService`（多屏与 DPI）、`WindowPlacement`、`SettingsService`、`SettingsMigrator`、`UpdateService` / `Updater`
  - `Toolkit/Capture/`：`RegionSelectorWindow` 选区遮罩、`ScreenshotPreviewWindow` 预览 / 取色、`ScreenshotToolbarWindow` 工具条、`ScreenCaptureService` 屏幕捕获、`ScreenshotService` 流程编排
  - `Toolkit/Ocr/`：`OcrEngine`、`OcrModelManager`、`OcrResultWindow`、`Toolkit/Models/ModelMigration`
  - `Views/`：`SettingsWindow`（常规 / 快捷键 / OCR 模型三页签）、`UpdateProgressDialog`
  - `Infrastructure/`：`AppPaths`、`TrayIconHost`、`SingleInstance`、`AutostartHelper`、`CrashLog`、`AppIcon`、`CursorScreen`、`UiDispatcher`、`StartupHooks`
  - `Diagnostics/`：窗口冒烟探针
- `SigxorCapture.Tests/`：xunit 单元测试，引用宿主工程，只测纯函数 / 序列化 / 文件路径
- `scripts/`：版本、发布、安装包与图标生成脚本
- `installer/`：NSIS 安装脚本（须 UTF-8 with BOM）
- `design/`：应用图标设计源文件

## 常用命令

```bash
make run           # Debug 编译并启动
make build         # Release 全量构建
make test          # 单元测试
make verify        # 校验 VERSION / csproj / CHANGELOG 一致
make publish-zip       # 单文件发布 -> publish/win-x64/
make publish     # 发布并用 NSIS 打安装包 -> publish/SigxorCapture-<ver>-win-x64-setup.exe
.\scripts\bump-version.ps1  # 递增补丁版本并同步 VERSION / csproj / CHANGELOG
make clean         # 清理构建产物
```

## 硬性约定

1. **提交信息用中文**：`类型: 标题` 加详细正文，类型用 `功能:` `修复:` `重构:` `性能:` `文档:` `样式:` `测试:` `杂项:`；**绝不添加 AI 署名**（`Co-Authored-By:`、`Generated with ...`、`Signed-off-by:`）。
2. **`Makefile` 保持纯 ASCII**：`LC_ALL=C grep -c '[^ -~\t]' Makefile` 必须为 `0`，中文写进脚本或文档。
3. **版本号三处同改**：`VERSION`、`SigxorCapture/SigxorCapture.csproj`（`Version` / `AssemblyVersion` / `FileVersion` / `InformationalVersion`）、`CHANGELOG.md`；改完跑 `make verify`。
4. **数据目录**：用户数据在 `文档\FNSoftware\SigxorCapture\`（`settings.json`、`Models\Ocr\`、`Screenshots\`、`Logs\`、`crash.log`）；不要写到 `%LOCALAPPDATA%`。首次启动新目录没有设置时，依次只读导入上一轮改名前的 `文档\FNSoftware\SigXorCapture\settings.json`、更早的 `文档\FNSoftware\SigCapture\settings.json`、旧 DevEnv 数据目录 `文档\FNSoftware\SigXor\` 与更早的独立 SigXor 配置；旧数据不修改、不删除。
5. **品牌**：产品 / 程序集 / 进程 / 产物名为 `SigxorCapture`；命名空间根 `SigxorCapture`。界面显示名（托盘提示、设置窗标题、气泡与开始菜单）为「燧岚截屏」；开始菜单目录统一为无空格的 `SigxorCapture`，目录内只放「燧岚截屏」一个启动快捷方式，不创建英文搜索别名「Sigxor Capture」快捷方式与卸载快捷方式；安装与卸载清理旧版英文别名快捷方式。
6. **界面结构**：全部界面都是原生 WinForms：设置窗 `SettingsWindow`（关闭只隐藏到托盘，`AllowClose` 控制真正关闭），选区 / 预览 / 工具条 / OCR 结果浮窗为无边框置顶窗体。不引入 WPF / XAML，也不引入 WebView2。
7. **原生窗口细则**：截图浮层用 GDI+ 自绘，配色为固定功能性颜色；`UiDispatcher` 负责把钩子回调与后台下载切回 UI 线程；原生窗口按物理像素定位与绘制（`AutoScaleMode.None` + 显式 DPI 缩放，设置窗按 DPI 自动缩放）。
8. **截屏流程**：`GlobalHotkeyService` 安装 `WH_KEYBOARD_LL`，15 秒看门狗定时重挂；`ScreenshotService` 以优先级 300 注册到 `GlobalHotkeyRouter`，支持 `Alt / Ctrl / Ctrl+Shift / Win + \`` 与无修饰 `` ` ``，`Esc` 取消；截图前若前台不是本程序则隐藏自己的窗口（`WindowVisibilityScope`），截图数据用 `System.Drawing.Bitmap`（BitBlt 抓虚拟桌面、`Clone` 裁剪、`Clipboard.SetImage`、PNG 保存）。
9. **OCR 与模型**：`RapidOcrNet` 引擎随程序内置（单文件发布）；`OcrModelManager` 负责从 ModelScope 下载 PP-OCRv6（失败回退 v5）、校验文件大小、复用/迁移旧版 `文档\FNSoftware\SigXorCapture\Models\Ocr`、`文档\FNSoftware\SigCapture\Models\Ocr` 与 `文档\FNSoftware\SigXor\Models\Ocr` 模型；分类器模型从输出目录 `models\v5\` 复制。环境变量 `SIGXORCAPTURE_OCR_MODEL_MIRROR` 可配置模型镜像。
10. **服务层逻辑改动配测试**：格式化断言锁 `InvariantCulture`；一个被测类型一个文件。
11. **自动更新**：`Services/UpdateService.cs` 读取 `https://github.com/pengcunfu/sigxor-capture/releases/latest/download/latest.json`（静态地址，不调用 GitHub API；`SIGXORCAPTURE_UPDATE_MANIFEST` 可覆盖用于联调）；`Services/Updater.cs` 以 `--updater apply|rollback` 第二进程运行（`Program.Main` 最先分发，不抢单实例锁），备份为 `exe.bak`，新版本启动后调用 `Updater.NotifyStartupReady()` 写 `.update_ok`，30 秒看门狗未就绪自动回滚。`.github/workflows/release.yml` 在 `v*` 标签时校验版本、跑测试并发布单文件 exe、安装包与 `latest.json`。
12. **安装包**：`installer/SigxorCapture.nsi` 含中文，必须保存为 UTF-8 with BOM；每用户安装到 `%LOCALAPPDATA%\Programs\SigxorCapture`，开始菜单目录为 `SigxorCapture`（只含「燧岚截屏」一个启动快捷方式，不创建英文别名快捷方式与卸载快捷方式），桌面快捷方式为可选组件且默认不勾选；安装与卸载清理改名前的旧版 `SigXorCapture` 与更早的 `SigCapture` / 「燧岚截屏」快捷方式、旧英文搜索别名快捷方式（`Sigxor Capture` / `SigXor Capture`）、卸载项、自启值与旧安装目录，卸载同时清除 HKCU Run 的 `SigxorCapture` 自启值并保留数据目录。
13. **图标**：源文件在 `design/sigxor-capture-icon/`，`scripts/generate-icon.ps1` 生成各尺寸 PNG / ICO 并同步到 `SigxorCapture/Resources/`；改图标要同时改 SVG、脚本与 `design/sigxor-capture-icon/README.md`。
