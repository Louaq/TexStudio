using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using TexStudio.Models;
using TexStudio.Pages;
using TexStudio.Services;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Graphics;
using Windows.Storage;
using Windows.Storage.Pickers;
using Windows.Storage.Streams;
using Microsoft.UI.Text;
using WinRT.Interop;

namespace TexStudio;

public sealed partial class MainWindow : Window
{
    private readonly SettingsService _settingsService;
    private readonly OcrService _ocr = new();
    private readonly ScreenshotService _screenshot = new();
    private readonly HotkeyService _hotkeys = new();
    private readonly DataService _data = new();
    private readonly UpdateService _updater = new();
    private readonly FormulaService _formula;
    private readonly HomePage _homePage;
    private readonly HistoryPage _historyPage;
    private readonly SettingsPage _settingsPage;
    private readonly AboutPage _aboutPage;
    private bool _screenshotBusy;
    private TrayService? _tray;
    private CancellationTokenSource? _ocrCts;
    private string _currentLatex = "";
    private bool _isRecognizing;
    private bool _initialized;
    private bool _expanded;
    private bool _notifiedTray;
    private bool _sidebarCollapsed;
    private string _currentView = "home";

    public AppSettings Settings => _settingsService.Settings;
    public string CurrentLatex => _currentLatex;
    public string ThemeMode => Settings.ThemeMode;

    public MainWindow(SettingsService settingsService)
    {
        _settingsService = settingsService;
        InitializeComponent();
        Title = "TexStudio OCR";

        _formula = new FormulaService(HiddenWeb, App.WebRoot);
        _homePage = new HomePage(this);
        _historyPage = new HistoryPage(this);
        _settingsPage = new SettingsPage(this);
        _aboutPage = new AboutPage(this);

        try
        {
            AppWindow.Resize(new SizeInt32(1051, 688));
        }
        catch (Exception ex)
        {
            Logger.Warn("设置窗口尺寸失败: " + ex.Message);
        }

        ApplyThemeMode();
        BuildSidebar();
        _historyPage.Refresh();
        ShowView("home");
        _homePage.SetLatex("");

        RootGrid.Loaded += RootGrid_Loaded;
        AppWindow.Closing += AppWindow_Closing;
        Closed += MainWindow_Closed;
    }

    private async void RootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        if (_initialized) return;
        _initialized = true;
        try
        {
            var hwnd = WindowNative.GetWindowHandle(this);
            _hotkeys.Attach(hwnd);
            _hotkeys.HotkeyPressed += OnHotkeyPressed;
            _hotkeys.RegistrationFailed += msg => DispatcherQueue.TryEnqueue(() => SetStatus(msg));
            _hotkeys.Register(Settings.Shortcuts.Capture, Settings.Shortcuts.Upload);

            _tray = new TrayService(hwnd, Settings.Shortcuts.Capture);
            _tray.ShowRequested += () => DispatcherQueue.TryEnqueue(ShowMainWindow);
            _tray.ToggleRequested += () => DispatcherQueue.TryEnqueue(ToggleMainWindow);
            _tray.CaptureRequested += () => DispatcherQueue.TryEnqueue(() => { _ = StartScreenshotAsync(); });
            _tray.ExitRequested += () => DispatcherQueue.TryEnqueue(ExitApp);

            await _formula.InitializeAsync();
            await _homePage.InitializeAsync();
        }
        catch (Exception ex)
        {
            Logger.Error("初始化服务失败", ex);
            SetStatus("初始化服务失败: " + ex.Message);
        }
    }

    private void OnHotkeyPressed(string action)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (action == "capture") _ = StartScreenshotAsync();
            else if (action == "upload") _ = PickImageAsync();
        });
    }

    private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_expanded) return;
        if (!Settings.MinimizeToTray || _tray == null) return;
        args.Cancel = true;
        AppWindow.Hide();
        if (!_notifiedTray)
        {
            _notifiedTray = true;
            _tray.ShowBalloon("TexStudio", "程序已最小化到系统托盘，点击托盘图标可恢复窗口。");
        }
    }

    private void MainWindow_Closed(object sender, WindowEventArgs args)
    {
        try
        {
            _ocrCts?.Cancel();
            _hotkeys.Dispose();
            _tray?.Dispose();
            _tray = null;
        }
        catch { }
    }

    private void ExitApp()
    {
        _expanded = true;
        try
        {
            _settingsService.Save();
            _ocrCts?.Cancel();
            _hotkeys.Dispose();
            _tray?.Dispose();
            _tray = null;
            _data.CleanupTempFiles();
        }
        catch { }
        Close();
        Application.Current.Exit();
    }

    private void ShowMainWindow()
    {
        AppWindow.Show();
        Activate();
    }

    private void ToggleMainWindow()
    {
        if (AppWindow.IsVisible) AppWindow.Hide();
        else ShowMainWindow();
    }

    // ---------- 主题与侧边栏 ----------

    public void ApplyThemeMode()
    {
        RootGrid.RequestedTheme = Settings.ThemeMode == "dark" ? ElementTheme.Dark : ElementTheme.Light;
        try
        {
            AppWindow.TitleBar.ButtonBackgroundColor = Colors.Transparent;
            AppWindow.TitleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        }
        catch { }
    }

    private void BuildSidebar()
    {
        SidebarPanel.Children.Clear();
        var items = Settings.SidebarConfig.Items.OrderBy(i => i.Order).Where(i => i.Visible).ToList();
        foreach (var item in items)
        {
            var selected = item.Type == "view" && item.Id == _currentView;
            var row = new Grid { ColumnSpacing = 4 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var accent = new Border
            {
                Width = 3,
                Height = 18,
                CornerRadius = new CornerRadius(2),
                Background = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 20, 108, 203)),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = selected ? Visibility.Visible : Visibility.Collapsed,
            };
            row.Children.Add(accent);

            var content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = _sidebarCollapsed ? 0 : 10 };
            content.Children.Add(new FontIcon { Glyph = IconGlyph(item.Icon), FontSize = 16 });
            if (!_sidebarCollapsed)
                content.Children.Add(new TextBlock { Text = item.Label, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });

            var btn = new Button
            {
                Content = content,
                Tag = item.Id,
                Style = (Style)Application.Current.Resources["NavButtonStyle"],
                Background = selected
                    ? new SolidColorBrush(Windows.UI.Color.FromArgb(0x24, 0x80, 0x80, 0x90))
                    : new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                HorizontalContentAlignment = _sidebarCollapsed ? HorizontalAlignment.Center : HorizontalAlignment.Left,
            };
            btn.Click += SidebarButton_Click;
            Grid.SetColumn(btn, 1);
            row.Children.Add(btn);
            SidebarPanel.Children.Add(row);
        }
    }

    private static string IconGlyph(string icon)
    {
        return icon switch
        {
            "home" => "\uE80F",
            "photo_camera" => "\uE722",
            "content_copy" => "\uE8C8",
            "download" => "\uE896",
            "history" => "\uE81C",
            "settings" => "\uE713",
            "info" => "\uE946",
            "upload_file" => "\uE898",
            _ => "\uE8A5",
        };
    }

    private void SidebarButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string id) return;
        switch (id)
        {
            case "home":
            case "history":
            case "settings":
            case "about": ShowView(id); break;
        }
    }

    public void ShowView(string id)
    {
        _currentView = id;
        BuildSidebar();
        switch (id)
        {
            case "history":
                _historyPage.Refresh();
                PageHost.Content = _historyPage;
                break;
            case "settings":
                _settingsPage.LoadFromSettings();
                PageHost.Content = _settingsPage;
                break;
            case "about":
                PageHost.Content = _aboutPage;
                break;
            default:
                PageHost.Content = _homePage;
                break;
        }
    }

    private void HamburgerButton_Click(object sender, RoutedEventArgs e)
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        SidebarColumn.Width = new GridLength(_sidebarCollapsed ? 64 : 200);
        PinLabel.Visibility = _sidebarCollapsed ? Visibility.Collapsed : Visibility.Visible;
        BuildSidebar();
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.IsAlwaysOnTop = !presenter.IsAlwaysOnTop;
            PinButton.Opacity = presenter.IsAlwaysOnTop ? 1 : 0.65;
            PinLabel.Text = presenter.IsAlwaysOnTop ? "已置顶" : "窗口置顶";
            SetStatus(presenter.IsAlwaysOnTop ? "窗口已置顶" : "已取消窗口置顶");
        }
    }

    public void SetStatus(string message)
    {
        // 底部提示已移除，保留方法供现有流程调用
    }

    // ---------- 文件选择 / 拖拽 ----------

    private void RootGrid_DragOver(object sender, DragEventArgs e)
    {
        if (e.DataView.Contains(StandardDataFormats.StorageItems))
        {
            e.AcceptedOperation = DataPackageOperation.Copy;
        }
        else
        {
            e.AcceptedOperation = DataPackageOperation.None;
        }
    }

    private async void RootGrid_Drop(object sender, DragEventArgs e)
    {
        if (!e.DataView.Contains(StandardDataFormats.StorageItems)) return;
        try
        {
            var items = await e.DataView.GetStorageItemsAsync();
            if (items.Count == 0) return;
            if (items[0] is StorageFile file) await AcceptImageFileAsync(file);
            else SetStatus("❌ 请拖拽图片文件");
        }
        catch (Exception ex)
        {
            Logger.Error("处理拖拽图片失败", ex);
            SetStatus("❌ 处理图片失败");
        }
    }

    private async Task AcceptImageFileAsync(StorageFile file)
    {
        var ext = Path.GetExtension(file.Path).ToLowerInvariant();
        if (ext is not (".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp"))
        {
            SetStatus("❌ 请拖拽图片文件");
            return;
        }
        try
        {
            var props = await file.GetBasicPropertiesAsync();
            if (props.Size > 10 * 1024 * 1024)
            {
                SetStatus("❌ 图片过大，最大支持 10MB");
                return;
            }
        }
        catch { }

        await LoadAndRecognizeAsync(file.Path);
    }

    public async Task PickImageAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".png");
            picker.FileTypeFilter.Add(".jpg");
            picker.FileTypeFilter.Add(".jpeg");
            picker.FileTypeFilter.Add(".bmp");
            picker.FileTypeFilter.Add(".gif");
            picker.FileTypeFilter.Add(".webp");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file != null) await AcceptImageFileAsync(file);
        }
        catch (Exception ex)
        {
            Logger.Error("选择图片失败", ex);
            SetStatus("❌ 上传失败");
        }
    }

    private IRandomAccessStream? _currentImageStream;

    private async Task<BitmapImage?> LoadBitmapAsync(string path)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(path);
            var ras = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(ras.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }
            ras.Seek(0);
            var bmp = new BitmapImage();
            await bmp.SetSourceAsync(ras);
            var old = _currentImageStream;
            _currentImageStream = ras;
            old?.Dispose();
            return bmp;
        }
        catch (Exception ex)
        {
            Logger.Error("加载图片失败", ex);
            return null;
        }
    }

    private async Task LoadAndRecognizeAsync(string imagePath)
    {
        _currentLatex = "";
        var bmp = await LoadBitmapAsync(imagePath);
        Logger.Info("[shot] image loaded=" + (bmp != null) + " path=" + imagePath);
        _homePage.SetImageSource(bmp);
        _homePage.SetLatex("");
        if (bmp == null)
        {
            SetStatus("❌ 图片加载失败，无法显示预览");
            return;
        }
        SetStatus("🔄 准备自动识别...");
        await RecognizeAsync(imagePath);
    }

    private Task RunOnUiThreadAsync(Func<Task> action)
    {
        if (DispatcherQueue.HasThreadAccess)
            return action();
        var tcs = new TaskCompletionSource<object?>();
        var queued = DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                await action();
                tcs.TrySetResult(null);
            }
            catch (Exception ex)
            {
                tcs.TrySetException(ex);
            }
        });
        if (!queued)
            tcs.TrySetException(new InvalidOperationException("无法回到 UI 线程"));
        return tcs.Task;
    }

    // ---------- 截图 ----------

    public async Task StartScreenshotAsync()
    {
        if (_screenshotBusy) return;
        _screenshotBusy = true;
        Logger.Info("[shot] begin");
        var wasVisible = AppWindow.IsVisible;
        try
        {
            if (wasVisible) AppWindow.Hide();
            await Task.Delay(180);

            var shot = await _screenshot.CaptureInteractiveAsync();
            Logger.Info("[shot] capture returned: " + (shot.Path ?? "null") + " cancelled=" + shot.Cancelled + " error=" + (shot.Error ?? ""));
            await RunOnUiThreadAsync(async () =>
            {
                Logger.Info("[shot] ui continue");
                ShowView("home");
                ShowMainWindow();

                if (!string.IsNullOrEmpty(shot.Path))
                {
                    if (File.Exists(shot.Path))
                        await LoadAndRecognizeAsync(shot.Path);
                    else
                        SetStatus("❌ 截图文件保存失败");
                }
                else if (!string.IsNullOrWhiteSpace(shot.Error))
                {
                    SetStatus("❌ 截图失败: " + shot.Error);
                }
                else
                {
                    SetStatus("已取消截图");
                }
            });
        }
        catch (Exception ex)
        {
            Logger.Error("截图失败", ex);
            await RunOnUiThreadAsync(() =>
            {
                ShowMainWindow();
                SetStatus("❌ 截图失败: " + ex.Message);
                return Task.CompletedTask;
            });
        }
        finally
        {
            _screenshotBusy = false;
        }
    }

    // ---------- OCR ----------

    private async Task RecognizeAsync(string imagePath)
    {
        _ocrCts?.Cancel();
        _ocrCts?.Dispose();
        _ocrCts = new CancellationTokenSource();
        var cts = _ocrCts;
        var ct = cts.Token;

        if (!SettingsService.ValidateApiConfig(Settings.ApiConfig))
        {
            SetStatus("❌ 请先在设置中配置API密钥");
            _ = ShowMessageAsync("需要配置 API 密钥", "请先在“设置”中填写 SimpleTex API 的 APP ID 和 APP Secret，保存后再识别。");
            return;
        }

        _isRecognizing = true;
        _homePage.SetRecognizing(true);
        Logger.Info("[ocr] request start");
        SetStatus("🤖 正在识别公式...");
        try
        {
            var result = await _ocr.RecognizeAsync(imagePath, Settings.ApiConfig, ct);
            Logger.Info("[ocr] result status=" + result.Status + " msg=" + (result.Message ?? "") + " latexLen=" + (result.Res?.Latex?.Length ?? 0));
            if (ct.IsCancellationRequested) return;
            if (result.Status && !string.IsNullOrWhiteSpace(result.Res?.Latex))
            {
                var latex = result.Res!.Latex.Trim();
                _currentLatex = latex;
                _homePage.SetLatex(latex);
                AddHistory(latex);
                SetStatus("✅ 公式识别成功！");
            }
            else if (result.ErrorCode == "NO_API_CONFIG")
            {
                SetStatus("❌ " + (result.Message ?? "请先在设置中配置API密钥"));
            }
            else
            {
                SetStatus("❌ 公式识别失败: " + (result.Message ?? "未知错误"));
            }
        }
        catch (OperationCanceledException)
        {
            SetStatus("识别已取消");
        }
        catch (Exception ex)
        {
            Logger.Error("公式识别异常", ex);
            SetStatus("❌ 公式识别出错，请重试");
        }
        finally
        {
            if (ReferenceEquals(_ocrCts, cts))
            {
                _isRecognizing = false;
                _homePage.SetRecognizing(false);
            }
        }
    }

    public void OnLatexEdited(string code)
    {
        _currentLatex = code ?? "";
        if (!string.IsNullOrEmpty(_currentLatex)) SetStatus("ℹ️ 正在手动编辑LaTeX代码");
    }

    private void AddHistory(string latex)
    {
        if (string.IsNullOrWhiteSpace(latex)) return;
        var trimmed = latex.Trim();
        if (Settings.History.Any(h => h.Latex == trimmed)) return;
        Settings.History.Insert(0, new HistoryItem
        {
            Date = DateTime.Now.ToString("yyyy/MM/dd HH:mm:ss"),
            Latex = trimmed,
        });
        _settingsService.Save();
        _historyPage.Refresh();
    }

    // ---------- 历史记录 ----------

    public void UseHistoryItem(string latex)
    {
        _currentLatex = latex ?? "";
        _homePage.SetLatex(_currentLatex);
        ShowView("home");
        SetStatus("已加载历史记录中的公式");
    }

    public void DeleteHistoryItem(string latex)
    {
        Settings.History.RemoveAll(h => h.Latex == latex);
        _settingsService.Save();
        _historyPage.Refresh();
        SetStatus("已删除历史记录");
    }

    public async Task ClearHistoryAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "清空全部历史记录",
            Content = new TextBlock { Text = "确定要清空全部历史记录吗？此操作不可撤销。", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "清空",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        Settings.History.Clear();
        _settingsService.Save();
        _historyPage.Refresh();
        SetStatus("已清空历史记录");
    }

    // ---------- 设置相关 ----------

    public async Task SaveApiConfigAsync(ApiConfig cfg)
    {
        var clearing = string.IsNullOrWhiteSpace(cfg.AppId) || string.IsNullOrWhiteSpace(cfg.AppSecret);
        string message;
        if (clearing)
        {
            Settings.ApiConfig = new ApiConfig
            {
                AppId = "",
                AppSecret = "",
                Endpoint = string.IsNullOrWhiteSpace(Settings.ApiConfig.Endpoint) ? "https://server.simpletex.cn/api/latex_ocr" : Settings.ApiConfig.Endpoint,
            };
            _currentLatex = "";
            _homePage.SetImageSource(null);
            _homePage.SetLatex("");
            message = "API 配置已清除";
        }
        else
        {
            cfg.AppId = cfg.AppId.Trim();
            cfg.AppSecret = cfg.AppSecret.Trim();
            if (string.IsNullOrWhiteSpace(cfg.Endpoint))
                cfg.Endpoint = "https://server.simpletex.cn/api/latex_ocr";
            Settings.ApiConfig = cfg;
            message = "API 设置已保存";
        }
        _settingsService.Save();
        await ShowMessageAsync("API 设置", message);
    }

    public void SaveShortcuts(ShortcutConfig shortcuts)
    {
        Settings.Shortcuts = shortcuts;
        _settingsService.Save();
        _hotkeys.Register(shortcuts.Capture, shortcuts.Upload);
        _tray?.UpdateCaptureShortcut(shortcuts.Capture);
        SetStatus("✅ 快捷键已保存");
    }

    public void SaveSidebarConfig(SidebarConfig config)
    {
        Settings.SidebarConfig = config;
        _settingsService.Save();
        BuildSidebar();
        SetStatus("✅ 侧边栏配置已保存");
    }

    public void SetMinimizeToTray(bool value)
    {
        Settings.MinimizeToTray = value;
        _settingsService.Save();
    }

    public void SetThemeMode(string mode)
    {
        Settings.ThemeMode = mode == "dark" ? "dark" : "light";
        _settingsService.Save();
        ApplyThemeMode();
        SetStatus(Settings.ThemeMode == "dark" ? "已切换为深色主题" : "已切换为浅色主题");
    }

    // ---------- 复制 ----------

    private static readonly (string Mode, string Title, string Description)[] CopyOptions =
    {
        ("normal", "复制原始代码", "不添加任何符号，直接复制LaTeX代码"),
        ("inline", "复制为 $...$", "行内公式格式，适用于文档中的单行公式"),
        ("display", "复制为 $$...$$", "显示公式格式，独立成行居中显示"),
        ("equation", "复制为 equation 环境", "编号公式环境格式，自动添加公式编号"),
        ("mathml", "复制为 MathML", "Word等软件兼容的格式，可直接粘贴到Word"),
    };

    public async Task ShowCopyDialogAsync(string latex)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            SetStatus("❌ 没有可复制的 LaTeX 代码");
            return;
        }
        var panel = new StackPanel { Spacing = 6 };
        var radios = new List<RadioButton>();
        for (var i = 0; i < CopyOptions.Length; i++)
        {
            var option = CopyOptions[i];
            var content = new StackPanel { Spacing = 2 };
            content.Children.Add(new TextBlock { Text = option.Title, FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = option.Description, FontSize = 12, Foreground = new SolidColorBrush(Colors.Gray) });
            var rb = new RadioButton { GroupName = "copyMode", Tag = option.Mode, Content = content };
            if (i == 0) rb.IsChecked = true;
            radios.Add(rb);
            panel.Children.Add(rb);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "选择复制格式",
            Content = new ScrollViewer { Content = panel, MaxHeight = 420 },
            PrimaryButtonText = "复制",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var selected = radios.FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "normal";
        await CopyLatexAsync(latex, selected);
    }

    public async Task CopyLatexAsync(string latex, string mode)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            SetStatus("❌ 没有可复制的 LaTeX 代码");
            return;
        }
        try
        {
            if (mode == "mathml")
            {
                await _formula.InitializeAsync();
                var mml = await _formula.GetMathMlAsync(latex);
                if (string.IsNullOrWhiteSpace(mml))
                {
                    SetStatus("❌ MathML转换失败");
                    return;
                }
                SetClipboardText(mml);
                SetStatus("📋 MathML公式已复制到剪贴板");
                return;
            }
            SetClipboardText(FormatLatex(latex, mode));
            SetStatus("📋 已复制到剪贴板");
        }
        catch (Exception ex)
        {
            Logger.Error("复制到剪贴板失败", ex);
            SetStatus("❌ 复制失败");
        }
    }

    public static string FormatLatex(string latex, string mode)
    {
        return mode switch
        {
            "inline" => "$" + latex + "$",
            "display" => "$$" + latex + "$$",
            "equation" => "\\begin{equation}\n" + latex + "\n\\end{equation}",
            _ => latex,
        };
    }

    private static void SetClipboardText(string text)
    {
        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        Clipboard.Flush();
    }

    // ---------- 导出 ----------

    private static readonly (string Format, string Title, string Description)[] ExportOptions =
    {
        ("svg", "SVG格式", "矢量图形，无损缩放，适合印刷和网页使用"),
        ("png", "PNG格式", "透明背景位图，适合网页和演示文稿使用"),
        ("jpg", "JPG格式", "白色背景位图，文件较小，适合文档插入"),
    };

    public async Task ShowExportDialogAsync(string latex)
    {
        if (string.IsNullOrWhiteSpace(latex))
        {
            SetStatus("❌ 请先识别或输入数学公式");
            return;
        }
        var panel = new StackPanel { Spacing = 6 };
        var radios = new List<RadioButton>();
        for (var i = 0; i < ExportOptions.Length; i++)
        {
            var option = ExportOptions[i];
            var content = new StackPanel { Spacing = 2 };
            content.Children.Add(new TextBlock { Text = option.Title, FontWeight = FontWeights.SemiBold });
            content.Children.Add(new TextBlock { Text = option.Description, FontSize = 12, Foreground = new SolidColorBrush(Colors.Gray) });
            var rb = new RadioButton { GroupName = "exportFormat", Tag = option.Format, Content = content };
            if (i == 0) rb.IsChecked = true;
            radios.Add(rb);
            panel.Children.Add(rb);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "选择导出格式",
            Content = panel,
            PrimaryButtonText = "下一步",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var format = radios.FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "svg";
        await ExportFormulaAsync(latex, format);
    }

    public async Task ExportFormulaAsync(string latex, string format)
    {
        try
        {
            var picker = new FileSavePicker { SuggestedFileName = "formula" };
            picker.FileTypeChoices.Add(format.ToUpperInvariant() + " 文件", new List<string> { "." + format });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file == null)
            {
                SetStatus("用户取消保存");
                return;
            }

            SetStatus($"🔄 正在导出为{format.ToUpperInvariant()}格式...");
            await _formula.InitializeAsync();
            if (format == "svg")
            {
                var svg = await _formula.GetSvgAsync(latex);
                if (string.IsNullOrWhiteSpace(svg))
                {
                    SetStatus("❌ 导出SVG失败");
                    return;
                }
                if (!svg.TrimStart().StartsWith("<?xml", StringComparison.OrdinalIgnoreCase))
                    svg = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + svg;
                await File.WriteAllTextAsync(file.Path, svg);
                SetStatus("✅ SVG文件导出成功");
            }
            else
            {
                var isJpg = format == "jpg";
                var size = await _formula.PrepareExportAsync(latex, isJpg);
                HiddenHost.Width = Math.Clamp(size.Width + 4, 16, 1800);
                HiddenHost.Height = Math.Clamp(size.Height + 4, 16, 1100);
                await Task.Delay(300);
                var bytes = await _formula.CaptureAsync(isJpg);
                if (bytes.Length == 0)
                {
                    SetStatus($"❌ 导出{format.ToUpperInvariant()}失败");
                    return;
                }
                await File.WriteAllBytesAsync(file.Path, bytes);
                SetStatus($"✅ {format.ToUpperInvariant()}文件导出成功");
            }
        }
        catch (Exception ex)
        {
            Logger.Error("导出公式图片失败", ex);
            SetStatus($"❌ 导出{format?.ToUpperInvariant()}失败");
        }
    }

    // ---------- 数据管理 ----------

    public async Task BackupDataAsync(bool simple)
    {
        try
        {
            var picker = new FileSavePicker
            {
                SuggestedFileName = "texstudio-backup-" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            };
            picker.FileTypeChoices.Add("ZIP文件", new List<string> { ".zip" });
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSaveFileAsync();
            if (file == null)
            {
                SetStatus("用户取消");
                return;
            }
            SetStatus("正在备份数据...");
            var (success, message, _) = await _data.BackupAsync(file.Path, simple);
            SetStatus((success ? "✅ " : "❌ ") + message);
            await ShowMessageAsync("数据备份", message);
        }
        catch (Exception ex)
        {
            Logger.Error("备份数据失败", ex);
            SetStatus("❌ 备份数据失败");
            await ShowMessageAsync("数据备份", "备份失败: " + ex.Message);
        }
    }

    public async Task RestoreDataAsync()
    {
        try
        {
            var picker = new FileOpenPicker();
            picker.FileTypeFilter.Add(".zip");
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            var file = await picker.PickSingleFileAsync();
            if (file == null)
            {
                SetStatus("用户取消");
                return;
            }
            SetStatus("正在恢复数据...");
            var (success, message, _) = await _data.RestoreAsync(file.Path);
            SetStatus((success ? "✅ " : "❌ ") + message);
            await ShowMessageAsync("数据恢复", message);
            if (success)
            {
                _settingsService.Load();
                ApplyThemeMode();
                BuildSidebar();
                _homePage.SetLatex("");
                _historyPage.Refresh();
                _settingsPage.LoadFromSettings();
                SetStatus("✅ 数据已恢复并重新加载");
            }
        }
        catch (Exception ex)
        {
            Logger.Error("恢复数据失败", ex);
            SetStatus("❌ 恢复数据失败");
            await ShowMessageAsync("数据恢复", "恢复失败: " + ex.Message);
        }
    }

    public void OpenDataFolder()
    {
        try
        {
            Directory.CreateDirectory(DataService.DataDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + DataService.DataDir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Error("打开数据目录失败", ex); }
    }

    public void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(DataService.LogDir);
            Process.Start(new ProcessStartInfo("explorer.exe", "\"" + DataService.LogDir + "\"") { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Error("打开日志目录失败", ex); }
    }

    public async Task ClearCacheAsync()
    {
        var count = _data.CleanupTempFiles();
        SetStatus($"✅ 已清除缓存（{count} 个临时文件）");
        await _settingsPage.UpdateCacheSizeAsync();
        await ShowMessageAsync("清除缓存", $"已清除 {count} 个临时文件。");
    }

    public async Task ResetAllDataAsync()
    {
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "重置数据",
            Content = new TextBlock { Text = "将删除全部配置、历史记录、日志和临时文件，并重启应用。确定继续吗？", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "重置",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        _expanded = true;
        _data.ResetAllData();
        try
        {
            var exe = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(exe))
                Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch (Exception ex) { Logger.Error("重启应用失败", ex); }
        Close();
        Application.Current.Exit();
    }

    // ---------- 自动更新 ----------

    public async Task CheckForUpdatesAsync()
    {
        var (hasUpdate, release, message) = await _updater.CheckAsync();
        if (!hasUpdate)
        {
            await ShowMessageAsync("检查更新", message);
            return;
        }

        var asset = UpdateService.PickInstallerAsset(release!);
        var notes = string.IsNullOrWhiteSpace(release!.Notes) ? "" : "\n\n更新说明:\n" + (release.Notes!.Length > 800 ? release.Notes[..800] + "..." : release.Notes);
        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "发现新版本 v" + release.Version,
            Content = new ScrollViewer
            {
                MaxHeight = 360,
                Content = new TextBlock
                {
                    Text = "当前版本: v" + _updater.CurrentVersion + notes,
                    TextWrapping = TextWrapping.Wrap,
                },
            },
            PrimaryButtonText = asset != null ? "下载并安装" : "打开发布页",
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        if (asset == null)
        {
            try
            {
                var url = string.IsNullOrWhiteSpace(release.HtmlUrl) ? release.ReleaseUrl : release.HtmlUrl;
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error("打开发布页失败", ex);
                await ShowMessageAsync("检查更新", "无法打开发布页: " + ex.Message);
            }
            return;
        }

        var dest = Path.Combine(DataService.TempDir, "texstudio-update-" + release.Version + Path.GetExtension(asset.Name));
        var progressBar = new ProgressBar { Minimum = 0, Maximum = 100, Value = 0 };
        var progressText = new TextBlock { Text = "正在准备下载...", FontSize = 12, TextWrapping = TextWrapping.Wrap };
        var progressPanel = new StackPanel { Spacing = 10 };
        progressPanel.Children.Add(progressBar);
        progressPanel.Children.Add(progressText);
        using var cts = new CancellationTokenSource();
        var progressDialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "正在下载更新 v" + release.Version,
            Content = progressPanel,
            CloseButtonText = "取消",
            DefaultButton = ContentDialogButton.Close,
        };
        progressDialog.CloseButtonClick += (_, _) => cts.Cancel();
        var dialogOp = progressDialog.ShowAsync();
        var progress = new Progress<double>(p =>
        {
            var percent = Math.Clamp(p * 100, 0, 100);
            progressBar.Value = percent;
            progressText.Text = $"正在下载更新... {percent:0}%";
        });
        try
        {
            await _updater.DownloadAsync(asset.Url, dest, progress, cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { progressDialog.Hide(); } catch { }
            await dialogOp;
            await ShowMessageAsync("下载更新", "已取消下载。");
            return;
        }
        catch (Exception ex)
        {
            Logger.Error("下载更新失败", ex);
            try { progressDialog.Hide(); } catch { }
            await dialogOp;
            await ShowMessageAsync("下载更新", "下载更新失败: " + ex.Message);
            return;
        }

        if (cts.IsCancellationRequested)
        {
            await dialogOp;
            await ShowMessageAsync("下载更新", "已取消下载。");
            return;
        }

        progressBar.Value = 100;
        progressText.Text = "下载完成";
        progressDialog.Hide();
        await dialogOp;

        var installDialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = "下载完成",
            Content = new TextBlock { Text = "更新已下载，是否立即安装？", TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = "立即安装",
            CloseButtonText = "稍后",
            DefaultButton = ContentDialogButton.Primary,
        };
        if (await installDialog.ShowAsync() == ContentDialogResult.Primary)
        {
            try
            {
                Process.Start(new ProcessStartInfo(dest) { UseShellExecute = true });
                ExitApp();
            }
            catch (Exception ex)
            {
                Logger.Error("启动安装程序失败", ex);
                await ShowMessageAsync("下载完成", "启动安装程序失败: " + ex.Message);
            }
        }
    }

    private async Task ShowMessageAsync(string title, string message)
    {
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                CloseButtonText = "确定",
            };
            await dialog.ShowAsync();
        }
        catch { }
    }

    public string GetVersionText()
    {
        var v = _updater.CurrentVersion;
        return "v" + v.Major + "." + v.Minor + "." + v.Build;
    }
}
