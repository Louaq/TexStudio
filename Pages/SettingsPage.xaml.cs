using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TexStudio.Models;
using TexStudio.Services;

namespace TexStudio.Pages;

public sealed partial class SettingsPage : UserControl
{
    private readonly MainWindow _host;
    private List<SidebarItem> _sidebarItems = new();
    private bool _loading;

    public SettingsPage(MainWindow host)
    {
        _host = host;
        InitializeComponent();
        Loaded += (_, _) => LoadFromSettings();
    }

    public void LoadFromSettings()
    {
        _loading = true;
        try
        {
            var s = _host.Settings;
            AppIdBox.Text = s.ApiConfig.AppId ?? "";
            AppSecretBox.Password = s.ApiConfig.AppSecret ?? "";
            CaptureBox.Text = s.Shortcuts.Capture ?? "";
            UploadBox.Text = s.Shortcuts.Upload ?? "";
            ShortcutHint.Text = "当前生效: 截图 " + s.Shortcuts.Capture + " / 上传 " + s.Shortcuts.Upload;
            ThemeToggle.IsOn = s.ThemeMode == "dark";
            TrayToggle.IsOn = s.MinimizeToTray;
            _sidebarItems = s.SidebarConfig.Items.OrderBy(i => i.Order).Select(Clone).ToList();
            BuildSidebarConfig();
            VersionText.Text = "当前版本: " + _host.GetVersionText();
            DataPathText.Text = DataService.DataDir;
            LogPathText.Text = DataService.LogDir;
        }
        finally
        {
            _loading = false;
        }
        _ = UpdateCacheSizeAsync();
    }

    private static SidebarItem Clone(SidebarItem item)
    {
        return new SidebarItem
        {
            Id = item.Id,
            Label = item.Label,
            Icon = item.Icon,
            Visible = item.Visible,
            Order = item.Order,
            Type = item.Type,
        };
    }

    private void BuildSidebarConfig()
    {
        SidebarConfigPanel.Children.Clear();
        for (var i = 0; i < _sidebarItems.Count; i++)
        {
            var item = _sidebarItems[i];
            var grid = new Grid { ColumnSpacing = 8 };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var check = new CheckBox
            {
                Content = item.Label,
                IsChecked = item.Visible,
                Tag = i,
                MinWidth = 120,
            };
            check.Checked += SidebarCheck_Changed;
            check.Unchecked += SidebarCheck_Changed;
            grid.Children.Add(check);

            var up = new Button { Content = "↑", Tag = i, FontSize = 12, Padding = new Thickness(8, 4, 8, 4) };
            up.Click += SidebarUp_Click;
            Grid.SetColumn(up, 1);
            grid.Children.Add(up);

            var down = new Button { Content = "↓", Tag = i, FontSize = 12, Padding = new Thickness(8, 4, 8, 4) };
            down.Click += SidebarDown_Click;
            Grid.SetColumn(down, 2);
            grid.Children.Add(down);

            SidebarConfigPanel.Children.Add(grid);
        }
    }

    private void SidebarCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        if (sender is CheckBox cb && cb.Tag is int index && index >= 0 && index < _sidebarItems.Count)
        {
            _sidebarItems[index].Visible = cb.IsChecked == true;
            SaveSidebar();
        }
    }

    private void SidebarUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is int index && index > 0 && index < _sidebarItems.Count)
        {
            var tmpUp = _sidebarItems[index - 1];
            _sidebarItems[index - 1] = _sidebarItems[index];
            _sidebarItems[index] = tmpUp;
            Reindex();
            BuildSidebarConfig();
            SaveSidebar();
        }
    }

    private void SidebarDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is int index && index >= 0 && index < _sidebarItems.Count - 1)
        {
            var tmpDown = _sidebarItems[index + 1];
            _sidebarItems[index + 1] = _sidebarItems[index];
            _sidebarItems[index] = tmpDown;
            Reindex();
            BuildSidebarConfig();
            SaveSidebar();
        }
    }

    private void Reindex()
    {
        for (var i = 0; i < _sidebarItems.Count; i++) _sidebarItems[i].Order = i;
    }

    private void SaveSidebar()
    {
        _host.SaveSidebarConfig(new SidebarConfig { Items = _sidebarItems.Select(Clone).ToList() });
    }

    private void SaveApiButton_Click(object sender, RoutedEventArgs e)
    {
        var cfg = new ApiConfig
        {
            AppId = AppIdBox.Text ?? "",
            AppSecret = AppSecretBox.Password ?? "",
            Endpoint = _host.Settings.ApiConfig.Endpoint,
        };
        _ = _host.SaveApiConfigAsync(cfg);
    }

    private void ClearApiButton_Click(object sender, RoutedEventArgs e)
    {
        AppIdBox.Text = "";
        AppSecretBox.Password = "";
        _ = _host.SaveApiConfigAsync(new ApiConfig());
    }

    private void SaveShortcutsButton_Click(object sender, RoutedEventArgs e)
    {
        var capture = (CaptureBox.Text ?? "").Trim();
        var upload = (UploadBox.Text ?? "").Trim();
        if (!HotkeyService.TryParseShortcut(capture, out _, out _))
        {
            ShortcutHint.Text = "❌ 截图快捷键格式无效，示例: Alt+A";
            return;
        }
        if (!HotkeyService.TryParseShortcut(upload, out _, out _))
        {
            ShortcutHint.Text = "❌ 上传快捷键格式无效，示例: Alt+S";
            return;
        }
        _host.SaveShortcuts(new ShortcutConfig { Capture = capture, Upload = upload });
        ShortcutHint.Text = "当前生效: 截图 " + capture + " / 上传 " + upload;
    }

    private void ThemeToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _host.SetThemeMode(ThemeToggle.IsOn ? "dark" : "light");
    }

    private void TrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _host.SetMinimizeToTray(TrayToggle.IsOn);
    }

    private void BackupFull_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.BackupDataAsync(false);
    }

    private void BackupSimple_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.BackupDataAsync(true);
    }

    private void Restore_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.RestoreDataAsync();
    }

    private void OpenData_Click(object sender, RoutedEventArgs e)
    {
        _host.OpenDataFolder();
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        _host.OpenLogFolder();
    }

    private void ClearCache_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.ClearCacheAsync();
    }

    private void Reset_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.ResetAllDataAsync();
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        try
        {
            await _host.CheckForUpdatesAsync();
        }
        catch (Exception ex)
        {
            _host.SetStatus("检查更新失败: " + ex.Message);
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    public async Task UpdateCacheSizeAsync()
    {
        try
        {
            var size = await Task.Run(() => new DataService().GetCacheSize());
            CacheSizeText.Text = "缓存大小: " + DataService.FormatSize(size);
        }
        catch
        {
            CacheSizeText.Text = "缓存大小: 0.00MB";
        }
    }
}
