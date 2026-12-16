using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TexStudio.Models;
using TexStudio.Services;

namespace TexStudio.Pages;

public sealed partial class HistoryPage : UserControl
{
    private const int PageSize = 5;
    private readonly MainWindow _host;
    private readonly List<FormulaService> _services = new();
    private List<HistoryItem> _all = new();
    private int _page = 1;

    public HistoryPage(MainWindow host)
    {
        _host = host;
        InitializeComponent();
        Loaded += (_, _) => Refresh();
    }

    public void Refresh()
    {
        _all = _host.Settings.History.ToList();
        var totalPages = Math.Max(1, (int)Math.Ceiling(_all.Count / (double)PageSize));
        if (_page > totalPages) _page = totalPages;
        if (_page < 1) _page = 1;
        Rebuild();
    }

    private void Rebuild()
    {
        ItemsPanel.Children.Clear();
        _services.Clear();

        CountText.Text = "共 " + _all.Count + " 条记录";
        EmptyPanel.Visibility = _all.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Scroll.Visibility = _all.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

        var totalPages = Math.Max(1, (int)Math.Ceiling(_all.Count / (double)PageSize));
        PageText.Text = "第 " + _page + " / " + totalPages + " 页";
        PrevButton.IsEnabled = _page > 1;
        NextButton.IsEnabled = _page < totalPages;

        var pageItems = _all.Skip((_page - 1) * PageSize).Take(PageSize).ToList();
        foreach (var item in pageItems)
        {
            var latex = item.Latex;
            var card = new Border
            {
                Style = (Style)Application.Current.Resources["CardBorderStyle"],
                Padding = new Thickness(14),
            };
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(96) });

            var header = new Grid();
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var dateText = new TextBlock
            {
                Text = item.Date,
                Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
                VerticalAlignment = VerticalAlignment.Center,
            };
            header.Children.Add(dateText);

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            var secondary = (Style)Application.Current.Resources["SecondaryButtonStyle"];
            var copyBtn = new Button { Content = "复制", FontSize = 12, Style = secondary, Padding = new Thickness(10, 5, 10, 5), MinHeight = 28 };
            copyBtn.Click += (_, _) => { _ = _host.ShowCopyDialogAsync(latex); };
            var useBtn = new Button { Content = "使用", FontSize = 12, Style = secondary, Padding = new Thickness(10, 5, 10, 5), MinHeight = 28 };
            useBtn.Click += (_, _) => _host.UseHistoryItem(latex);
            var deleteBtn = new Button { Content = "删除", FontSize = 12, Style = secondary, Padding = new Thickness(10, 5, 10, 5), MinHeight = 28 };
            deleteBtn.Click += (_, _) => _host.DeleteHistoryItem(latex);
            actions.Children.Add(copyBtn);
            actions.Children.Add(useBtn);
            actions.Children.Add(deleteBtn);
            Grid.SetColumn(actions, 1);
            header.Children.Add(actions);
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            var web = new WebView2
            {
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                IsHitTestVisible = false,
            };
            var body = new Border
            {
                Child = web,
                Background = new SolidColorBrush(Colors.Transparent),
                Margin = new Thickness(0, 6, 0, 0),
            };
            body.Tapped += (_, _) => _host.UseHistoryItem(latex);
            Grid.SetRow(body, 1);
            grid.Children.Add(body);

            var svc = new FormulaService(web, App.WebRoot);
            _services.Add(svc);
            _ = RenderCardAsync(svc, web, latex);

            card.Child = grid;
            ItemsPanel.Children.Add(card);
        }
    }

    private static async Task RenderCardAsync(FormulaService service, WebView2 web, string latex)
    {
        try
        {
            if (!web.IsLoaded)
            {
                var tcs = new TaskCompletionSource<bool>();
                void Handler(object sender, RoutedEventArgs e) => tcs.TrySetResult(true);
                web.Loaded += Handler;
                await Task.WhenAny(tcs.Task, Task.Delay(3000));
                web.Loaded -= Handler;
            }
            await service.InitializeAsync();
            await service.RenderPreviewAsync(latex);
        }
        catch { }
    }

    private void ClearAllButton_Click(object sender, RoutedEventArgs e)
    {
        _ = _host.ClearHistoryAsync();
    }

    private void PrevButton_Click(object sender, RoutedEventArgs e)
    {
        if (_page > 1)
        {
            _page--;
            Rebuild();
        }
    }

    private void NextButton_Click(object sender, RoutedEventArgs e)
    {
        var totalPages = Math.Max(1, (int)Math.Ceiling(_all.Count / (double)PageSize));
        if (_page < totalPages)
        {
            _page++;
            Rebuild();
        }
    }
}
