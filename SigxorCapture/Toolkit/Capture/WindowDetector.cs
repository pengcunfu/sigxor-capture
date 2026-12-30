using System.Runtime.InteropServices;
using System.Text;
using SigxorCapture.Core;

namespace SigxorCapture.Toolkit.Capture;

/// <summary>
/// 光标下的窗口 / 控件检测（纯 Win32）：按 Z 序枚举顶层窗口，跳过本进程、不可见、
/// 被 DWM 隐藏（cloaked）与桌面根窗口，再用 ChildWindowFromPointEx 下钻到最深的子控件。
/// 顶层窗口优先用 DWM 扩展边框，去掉 Win10 / Win11 窗口四周不可见的缩放边框。
/// 全部是轻量系统调用，可在鼠标移动时逐帧调用。
/// </summary>
public static class WindowDetector
{
    private const uint GwHwndNext = 2;
    private const int GwlExStyle = -20;
    private const long WsExTransparent = 0x00000020L;
    private const int DwmwaExtendedFrameBounds = 9;
    private const int DwmwaCloaked = 14;
    private const uint CwpSkipInvisible = 0x0001;
    private const uint CwpSkipDisabled = 0x0002;
    private const uint CwpSkipTransparent = 0x0004;
    private const int MaxChildDepth = 16;

    /// <summary>返回光标下窗口 / 控件在屏幕坐标系中的物理像素矩形；光标在桌面空白处时返回 null。</summary>
    public static PixelRect? DetectAtPoint(int screenX, int screenY, PixelRect virtualBounds)
    {
        if (virtualBounds.IsEmpty || !virtualBounds.Contains(screenX, screenY))
            return null;

        uint ownPid = (uint)Environment.ProcessId;
        IntPtr hwnd = GetTopWindow(IntPtr.Zero);
        while (hwnd != IntPtr.Zero)
        {
            if (TryGetTopLevelHit(hwnd, screenX, screenY, ownPid, virtualBounds, out PixelRect topRect))
            {
                IntPtr child = FindDeepestChild(hwnd, screenX, screenY, virtualBounds);
                if (child != IntPtr.Zero
                    && TryGetChildRect(child, screenX, screenY, virtualBounds, out PixelRect childRect)
                    && childRect.Width >= 2 && childRect.Height >= 2)
                {
                    return childRect;
                }
                return topRect;
            }
            hwnd = GetWindow(hwnd, GwHwndNext);
        }
        return null;
    }

    private static bool TryGetTopLevelHit(
        IntPtr hwnd, int screenX, int screenY, uint ownPid, PixelRect bounds, out PixelRect rect)
    {
        rect = default;
        if (hwnd == IntPtr.Zero)
            return false;

        _ = GetWindowThreadProcessId(hwnd, out uint pid);
        if (pid == ownPid)
            return false;
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd))
            return false;

        long exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
        if ((exStyle & WsExTransparent) != 0)
            return false;

        if (!TryGetWindowRect(hwnd, bounds, out PixelRect raw) || !raw.Contains(screenX, screenY))
            return false;

        if (IsDesktopRootClass(GetClassNameText(hwnd)))
            return false;
        if (IsCloaked(hwnd))
            return false;

        if (TryGetExtendedFrameBounds(hwnd, bounds, out PixelRect frame))
        {
            // 光标落在窗口不可见的缩放边框上时，视为没有命中该窗口，继续找下层窗口。
            if (!frame.Contains(screenX, screenY))
                return false;
            rect = frame;
            return true;
        }

        rect = raw;
        return true;
    }

    private static IntPtr FindDeepestChild(IntPtr top, int screenX, int screenY, PixelRect bounds)
    {
        IntPtr current = top;
        if (!TryGetWindowRect(current, bounds, out PixelRect currentRect))
            return IntPtr.Zero;

        IntPtr deepest = IntPtr.Zero;
        for (int depth = 0; depth < MaxChildDepth; depth++)
        {
            var point = new NativePoint { X = screenX, Y = screenY };
            if (!ScreenToClient(current, ref point))
                break;

            IntPtr child = ChildWindowFromPointEx(
                current, point, CwpSkipInvisible | CwpSkipDisabled | CwpSkipTransparent);
            if (child == IntPtr.Zero || child == current)
                break;
            if (!TryGetChildRect(child, screenX, screenY, bounds, out PixelRect childRect))
                break;
            if (childRect.Width > currentRect.Width || childRect.Height > currentRect.Height)
                break;

            deepest = child;
            current = child;
            currentRect = childRect;
        }
        return deepest;
    }

    private static bool TryGetChildRect(IntPtr hwnd, int screenX, int screenY, PixelRect bounds, out PixelRect rect)
    {
        if (!TryGetWindowRect(hwnd, bounds, out rect))
            return false;
        return rect.Contains(screenX, screenY);
    }

    private static bool TryGetWindowRect(IntPtr hwnd, PixelRect bounds, out PixelRect rect)
    {
        rect = default;
        if (!GetWindowRect(hwnd, out NativeRect native))
            return false;
        rect = ClampToBounds(native.Left, native.Top, native.Right, native.Bottom, bounds);
        return !rect.IsEmpty;
    }

    private static bool TryGetExtendedFrameBounds(IntPtr hwnd, PixelRect bounds, out PixelRect rect)
    {
        rect = default;
        if (DwmGetWindowAttribute(
                hwnd, DwmwaExtendedFrameBounds, out NativeRect native, Marshal.SizeOf<NativeRect>()) != 0)
        {
            return false;
        }
        rect = ClampToBounds(native.Left, native.Top, native.Right, native.Bottom, bounds);
        return !rect.IsEmpty;
    }

    private static bool IsCloaked(IntPtr hwnd)
    {
        if (DwmGetWindowAttribute(hwnd, DwmwaCloaked, out int cloaked, sizeof(int)) != 0)
            return false;
        return cloaked != 0;
    }

    private static string GetClassNameText(IntPtr hwnd)
    {
        var buffer = new StringBuilder(64);
        int length = GetClassName(hwnd, buffer, buffer.Capacity);
        return length > 0 ? buffer.ToString(0, length) : string.Empty;
    }

    /// <summary>把原生矩形裁剪到虚拟桌面范围；与范围无交集时返回 default。</summary>
    public static PixelRect ClampToBounds(int left, int top, int right, int bottom, PixelRect bounds)
    {
        int l = Math.Max(left, bounds.X);
        int t = Math.Max(top, bounds.Y);
        int r = Math.Min(right, bounds.Right);
        int b = Math.Min(bottom, bounds.Bottom);
        return r <= l || b <= t ? default : PixelRect.FromLtrb(l, t, r, b);
    }

    /// <summary>桌面根窗口（Progman / WorkerW）不作为可选目标，否则桌面空白处也会被整屏高亮。</summary>
    public static bool IsDesktopRootClass(string? className) =>
        string.Equals(className, "Progman", StringComparison.Ordinal)
        || string.Equals(className, "WorkerW", StringComparison.Ordinal);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetTopWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hWnd);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect lpRect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ScreenToClient(IntPtr hWnd, ref NativePoint lpPoint);

    [DllImport("user32.dll")]
    private static extern IntPtr ChildWindowFromPointEx(IntPtr hWndParent, NativePoint pt, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "GetClassNameW")]
    private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out NativeRect pvAttribute, int cbAttribute);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}
