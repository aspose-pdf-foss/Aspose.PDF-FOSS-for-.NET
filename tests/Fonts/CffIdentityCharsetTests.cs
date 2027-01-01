using System;
using System.Collections.Generic;
using System.Linq;
using Aspose.Pdf.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Fonts;

/// <summary>The embedded copy of a CID-keyed CFF program answers to glyph ids: its charset is rewritten, in
/// place, to the one range in which every glyph's CID is its own id. Any other program is left as it is.</summary>
public sealed class CffIdentityCharsetTests
{
    private const int CffStart = 28;
    private const int CharsetAt = 36;
    private const int CharStringsAt = 43;

    private static byte[] Int(int value) => [29, (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

    /// <summary>A minimal OpenType wrapper round a CFF of four glyphs whose charset is <paramref name="charset"/>;
    /// CID-keyed when <paramref name="cidKeyed"/>.</summary>
    private static byte[] Program(byte[] charset, bool cidKeyed = true)
    {
        Assert.Equal(CharStringsAt - CharsetAt, charset.Length);
        var top = new List<byte>();
        // (padded to the same length either way: a ROS of three zeros, or three no-op integers and a version)
        top.AddRange(cidKeyed ? [0x8b, 0x8b, 0x8b, 0x0c, 0x1e] : [0x8b, 0x00, 0x8b, 0x8b, 0x01]);
        top.AddRange(Int(CharsetAt)); top.Add(15);
        top.AddRange(Int(CharStringsAt)); top.Add(17);
        var cff = new List<byte> { 1, 0, 4, 1 };
        cff.AddRange([0, 1, 1, 1, 2, (byte)'A']);                       // Name INDEX
        cff.AddRange([0, 1, 1, 1, (byte)(1 + top.Count)]); cff.AddRange(top); // Top DICT INDEX
        cff.AddRange([0, 0]);                                              // String INDEX
        cff.AddRange([0, 0]);                                              // Global Subr INDEX
        Assert.Equal(CharsetAt, cff.Count);
        cff.AddRange(charset);
        cff.AddRange([0, 4, 1, 1, 2, 3, 4, 5, 0x0e, 0x0e, 0x0e, 0x0e]);    // CharStrings INDEX: four glyphs
        var otf = new List<byte> { (byte)'O', (byte)'T', (byte)'T', (byte)'O', 0, 1, 0, 0, 0, 0, 0, 0 };
        otf.AddRange([(byte)'C', (byte)'F', (byte)'F', (byte)' ', 0, 0, 0, 0, 0, 0, 0, CffStart, 0, 0, 0, (byte)cff.Count]);
        Assert.Equal(CffStart, otf.Count);
        otf.AddRange(cff);
        return otf.ToArray();
    }

    // Glyphs 1..3 answering to CIDs 10, 20 and 30 - a subset that kept the CIDs of the face it was cut from.
    private static readonly byte[] ScatteredCids = [0, 0, 10, 0, 20, 0, 30];

    [Fact]
    public void AScatteredCharsetBecomesTheOneRangeOfGlyphIds()
    {
        var program = Program(ScatteredCids);
        var embedded = CffIdentityCharset.Apply(program);
        Assert.NotSame(program, embedded);
        Assert.Equal(program.Length, embedded.Length);
        var changed = Enumerable.Range(0, program.Length).Where(i => program[i] != embedded[i]).ToArray();
        Assert.All(changed, i => Assert.InRange(i, CffStart + CharsetAt, CffStart + CharsetAt + 4));
        // format 2, first CID 1, two more after it: glyphs 1, 2 and 3 answer to CIDs 1, 2 and 3
        Assert.Equal(new byte[] { 2, 0, 1, 0, 2 }, embedded.Skip(CffStart + CharsetAt).Take(5).ToArray());
    }

    [Fact]
    public void ACharsetThatIsGlyphIdsAlreadyIsLeftAlone()
    {
        var program = Program([0, 0, 1, 0, 2, 0, 3]);
        Assert.Same(program, CffIdentityCharset.Apply(program));
    }

    [Fact]
    public void AProgramThatIsNotCidKeyedIsLeftAlone()
    {
        var program = Program(ScatteredCids, cidKeyed: false);
        Assert.Same(program, CffIdentityCharset.Apply(program));
    }

    [Fact]
    public void BytesThatAreNoOpenTypeCffProgramAreLeftAlone()
    {
        byte[] trueType = [0, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4];
        Assert.Same(trueType, CffIdentityCharset.Apply(trueType));
        var empty = Array.Empty<byte>();
        Assert.Same(empty, CffIdentityCharset.Apply(empty));
    }
}
