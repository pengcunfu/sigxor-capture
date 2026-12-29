# 截屏图标

SigCapture 的应用图标：天蓝色圆角方块 + 白色取景框四角与中心圆。

## 文件

| 文件 | 说明 |
|------|------|
| `sigcapture-icon.svg` | 主图标矢量源文件（1024×1024 画布） |
| `sigcapture.ico` | 多尺寸图标（16 / 24 / 32 / 48 / 64 / 128 / 256） |
| `png/sigcapture-{16,24,32,48,64,128,256}.png` | 各尺寸透明背景 PNG |

## 颜色

| 元素 | 颜色 |
|------|------|
| 圆角方块背景 | `#0284C7` |
| 取景框与中心圆 | `#FFFFFF` |

## 使用

- 窗口 / exe / 托盘图标：`SigCapture/Resources/icon.ico`
- 重新生成：运行 `scripts/generate-icon.ps1`（路径数据内嵌在脚本中，需与 `sigcapture-icon.svg` 同步）
