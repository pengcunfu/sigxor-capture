using System.Runtime.InteropServices;
using SigxorCapture.Core;
using SigxorCapture.Infrastructure;

namespace SigxorCapture.Services;

/// <summary>全局低级键盘钩子：过滤注入事件，分发按下/抬起。</summary>
public sealed class GlobalHotkeyService : IDisposable
{
    public const int VK_SPACE = 0x20;
    public const int VK_ESCAPE = 0x1B;
    public const int VK_OEM_3 = 0xC0;

    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint LLKHF_INJECTED = 0x10;
    private const uint LLKHF_EXTENDED = 0x01;

    /// <summary>仅自检使用：允许 SendInput / keybd_event 注入的按键进入热键路由。</summary>
    private static readonly bool AllowInjectedHotkeys = string.Equals(
        Environment.GetEnvironmentVariable("SIGXORCAPTURE_ALLOW_INJECTED_HOTKEYS"),
        "1",
        StringComparison.Ordinal);

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    private readonly LowLevelKeyboardProc _proc;
    private IntPtr _hookId;
    private long _lastEventTick;

    public Func<int, bool>? KeyDown;
    public Func<int, bool>? KeyUp;

    public bool IsInstalled => _hookId != IntPtr.Zero;

    public GlobalHotkeyService() => _proc = HookCallback;

    public bool Install()
    {
        if (_hookId != IntPtr.Zero) return true;

        // WH_KEYBOARD_LL 的回调由系统投递到安装线程的消息循环；线程池线程没有消息泵，
        // 钩子挂上去也永远收不到按键，所以统一回到 UI 线程安装。
        if (!UiDispatcher.CheckAccess())
        {
            bool installed = false;
            UiDispatcher.Send(() => installed = Install());
            return installed;
        }

        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        return _hookId != IntPtr.Zero;
    }

    public void Uninstall()
    {
        if (_hookId == IntPtr.Zero) return;
        UnhookWindowsHookEx(_hookId);
        _hookId = IntPtr.Zero;
    }

    /// <summary>
    /// 重新挂载钩子（必须在有消息泵的 UI 线程调用）。
    /// Windows 在低级钩子回调超过 LowLevelHooksTimeout 时会静默卸载 WH_KEYBOARD_LL，
    /// 且没有 API 能查询钩子是否还在；UI 线程被 WebView2 初始化等阻塞时
    /// 就会触发，表现为截图偶发失灵。宿主用定时器周期性调用这里。
    /// </summary>
    public bool Reinstall() => ReinstallCore(defer: true);

    /// <summary>
    /// 立即重挂钩子（不因刚按过键而推迟）。SetWindowsHookEx 会把新钩子插到钩子链最前面，
    /// 切换 / 强制占用快捷键后调用它，让本程序优先于其它钩子收到按键。
    /// </summary>
    public bool ReinstallImmediate() => ReinstallCore(defer: false);

    private bool ReinstallCore(bool defer)
    {
        // 看门狗定时器等后台线程也必须切回 UI 线程：在无线程消息循环的线程上重挂，
        // 新钩子不会再收到任何按键，快捷键会彻底失效。
        if (!UiDispatcher.CheckAccess())
        {
            bool reinstalled = false;
            UiDispatcher.Send(() => reinstalled = ReinstallCore(defer));
            return reinstalled;
        }

        // 刚有按键（连续打字）时跳过这一轮，避免在按下与抬起之间换钩子。
        // 钩子已经被系统卸载时收不到事件，_lastEventTick 不会更新，不受影响。
        if (defer && ShouldDeferReinstall(Environment.TickCount64, Volatile.Read(ref _lastEventTick)))
            return IsInstalled;

        Uninstall();
        return Install();
    }

    /// <summary>距上一次按键不足 1 秒时推迟重挂，避免在按下与抬起之间更换钩子。</summary>
    public static bool ShouldDeferReinstall(long nowTick, long lastEventTick) =>
        nowTick - lastEventTick < 1000;

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && lParam != IntPtr.Zero)
        {
            var data = Marshal.PtrToStructure<KbdLlHookStruct>(lParam);
            bool injected = (data.flags & LLKHF_INJECTED) != 0;

            // 默认忽略注入按键，避免自己注入文字时再次触发热键；
            // SIGXORCAPTURE_ALLOW_INJECTED_HOTKEYS=1 仅用于自动化自检。
            if (!injected || AllowInjectedHotkeys)
            {
                Volatile.Write(ref _lastEventTick, Environment.TickCount64);
                bool isDown = wParam == (IntPtr)WM_KEYDOWN || wParam == (IntPtr)WM_SYSKEYDOWN;
                bool isUp = wParam == (IntPtr)WM_KEYUP || wParam == (IntPtr)WM_SYSKEYUP;

                // 有些输入栈把左右 Alt / Ctrl / Shift 报成通用 VK_MENU 等；这里统一修正成
                // 左右专用码，方便按左右修饰键区分的处理器。
                int vkCode = ShortcutDefinition.NormalizeModifierKey(
                    (int)data.vkCode, (data.flags & LLKHF_EXTENDED) != 0);

                // 处理器异常不能冒泡到低级钩子回调：既会让这次按键卡住，
                // 也可能让系统直接丢弃钩子。
                if (isDown && InvokeSafely(KeyDown, vkCode))
                    return (IntPtr)1;

                if (isUp && InvokeSafely(KeyUp, vkCode))
                    return (IntPtr)1;
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static bool InvokeSafely(Func<int, bool>? handler, int vkCode)
    {
        if (handler is null) return false;
        try
        {
            return handler(vkCode);
        }
        catch
        {
            return false;
        }
    }

    public void Dispose() => Uninstall();

    [StructLayout(LayoutKind.Sequential)]
    private struct KbdLlHookStruct
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
