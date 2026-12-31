using System.Runtime.InteropServices;
using SigxorCapture.Core;
using SigxorCapture.Infrastructure;

namespace SigxorCapture.Services;

/// <summary>
/// 通过 RegisterHotKey 在系统层面占用截屏快捷键，并据此检测快捷键冲突。
/// 注册失败且错误码为 ERROR_HOTKEY_ALREADY_REGISTERED 时，说明快捷键已被其它程序注册；
/// Windows 不允许跨线程注销别人的注册，因此用户选择「强制占用」后，由低级键盘钩子
/// 抢先拦截该按键（返回已处理），冲突程序运行期间收不到此快捷键。
/// </summary>
public sealed class HotkeyBindingService : IDisposable
{
    public const int ErrorHotkeyAlreadyRegistered = 1409;

    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;
    public const uint ModNoRepeat = 0x4000;

    private const int HotkeyId = 0x5343;
    private const int ProbeHotkeyId = 0x5344;
    private const int WmHotkey = 0x0312;
    private const uint VkOem3 = 0xC0;

    private readonly Action _hotkeyPressed;
    private readonly HotkeyMessageWindow _window;
    private bool _registered;
    private string? _registeredKey;

    /// <summary>hotkeyPressed 在 UI 线程上触发（WM_HOTKEY 由消息循环投递）。</summary>
    public HotkeyBindingService(Action hotkeyPressed)
    {
        _hotkeyPressed = hotkeyPressed;
        _window = new HotkeyMessageWindow(OnHotkeyMessage);
    }

    /// <summary>当前是否已通过 RegisterHotKey 占用快捷键。</summary>
    public bool IsRegistered => _registered;

    /// <summary>当前注册占用的快捷键标识；未注册时为 null。</summary>
    public string? RegisteredKey => _registeredKey;

    /// <summary>
    /// 尝试在系统层面注册快捷键；失败时返回 false 并带出 Win32 错误码。
    /// 会先注销上一个注册。必须在 UI 线程调用（内部会自动切回 UI 线程）。
    /// </summary>
    public bool TryBind(string? modifier, bool allowBareBacktick, out int errorCode)
    {
        errorCode = 0;
        if (!UiDispatcher.CheckAccess())
        {
            bool bound = false;
            int error = 0;
            UiDispatcher.Send(() => bound = TryBind(modifier, allowBareBacktick, out error));
            errorCode = error;
            return bound;
        }

        Unbind();
        if (RegisterHotKey(_window.Handle, HotkeyId, BuildModifiers(modifier, allowBareBacktick), VkOem3))
        {
            _registered = true;
            _registeredKey = ShortcutKey(modifier, allowBareBacktick);
            return true;
        }

        errorCode = Marshal.GetLastWin32Error();
        return false;
    }

    /// <summary>注销当前通过 RegisterHotKey 占用的快捷键。</summary>
    public void Unbind()
    {
        if (!_registered) return;
        if (!UiDispatcher.CheckAccess())
        {
            UiDispatcher.Send(Unbind);
            return;
        }

        UnregisterHotKey(_window.Handle, HotkeyId);
        _registered = false;
        _registeredKey = null;
    }

    /// <summary>探测某个组合当前能否注册（已被其它程序占用则返回 false）。</summary>
    public bool IsShortcutAvailable(string? modifier, bool allowBareBacktick)
    {
        if (!UiDispatcher.CheckAccess())
        {
            bool available = false;
            UiDispatcher.Send(() => available = IsShortcutAvailable(modifier, allowBareBacktick));
            return available;
        }

        string key = ShortcutKey(modifier, allowBareBacktick);
        if (_registered && string.Equals(_registeredKey, key, StringComparison.Ordinal))
            return true;

        if (!RegisterHotKey(_window.Handle, ProbeHotkeyId, BuildModifiers(modifier, allowBareBacktick), VkOem3))
            return false;

        UnregisterHotKey(_window.Handle, ProbeHotkeyId);
        return true;
    }

    private void OnHotkeyMessage()
    {
        // 录制快捷键期间忽略系统热键消息；其它时候属于兜底触发：
        // 正常情况下按键已在低级键盘钩子里被拦截，系统不会再投递 WM_HOTKEY。
        if (HotkeyCaptureState.IsCapturing) return;
        _hotkeyPressed();
    }

    /// <summary>快捷键标识：无修饰反引号为 bare，其余为归一化后的修饰键名。</summary>
    public static string ShortcutKey(string? modifier, bool allowBareBacktick) =>
        allowBareBacktick ? "bare" : ShortcutDefinition.NormalizeCaptureModifier(modifier);

    /// <summary>计算 RegisterHotKey 的 fsModifiers（始终带 MOD_NOREPEAT，长按不重复触发）。</summary>
    public static uint BuildModifiers(string? modifier, bool allowBareBacktick)
    {
        if (allowBareBacktick)
            return ModNoRepeat;

        uint modifiers = ShortcutDefinition.NormalizeCaptureModifier(modifier) switch
        {
            ShortcutDefinition.CaptureCtrl => ModControl,
            ShortcutDefinition.CaptureCtrlShift => ModControl | ModShift,
            ShortcutDefinition.CaptureWin => ModWin,
            _ => ModAlt,
        };
        return modifiers | ModNoRepeat;
    }

    /// <summary>同一个冲突组合上次已选择强制占用时，本次不再弹窗询问。</summary>
    public static bool ShouldSilentlyForce(string? forcedShortcut, string shortcutKey) =>
        !string.IsNullOrEmpty(forcedShortcut)
        && string.Equals(forcedShortcut, shortcutKey, StringComparison.Ordinal);

    /// <summary>生成设置页显示的快捷键绑定状态文案。</summary>
    public static string DescribeBindingStatus(
        bool enabled,
        bool registered,
        bool forced,
        string shortcutDisplay)
    {
        if (!enabled) return "状态：未启用";
        if (registered) return $"状态：已绑定（{shortcutDisplay}）";
        if (forced) return $"状态：已强制占用（{shortcutDisplay}，运行期间屏蔽冲突程序）";
        return "状态：尚未绑定";
    }

    public void Dispose()
    {
        Unbind();
        _window.Destroy();
    }

    private sealed class HotkeyMessageWindow : System.Windows.Forms.NativeWindow
    {
        private readonly Action _onHotkey;

        public HotkeyMessageWindow(Action onHotkey)
        {
            _onHotkey = onHotkey;
            // HWND_MESSAGE：只接收消息的隐藏窗口，不显示在桌面与任务切换中。
            CreateHandle(new System.Windows.Forms.CreateParams { Parent = new IntPtr(-3) });
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == WmHotkey && (int)m.WParam == HotkeyId)
            {
                _onHotkey();
                return;
            }
            base.WndProc(ref m);
        }

        public void Destroy()
        {
            if (Handle != IntPtr.Zero)
                DestroyHandle();
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
