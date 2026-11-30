using CastleOverlayV2.Services;
using System;
using System.Windows;

namespace CastleOverlayV2
{
    internal static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            System.Windows.Forms.Application.EnableVisualStyles();
            System.Windows.Forms.Integration.WindowsFormsHost.EnableWindowsFormsInterop();
            var app = new App { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            app.InitializeComponent();

            // Preview mode: --shots <folder> opens the real windows with stand-in data, saves
            // light and dark pictures, runs the layout checks and exits (0 = clean).
            int shots = Array.IndexOf(args, "--shots");
            if (shots >= 0)
            {
                string folder = args.Length > shots + 1 ? args[shots + 1] : ".";
                return Preview.PreviewRunner.Run(app, folder);
            }

            var configService = new ConfigService();
            Logger.Init(configService.IsDebugLoggingEnabled());
            Logger.Log($"App started - Build {configService.GetBuildNumber()}");

            ThemeService.SetMode(ThemeService.Parse(configService.Config.ThemeMode));

            app.ShutdownMode = ShutdownMode.OnMainWindowClose;
            var window = new MainWindow(configService, args);
            window.WindowState = WindowState.Maximized;
            app.MainWindow = window;
            window.Show();
            return app.Run();
        }
    }
}
