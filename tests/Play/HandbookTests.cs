using System;
using System.Linq;
using LeftBelow.Sim.Play;
using Xunit;

namespace LeftBelow.Tests.Play;

/// <summary>The operator's handbook: both languages say the same amount, in short lines.</summary>
public class HandbookTests
{
    public static TheoryData<string> Chapters { get { var d = new TheoryData<string>(); foreach (Chapter c in Handbook.All) d.Add(c.Id); return d; } }

    [Fact]
    public void It_has_chapters_with_names_of_their_own()
    {
        Assert.True(Handbook.All.Count >= 10);
        Assert.Equal(Handbook.All.Count, Handbook.All.Select(c => c.Id).Distinct().Count());
        Assert.Equal(Handbook.All.Count, Handbook.All.Select(c => c.TitleCzech).Distinct().Count());
        Assert.All(Handbook.All, c => Assert.InRange(c.TitleCzech.Length, 3, 30));
        Assert.All(Handbook.All, c => Assert.InRange(c.TitleEnglish.Length, 3, 30));
    }

    [Theory]
    [MemberData(nameof(Chapters))]
    public void Both_languages_give_the_same_tips_in_short(string id)
    {
        Chapter c = Handbook.All.First(k => k.Id == id);
        string[] cs = c.Czech.Split('\n'), en = c.English.Split('\n');
        Assert.Equal(cs.Length, en.Length);
        for (int i = 0; i < cs.Length; i++)
        {
            Assert.Equal(cs[i].StartsWith("- "), en[i].StartsWith("- "));
            Assert.Equal(i > 0, cs[i].StartsWith("- ")); // (first what it is about, then tips only)
            Assert.InRange(cs[i].Length, 20, 260);
            Assert.InRange(en[i].Length, 20, 260);
        }
        Assert.InRange(cs.Length, 5, 9);
    }

    [Theory]
    [InlineData("## a | b\nCS:\nx\nEN:\nx")]
    [InlineData("## a | b | c\nCS:\nx")]
    public void A_chapter_that_lacks_something_is_an_error(string file) => Assert.Throws<FormatException>(() => Handbook.Read(file));
}
