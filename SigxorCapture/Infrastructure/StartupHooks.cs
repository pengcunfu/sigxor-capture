namespace SigxorCapture.Infrastructure;

/// <summary>解析更新器重启时携带的命令行参数，供启动后提示「已更新 / 已回滚」。</summary>
internal static class StartupHooks
{
    public static string? UpdatedTo { get; private set; }
    public static string? RolledBackFrom { get; private set; }
    public static string? RolledBackTo { get; private set; }
    public static bool ManualRollback { get; private set; }

    /// <summary>是否由开机自启或 --silent 启动（不弹设置窗）。</summary>
    public static bool SilentStart { get; private set; }

    public static void ParseArgs(string[] args)
    {
        UpdatedTo = GetArg(args, "--updated-to");
        RolledBackFrom = GetArg(args, "--rollback-from");
        RolledBackTo = GetArg(args, "--rollback-to");
        ManualRollback = args.Contains("--manual-rollback", StringComparer.OrdinalIgnoreCase);
        SilentStart = args.Contains(AutostartHelper.SilentArgument, StringComparer.OrdinalIgnoreCase);
    }

    private static string? GetArg(string[] args, string key)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], key, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
