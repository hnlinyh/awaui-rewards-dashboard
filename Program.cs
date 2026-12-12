using System;
using AwAUI;
using AwAUI.Desktop;
using AwAUI.Platform;
using AwAUI.Themes.Fluent;
using AwAUI.UI;

namespace RewardsApp;

/// <summary>入口 / 组合根：显式装配平台、渲染、文本与 Fluent 主题，全部静态引用，可 NativeAOT。</summary>
public static class Program
{
    public static int Main(string[] args)
    {
        AppServices.Initialize();
        bool preferGpu = Array.IndexOf(args, "--software") < 0;
        try
        {
            return AwAppBuilder.Create()
                .UsePlatformDetect()
                .UseGpuRenderer(preferGpu)
                .UseDefaultTextEngine()
                .ConfigureHost(host => host.UseFluentTheme())
                .Run<RewardsApplication>(args);
        }
        finally
        {
            AppServices.Shutdown();
        }
    }
}

public sealed class RewardsApplication : Application
{
    public override void OnFrameworkInitializationCompleted()
    {
        switch (Lifetime)
        {
            case DesktopApplicationLifetime desktop:
                desktop.MainWindow = new Window(new WindowOptions
                {
                    Title = "微软积分管家 · Microsoft Rewards",
                    Size = new Size(1400, 900),
                })
                {
                    Content = new App(),
                };
                break;

            case SingleViewApplicationLifetime singleView:
                singleView.MainView = new App();
                break;
        }

        // Store 的启动放在 App.OnMount()（AppServices.Start()）：必须等 UI 调度器就绪后再开始跨线程写 State。
    }
}
