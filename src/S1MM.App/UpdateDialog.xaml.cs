using System.Windows;

namespace S1MM.App;

public sealed class ModUpdate
{
    public required int ModId { get; init; }
    public required string Name { get; init; }
    public required string Current { get; init; }
    public required string Latest { get; init; }
    public bool Selected { get; set; } = true;
}

public partial class UpdateDialog : Window
{
    private readonly List<ModUpdate> _updates;

    public UpdateDialog(List<ModUpdate> updates)
    {
        InitializeComponent();
        DarkTitleBar.Apply(this);
        _updates = updates;
        UpdatesGrid.ItemsSource = updates;
    }

    public List<ModUpdate> Chosen => _updates.Where(u => u.Selected).ToList();

    private void Tick_Click(object sender, RoutedEventArgs e) => UpdateBtn.IsEnabled = _updates.Any(u => u.Selected);

    private void Update_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
