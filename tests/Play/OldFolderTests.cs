using System;
using System.IO;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Play;

/// <summary>What was saved under the game's old name is there under the new one.</summary>
public sealed class OldFolderTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("leftbelow").FullName;
    private string From => Path.Combine(_root, OldFolder.Name);
    private string To => Path.Combine(_root, "Left Below");
    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Put(string folder, string file, string text)
    {
        string at = Path.Combine(folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(at)!);
        File.WriteAllText(at, text);
    }

    private static string Get(string folder, string file) => File.ReadAllText(Path.Combine(folder, file));

    [Fact]
    public void Everything_is_copied_once_and_the_old_folder_stays()
    {
        string[] files = { "career.json", "settings.cfg", "saves/slot1.save", "saves/slot3.save", "career_maps/9-2-0.map", "designs/crab.json" };
        foreach (string f in files) Put(From, f, "old " + f);
        Put(From, "logs/godot.log", "not wanted");
        Directory.CreateDirectory(To); // (Godot makes it before the game starts)
        Assert.Equal(files.Length, OldFolder.Bring(From, To, out string? why));
        Assert.Null(why);
        foreach (string f in files) { Assert.Equal("old " + f, Get(To, f)); Assert.Equal("old " + f, Get(From, f)); }
        Assert.False(Directory.Exists(Path.Combine(To, "logs")));
        // what is changed or deleted later does not come back
        Put(To, "career.json", "new");
        File.Delete(Path.Combine(To, "saves/slot1.save"));
        Assert.Equal(0, OldFolder.Bring(From, To, out _));
        Assert.Equal("new", Get(To, "career.json"));
        Assert.False(File.Exists(Path.Combine(To, "saves/slot1.save")));
    }

    [Fact]
    public void What_is_there_already_stays_and_a_first_player_notices_nothing()
    {
        Assert.Equal(0, OldFolder.Bring(From, To, out string? why));
        Assert.Null(why);
        Assert.False(Directory.Exists(To));
        Put(From, "career.json", "old");
        Put(From, "saves/slot2.save", "old");
        Put(To, "career.json", "new");
        Assert.Equal(1, OldFolder.Bring(From, To, out _));
        Assert.Equal("new", Get(To, "career.json"));
        Assert.Equal("old", Get(To, "saves/slot2.save"));
    }

    [Fact]
    public void One_that_cannot_be_read_is_told_and_tried_again()
    {
        Put(From, "career.json", "old");
        Put(From, "saves/slot1.save", "old");
        using (new FileStream(Path.Combine(From, "career.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            OldFolder.Bring(From, To, out string? why);
            if (!OperatingSystem.IsWindows()) return; // (elsewhere a lock does not keep a copy off)
            Assert.NotNull(why);
        }
        Assert.Equal(1, OldFolder.Bring(From, To, out string? now));
        Assert.Null(now);
        Assert.Equal("old", Get(To, "career.json"));
    }
}
