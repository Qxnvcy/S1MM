using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;

namespace S1MM.App;

/// <summary>Shown while the mod manager gets everything ready, before the main window appears.</summary>
public partial class StartupWindow : Window
{
    public StartupWindow()
    {
        InitializeComponent();
        // An .ico holds several sizes; take the largest so it isn't blurry.
        var icon = BitmapDecoder.Create(new Uri("pack://application:,,,/Assets/s1mm.ico"),
            BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        Logo.Source = icon.Frames.OrderByDescending(f => f.PixelWidth).First();
        VersionText.Text = "v" + typeof(StartupWindow).Assembly.GetName().Version?.ToString(3);
    }

    public void SetStatus(string text) => StatusText.Text = text;

    private void Drag(object sender, MouseButtonEventArgs e) => DragMove();
}
