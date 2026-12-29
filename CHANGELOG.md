# 变更日志

本文件记录 SigCapture 的版本变更。格式参考 Keep a Changelog。

## [未发布]

### Added

- 从燧岚工具箱（DevEnv）内置截屏模块独立为单独项目 SigCapture（显示名「燧岚截屏」），WinForms 托盘宿主 + 原生截图 / OCR / 取色浮层
- 区域截屏、截图预览与工具条、复制 / 保存 PNG、OCR 文字识别与像素取色
- 原生 WinForms 设置窗：常规（开机自启 / 启动检查更新 / 气泡通知）、快捷键（启用 / 修饰键 / 无修饰反引号）、OCR 模型（下载 / 删除 / 打开目录 / 迁移旧版模型）
- 首次启动从旧 DevEnv 数据目录 `文档\FNSoftware\SigXor\` 只读导入设置与 OCR 模型
- 自研自动更新与 NSIS 安装包、窗口冒烟探针 `--sigcapture-smoke`

## [0.1.0] - 2026-12-29

### Added

- 首个独立版本：区域截图、OCR 文字识别、像素取色、托盘常驻、设置窗与自动更新
