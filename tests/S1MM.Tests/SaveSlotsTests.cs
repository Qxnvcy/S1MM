using S1MM.Core;

namespace S1MM.Tests;

public class SaveSlotsTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly GameInstall _game;

    public SaveSlotsTests() => _game = GameLocator.Inspect(FakeGame.Create(_tmp, "Game"));

    public void Dispose() => _tmp.Dispose();

    private string G(params string[] parts) => Path.Combine(new[] { _game.RootPath }.Concat(parts).ToArray());

    /// <summary>Writes MelonPreferences.cfg the way MelonLoader does, with Save Expansion 1.0.1's category in it.</summary>
    private void Preferences(string slotCapacityLine)
    {
        Directory.CreateDirectory(G("UserData"));
        File.WriteAllText(G("UserData", "MelonPreferences.cfg"),
            "[Other]\nSlotCapacity = 15\n\n" +
            "[SaveExpansion]\n" +
            "# Supported values are 10, 15, and 20. The game continues to own all SaveGame_N data.\n" +
            slotCapacityLine + "\n" +
            "# When enabled, logs compatibility discovery, save-flow details, and UI-extension diagnostics.\n" +
            "EnableDebugLogging = false\n");
    }

    [Fact]
    public void The_game_has_5_slots_while_save_expansion_is_off()
    {
        TestAssemblies.EmitMod(G("Mods", "Other.dll"), "Other");
        TestAssemblies.EmitMod(G("Mods", "SaveExpansion-IL2CPP.dll.disabled"), "Save Expansion");
        Preferences("SlotCapacity = 20");

        Assert.Equal(5, SaveSlots.Count(_game));
    }

    [Fact]
    public void Save_expansion_gives_10_slots_unless_its_setting_says_otherwise()
    {
        TestAssemblies.EmitMod(G("Mods", "SaveExpansion-IL2CPP.dll"), "Save Expansion");
        Assert.Equal(10, SaveSlots.Count(_game));

        Preferences("SlotCapacity = 20");
        Assert.Equal(20, SaveSlots.Count(_game));
    }

    [Theory]
    [InlineData(3, 10)]
    [InlineData(12, 15)]
    [InlineData(15, 15)]
    [InlineData(17, 20)]
    [InlineData(99, 20)]
    public void Save_expansion_rounds_its_setting_up_to_10_15_or_20(int setting, int slots)
    {
        TestAssemblies.EmitMod(G("Mods", "SaveExpansion-IL2CPP.dll"), "Save Expansion");
        Preferences($"SlotCapacity = {setting}");

        Assert.Equal(slots, SaveSlots.Count(_game));
    }

    [Fact]
    public void Only_the_SlotCapacity_entry_counts()
    {
        TestAssemblies.EmitMod(G("Mods", "SaveExpansion-IL2CPP.dll"), "Save Expansion");
        Preferences("MaxCapacity = 20");

        Assert.Equal(10, SaveSlots.Count(_game));
    }
}
