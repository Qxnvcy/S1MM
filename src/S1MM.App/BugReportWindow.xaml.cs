using System.Diagnostics;
using System.Windows;

namespace S1MM.App;

public partial class BugReportWindow : Window
{
    private readonly string _details;
    private readonly List<string> _log;

    public BugReportWindow(string details, List<string> log)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        _details = details;
        _log = log;
        Input_Changed(this, new RoutedEventArgs());
        Loaded += (_, _) => TitleBox.Focus();
    }

    private List<string> ChosenLog => LogBox.IsChecked == true ? _log : new List<string>();

    private void Input_Changed(object sender, RoutedEventArgs e)
    {
        if (PreviewBox == null) return; // still being built
        PreviewBox.Text = BugReport.Body(DescriptionBox.Text, _details, ChosenLog);
        SendBtn.IsEnabled = TitleBox.Text.Trim().Length > 0;
    }

    private void Send_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var url = BugReport.Url(TitleBox.Text, DescriptionBox.Text, _details, ChosenLog);
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            Close();
        }
        catch (Exception ex)
        {
            Log.Error("Couldn't open the bug report page", ex);
            MessageBox.Show(this, $"Couldn't open your browser: {ex.Message}", Title, MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }
}
