using System.Windows;
using S1MM.Core;

namespace S1MM.App;

public partial class InstallDialog : Window
{
    public string ModName => NameBox.Text.Trim();

    public InstallDialog(InstallPlan plan, string sourceName)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        NameBox.Text = plan.SuggestedName;
        var count = plan.Files.Count(f => !f.Skipped);
        var overwrites = plan.Files.Count(f => f.Overwrites && !f.Skipped);
        SummaryText.Text = $"From {sourceName}: {count} file(s) will be installed" +
                           (overwrites > 0 ? $", {overwrites} replacing existing files." : ".") +
                           (plan.IsMelonLoader ? "  This looks like MelonLoader itself and will be installed into the game root." : "");
        WarningsList.ItemsSource = plan.Warnings;
        FilesGrid.ItemsSource = plan.Files.Select(f => new
        {
            f.TargetRelative,
            Note = f.Skipped ? f.Reason ?? "Skipped" : f.Overwrites ? "Replaces existing" : "New",
        }).ToList();
        InstallBtn.IsEnabled = count > 0;
    }

    private void Install_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ModName))
        {
            MessageBox.Show(this, "Please enter a name for this mod.", Title, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}
