using System;
using System.IO;

namespace RewardsApp;

/// <summary>运行期配置：Control API 地址 / Token / 后端目录。可用环境变量覆盖。</summary>
public static class AppConfig
{
    // Token 不写入仓库；运行时通过环境变量 REWARDS_API_TOKEN 提供。
    public const string DefaultToken = "";

    public static string ApiHost { get; } = Environment.GetEnvironmentVariable("REWARDS_API_HOST") is { Length: > 0 } h ? h : "127.0.0.1";
    public static int ApiPort { get; } = int.TryParse(Environment.GetEnvironmentVariable("REWARDS_API_PORT"), out var p) ? p : 3010;
    public static string Token { get; } = Environment.GetEnvironmentVariable("REWARDS_API_TOKEN") is { Length: > 0 } t ? t : DefaultToken;
    public static string BaseUrl => $"http://{ApiHost}:{ApiPort}";

    /// <summary>定位后端项目根（含 dist/control-api/server.js）。找不到返回 null。</summary>
    public static string? ResolveBackendDir()
    {
        var env = Environment.GetEnvironmentVariable("REWARDS_BACKEND_DIR");
        if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return Path.GetFullPath(env);

        foreach (var start in new[] { Environment.CurrentDirectory, AppContext.BaseDirectory })
        {
            var dir = new DirectoryInfo(start);
            for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "backend");
                if (File.Exists(Path.Combine(candidate, "dist", "control-api", "server.js"))) return candidate;
                if (File.Exists(Path.Combine(dir.FullName, "dist", "control-api", "server.js"))) return dir.FullName;
            }
        }
        return null;
    }

    /// <summary>后端 .env 路径（账号凭据所在）；未找到后端目录返回 null。</summary>
    public static string? ResolveEnvFile()
    {
        var dir = ResolveBackendDir();
        return dir is null ? null : Path.Combine(dir, ".env");
    }

    public static string? ResolveNodeExe()
    {
        var env = Environment.GetEnvironmentVariable("REWARDS_NODE");
        if (!string.IsNullOrWhiteSpace(env)) return env;

        // 优先使用随应用打包的 Node（与 exe 同目录），便于 Windows 免安装直接运行。
        var baseDir = AppContext.BaseDirectory;
        var bundledWin = Path.Combine(baseDir, "node.exe");
        if (File.Exists(bundledWin)) return bundledWin;
        var bundledNix = Path.Combine(baseDir, "node");
        if (File.Exists(bundledNix)) return bundledNix;

        return "node";
    }
}
