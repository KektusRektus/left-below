using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;

namespace LeftBelow.Sim.Play;

/// <summary>What a slot shows of its save.</summary>
/// <param name="When">Written by whoever saved it: the simulation knows no calendar.</param>
/// <param name="Run">There is a run in it.</param>
/// <param name="Career">There is a career in it, which takes the place of the one being played.</param>
public sealed record SaveNote(string When, string Title, string Detail, bool Run, bool Career)
{
    /// <summary>Raised when older files can no longer be read.</summary>
    public const int Current = 1;
    public int Format { get; init; } = Current;
}

/// <summary>A save as one file: a zip with a note on top and any number of named parts (docs/SAVES.md).</summary>
public static class SaveArchive
{
    private const string Note = "about.json";
    /// <summary>No part of a save is larger than this; a file that says so is broken.</summary>
    private const long Most = 1L << 30;

    public static byte[] Write(SaveNote note, IReadOnlyDictionary<string, byte[]> parts)
    {
        using var file = new MemoryStream();
        using (var zip = new ZipArchive(file, ZipArchiveMode.Create, leaveOpen: true))
        {
            Put(zip, Note, JsonSerializer.SerializeToUtf8Bytes(note));
            var names = new List<string>(parts.Keys);
            names.Sort(string.CompareOrdinal);
            foreach (string n in names) Put(zip, n, parts[n]);
        }
        return file.ToArray();
    }

    private static void Put(ZipArchive zip, string name, byte[] what)
    {
        // (what is packed already does not get smaller)
        bool packed = what.Length > 2 && what[0] == 0x1f && what[1] == 0x8b;
        ZipArchiveEntry e = zip.CreateEntry(name, packed ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
        e.LastWriteTime = new DateTimeOffset(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using Stream to = e.Open();
        to.Write(what);
    }

    /// <summary>The note alone, for the list of slots. Null: no save, or one of another version.</summary>
    public static SaveNote? Peek(Stream file) => Try(() =>
    {
        using var zip = new ZipArchive(file, ZipArchiveMode.Read, leaveOpen: true);
        return NoteOf(zip);
    });

    /// <summary>All of it. Null: no save, broken, or of another version.</summary>
    public static (SaveNote Note, IReadOnlyDictionary<string, byte[]> Parts)? Read(byte[] file)
    {
        var parts = new Dictionary<string, byte[]>();
        SaveNote? note = Try(() =>
        {
            using var zip = new ZipArchive(new MemoryStream(file), ZipArchiveMode.Read);
            foreach (ZipArchiveEntry e in zip.Entries) if (e.FullName != Note) parts[e.FullName] = Bytes(e);
            return NoteOf(zip);
        });
        return note is null ? null : (note, parts);
    }

    private static SaveNote? NoteOf(ZipArchive zip) =>
        zip.GetEntry(Note) is { } e && JsonSerializer.Deserialize<SaveNote>(Bytes(e)) is { Format: SaveNote.Current, When: not null, Title: not null, Detail: not null } n ? n : null;

    private static byte[] Bytes(ZipArchiveEntry e)
    {
        if (e.Length > Most) throw new InvalidDataException("size");
        using Stream from = e.Open();
        using var to = new MemoryStream();
        from.CopyTo(to);
        // (some versions of the library do not check it)
        return to.Length == e.Length ? to.ToArray() : throw new InvalidDataException("length");
    }

    private static SaveNote? Try(Func<SaveNote?> read)
    {
        try { return read(); }
        catch (Exception x) when (x is IOException or InvalidDataException or JsonException or NotSupportedException or ArgumentException) { return null; }
    }
}
