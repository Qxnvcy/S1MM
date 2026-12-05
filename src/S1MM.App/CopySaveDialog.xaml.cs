using System.Windows;

namespace S1MM.App;

/// <summary>Lists the saves of every inactive profile and every save backup, so one can be copied into the active profile.</summary>
public partial class CopySaveDialog : Window
{
    /// <summary>
    /// A save slot ("7656\SaveGame_2"): kept aside for an inactive profile (in <paramref name="ProfileSavesDir"/>),
    /// or inside a backup zip (<paramref name="BackupZip"/>).
    /// </summary>
    public sealed record SaveChoice(string From, string Slot, string Modified, string? ProfileSavesDir = null, string? BackupZip = null);

    public SaveChoice? Chosen { get; private set; }

    public CopySaveDialog(IEnumerable<SaveChoice> saves)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        SavesGrid.ItemsSource = saves.ToList();
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (SavesGrid.SelectedItem is not SaveChoice choice) return;
        Chosen = choice;
        DialogResult = true;
    }
}
