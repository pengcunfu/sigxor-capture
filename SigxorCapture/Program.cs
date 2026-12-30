using SigxorCapture.Diagnostics;
using SigxorCapture.Infrastructure;
using SigxorCapture.Services;
using Forms = System.Windows.Forms;

namespace SigxorCapture;

/// <summary>应用入口：先分发更新器模式与自检探针，再初始化 WinForms 并运行托盘宿主上下文。</summary>
internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 更新/回滚助手模式：作为独立进程运行，不初始化界面，也不抢单实例锁。
        if (args.Length > 0 && string.Equals(args[0], "--updater", StringComparison.OrdinalIgnoreCase))
        {
            Environment.Exit(Updater.Run(args.Skip(1).ToArray()));
            return;
        }

        // 窗口冒烟探针：实例化各原生窗口后退出，不建托盘。
        int smokeIndex = Array.FindIndex(
            args, a => string.Equals(a, SigxorCaptureSmokeProbe.Argument, StringComparison.OrdinalIgnoreCase));
        if (smokeIndex >= 0)
        {
            string report = smokeIndex + 1 < args.Length ? args[smokeIndex + 1] : "";
            Environment.Exit(SigxorCaptureSmokeProbe.Run(
                string.IsNullOrWhiteSpace(report) || report.StartsWith("--", StringComparison.Ordinal)
                    ? []
                    : [report]));
            return;
        }

        StartupHooks.ParseArgs(args);

        Forms.Application.SetHighDpiMode(Forms.HighDpiMode.PerMonitorV2);
        Forms.Application.EnableVisualStyles();
        Forms.Application.SetCompatibleTextRenderingDefault(false);
        Forms.Application.SetUnhandledExceptionMode(Forms.UnhandledExceptionMode.CatchException);
        Forms.Application.ThreadException += (_, e) => CrashLog.Write(e.Exception, "UI");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => CrashLog.Write(e.ExceptionObject as Exception, "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            CrashLog.Write(e.Exception, "Task");
            e.SetObserved();
        };
        UiDispatcher.Initialize();

        if (!SingleInstance.TryStartAsPrimary())
            return;

        AppPaths.EnsureCreated();

        // 通知更新器看门狗：本次启动已成功完成初始化（标记出现才不会被自动回滚）
        Updater.NotifyStartupReady();

        using var app = new App();
        Forms.Application.Run(app);
    }
}
