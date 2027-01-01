using System.IO;

namespace Aspose.Pdf.Annotations;

public enum SoundIcon
{
    Mic,
    Speaker,
}

public enum SoundEncoding
{
    Raw,
    Signed,
    MuLaw,
    ALaw,
}

public enum SoundSampleDataEncodingFormat
{
    Raw,
    Signed,
    muLaw,
    ALaw,
}

public class SoundData
{
    private byte[] _bytes = System.Array.Empty<byte>();

    public int Bits { get; set; } = SoundSampleData.DefaultOfBitsPerChannel;
    public int Channels { get; set; } = SoundSampleData.DefaultOfSoundChannels;
    public int Rate { get; set; } = (int)SoundSampleData.DefaultSamplingRate;
    public SoundEncoding Encoding { get; set; } = SoundEncoding.Raw;

    public Stream Contents => new MemoryStream(_bytes, writable: false);

    internal void SetContents(byte[] bytes) => _bytes = bytes ?? System.Array.Empty<byte>();

    /// <summary>The samples were read out of a WAVE file, whose header gave their format.</summary>
    internal bool FromWaveFile { get; set; }
}

/// <summary>Reads a RIFF WAVE file into sound data as a PDF sound object holds it (PDF 32000-1 section 13.3): the
/// samples alone, without the file's header, in the format the header states - PCM of more than eight bits is
/// signed and, in the file, least significant byte first, where a sound object stores the most significant
/// byte first.</summary>
internal static class WaveFile
{
    private const int RiffHeaderLength = 12;
    private const int ChunkHeaderLength = 8;
    private const int FormatChunkMinLength = 16;
    private const int ExtensibleSubFormatOffset = 24;
    private const int FormatPcm = 1, FormatALaw = 6, FormatMuLaw = 7, FormatExtensible = 0xFFFE;
    private const int BitsPerByte = 8;

    /// <summary>Fills <paramref name="sound"/> from the WAVE file in <paramref name="file"/>; false when the bytes
    /// are no WAVE file or hold a format a sound object has no encoding for.</summary>
    public static bool TryRead(byte[] file, SoundData sound)
    {
        if (file.Length < RiffHeaderLength || Tag(file, 0) != "RIFF" || Tag(file, 8) != "WAVE") return false;
        int format = 0, channels = 0, rate = 0, bits = 0;
        for (var at = RiffHeaderLength; at + ChunkHeaderLength <= file.Length;)
        {
            var length = (int)Math.Min(BitConverter.ToUInt32(file, at + 4), (uint)(file.Length - at - ChunkHeaderLength));
            var body = at + ChunkHeaderLength;
            if (Tag(file, at) == "fmt " && length >= FormatChunkMinLength)
            {
                format = BitConverter.ToUInt16(file, body);
                channels = BitConverter.ToUInt16(file, body + 2);
                rate = BitConverter.ToInt32(file, body + 4);
                bits = BitConverter.ToUInt16(file, body + 14);
                if (format == FormatExtensible && length >= ExtensibleSubFormatOffset + 2)
                    format = BitConverter.ToUInt16(file, body + ExtensibleSubFormatOffset);
            }
            else if (Tag(file, at) == "data" && channels > 0)
            {
                return Fill(sound, file.AsSpan(body, length), format, channels, rate, bits);
            }
            at = body + length + (length & 1); // chunks are padded to an even length
        }
        return false;
    }

    private static bool Fill(SoundData sound, ReadOnlySpan<byte> samples, int format, int channels, int rate, int bits)
    {
        SoundEncoding encoding;
        switch (format)
        {
            case FormatPcm: encoding = bits > BitsPerByte ? SoundEncoding.Signed : SoundEncoding.Raw; break;
            case FormatALaw: encoding = SoundEncoding.ALaw; break;
            case FormatMuLaw: encoding = SoundEncoding.MuLaw; break;
            default: return false;
        }
        var bytes = samples.ToArray();
        var width = bits / BitsPerByte;
        if (format == FormatPcm && width > 1)
            for (var i = 0; i + width <= bytes.Length; i += width) Array.Reverse(bytes, i, width);
        sound.SetContents(bytes);
        sound.Rate = rate;
        sound.Channels = channels;
        sound.Bits = bits;
        sound.Encoding = encoding;
        sound.FromWaveFile = true;
        return true;
    }

    private static string Tag(byte[] file, int at) => System.Text.Encoding.ASCII.GetString(file, at, 4);
}

/// <summary>Describes the format of embedded sound samples: sampling rate, number of channels, bits per channel and encoding.</summary>
public class SoundSampleData
{
    public const long DefaultSamplingRate = 11025L;
    public const int DefaultOfSoundChannels = 1;
    public const int DefaultOfBitsPerChannel = 8;
    public const SoundSampleDataEncodingFormat DefaultEncodingFormat = SoundSampleDataEncodingFormat.Raw;

    /// <summary>Creates a sample format with the given sampling rate (samples per second), 1 channel, 8 bits per channel and raw encoding.</summary>
    public SoundSampleData(long samplingRate)
        : this(samplingRate, DefaultOfSoundChannels, DefaultOfBitsPerChannel, DefaultEncodingFormat) { }

    /// <summary>Creates a sample format with the given sampling rate and channel count, 8 bits per channel and raw encoding.</summary>
    public SoundSampleData(long samplingRate, int numberOfSoundChannels)
        : this(samplingRate, numberOfSoundChannels, DefaultOfBitsPerChannel, DefaultEncodingFormat) { }

    /// <summary>Creates a sample format with the given sampling rate, channel count and bits per channel, using raw encoding.</summary>
    public SoundSampleData(long samplingRate, int numberOfSoundChannels, int bitsPerChannel)
        : this(samplingRate, numberOfSoundChannels, bitsPerChannel, DefaultEncodingFormat) { }

    /// <summary>Creates a sample format with the given sampling rate, channel count, bits per channel and encoding.</summary>
    public SoundSampleData(
        long samplingRate,
        int numberOfSoundChannels,
        int bitsPerChannel,
        SoundSampleDataEncodingFormat soundSampleDataEncodingFormat)
    {
        SamplingRate = samplingRate;
        NumberOfSoundChannels = numberOfSoundChannels;
        BitsPerChannel = bitsPerChannel;
        EncodingFormat = soundSampleDataEncodingFormat;
    }

    public long SamplingRate { get; set; }
    public int NumberOfSoundChannels { get; set; }
    public int BitsPerChannel { get; set; }
    public SoundSampleDataEncodingFormat EncodingFormat { get; set; }
}
