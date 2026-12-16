using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace TexStudio.Services;

public sealed class FormulaService
{
    private const string VirtualHost = "texstudio.local";
    private readonly WebView2 _web;
    private readonly string _webRoot;
    private Task<bool>? _initTask;

    public FormulaService(WebView2 web, string webRoot)
    {
        _web = web;
        _webRoot = webRoot;
    }

    public Task<bool> InitializeAsync()
    {
        if (_initTask == null) _initTask = InitCoreAsync();
        return _initTask;
    }

    private async Task<bool> InitAsync() => await _initTask!;

    private async Task<bool> InitCoreAsync()
    {
        var ok = await InitInnerAsync();
        if (!ok) _initTask = null;
        return ok;
    }

    private async Task<bool> InitInnerAsync()
    {
        try
        {
            await _web.EnsureCoreWebView2Async();
            var core = _web.CoreWebView2;
            _web.DefaultBackgroundColor = Windows.UI.Color.FromArgb(0, 0, 0, 0);
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.SetVirtualHostNameToFolderMapping(VirtualHost, _webRoot, CoreWebView2HostResourceAccessKind.Allow);

            var tcs = new TaskCompletionSource<bool>();
            void Handler(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args) => tcs.TrySetResult(args.IsSuccess);
            _web.NavigationCompleted += Handler;
            try
            {
                _web.Source = new Uri($"https://{VirtualHost}/formula.html");
                var ok = await tcs.Task;
                if (!ok)
                {
                    Logger.Error("公式页面加载失败");
                    return false;
                }
            }
            finally
            {
                _web.NavigationCompleted -= Handler;
            }

            // 等待 MathJax 初始化完成（最多约 12 秒）
            for (var i = 0; i < 120; i++)
            {
                var state = await _web.ExecuteScriptAsync("window.__mathjaxState || 'loading'");
                if (state == "\"ready\"" || state == "\"failed\"")
                    return true;
                await Task.Delay(100);
            }
            return true;
        }
        catch (Exception ex)
        {
            Logger.Error("初始化公式渲染服务失败", ex);
            return false;
        }
    }

    private async Task<string> EvalAsync(string script)
    {
        try
        {
            if (!await InitializeAsync()) return "null";
            return await _web.ExecuteScriptAsync(script);
        }
        catch (Exception ex)
        {
            Logger.Error("执行公式脚本失败", ex);
            return "null";
        }
    }

    public Task RenderPreviewAsync(string latex)
    {
        return EvalAsync("window.setPreview(" + JsonSerializer.Serialize(latex ?? "") + ")");
    }

    public async Task<string?> GetSvgAsync(string latex)
    {
        var raw = await EvalAsync("window.renderSvg(" + JsonSerializer.Serialize(latex ?? "") + ")");
        return UnwrapString(raw);
    }

    public async Task<string?> GetMathMlAsync(string latex)
    {
        var raw = await EvalAsync("window.renderMml(" + JsonSerializer.Serialize(latex ?? "") + ")");
        return UnwrapString(raw);
    }

    public async Task<(double Width, double Height)> PrepareExportAsync(string latex, bool whiteBackground)
    {
        var script = "window.prepareExport(" + JsonSerializer.Serialize(latex ?? "") + ", " + (whiteBackground ? "true" : "false") + ")";
        var raw = await EvalAsync(script);
        try
        {
            using var doc = JsonDocument.Parse(raw);
            var w = doc.RootElement.TryGetProperty("width", out var we) ? we.GetDouble() : 400;
            var h = doc.RootElement.TryGetProperty("height", out var he) ? he.GetDouble() : 100;
            return (w, h);
        }
        catch
        {
            return (400, 100);
        }
    }

    public async Task<byte[]> CaptureAsync(bool jpeg)
    {
        try
        {
            if (!await InitializeAsync()) return Array.Empty<byte>();
            using var ras = new Windows.Storage.Streams.InMemoryRandomAccessStream();
            var format = jpeg ? CoreWebView2CapturePreviewImageFormat.Jpeg : CoreWebView2CapturePreviewImageFormat.Png;
            await _web.CoreWebView2.CapturePreviewAsync(format, ras);
            var size = (uint)ras.Size;
            if (size == 0) return Array.Empty<byte>();
            ras.Seek(0);
            using var reader = new Windows.Storage.Streams.DataReader(ras.GetInputStreamAt(0));
            await reader.LoadAsync(size);
            var bytes = new byte[(int)size];
            reader.ReadBytes(bytes);
            return bytes;
        }
        catch (Exception ex)
        {
            Logger.Error("捕获公式图片失败", ex);
            return Array.Empty<byte>();
        }
    }

    private static string? UnwrapString(string raw)
    {
        if (string.IsNullOrEmpty(raw) || raw == "null") return null;
        try
        {
            return JsonSerializer.Deserialize<string>(raw);
        }
        catch
        {
            return null;
        }
    }
}
