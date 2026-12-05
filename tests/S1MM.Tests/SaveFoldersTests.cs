using System.IO.Compression;
using S1MM.Core;

namespace S1MM.Tests;

public class SaveFoldersTests : IDisposable
{
    private readonly TempDir _tmp = new();

    public void Dispose() => _tmp.Dispose();

    /// <summary>Creates a folder under the temp dir holding the given files ("7656/SaveGame_1/Game.json").</summary>
    private string MakeDir(string name, params (string rel, string content)[] files)
    {
        var dir = _tmp.Combine(name);
        Directory.CreateDirectory(dir);
        foreach (var (rel, content) in files) _tmp.File(Path.Combine(name, rel), content);
        return dir;
    }

    private static Dictionary<string, string> Snapshot(string dir) =>
        Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(dir, f), File.ReadAllText, StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, string>();

    [Fact]
    public void MoveContents_moves_every_entry_and_creates_target()
    {
        var from = MakeDir("from", ("7656/SaveGame_1/Game.json", "a"), ("7656/SaveGame_2/Game.json", "b"), ("other.txt", "c"));
        var before = Snapshot(from);
        var to = _tmp.Combine("to");

        SaveFolders.MoveContents(from, to);

        Assert.Equal(before, Snapshot(to));
        Assert.True(Directory.Exists(from));
        Assert.Empty(Directory.EnumerateFileSystemEntries(from));
    }

    [Fact]
    public void MoveContents_refuses_to_overwrite_and_moves_nothing()
    {
        // "1111" sorts before the clashing "7656": nothing may move before the clash is found.
        var from = MakeDir("from", ("1111/SaveGame_1/Game.json", "x"), ("7656/SaveGame_1/Game.json", "a"));
        var to = MakeDir("to", ("7656/SaveGame_9/Game.json", "existing"));
        var before = Snapshot(from);

        Assert.Throws<IOException>(() => SaveFolders.MoveContents(from, to));

        Assert.Equal(before, Snapshot(from));
        Assert.False(Directory.Exists(Path.Combine(to, "1111")));
        Assert.Equal("existing", File.ReadAllText(Path.Combine(to, "7656", "SaveGame_9", "Game.json")));
    }

    [Fact]
    public void MoveContents_with_missing_source_does_nothing()
    {
        var to = _tmp.Combine("to");

        SaveFolders.MoveContents(_tmp.Combine("missing"), to);

        Assert.False(Directory.Exists(to));
    }

    [Fact]
    public void Backup_zips_the_saves_and_keeps_the_newest()
    {
        var saves = MakeDir("saves", ("7656/SaveGame_1/Game.json", "a"));
        var backups = _tmp.Combine("backups");

        string? last = null;
        for (int i = 0; i < 3; i++)
        {
            last = SaveFolders.Backup(saves, backups, "Default", keep: 2);
            Thread.Sleep(15); // distinct millisecond timestamps
        }

        Assert.NotNull(last);
        var zips = Directory.GetFiles(backups, "*.zip").Select(Path.GetFileName).ToList();
        Assert.Equal(2, zips.Count);
        Assert.Contains(Path.GetFileName(last), zips);
        Assert.EndsWith("-Default.zip", last);
        using (var zip = ZipFile.OpenRead(last!))
            Assert.Contains(zip.Entries, e => e.FullName == "7656/SaveGame_1/Game.json");
        Assert.Equal("a", File.ReadAllText(Path.Combine(saves, "7656", "SaveGame_1", "Game.json"))); // a copy, not a move
    }

    [Fact]
    public void Backup_returns_null_when_there_is_nothing_to_back_up()
    {
        var backups = _tmp.Combine("backups");
        var empty = MakeDir("empty");

        Assert.Null(SaveFolders.Backup(_tmp.Combine("missing"), backups, "x"));
        Assert.Null(SaveFolders.Backup(empty, backups, "x"));
        Assert.False(Directory.Exists(backups) && Directory.EnumerateFiles(backups).Any());
    }

    [Fact]
    public void CopySlot_uses_the_first_free_slot_under_the_same_steam_id()
    {
        var from = MakeDir("from", ("7656/SaveGame_3/Game.json", "mine"), ("7656/SaveGame_3/Players/Player_0/Inventory.json", "inv"));
        var to = MakeDir("to", ("7656/SaveGame_1/Game.json", "other"));

        var result = SaveFolders.CopySlot(from, Path.Combine("7656", "SaveGame_3"), to);

        Assert.Equal(Path.Combine(to, "7656", "SaveGame_2"), result);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(result!, "Game.json")));
        Assert.Equal("inv", File.ReadAllText(Path.Combine(result!, "Players", "Player_0", "Inventory.json")));
        Assert.Equal("other", File.ReadAllText(Path.Combine(to, "7656", "SaveGame_1", "Game.json")));
        Assert.True(File.Exists(Path.Combine(from, "7656", "SaveGame_3", "Game.json"))); // copied, not moved
    }

    [Fact]
    public void CopySlot_returns_null_when_every_slot_is_taken()
    {
        var from = MakeDir("from", ("7656/SaveGame_1/Game.json", "mine"));
        var to = MakeDir("to", Enumerable.Range(1, 5).Select(i => ($"7656/SaveGame_{i}/Game.json", "x")).ToArray());

        Assert.Null(SaveFolders.CopySlot(from, Path.Combine("7656", "SaveGame_1"), to));
    }

    [Fact]
    public void CountSaves_counts_slot_folders_across_steam_ids()
    {
        var saves = MakeDir("saves",
            ("7656/SaveGame_1/Game.json", "a"), ("7656/SaveGame_2/Game.json", "b"),
            ("9999/SaveGame_1/Game.json", "c"), ("9999/notes.txt", "n"));

        Assert.Equal(3, SaveFolders.CountSaves(saves));
        Assert.Equal(0, SaveFolders.CountSaves(_tmp.Combine("missing")));
    }

    [Fact]
    public void ListSlots_lists_slot_folders_relative_to_the_saves_folder()
    {
        var saves = MakeDir("saves",
            ("9999/SaveGame_1/Game.json", "c"), ("7656/SaveGame_2/Game.json", "b"), ("7656/SaveGame_1/Game.json", "a"),
            ("7656/Backups/Game.json", "not a slot"));

        Assert.Equal(
            new[] { Path.Combine("7656", "SaveGame_1"), Path.Combine("7656", "SaveGame_2"), Path.Combine("9999", "SaveGame_1") },
            SaveFolders.ListSlots(saves));
    }

    [Fact]
    public void Backup_leaves_no_temporary_file_when_it_fails()
    {
        var saves = MakeDir("saves", ("7656/SaveGame_1/Game.json", "a"));
        var backups = _tmp.Combine("backups");

        using (new FileStream(Path.Combine(saves, "7656", "SaveGame_1", "Game.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => SaveFolders.Backup(saves, backups, "Default"));

        Assert.Empty(Directory.GetFiles(backups));
    }

    [Fact]
    public void MoveDirectoryAcrossVolumes_leaves_no_partial_copy_when_copying_fails()
    {
        var from = MakeDir("from", ("SaveGame_1/a.json", "a"), ("SaveGame_1/b.json", "b"));
        var source = Path.Combine(from, "SaveGame_1");
        var dest = _tmp.Combine("to", "SaveGame_1");

        using (new FileStream(Path.Combine(source, "b.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => SaveFolders.MoveDirectoryAcrossVolumes(source, dest));

        Assert.False(Directory.Exists(dest));
        Assert.Equal(new[] { "a.json", "b.json" }, Directory.GetFiles(source).Select(Path.GetFileName).Order().ToArray());
    }

    [Fact]
    public void CopySlot_leaves_no_partial_copy_when_copying_fails()
    {
        var from = MakeDir("from", ("7656/SaveGame_1/a.json", "a"), ("7656/SaveGame_1/b.json", "b"));
        var to = MakeDir("to");

        using (new FileStream(Path.Combine(from, "7656", "SaveGame_1", "b.json"), FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.ThrowsAny<IOException>(() => SaveFolders.CopySlot(from, Path.Combine("7656", "SaveGame_1"), to));

        Assert.Equal(0, SaveFolders.CountSaves(to));
    }

    [Fact]
    public void ListBackups_lists_switch_and_deleted_profile_backups_newest_first()
    {
        var saves = MakeDir("saves", ("7656/SaveGame_1/Game.json", "a"));
        var backups = _tmp.Combine("backups");
        var first = SaveFolders.Backup(saves, backups, "Default")!;
        Thread.Sleep(15);
        var deleted = SaveFolders.Backup(saves, Path.Combine(backups, SaveFolders.DeletedProfilesFolder), "Old")!;
        Thread.Sleep(15);
        var last = SaveFolders.Backup(saves, backups, "Second")!;

        var list = SaveFolders.ListBackups(backups);

        Assert.Equal(new[] { last, deleted, first }, list.Select(b => b.ZipPath));
        Assert.Equal(new[] { "Second", "Old", "Default" }, list.Select(b => b.ProfileName));
        Assert.Equal(new[] { false, true, false }, list.Select(b => b.OfDeletedProfile));
        Assert.All(list, b => Assert.True((DateTime.Now - b.TakenAt).Duration() < TimeSpan.FromMinutes(1)));
        Assert.Empty(SaveFolders.ListBackups(_tmp.Combine("missing")));
    }

    [Fact]
    public void ListSlotsInBackup_lists_the_slots_a_backup_holds()
    {
        var saves = MakeDir("saves",
            ("9999/SaveGame_1/Game.json", "c"), ("7656/SaveGame_2/Game.json", "b"), ("7656/SaveGame_1/Game.json", "a"),
            ("7656/SaveGame_1/Players/Player_0/Inventory.json", "inv"), ("7656/Backups/Game.json", "not a slot"));
        var zip = SaveFolders.Backup(saves, _tmp.Combine("backups"), "Default")!;

        var slots = SaveFolders.ListSlotsInBackup(zip);

        Assert.Equal(
            new[] { Path.Combine("7656", "SaveGame_1"), Path.Combine("7656", "SaveGame_2"), Path.Combine("9999", "SaveGame_1") },
            slots.Select(s => s.Slot));
    }

    [Fact]
    public void CopySlotFromBackup_copies_one_slot_into_the_first_free_slot()
    {
        var saves = MakeDir("saves", ("7656/SaveGame_3/Game.json", "mine"), ("7656/SaveGame_3/Players/Player_0/Inventory.json", "inv"),
            ("7656/SaveGame_1/Game.json", "not this one"));
        var zip = SaveFolders.Backup(saves, _tmp.Combine("backups"), "Default")!;
        var to = MakeDir("to", ("7656/SaveGame_1/Game.json", "other"));

        var result = SaveFolders.CopySlotFromBackup(zip, Path.Combine("7656", "SaveGame_3"), to);

        Assert.Equal(Path.Combine(to, "7656", "SaveGame_2"), result);
        Assert.Equal(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [Path.Combine("7656", "SaveGame_1", "Game.json")] = "other",
            [Path.Combine("7656", "SaveGame_2", "Game.json")] = "mine",
            [Path.Combine("7656", "SaveGame_2", "Players", "Player_0", "Inventory.json")] = "inv",
        }, Snapshot(to));
    }

    [Fact]
    public void CopySlotFromBackup_returns_null_when_every_slot_is_taken()
    {
        var saves = MakeDir("saves", ("7656/SaveGame_1/Game.json", "mine"));
        var zip = SaveFolders.Backup(saves, _tmp.Combine("backups"), "Default")!;
        var to = MakeDir("to", Enumerable.Range(1, 5).Select(i => ($"7656/SaveGame_{i}/Game.json", "x")).ToArray());

        Assert.Null(SaveFolders.CopySlotFromBackup(zip, Path.Combine("7656", "SaveGame_1"), to));
        Assert.Equal(5, SaveFolders.CountSaves(to));
    }

    [Fact]
    public void CopySlotFromBackup_refuses_a_backup_whose_entries_leave_the_slot()
    {
        var zip = Zip.Create(_tmp.Combine("backups", "evil.zip"),
            ("7656/SaveGame_1/Game.json", Zip.Text("a")), ("7656/SaveGame_1/../../../evil.txt", Zip.Text("evil")));
        var to = MakeDir("to");

        Assert.Throws<InvalidDataException>(() => SaveFolders.CopySlotFromBackup(zip, Path.Combine("7656", "SaveGame_1"), to));

        Assert.Empty(Directory.EnumerateFileSystemEntries(to));
        Assert.False(File.Exists(_tmp.Combine("evil.txt")));
    }

    [Fact]
    public void Safe_replaces_invalid_characters()
    {
        Assert.Equal("Friday_ Night_2", FileNames.Safe("Friday: Night/2"));
        Assert.Equal("untitled", FileNames.Safe("  "));
    }
}
