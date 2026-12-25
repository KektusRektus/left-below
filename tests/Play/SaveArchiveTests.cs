using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using LeftBelow.Sim.Numerics;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Play;

public class SaveArchiveTests
{
    private static readonly SaveNote Note = new("2026-12-25 19:40", "KLADNO SOUTH", "level 2, 2 units", true, true);

    private static byte[] Example()
    {
        var rng = new Rng(3);
        return SaveArchive.Write(Note, new Dictionary<string, byte[]>
        {
            ["run.json"] = Encoding.UTF8.GetBytes("{\"a\":1}"), ["empty"] = System.Array.Empty<byte>(), ["maps/7-0-0.map"] = Enumerable.Range(0, 5000).Select(_ => (byte)(256 * rng.NextDouble())).ToArray(),
        });
    }

    [Fact]
    public void What_goes_in_comes_out()
    {
        byte[] file = Example();
        Assert.Equal(file, Example()); // (the same save is the same file)
        Assert.Equal(Note, SaveArchive.Peek(new MemoryStream(file)));
        var got = SaveArchive.Read(file);
        Assert.NotNull(got);
        Assert.Equal(Note, got!.Value.Note);
        Assert.Equal(new[] { "empty", "maps/7-0-0.map", "run.json" }, got.Value.Parts.Keys.OrderBy(k => k, System.StringComparer.Ordinal));
        Assert.Equal("{\"a\":1}", Encoding.UTF8.GetString(got.Value.Parts["run.json"]));
        Assert.Equal(5000, got.Value.Parts["maps/7-0-0.map"].Length);
    }

    [Fact]
    public void A_file_that_is_no_save_gives_none()
    {
        byte[] file = Example();
        Assert.Null(SaveArchive.Read(System.Array.Empty<byte>()));
        Assert.Null(SaveArchive.Read(Encoding.UTF8.GetBytes("not a save")));
        Assert.Null(SaveArchive.Read(file[..(file.Length / 2)]));
        Assert.Null(SaveArchive.Peek(new MemoryStream(file[..(file.Length / 2)])));
        Assert.Null(SaveArchive.Read(SaveArchive.Write(Note with { Format = 99 }, new Dictionary<string, byte[]>())));
        var rng = new Rng(8);
        for (int i = 0; i < 300; i++)
        {
            byte[] broken = (byte[])file.Clone();
            broken[(int)(rng.NextDouble() * file.Length)] ^= 0x5a;
            SaveArchive.Read(broken); // (whatever comes of it, it does not throw)
            SaveArchive.Peek(new MemoryStream(broken));
        }
    }
}
