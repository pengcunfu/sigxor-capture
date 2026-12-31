using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using SigxorCapture.Core;
using SigxorCapture.Infrastructure;
using SigxorCapture.Services;
using SigxorCapture.Toolkit.Annotation;
using SigxorCapture.Toolkit.Ocr;
using Forms = System.Windows.Forms;

namespace SigxorCapture.Toolkit.Capture;

public sealed class ScreenshotService : IDisposable
{
    private const int MaxLongSteps = 80;
    private const int MaxLongHeight = 20000;
    private const long MaxLongDurationMs = 60000;
    private const int MouseEventWheel = 0x0800;
    private const int WheelNotch = 120;

    private readonly SettingsService _settings;
    private readonly ScreenService _screens;
    private readonly IDisposable _hotkeyRegistration;
    private WindowVisibilityScope? _visibility;
    private RegionSelectorWindow? _selector;
    private ScreenshotPreviewWindow? _preview;
    private ScreenshotToolbarWindow? _toolbar;
    private OcrResultWindow? _ocrWindow;
    private LongCaptureOverlayWindow? _longOverlay;
    private OcrEngine? _ocrEngine;
    private string? _lastPickedColor;
    private Bitmap? _fullImage;
    private Bitmap? _regionImage;
    private PixelRect _virtualBounds;
    private bool _ocrBusy;
    private PixelRect _selectionScreenRect;
    private bool _isCapturing;
    private bool _closing;
    private bool _disposed;
    private bool _longCaptureRunning;
    private bool _longCaptureCancel;

    public ScreenshotService(
        SettingsService settings,
        GlobalHotkeyRouter router,
        ScreenService screens)
    {
        _settings = settings;
        _screens = screens;
        _hotkeyRegistration = router.Register(300, OnKeyDown, OnKeyUp);
    }

    public event Action<string, string>? NotificationRequested;

    public bool IsCapturing => _isCapturing;

    private bool OnKeyDown(int vkCode)
    {
        if (_disposed) return false;

        if (vkCode == GlobalHotkeyService.VK_OEM_3)
        {
            CaptureSettings capture = _settings.Current.Capture;
            if (!capture.Enabled) return false;
            if (!MatchesCaptureShortcut(capture)) return false;
            if (_isCapturing) return true;
            UiDispatcher.Post(StartCapture);
            return true;
        }

        if (vkCode == GlobalHotkeyService.VK_ESCAPE)
        {
            if (_isCapturing)
            {
                UiDispatcher.Post(HandleEscapeKey);
                return true;
            }
        }

        return false;
    }

    private bool OnKeyUp(int vkCode) => false;

    /// <summary>
    /// Esc 的分级处理：先结束取色 / 取消长截图，再交给选区窗、工具条菜单、标注交互，
    /// 最后才结束整个截图流程。
    /// </summary>
    private void HandleEscapeKey()
    {
        if (_disposed) return;

        if (_preview?.IsColorPicking == true)
        {
            EndColorPick();
            return;
        }

        if (_longCaptureRunning)
        {
            _longCaptureCancel = true;
            return;
        }

        if (_selector is not null)
        {
            CancelCapture();
            return;
        }

        if (_toolbar?.CloseOpenMenu() == true)
            return;

        if (_preview is not null)
        {
            if (_preview.IsEscapeSuppressed)
                return;
            if (_preview.HasPendingInteraction)
            {
                _preview.HandleEscape();
                SyncToolbarState();
                return;
            }
        }

        if (_isCapturing)
            CancelCapture();
    }

    private bool MatchesCaptureShortcut(CaptureSettings capture)
    {
        bool ctrl = IsDown(VkControl) || IsDown(VkLControl) || IsDown(VkRControl);
        bool alt = IsDown(VkMenu) || IsDown(VkLMenu) || IsDown(VkRMenu);
        bool shift = IsDown(VkShift);
        bool win = IsDown(VkLWin) || IsDown(VkRWin);

        if (capture.AllowBareBacktick)
            return !ctrl && !alt && !shift && !win;

        return ShortcutDefinition.NormalizeCaptureModifier(capture.Modifier) switch
        {
            ShortcutDefinition.CaptureCtrl =>
                IsCtrlForScreenshot() && !alt && !shift && !win,
            ShortcutDefinition.CaptureCtrlShift =>
                IsCtrlForScreenshot() && shift && !alt && !win,
            ShortcutDefinition.CaptureWin =>
                win && !ctrl && !alt && !shift,
            _ =>
                IsAltForScreenshot() && !ctrl && !shift && !win,
        };
    }

    private static bool IsAltForScreenshot() =>
        IsDown(VkMenu) || IsDown(VkLMenu) || IsDown(VkRMenu);

    private static bool IsCtrlForScreenshot() =>
        IsDown(VkControl) || IsDown(VkLControl) || IsDown(VkRControl);

    public async void StartCapture()
    {
        if (_disposed || _isCapturing) return;
        _isCapturing = true;

        try
        {
            _virtualBounds = _screens.VirtualBounds;

            // 待截取的目标就是我们自己的窗口（更新窗在前台）时不要隐藏它们，
            // 否则用户想截取窗口内容，拍到的却只是底下的桌面。
            if (!IsOwnProcessForeground())
                _visibility = WindowVisibilityScope.HideOwnedWindows();
            if (_visibility is { HiddenCount: > 0 })
                await Task.Delay(150);

            if (!_isCapturing) return;

            _fullImage = ScreenCaptureService.CaptureVirtualDesktop();
            if (_fullImage is null)
            {
                Notify("截屏失败", "无法获取屏幕图像。");
                FinishCapture();
                return;
            }

            double scale = _screens.GetScaleForPoint(
                _virtualBounds.X + _virtualBounds.Width / 2,
                _virtualBounds.Y + _virtualBounds.Height / 2);

            _selector = new RegionSelectorWindow(_fullImage, _virtualBounds, scale);
            _selector.SelectionConfirmed += OnSelectionConfirmed;
            _selector.SelectionCancelled += OnSelectionCancelled;
            _selector.Show();
            _selector.Activate();
            PrewarmSelectionResultWindows();
        }
        catch (Exception ex)
        {
            Notify("截屏失败", ex.Message);
            FinishCapture();
        }
    }

    private async void OnSelectionConfirmed(object? sender, PixelRect localRect)
    {
        if (_disposed || _fullImage is null || !_isCapturing) return;

        bool longRequested = _selector?.LongScreenshotRequested == true;
        var screenRect = new PixelRect(
            _virtualBounds.X + localRect.X,
            _virtualBounds.Y + localRect.Y,
            localRect.Width,
            localRect.Height);

        try
        {
            if (longRequested)
            {
                CloseSelector();
                await RunScrollCaptureAsync(screenRect);
                return;
            }

            Bitmap? region = ScreenCaptureService.Crop(_fullImage, localRect);
            if (region is null)
            {
                Notify("截屏失败", "无法裁剪选区。");
                FinishCapture();
                return;
            }

            _regionImage = region;
            _selectionScreenRect = screenRect;

            // 先显示预览与工具条，再关掉选区窗，中间不露出未遮罩的桌面，避免松手后闪一下。
            OpenPreviewAndToolbar();
            CloseSelector();
        }
        catch (Exception ex)
        {
            Notify("截屏失败", ex.Message);
            FinishCapture();
        }
    }

    /// <summary>
    /// 滚动长截图：把光标移到选区内逐格滚轮向下，逐帧截取选区并与上一帧对齐拼接，
    /// 直到画面不再变化、无法对齐、达到限制或用户按 Esc / 右键结束。
    /// </summary>
    private async Task RunScrollCaptureAsync(PixelRect region)
    {
        _longCaptureRunning = true;
        _longCaptureCancel = false;

        var overlay = new LongCaptureOverlayWindow(_screens);
        _longOverlay = overlay;
        overlay.StopRequested += OnLongCaptureStopRequested;
        overlay.ShowAt(region);
        overlay.SetStatus("滚动截图中… 向下滚动页面", "Esc / 右键结束");
        bool overlayInsideRegion = overlay.Bounds.Intersects(region);

        var frames = new List<ScrollFrame>();
        var segments = new List<ScrollSegment>();
        Bitmap? result = null;
        bool cancelled = false;

        try
        {
            // 关闭选区窗后稍等片刻，确保桌面恢复原样再取首帧。
            await Task.Delay(90);
            if (!_isCapturing)
                return;

            ScrollFrame? first = await CaptureLongFrameAsync(region, overlay, overlayInsideRegion);
            if (first is null)
            {
                Notify("长截图失败", "无法捕获选区画面。");
                FinishCapture();
                return;
            }

            frames.Add(first);
            segments.Add(new ScrollSegment(first, 0, first.Height, 0));
            int totalHeight = first.Height;
            ScrollFrame lastAccepted = first;

            GetCursorPos(out NativePoint originalCursor);
            SetCursorPos(region.X + region.Width / 2, region.Y + region.Height / 2);

            int step = 0;
            int stallCount = 0;
            int delayMs = 320;
            long startTicks = Environment.TickCount64;

            try
            {
                RefreshLongOverlay(overlay, totalHeight);

                while (!_longCaptureCancel && _isCapturing
                    && step < MaxLongSteps && totalHeight < MaxLongHeight
                    && Environment.TickCount64 - startTicks < MaxLongDurationMs)
                {
                    step++;
                    ScrollWheelDown();
                    await Task.Delay(delayMs);
                    if (_longCaptureCancel || !_isCapturing) break;

                    ScrollFrame? next = await CaptureLongFrameAsync(region, overlay, overlayInsideRegion);
                    if (next is null) break;
                    frames.Add(next);

                    if (ScrollStitcher.FramesEqual(
                            lastAccepted.Pixels, lastAccepted.Width, lastAccepted.Height, lastAccepted.Stride,
                            next.Pixels, next.Height, next.Stride))
                    {
                        // 页面没有继续滚动（到底 / 滚轮未生效）：多等一会儿再试，连续无变化则结束。
                        stallCount++;
                        if (stallCount >= 2) break;
                        delayMs = Math.Min(700, delayMs + 150);
                        continue;
                    }

                    int overlap = ScrollStitcher.FindOverlap(
                        lastAccepted.Pixels, lastAccepted.Width, lastAccepted.Height, lastAccepted.Stride,
                        next.Pixels, next.Width, next.Height, next.Stride);
                    int newRows = next.Height - overlap;
                    if (overlap <= 0 || newRows < 2)
                    {
                        // 无法与上一帧对齐（滚动幅度过大或画面突变）：保留已拼接部分结束。
                        break;
                    }

                    stallCount = 0;
                    delayMs = 320;
                    segments.Add(new ScrollSegment(next, overlap, newRows, totalHeight));
                    totalHeight += newRows;
                    lastAccepted = next;
                    RefreshLongOverlay(overlay, totalHeight);
                }
            }
            finally
            {
                SetCursorPos(originalCursor.X, originalCursor.Y);
            }

            cancelled = _longCaptureCancel && segments.Count <= 1;
            if (_isCapturing && !cancelled)
                result = ComposeLongImage(region.Width, totalHeight, segments);
        }
        catch (Exception ex)
        {
            Notify("长截图失败", ex.Message);
        }
        finally
        {
            CloseLongOverlay();
            foreach (ScrollFrame frame in frames)
                frame.Dispose();
            _longCaptureRunning = false;
        }

        if (!_isCapturing)
        {
            result?.Dispose();
            return;
        }

        if (cancelled || result is null)
        {
            result?.Dispose();
            FinishCapture();
            return;
        }

        _regionImage = result;
        _selectionScreenRect = region;
        OpenPreviewAndToolbar();
    }

    private void OnLongCaptureStopRequested(object? sender, EventArgs e) => _longCaptureCancel = true;

    private static async Task<ScrollFrame?> CaptureLongFrameAsync(
        PixelRect region,
        LongCaptureOverlayWindow overlay,
        bool overlayInsideRegion)
    {
        bool suspended = false;
        if (overlayInsideRegion && !overlay.IsDisposed && overlay.Visible)
        {
            overlay.SuspendOverlay();
            suspended = true;
            await Task.Delay(60);
        }

        Bitmap? bitmap = null;
        try
        {
            bitmap = ScreenCaptureService.CaptureScreenRect(region);
            if (bitmap is null) return null;
            byte[] pixels = ReadPixels(bitmap, out int stride);
            return new ScrollFrame(bitmap, pixels, stride);
        }
        catch
        {
            bitmap?.Dispose();
            return null;
        }
        finally
        {
            if (suspended && !overlay.IsDisposed)
                overlay.ResumeOverlay();
        }
    }

    private static byte[] ReadPixels(Bitmap bitmap, out int stride)
    {
        var rect = new Rectangle(0, 0, bitmap.Width, bitmap.Height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format32bppRgb);
        try
        {
            stride = data.Stride;
            int length = stride * bitmap.Height;
            byte[] buffer = new byte[length];
            Marshal.Copy(data.Scan0, buffer, 0, length);
            return buffer;
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private static void ScrollWheelDown() =>
        mouse_event(MouseEventWheel, 0, 0, -WheelNotch, UIntPtr.Zero);

    private static void RefreshLongOverlay(LongCaptureOverlayWindow overlay, int totalHeight)
    {
        if (overlay.IsDisposed) return;
        overlay.SetStatus("滚动截图中… 向下滚动页面", $"已拼接 {totalHeight}px · Esc / 右键结束");
    }

    private static Bitmap? ComposeLongImage(int width, int totalHeight, List<ScrollSegment> segments)
    {
        if (width <= 0 || totalHeight <= 0 || segments.Count == 0)
            return null;

        var result = new Bitmap(width, totalHeight, PixelFormat.Format32bppRgb);
        try
        {
            using Graphics g = Graphics.FromImage(result);
            g.CompositingMode = CompositingMode.SourceCopy;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            foreach (ScrollSegment segment in segments)
            {
                var dest = new Rectangle(0, segment.DestY, width, segment.Height);
                var src = new Rectangle(0, segment.SrcTop, width, segment.Height);
                g.DrawImage(segment.Frame.Bitmap, dest, src, GraphicsUnit.Pixel);
            }
            return result;
        }
        catch
        {
            result.Dispose();
            return null;
        }
    }

    private sealed class ScrollFrame : IDisposable
    {
        public ScrollFrame(Bitmap bitmap, byte[] pixels, int stride)
        {
            Bitmap = bitmap;
            Pixels = pixels;
            Stride = stride;
        }

        public Bitmap Bitmap { get; }

        public byte[] Pixels { get; }

        public int Stride { get; }

        public int Width => Bitmap.Width;

        public int Height => Bitmap.Height;

        public void Dispose() => Bitmap.Dispose();
    }

    private readonly record struct ScrollSegment(ScrollFrame Frame, int SrcTop, int Height, int DestY);

    private void PrewarmSelectionResultWindows()
    {
        // 选区窗显示后利用空闲时间只构造（不显示）预览窗和工具条，
        // 等确认选区时省掉窗体首次构造耗时，避免松手瞬间顿一下。
        UiDispatcher.Post(() =>
        {
            if (_disposed || !_isCapturing || _selector is null) return;
            _preview ??= new ScreenshotPreviewWindow();
            _toolbar ??= new ScreenshotToolbarWindow(_screens);
        });
    }

    private void OnSelectionCancelled(object? sender, EventArgs e) => FinishCapture();

    private void OpenPreviewAndToolbar()
    {
        if (_regionImage is null) return;

        double scale = _screens.GetScaleForPoint(
            _selectionScreenRect.X + _selectionScreenRect.Width / 2,
            _selectionScreenRect.Y + _selectionScreenRect.Height / 2);

        _preview ??= new ScreenshotPreviewWindow();
        _preview.DragPositionChanged += OnPreviewPositionChanged;
        _preview.FormClosed += OnPreviewClosed;
        _preview.ColorCopied += OnColorCopied;
        _preview.ColorPickEnded += OnColorPickEnded;
        _preview.StateChanged += OnPreviewStateChanged;
        _preview.ShowAt(_regionImage, _selectionScreenRect, scale);

        _toolbar ??= new ScreenshotToolbarWindow(_screens);
        _toolbar.OcrRequested += OnOcrRequested;
        _toolbar.ColorPickRequested += OnColorPickRequested;
        _toolbar.CopyRequested += OnCopyRequested;
        _toolbar.SaveRequested += OnSaveRequested;
        _toolbar.DoneRequested += OnDoneRequested;
        _toolbar.ToolRequested += OnToolRequested;
        _toolbar.UndoRequested += OnUndoRequested;
        _toolbar.RedoRequested += OnRedoRequested;
        _toolbar.StyleChanged += OnStyleChanged;
        _toolbar.ShowAt(_selectionScreenRect);
        _toolbar.SetIdle();
        _toolbar.SetOcrEnabled(true);
        _toolbar.SetColorPickEnabled(true);
        SyncToolbarState();
    }

    private void OnPreviewStateChanged(object? sender, EventArgs e) => SyncToolbarState();

    private void SyncToolbarState()
    {
        if (_toolbar is null || _preview is null) return;
        AnnotationTool tool = _preview.Tool;
        bool textActive = tool == AnnotationTool.Text || _preview.SelectedShape is TextShape;
        _toolbar.SetAnnotationState(
            tool,
            _preview.ActiveStyle,
            _preview.CanUndo,
            _preview.CanRedo,
            textActive);
    }

    private void OnToolRequested(object? sender, AnnotationTool tool)
    {
        if (_preview is null) return;
        _preview.SetTool(tool);
        SyncToolbarState();
    }

    private void OnUndoRequested(object? sender, EventArgs e)
    {
        _preview?.Undo();
        SyncToolbarState();
    }

    private void OnRedoRequested(object? sender, EventArgs e)
    {
        _preview?.Redo();
        SyncToolbarState();
    }

    private void OnStyleChanged(object? sender, AnnotationStyle style)
    {
        if (_preview is null) return;
        _preview.ApplyStyle(style);
        SyncToolbarState();
    }

    /// <summary>把原图与当前标注合成为独立位图副本（调用方负责释放）。</summary>
    private Bitmap? RenderOutput()
    {
        if (_preview is { IsDisposed: false } preview && preview.Visible)
        {
            Bitmap? output = preview.CommitAndRender();
            if (output is not null)
            {
                SyncToolbarState();
                return output;
            }
        }

        if (_regionImage is null) return null;
        return ScreenCaptureService.Crop(
            _regionImage, new PixelRect(0, 0, _regionImage.Width, _regionImage.Height));
    }

    private void OnPreviewPositionChanged(object? sender, PixelRect rect)
    {
        _selectionScreenRect = rect;
        _toolbar?.MoveNear(rect);
        _ocrWindow?.MoveTo(rect);
    }

    private void OnPreviewClosed(object? sender, EventArgs e)
    {
        if (_closing) return;
        FinishCapture();
    }

    private void OnCopyRequested(object? sender, EventArgs e)
    {
        using Bitmap? output = RenderOutput();
        if (output is null) return;
        bool copied = ScreenCaptureService.CopyToClipboard(output);
        FinishCapture();
        Notify(copied ? "已复制" : "复制失败",
            copied ? "选区图片已复制到剪贴板。" : "无法写入剪贴板。");
    }

    private void OnSaveRequested(object? sender, EventArgs e)
    {
        using Bitmap? output = RenderOutput();
        if (output is null) return;

        try
        {
            Directory.CreateDirectory(AppPaths.ScreenshotsDirectory);
            using var dialog = new Forms.SaveFileDialog
            {
                Title = "保存截图",
                Filter = "PNG 图片|*.png",
                DefaultExt = ".png",
                AddExtension = true,
                FileName = $"screenshot_{DateTime.Now:yyyyMMdd_HHmmss}.png",
                InitialDirectory = AppPaths.ScreenshotsDirectory,
            };

            Forms.DialogResult result = _toolbar is null ? dialog.ShowDialog() : dialog.ShowDialog(_toolbar);
            if (result != Forms.DialogResult.OK) return;

            ScreenCaptureService.SavePng(output, dialog.FileName);
            _toolbar?.ShowToast($"已保存: {Path.GetFileName(dialog.FileName)}");
            Notify("已保存", dialog.FileName);
        }
        catch (Exception ex)
        {
            _toolbar?.ShowToast("保存失败");
            Notify("保存失败", ex.Message);
        }
    }

    private void OnDoneRequested(object? sender, EventArgs e) => FinishCapture();

    private async void OnOcrRequested(object? sender, EventArgs e)
    {
        if (_regionImage is null || _ocrBusy || _ocrWindow is not null) return;

        Bitmap? output = RenderOutput();
        if (output is null) return;

        _ocrBusy = true;
        ShowOcrResultDialog();

        try
        {
            _ocrEngine ??= new OcrEngine();
            string? text = await _ocrEngine.RecognizeAsync(
                output,
                message => UiDispatcher.Post(() => _ocrWindow?.SetBusy(message)));

            if (string.IsNullOrWhiteSpace(text))
            {
                string failure = _ocrEngine?.LastError ?? "未识别到文字";
                _ocrWindow?.ShowFailure(failure);
                Notify("OCR", failure);
            }
            else
            {
                _ocrWindow?.ShowResult(text);
                Notify("OCR 识别完成", "已弹出识别结果窗口。");
            }
        }
        catch (Exception ex)
        {
            string message = ex is FileNotFoundException or DllNotFoundException or TypeLoadException
                ? "OCR 引擎组件加载失败，请重新安装程序。"
                : ex.Message;
            _ocrWindow?.ShowFailure($"识别失败：{message}");
            Notify("OCR 识别失败", message);
        }
        finally
        {
            output.Dispose();
            _ocrBusy = false;
        }
    }

    private void OnColorPickRequested(object? sender, EventArgs e)
    {
        if (_preview is null || _regionImage is null || _preview.IsColorPicking || _ocrBusy) return;

        // 取色直接在截图预览图上进行，预览保持可见；工具条暂时收起避免干扰。
        if (_toolbar is not null)
            _toolbar.Hide();

        _lastPickedColor = null;
        _preview.StartColorPick();
    }

    private void OnColorCopied(object? sender, string value) => _lastPickedColor = value;

    private void OnColorPickEnded(object? sender, EventArgs e)
    {
        if (_closing) return;
        RestoreAfterColorPick();
    }

    private void EndColorPick() => _preview?.StopColorPick();

    private void RestoreAfterColorPick()
    {
        if (!_isCapturing) return;

        if (_preview is { Visible: false })
            _preview.Show();
        if (_toolbar is not null)
        {
            if (!_toolbar.Visible)
                _toolbar.Show();
            _toolbar.MoveNear(_selectionScreenRect);
        }

        if (!string.IsNullOrEmpty(_lastPickedColor))
        {
            _toolbar?.ShowToast($"已复制 {_lastPickedColor}");
            Notify("已复制颜色", _lastPickedColor);
            _lastPickedColor = null;
        }
    }

    private void ShowOcrResultDialog()
    {
        if (_ocrWindow is not null) return;

        // 保留截图预览，让识别结果浮在图片上方；预览与结果窗同为 Topmost，
        // 由 OcrResultWindow 显示后自行抬到最前（见 ShowBusy）。
        CloseToolbar();

        var window = new OcrResultWindow(_screens);
        _ocrWindow = window;
        window.FormClosed += OnOcrWindowClosed;
        window.ShowBusy("正在准备 OCR 模型...", _selectionScreenRect);
    }

    private void OnOcrWindowClosed(object? sender, EventArgs e)
    {
        if (sender is OcrResultWindow window)
            window.FormClosed -= OnOcrWindowClosed;
        _ocrWindow = null;
        if (!_closing) FinishCapture();
    }

    public void CancelCapture()
    {
        if (!_isCapturing) return;
        _longCaptureCancel = true;
        FinishCapture();
    }

    private void FinishCapture()
    {
        if (_closing) return;
        _closing = true;
        _longCaptureCancel = true;
        try
        {
            CloseSelector();
            CloseLongOverlay();
            CloseOcrWindow();
            ClosePreview();
            CloseToolbar();
            _regionImage?.Dispose();
            _fullImage?.Dispose();
            _regionImage = null;
            _fullImage = null;
            _selectionScreenRect = default;
            _isCapturing = false;
            _visibility?.Restore();
            _visibility = null;
        }
        finally
        {
            _closing = false;
        }
    }

    private void CloseSelector()
    {
        if (_selector is null) return;
        RegionSelectorWindow selector = _selector;
        _selector = null;
        selector.SelectionConfirmed -= OnSelectionConfirmed;
        selector.SelectionCancelled -= OnSelectionCancelled;
        CloseWindowSafely(selector);
    }

    private void CloseLongOverlay()
    {
        if (_longOverlay is null) return;
        LongCaptureOverlayWindow overlay = _longOverlay;
        _longOverlay = null;
        overlay.StopRequested -= OnLongCaptureStopRequested;
        CloseWindowSafely(overlay);
    }

    private void ClosePreview()
    {
        if (_preview is null) return;
        ScreenshotPreviewWindow preview = _preview;
        _preview = null;
        preview.DragPositionChanged -= OnPreviewPositionChanged;
        preview.FormClosed -= OnPreviewClosed;
        preview.ColorCopied -= OnColorCopied;
        preview.ColorPickEnded -= OnColorPickEnded;
        preview.StateChanged -= OnPreviewStateChanged;
        CloseWindowSafely(preview);
    }

    /// <summary>关闭原生浮窗（未显示过的窗体同样可以安全 Close）。</summary>
    private static void CloseWindowSafely(Forms.Form window)
    {
        try
        {
            if (!window.IsDisposed)
                window.Close();
        }
        catch
        {
        }
    }

    private void CloseToolbar()
    {
        if (_toolbar is null) return;
        ScreenshotToolbarWindow toolbar = _toolbar;
        _toolbar = null;
        toolbar.OcrRequested -= OnOcrRequested;
        toolbar.ColorPickRequested -= OnColorPickRequested;
        toolbar.CopyRequested -= OnCopyRequested;
        toolbar.SaveRequested -= OnSaveRequested;
        toolbar.DoneRequested -= OnDoneRequested;
        toolbar.ToolRequested -= OnToolRequested;
        toolbar.UndoRequested -= OnUndoRequested;
        toolbar.RedoRequested -= OnRedoRequested;
        toolbar.StyleChanged -= OnStyleChanged;
        CloseWindowSafely(toolbar);
    }

    private void CloseOcrWindow()
    {
        if (_ocrWindow is null) return;
        OcrResultWindow window = _ocrWindow;
        _ocrWindow = null;
        window.FormClosed -= OnOcrWindowClosed;
        CloseWindowSafely(window);
    }

    private void Notify(string title, string message)
    {
        if (_settings.Current.Ui.ShowNotifications)
            NotificationRequested?.Invoke(title, message);
    }

    private static bool IsDown(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    /// <summary>前台窗口是否属于本程序（截屏时据此决定要不要隐藏自己的浮窗）。</summary>
    private static bool IsOwnProcessForeground()
    {
        IntPtr foreground = GetForegroundWindow();
        if (foreground == IntPtr.Zero) return false;

        _ = GetWindowThreadProcessId(foreground, out uint processId);
        return processId == (uint)Environment.ProcessId;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _hotkeyRegistration.Dispose();
        FinishCapture();
        if (!_ocrBusy)
        {
            _ocrEngine?.Dispose();
            _ocrEngine = null;
        }
        _disposed = true;
    }

    private const int VkShift = 0x10;
    private const int VkControl = 0x11;
    private const int VkMenu = 0x12;
    private const int VkLControl = 0xA2;
    private const int VkRControl = 0xA3;
    private const int VkLMenu = 0xA4;
    private const int VkRMenu = 0xA5;
    private const int VkLWin = 0x5B;
    private const int VkRWin = 0x5C;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern void mouse_event(uint dwFlags, uint dx, uint dy, int dwData, UIntPtr dwExtraInfo);

    [DllImport("user32.dll")]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);
}
