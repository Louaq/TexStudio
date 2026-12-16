using System;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TexStudio.Services;

namespace TexStudio.Pages;

public sealed partial class HomePage : UserControl
{
    private readonly MainWindow _host;
    private readonly FormulaService _preview;
    private Task? _readyTask;
    private bool _loaded;
    private bool _suppress;
    private string _pendingLatex = "";

    public HomePage(MainWindow host)
    {
        _host = host;
        InitializeComponent();
        _preview = new FormulaService(PreviewWeb, App.WebRoot);
        Loaded += (_, _) => { _loaded = true; _ = InitializeAsync(); };
    }

    public Task InitializeAsync() => _readyTask ??= InitAsync();

    private async Task InitAsync()
    {
        await _preview.InitializeAsync();
        await _preview.RenderPreviewAsync(_pendingLatex);
    }

    public void SetImageSource(ImageSource? source)
    {
        ImagePreview.Source = source;
        DropHint.Visibility = source == null ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SetRecognizing(bool value)
    {
        ImageProgressRing.IsActive = value;
        ImageProgressRing.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        RecognizingText.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        PreviewProgress.IsActive = value;
        PreviewProgress.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        LatexBox.IsReadOnly = value;
    }

    public void SetLatex(string latex)
    {
        latex ??= "";
        _suppress = true;
        if (LatexBox.Text != latex) LatexBox.Text = latex;
        _suppress = false;
        _pendingLatex = latex;
        if (_loaded) _ = RenderPreviewSafeAsync();
    }

    private async Task RenderPreviewSafeAsync()
    {
        if (!_loaded) return;
        try
        {
            await InitializeAsync();
            await _preview.RenderPreviewAsync(_pendingLatex);
        }
        catch { }
    }

    private void LatexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress) return;
        _pendingLatex = LatexBox.Text ?? "";
        _host.OnLatexEdited(_pendingLatex);
        _ = RenderPreviewSafeAsync();
    }

    private async void UploadButton_Click(object sender, RoutedEventArgs e)
    {
        await _host.PickImageAsync();
    }

    private void CaptureButton_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.StartScreenshotAsync();
    }

    private void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.ShowCopyDialogAsync(_host.CurrentLatex);
    }

    private void ExportButton_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.ShowExportDialogAsync(_host.CurrentLatex);
    }

    private void ImageBorder_Tapped(object sender, TappedRoutedEventArgs e)
    {
        _ = _host.PickImageAsync();
    }
}
