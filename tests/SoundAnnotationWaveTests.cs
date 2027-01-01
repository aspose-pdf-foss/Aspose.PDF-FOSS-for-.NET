using System.IO;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A sound annotation made from a WAVE file embeds the file's samples as a sound object holds them:
/// without the RIFF header, in the format the header states, sixteen-bit samples signed and most significant
/// byte first.</summary>
public sealed class SoundAnnotationWaveTests
{
    /// <summary>A mono PCM WAVE file of the given samples.</summary>
    private static string Wave(int rate, int bits, byte[] samples)
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".wav");
        using var w = new BinaryWriter(File.Create(path));
        void Tag(string tag) => w.Write(System.Text.Encoding.ASCII.GetBytes(tag));
        Tag("RIFF"); w.Write(36 + samples.Length); Tag("WAVE");
        Tag("fmt "); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate);
        w.Write(rate * bits / 8); w.Write((short)(bits / 8)); w.Write((short)bits);
        Tag("data"); w.Write(samples.Length); w.Write(samples);
        return path;
    }

    private static SoundData Reloaded(string wave, SoundSampleData? described)
    {
        var doc = new Document();
        var page = doc.Pages.Add();
        var rect = new Rectangle(20, 20, 40, 40);
        page.Annotations.Add(described is null ? new SoundAnnotation(page, rect, wave) : new SoundAnnotation(page, rect, wave, described));
        File.Delete(wave);
        return ((SoundAnnotation)Document.Open(doc.ToArray()).Pages[1].Annotations[1]).SoundData;
    }

    private static byte[] Bytes(SoundData sound)
    {
        var copy = new MemoryStream();
        sound.Contents.CopyTo(copy);
        return copy.ToArray();
    }

    [Fact]
    public void SixteenBitSamplesAreSignedAndMostSignificantByteFirst()
    {
        // The samples 1 and -2, least significant byte first as a WAVE file holds them.
        var sound = Reloaded(Wave(44100, 16, new byte[] { 0x01, 0x00, 0xFE, 0xFF }),
            new SoundSampleData(44100, 1, 16, SoundSampleDataEncodingFormat.Raw));
        Assert.Equal(new byte[] { 0x00, 0x01, 0xFF, 0xFE }, Bytes(sound));
        Assert.Equal(SoundEncoding.Signed, sound.Encoding);
        Assert.Equal((44100, 1, 16), (sound.Rate, sound.Channels, sound.Bits));
    }

    [Fact]
    public void EightBitSamplesAreEmbeddedAsTheyAre_InTheFormatTheFileStates()
    {
        var sound = Reloaded(Wave(22050, 8, new byte[] { 0x80, 0x90, 0x70 }), null);
        Assert.Equal(new byte[] { 0x80, 0x90, 0x70 }, Bytes(sound));
        Assert.Equal(SoundEncoding.Raw, sound.Encoding);
        Assert.Equal((22050, 1, 8), (sound.Rate, sound.Channels, sound.Bits));
    }

    [Fact]
    public void AFileOfBareSamplesKeepsTheFormatItIsDescribedBy()
    {
        var path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".raw");
        File.WriteAllBytes(path, new byte[] { 1, 2, 3, 4 });
        var sound = Reloaded(path, new SoundSampleData(8000, 2, 8, SoundSampleDataEncodingFormat.muLaw));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, Bytes(sound));
        Assert.Equal((8000, 2, 8, SoundEncoding.MuLaw), (sound.Rate, sound.Channels, sound.Bits, sound.Encoding));
    }
}
