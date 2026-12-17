using System;
using CSharpMath.SkiaSharp;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using SkiaSharp;
using SkiaSharp.Views.Windows;
using TexStudio.Services;

namespace TexStudio.Pages;

public sealed class FormulaPreview : UserControl
{
    private const float PaddingSize = 4;
    private readonly SKXamlCanvas _canvas = new() { IgnorePixelScaling = true };
    private readonly MathPainter _painter = new() { FontSize = 22, DisplayErrorInline = false };
    private readonly TextBlock _message = new()
    {
        FontSize = 13,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(PaddingSize),
        VerticalAlignment = VerticalAlignment.Top,
    };
    private string _latex = "";
    private bool _canRender;
    public FormulaPreview()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        VerticalContentAlignment = VerticalAlignment.Stretch;
        var grid = new Grid();
        grid.Children.Add(_canvas);
        grid.Children.Add(_message);
        Content = grid;
        _canvas.PaintSurface += PaintFormula;
        ActualThemeChanged += (_, _) =>
        {
            UpdateColors();
            _canvas.Invalidate();
        };
        UpdateColors();
        ShowMessage("");
    }

    public void SetFontSize(double fontSize)
    {
        // WinUI uses DIPs; CSharpMath uses typographic points.
        _painter.FontSize = (float)(fontSize * 72 / 96);
        _canvas.Invalidate();
    }

    public void SetLatex(string? latex)
    {
        latex ??= "";
        if (_latex == latex) return;
        _latex = latex;
        _canRender = false;
        if (string.IsNullOrWhiteSpace(latex))
        {
            ShowMessage("");
        }
        else
        {
            try
            {
                _painter.LaTeX = latex;
                _canRender = string.IsNullOrEmpty(_painter.ErrorMessage);
                ShowMessage(_canRender ? "" : "无法渲染公式，请检查 LaTeX 代码");
            }
            catch (Exception ex)
            {
                Logger.Warn("解析公式失败: " + ex.Message);
                ShowMessage("无法渲染公式，请检查 LaTeX 代码");
            }
        }
        _canvas.Invalidate();
    }

    private void UpdateColors()
    {
        var dark = ActualTheme == ElementTheme.Dark;
        _painter.TextColor = dark ? new SKColor(241, 243, 246) : new SKColor(32, 36, 45);
        _message.Foreground = new SolidColorBrush(dark
            ? Windows.UI.Color.FromArgb(255, 169, 177, 191)
            : Windows.UI.Color.FromArgb(255, 102, 111, 124));
    }

    private void ShowMessage(string text)
    {
        _message.Text = text;
        _message.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void PaintFormula(object? sender, SKPaintSurfaceEventArgs e)
    {
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        if (!_canRender) return;

        var width = e.Info.Width - 2 * PaddingSize;
        var height = e.Info.Height - 2 * PaddingSize;
        if (width <= 0 || height <= 0) return;

        try
        {
            var bounds = _painter.Measure();
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var scale = Math.Min(1f, Math.Min(width / bounds.Width, height / bounds.Height));
            canvas.Save();
            try
            {
                canvas.Translate(PaddingSize, PaddingSize);
                canvas.Scale(scale);
                _painter.Draw(canvas, -bounds.Left, -bounds.Top);
            }
            finally
            {
                canvas.Restore();
            }
        }
        catch (Exception ex)
        {
            canvas.Clear(SKColors.Transparent);
            _canRender = false;
            Logger.Warn("渲染公式失败: " + ex.Message);
            ShowMessage("无法渲染公式，请检查 LaTeX 代码");
        }
    }
}
