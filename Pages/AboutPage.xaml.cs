using Microsoft.UI.Xaml.Controls;

namespace TexStudio.Pages;

public sealed partial class AboutPage : UserControl
{
    public AboutPage(MainWindow host)
    {
        InitializeComponent();
        VersionText.Text = host.GetVersionText();
    }
}
