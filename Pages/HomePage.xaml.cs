using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace TexStudio.Pages;

public sealed partial class HomePage : UserControl
{
    private readonly MainWindow _host;
    private readonly FormulaPreview _preview = new();
    private bool _suppress;

    public HomePage(MainWindow host)
    {
        _host = host;
        InitializeComponent();
        _preview.SetFontSize(LatexBox.FontSize);
        PreviewHost.Children.Add(_preview);
    }

    public void SetImageSource(ImageSource? source)
    {
        ImagePreview.Source = source;
        ImagePlaceholder.Visibility = source == null ? Visibility.Visible : Visibility.Collapsed;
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
        _preview.SetLatex(latex);
    }

    private void LatexBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppress) return;
        var latex = LatexBox.Text ?? "";
        _host.OnLatexEdited(latex);
        _preview.SetLatex(latex);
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

}
