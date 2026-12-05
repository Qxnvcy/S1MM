using S1MM.Core;

namespace S1MM.Tests;

public class SaveSlotsTests : IDisposable
{
    private readonly TempDir _tmp = new();
    private readonly GameInstall _game;

    public SaveSlotsTests() => _game = GameLocator.Inspect(FakeGame.Create(_tmp, "Game"));

    public void Dispose() => _tmp.Dispose();

    private string G(params string[] parts) => Path.Combine(new[] { _game.RootPath }.Concat(parts).ToArray());

    [Fact]
    public void The_game_has_5_slots_while_save_expansion_is_off()
    {
        TestAssemblies.EmitMod(G("Mods", "Other.dll"), "Other");
        TestAssemblies.EmitMod(G("Mods", "SaveExpansion_IL2CPP.dll.disabled"), "Save Expansion");

        Assert.Equal(5, SaveSlots.Count(_game));
    }

    [Fact]
    public void Save_expansion_gives_10_slots_unless_its_setting_says_otherwise()
    {
        TestAssemblies.EmitMod(G("Mods", "SaveExpansion_IL2CPP.dll"), "Save Expansion");
        Assert.Equal(10, SaveSlots.Count(_game));

        Directory.CreateDirectory(G("UserData"));
        File.WriteAllText(G("UserData", "MelonPreferences.cfg"),
            "[Other]\nCapacity = 3\n\n[SaveExpansion]\n# How many save slots the menu shows\nSaveSlotCapacity = 20\n");
        Assert.Equal(20, SaveSlots.Count(_game));
    }
}
