# 变更日志

本文件记录 SigxorCapture 的版本变更。格式参考 Keep a Changelog。

## [未发布]

### Added

- 从燧岚工具箱（DevEnv）内置截屏模块独立为单独项目 SigxorCapture（显示名「燧岚截屏」），WinForms 托盘宿主 + 原生截图 / OCR / 取色浮层
- 区域截屏、截图预览与工具条、复制 / 保存 PNG、OCR 文字识别与像素取色
- 选区遮罩支持窗口 / 控件自动检测：悬停高亮光标下的窗口或子控件（蓝色虚线边框 + 物理像素尺寸），单击直接截取，拖动自由框选；悬停时显示像素放大镜与颜色卡片（`C` 复制颜色，`Shift` 切换 RGB / HEX）
- 原生 WinForms 设置窗：常规（开机自启 / 启动检查更新 / 气泡通知）、快捷键（启用 / 修饰键 / 无修饰反引号）、OCR 模型（下载 / 删除 / 打开目录 / 迁移旧版模型）
- 首次启动从旧 DevEnv 数据目录 `文档\FNSoftware\SigXor\` 只读导入设置与 OCR 模型
- 自研自动更新与 NSIS 安装包、窗口冒烟探针 `--capture-check`
- 截屏快捷键系统级绑定与冲突处理：启动与保存设置时用 `RegisterHotKey` 注册快捷键并检测冲突；被其它程序占用时弹出对话框让用户选择「强制占用」（本程序运行期间由低级键盘钩子抢先拦截、屏蔽冲突程序，并记住选择，下次启动不再询问）或切换到其它空闲组合；设置窗快捷键页显示当前绑定状态

### Changed

- 产品英文标识按 `BRAND-01`、`BRAND-07` 由 `SigCapture` 改为 `SigxorCapture`（经 `SigXorCapture` 过渡）：程序集、exe、进程、命名空间、解决方案与工程目录名、安装目录（`%LOCALAPPDATA%\Programs\SigxorCapture`）、卸载注册表键、单实例互斥体、自启值名、环境变量前缀（`SIGXORCAPTURE_*`）、自检探针参数（`--capture-check`）与仓库地址同步更新
- 中文显示名保持「燧岚截屏」；开始菜单目录统一为无空格的 `SigxorCapture`，目录内创建「燧岚截屏」与「Sigxor Capture」两个启动快捷方式，中英文搜索都能命中；不创建卸载快捷方式，卸载改走 Windows「设置 > 应用」
- 桌面快捷方式改为可选组件且默认不勾选；安装与卸载按 `BRAND-08` 清理改名前的 `SigXorCapture` 与更早的 `SigCapture` / 「燧岚截屏」开始菜单目录、快捷方式、桌面快捷方式、卸载项、自启值与旧安装目录
- 安装程序按 `BRAND-05` 调整开始菜单入口：目录 `SigxorCapture` 内只创建「燧岚截屏.lnk」一个启动快捷方式，不再创建英文搜索别名「Sigxor Capture.lnk」；安装与卸载同时清理旧版英文别名快捷方式与历史桌面快捷方式
- 数据目录改为 `文档\FNSoftware\SigxorCapture\`；首次启动新目录没有设置时依次只读导入上一轮改名前的 `文档\FNSoftware\SigXorCapture\settings.json` 与更早的 `文档\FNSoftware\SigCapture\settings.json`（旧目录不修改、不删除）；OCR 模型复用与迁移兼容旧 `SigXorCapture`、`SigCapture` 数据目录，其次为原 `文档\FNSoftware\SigXor\`
- `NOTICE` 产品名修正为 `SigxorCapture`

### Fixed

- 修复点击截图工具条「完成」后全局快捷键失效的问题：热键看门狗原本在线程池线程重挂 `WH_KEYBOARD_LL` 钩子，钩子挂到没有消息泵的线程上后不再收到任何按键；现在看门狗与 `GlobalHotkeyService` 都会切回 UI 线程安装 / 重挂钩子

## [0.1.0] - 2026-12-29

### Added

- 首个独立版本：区域截图、OCR 文字识别、像素取色、托盘常驻、设置窗与自动更新
