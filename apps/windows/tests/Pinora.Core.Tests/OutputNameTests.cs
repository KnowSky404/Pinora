using Pinora.Core;
using Xunit;

namespace Pinora.Core.Tests;

public class OutputNameTests
{
    private static readonly DateTime Stamp = new(2026, 11, 13, 17, 4, 5);

    [Fact]
    public void RendersLegacyFieldsAndBothCollisionModes()
    {
        Assert.Equal("Pinora_20261113170405", OutputName.Render(OutputName.Default, Stamp, 1));
        Assert.Equal("name.with.dots-1", OutputName.Render("name.with.dots", Stamp, 2));
        Assert.Equal("2026-11-13_26.17-04-05.17", OutputName.Render("$yyyy-MM-dd$_$yy$.$HH-mm-ss$.$hh$", Stamp, 1));
        Assert.Equal("留存.$.2026年11月13日042_%title%", OutputName.Render("留存.$$.$yyyy年MM月dd日$$seq$_%title%", Stamp, 42));
        Assert.Equal("$seq$-999", OutputName.Render("$$seq$$", Stamp, 1000));
        Assert.Equal("1000", OutputName.Render("$seq$", Stamp, 1000));
    }

    [Fact]
    public void PreviewRejectsTemplatesThatOnlyFitThreeDigitSequences()
    {
        string prefix = new string('字', 79);
        string pattern = prefix + "$seq$";
        Assert.Equal(prefix + "001", OutputName.Render(pattern, Stamp, 1));
        Assert.Throws<InvalidDataException>(() => OutputName.Render(pattern, Stamp, 1000));
        Assert.Throws<InvalidDataException>(() => OutputName.Preview(pattern, Stamp));
    }

    [Fact]
    public void PreviewShowsFirstCandidateAtTheUtf8Boundary()
    {
        string prefix = new string('字', 78) + "ab";
        Assert.Equal(prefix + "1000", OutputName.Render(prefix + "$seq$", Stamp, 1000));
        Assert.Equal(prefix + "001", OutputName.Preview(prefix + "$seq$", Stamp));
        Assert.Equal("plain", OutputName.Preview("plain", Stamp));
        Assert.Equal("Pinora_20261113170405", OutputName.Preview(OutputName.Default, Stamp));
    }

    [Fact]
    public void InvalidOrNonPortableStemsFailValidation()
    {
        foreach (string input in new[] { "", ".", "..", "末尾 ", "../test", @"a\b", "a:b", "AUX.txt", "cOn .etc",
            "PRN", "COM1", "lpt9.a", "LPT³.png", "conout$$.txt", "unfinished$", "$yyy$", "$yyyy-02$", "$---$",
            "$seq:1$", "x?y", "x\ny", new string('字', 81) })
            Assert.Throws<InvalidDataException>(() => OutputName.Render(input, Stamp, 1000));
    }
}
