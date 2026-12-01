namespace Aspose.Pdf.IO;

internal static partial class JpegEncoderImpl
{
    private const int DefaultInkQuality = 85;

    /// <summary>
    /// Encode 8-bit CMYK samples (four bytes per pixel, each the amount of its ink) as a
    /// four-component baseline JPEG: the components are the inks themselves, at full
    /// resolution, under an Adobe marker that says no colour transform was applied - the form
    /// a DCT image in DeviceCMYK takes. <paramref name="sourceJpeg"/>, when the samples came
    /// from a JPEG, lends its first quantisation table, so the picture is packed as finely as
    /// it was and no finer.
    /// </summary>
    public static byte[] EncodeInks(byte[] cmyk, int width, int height, byte[]? sourceJpeg = null)
    {
        using var ms = new MemoryStream();
        var writer = new JpegWriter(ms, width, height, DefaultInkQuality, (_, _) => (0, 0, 0), 0, 0, gray: true);
        writer.WriteInks(cmyk, sourceJpeg is null ? null : FirstQuantTable(sourceJpeg));
        return ms.ToArray();
    }

    /// <summary>The first 8-bit quantisation table of a JPEG, in the zigzag order it is stored
    /// in; null when none is found before the scan.</summary>
    private static byte[]? FirstQuantTable(byte[] jpeg)
    {
        const int Soi = 2, TableSize = 64;
        var at = Soi;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF)
        {
            int marker = jpeg[at + 1], length = jpeg[at + 2] << 8 | jpeg[at + 3];
            if (marker == 0xDA || length < 2) return null;
            if (marker == 0xDB && at + 4 + 1 + TableSize <= jpeg.Length && jpeg[at + 4] >> 4 == 0)
            {
                var table = new byte[TableSize];
                Array.Copy(jpeg, at + 5, table, 0, TableSize);
                return table;
            }
            at += 2 + length;
        }
        return null;
    }

    private sealed partial class JpegWriter
    {
        private const int InkChannels = 4;
        private const int AdobeSegmentLength = 14;
        private const int AdobeVersion = 100;

        /// <summary>The four-component stream: pass 1 counts the symbols, pass 2 writes with
        /// tables made for them.</summary>
        public void WriteInks(byte[] cmyk, byte[]? zigzagTable)
        {
            if (zigzagTable is not null)
                for (var i = 0; i < BlockSize; i++) _lumQt[ZigZag[i]] = Math.Max(1, (int)zigzagTable[i]);
            _gathering = true;
            InkScan(cmyk);
            _gathering = false;
            BuildOptimizedTables();

            WriteSOI();
            WriteMarker(0xEE);                       // APP14 "Adobe": transform 0 = the components are as stored
            Write16(AdobeSegmentLength);
            _out.Write("Adobe"u8);
            Write16(AdobeVersion);
            Write16(0);
            Write16(0);
            _out.WriteByte(0);
            WriteDQT(0, _lumQt);
            WriteMarker(0xC0);
            Write16(8 + 3 * InkChannels);
            _out.WriteByte(8);
            Write16(_height);
            Write16(_width);
            _out.WriteByte(InkChannels);
            for (var c = 1; c <= InkChannels; c++) { _out.WriteByte((byte)c); _out.WriteByte(0x11); _out.WriteByte(0); }
            WriteDHT(0, 0, _dcLumBits, _dcLumVals);
            WriteDHT(1, 0, _acLumBits, _acLumVals);
            WriteMarker(0xDA);
            Write16(6 + 2 * InkChannels);
            _out.WriteByte(InkChannels);
            for (var c = 1; c <= InkChannels; c++) { _out.WriteByte((byte)c); _out.WriteByte(0x00); }
            _out.WriteByte(0);
            _out.WriteByte(63);
            _out.WriteByte(0);
            InkScan(cmyk);
            FlushBits();
            WriteEOI();
        }

        /// <summary>One interleaved scan: per 8x8 pixel unit a block of each ink, edge pixels
        /// repeated past the border of the picture.</summary>
        private void InkScan(byte[] cmyk)
        {
            var block = new int[BlockSize];
            var qblock = new int[BlockSize];
            var dc = new int[InkChannels];
            for (var by = 0; by < _height; by += 8)
                for (var bx = 0; bx < _width; bx += 8)
                    for (var c = 0; c < InkChannels; c++)
                    {
                        for (var y = 0; y < 8; y++)
                        {
                            var row = Math.Min(by + y, _height - 1) * _width;
                            for (var x = 0; x < 8; x++)
                                block[y * 8 + x] = cmyk[(row + Math.Min(bx + x, _width - 1)) * InkChannels + c] - 128;
                        }
                        Quantize(block, _lumQt, qblock);
                        dc[c] = EmitBlock(qblock, dc[c], _dcLumCo, _dcLumSi, _acLumCo, _acLumSi, _dcLumFreq, _acLumFreq);
                    }
        }
    }
}
