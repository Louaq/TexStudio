using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using TexStudio.Models;

namespace TexStudio.Services;

public sealed class SettingsService
{
    public static string DataDir
    {
        get
        {
            var overrideDir = Environment.GetEnvironmentVariable("TEXSTUDIO_DATA_DIR");
            if (!string.IsNullOrWhiteSpace(overrideDir))
                return overrideDir;
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrWhiteSpace(appData))
                appData = AppContext.BaseDirectory;
            return Path.Combine(appData, "TexStudio");
        }
    }

    public static string ConfigPath => Path.Combine(DataDir, "config.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    private readonly object _sync = new();
    public AppSettings Settings { get; private set; } = new();

    public SettingsService()
    {
        Load();
    }

    public AppSettings Load()
    {
        lock (_sync)
        {
            AppSettings? loaded = null;
            try
            {
                if (File.Exists(ConfigPath))
                {
                    var json = File.ReadAllText(ConfigPath, Encoding.UTF8);
                    loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("读取配置失败", ex);
            }

            Settings = loaded ?? new AppSettings();
            Normalize(Settings);
            return Settings;
        }
    }

    public static void Normalize(AppSettings settings)
    {
        settings.ApiConfig ??= new ApiConfig();
        if (string.IsNullOrWhiteSpace(settings.ApiConfig.Endpoint))
            settings.ApiConfig.Endpoint = "https://server.simpletex.cn/api/latex_ocr";
        settings.Shortcuts ??= new ShortcutConfig();
        if (string.IsNullOrWhiteSpace(settings.Shortcuts.Capture)) settings.Shortcuts.Capture = "Alt+A";
        if (string.IsNullOrWhiteSpace(settings.Shortcuts.Upload)) settings.Shortcuts.Upload = "Alt+S";
        settings.History ??= new List<HistoryItem>();
        if (string.IsNullOrWhiteSpace(settings.Theme)) settings.Theme = "formal";
        if (settings.ThemeMode != "dark" && settings.ThemeMode != "light") settings.ThemeMode = "light";
        settings.SidebarConfig ??= new SidebarConfig();
        settings.SidebarConfig.Items ??= new List<SidebarItem>();
        settings.SidebarConfig.Items = settings.SidebarConfig.Items
            .Where(i => i.Id is "home" or "history" or "settings" or "about")
            .OrderBy(i => i.Order)
            .ToList();
        if (settings.SidebarConfig.Items.Count == 0)
            settings.SidebarConfig.Items = DefaultSidebar();
        for (var i = 0; i < settings.SidebarConfig.Items.Count; i++)
            settings.SidebarConfig.Items[i].Order = i;
    }

    public static List<SidebarItem> DefaultSidebar()
    {
        return new List<SidebarItem>
        {
            new() { Id = "home", Label = "主页", Icon = "home", Visible = true, Order = 0, Type = "view" },
            new() { Id = "history", Label = "历史记录", Icon = "history", Visible = true, Order = 1, Type = "view" },
            new() { Id = "settings", Label = "设置", Icon = "settings", Visible = true, Order = 2, Type = "view" },
            new() { Id = "about", Label = "关于", Icon = "info", Visible = true, Order = 3, Type = "view" },
        };
    }

    public void Save()
    {
        lock (_sync)
        {
            try
            {
                Directory.CreateDirectory(DataDir);
                var json = JsonSerializer.Serialize(Settings, JsonOptions);
                var tmp = ConfigPath + ".tmp";
                File.WriteAllText(tmp, json, Encoding.UTF8);
                if (File.Exists(ConfigPath))
                    File.Replace(tmp, ConfigPath, null);
                else
                    File.Move(tmp, ConfigPath);
            }
            catch (Exception ex)
            {
                Logger.Error("保存配置失败", ex);
            }
        }
    }

    public void Save(Action<AppSettings> mutate)
    {
        lock (_sync)
        {
            mutate(Settings);
            Save();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            Settings = new AppSettings();
            Normalize(Settings);
            Save();
        }
    }

    public static bool ValidateApiConfig(ApiConfig? config)
    {
        return config != null &&
               !string.IsNullOrWhiteSpace(config.AppId) &&
               !string.IsNullOrWhiteSpace(config.AppSecret);
    }
}
