using SigxorCapture.Core;
using SigxorCapture.Infrastructure;
using SigxorCapture.Services;
using SigxorCapture.Toolkit.Capture;
using SigxorCapture.Views;
using Forms = System.Windows.Forms;

namespace SigxorCapture;

/// <summary>
/// 应用上下文：截屏服务、全局热键、托盘与设置窗装配都在这里完成。
/// 关闭设置窗只隐藏到托盘，截屏热键继续可用；只有显式退出或自更新才真正结束进程。
/// </summary>
internal sealed class App : ApplicationContext
{
    private SynchronizationContext _uiContext;
    private readonly SettingsService _settings = new();
    private readonly GlobalHotkeyRouter _hotkeyRouter = new();
    private readonly ScreenService _screens = new();
    private readonly GlobalHotkeyService _hotkeys;
    private readonly HotkeyBindingService _hotkeyBinding;
    private readonly ScreenshotService _screenshotService;
    private System.Threading.Timer? _hotkeyWatchdog;
    private TrayIconHost? _tray;
    private SettingsWindow? _settingsWindow;
    private bool _exiting;

    /// <summary>当前应用实例，供更新服务请求干净退出。</summary>
    public static App? Current { get; private set; }

    public App()
    {
        Current = this;
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

        AppPaths.EnsureCreated();
        if (SettingsMigrator.TryMigrate(_settings.Current))
            _settings.Save();
        AutostartHelper.Set(_settings.Current.AutoStartEnabled);

        _hotkeys = new GlobalHotkeyService
        {
            KeyDown = _hotkeyRouter.HandleKeyDown,
            KeyUp = _hotkeyRouter.HandleKeyUp,
        };
        _screenshotService = new ScreenshotService(_settings, _hotkeyRouter, _screens);
        _screenshotService.NotificationRequested += (title, message) =>
            PostToUi(() => Notify(title, message));
        // 系统热键消息兜底：正常情况下按键已在低级键盘钩子里被拦截并直接触发截屏。
        _hotkeyBinding = new HotkeyBindingService(() => PostToUi(StartCapture));

        _hotkeys.Install();
        StartHotkeyWatchdog();

        _tray = new TrayIconHost(AppPaths.DisplayName, AppIcon.LoadFormIcon());
        _tray.ScreenshotRequested += () => PostToUi(StartCapture);
        _tray.SettingsRequested += () => PostToUi(ShowSettings);
        _tray.CheckUpdateRequested += () => PostToUi(() => _ = CheckForUpdatesAsync());
        _tray.ExitRequested += () => PostToUi(ExitApp);

        // 创建托盘后 WinForms 已安装 WindowsFormsSynchronizationContext，用它把跨线程回调切回 UI 线程。
        _uiContext = SynchronizationContext.Current ?? _uiContext;
        SingleInstance.StartActivateListener(_uiContext, ShowSettings);

        if (!StartupHooks.SilentStart)
            ShowSettings();

        // 启动时在系统层面绑定截屏快捷键；有冲突时等窗口显示后弹窗让用户选择。
        PostToUi(() => ApplyCaptureShortcut(VisibleSettingsWindow()));

        NotifyStartupHooks();
        _ = RunAutoUpdateCheckAsync();
    }

    #region 截屏

    public void StartCapture()
    {
        if (_exiting)
            return;
        try
        {
            _screenshotService.StartCapture();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "StartCapture");
        }
    }

    #endregion

    #region 设置

    public void ShowSettings()
    {
        if (_exiting)
            return;

        if (_settingsWindow is null || _settingsWindow.IsDisposed)
        {
            SettingsWindow window = new(_settings, OnSettingsSaved);
            window.FormClosed += (_, _) =>
            {
                if (ReferenceEquals(_settingsWindow, window))
                    _settingsWindow = null;
            };
            _settingsWindow = window;
        }

        try
        {
            _settingsWindow.Show();
            if (_settingsWindow.WindowState == Forms.FormWindowState.Minimized)
                _settingsWindow.WindowState = Forms.FormWindowState.Normal;
            _settingsWindow.Activate();
            UpdateBindingStatus();
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "ShowSettings");
        }
    }

    private void OnSettingsSaved()
    {
        _settings.Save();
        AutostartHelper.Set(_settings.Current.AutoStartEnabled);
        ApplyCaptureShortcut(VisibleSettingsWindow());
        _settingsWindow?.RefreshShortcutFromSettings();
        UpdateBindingStatus();
    }

    #endregion

    #region 热键

    /// <summary>
    /// 绑定截屏快捷键。快捷键必须绑定成功：系统层面注册失败（被其它程序占用）时，
    /// 让用户选择「强制占用」（由低级键盘钩子抢先拦截，运行期间屏蔽冲突程序）或切换到其它组合。
    /// 强制占用会写入设置，下次启动仍冲突时不再重复询问。
    /// </summary>
    private void ApplyCaptureShortcut(Forms.IWin32Window? owner)
    {
        CaptureSettings capture = _settings.Current.Capture;
        if (!capture.Enabled)
        {
            _hotkeyBinding.Unbind();
            if (capture.ForcedShortcut is not null)
            {
                capture.ForcedShortcut = null;
                _settings.Save();
            }
            UpdateBindingStatus();
            return;
        }

        // 改选的新组合也可能被别的程序占用，这里循环询问直到绑定成功或选择强制占用。
        for (int attempt = 0; attempt < 16; attempt++)
        {
            string modifier = capture.Modifier;
            bool bare = capture.AllowBareBacktick;
            string key = HotkeyBindingService.ShortcutKey(modifier, bare);

            if (_hotkeyBinding.TryBind(modifier, bare, out int errorCode))
            {
                if (capture.ForcedShortcut is not null)
                {
                    capture.ForcedShortcut = null;
                    _settings.Save();
                }
                _hotkeys.ReinstallImmediate();
                UpdateBindingStatus();
                return;
            }

            if (HotkeyBindingService.ShouldSilentlyForce(capture.ForcedShortcut, key))
            {
                // 上次启动已对同一组合选择强制占用，保持静默，由低级钩子抢先拦截按键。
                _hotkeys.ReinstallImmediate();
                UpdateBindingStatus();
                return;
            }

            string display = ShortcutDefinition.FormatCaptureModifier(modifier, bare);
            HotkeyConflictChoice choice;
            using (var dialog = new HotkeyConflictDialog(
                       display, errorCode, modifier, bare, _hotkeyBinding.IsShortcutAvailable))
            {
                dialog.ShowDialog(owner);
                choice = dialog.Choice;
            }

            if (choice.ForceTakeOver)
            {
                capture.ForcedShortcut = key;
                _settings.Save();
                _hotkeys.ReinstallImmediate();
                UpdateBindingStatus();
                return;
            }

            capture.Modifier = ShortcutDefinition.NormalizeCaptureModifier(choice.Modifier);
            capture.AllowBareBacktick = choice.AllowBareBacktick;
            capture.ForcedShortcut = null;
            _settings.Save();
            _settingsWindow?.RefreshShortcutFromSettings();
        }
    }

    private void UpdateBindingStatus()
    {
        CaptureSettings capture = _settings.Current.Capture;
        string display = ShortcutDefinition.FormatCaptureModifier(capture.Modifier, capture.AllowBareBacktick);
        bool registered = _hotkeyBinding.IsRegistered;
        bool forced = !registered
            && HotkeyBindingService.ShouldSilentlyForce(
                capture.ForcedShortcut,
                HotkeyBindingService.ShortcutKey(capture.Modifier, capture.AllowBareBacktick));
        _settingsWindow?.SetBindingStatus(
            HotkeyBindingService.DescribeBindingStatus(capture.Enabled, registered, forced, display));
    }

    /// <summary>
    /// 低级键盘钩子看门狗。Windows 在钩子回调超过 LowLevelHooksTimeout 后会静默卸载
    /// WH_KEYBOARD_LL，且没有 API 能查询状态；定时重挂一次代价可以忽略。
    /// </summary>
    private void StartHotkeyWatchdog()
    {
        _hotkeyWatchdog = new System.Threading.Timer(
            _ =>
            {
                if (_exiting) return;

                // 定时器回调在线程池线程；低级键盘钩子必须在有消息泵的 UI 线程重挂，
                // 否则钩子虽然挂上了却收不到按键，快捷键会失效。
                UiDispatcher.Post(() =>
                {
                    if (!_exiting)
                        _hotkeys.Reinstall();
                });
            },
            null,
            TimeSpan.FromSeconds(15),
            TimeSpan.FromSeconds(15));
    }

    #endregion

    #region 更新

    private void NotifyStartupHooks()
    {
        if (!string.IsNullOrEmpty(StartupHooks.UpdatedTo))
            Notify("已更新", $"{AppPaths.DisplayName}已更新到 v{StartupHooks.UpdatedTo}。");
        else if (!string.IsNullOrEmpty(StartupHooks.RolledBackFrom))
            Notify("更新已回滚",
                $"新版本 v{StartupHooks.RolledBackFrom} 启动失败，已回滚到 v{StartupHooks.RolledBackTo}。",
                Forms.ToolTipIcon.Warning);
        else if (StartupHooks.ManualRollback)
            Notify("已回滚", "已恢复到上一版本。", Forms.ToolTipIcon.Warning);
    }

    private async Task RunAutoUpdateCheckAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(5));
            if (_exiting || !_settings.Current.CheckUpdatesOnStartup)
                return;
            await UpdateService.CheckAndApplyAsync(silent: true, owner: VisibleSettingsWindow());
        }
        catch (Exception ex)
        {
            CrashLog.Write(ex, "AutoUpdateCheck");
        }
    }

    public async Task CheckForUpdatesAsync()
    {
        await UpdateService.CheckAndApplyAsync(silent: false, owner: VisibleSettingsWindow());
    }

    private Forms.Form? VisibleSettingsWindow() =>
        _settingsWindow is { Visible: true, IsDisposed: false } ? _settingsWindow : null;

    #endregion

    private void Notify(string title, string message, Forms.ToolTipIcon icon = Forms.ToolTipIcon.Info)
    {
        if (!_settings.Current.Ui.ShowNotifications)
            return;
        _tray?.ShowBalloon(title, message, icon);
    }

    /// <summary>请求主进程干净退出（供更新器替换 exe 前调用）。</summary>
    public void RequestExit()
    {
        if (_exiting)
            return;
        try
        {
            _uiContext.Post(_ => ExitApp(), null);
        }
        catch
        {
            ExitApp();
        }
    }

    private void PostToUi(Action action)
    {
        if (_exiting)
            return;
        try
        {
            _uiContext.Post(_ =>
            {
                try { action(); }
                catch (Exception ex) { CrashLog.Write(ex, "UiDispatch"); }
            }, null);
        }
        catch
        {
            // 上下文已释放时忽略
        }
    }

    private void ExitApp()
    {
        if (_exiting)
            return;
        _exiting = true;

        SingleInstance.Dispose();

        try { _hotkeyWatchdog?.Dispose(); _hotkeyWatchdog = null; } catch { }
        try { _screenshotService.Dispose(); } catch { }
        try { _hotkeyBinding.Dispose(); } catch { }
        try { _hotkeys.Dispose(); } catch { }

        if (_settingsWindow is not null)
        {
            _settingsWindow.AllowClose = true;
            try { _settingsWindow.Close(); } catch { }
            try { _settingsWindow.Dispose(); } catch { }
            _settingsWindow = null;
        }

        try { _tray?.Dispose(); } catch { }
        _tray = null;

        ExitThread();
    }
}
