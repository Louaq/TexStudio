using System;
using System.IO;
using Microsoft.UI.Xaml;

namespace TexStudio;

public partial class App : Application
{
    public static string WebRoot => Path.Combine(AppContext.BaseDirectory, "Assets", "web");
    public static MainWindow? MainWindowInstance { get; private set; }

    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            Services.Logger.Error("UnhandledException: " + e.Exception);
            e.Handled = true;
        };
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settingsService = new Services.SettingsService();
        var window = new MainWindow(settingsService);
        MainWindowInstance = window;
        window.Activate();
    }
}
