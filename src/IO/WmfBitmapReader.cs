namespace Aspose.Pdf.IO;

/// <summary>
/// Reads the one kind of Windows metafile that needs no drawing: a file whose only painting record
/// places a single device-independent bitmap over its whole frame - what a scanner or a screen
/// capture saved "as WMF" holds. Such a file is a bitmap in a wrapper, so it is read here on every
/// system. A metafile that draws lines, shapes or text is a recording of drawing calls and is
/// declined: replaying those is a renderer of its own.
/// </summary>
internal static class WmfBitmapReader
{
    private const uint PlaceableKey = 0x9AC6CDD7;
    private const int PlaceableHeaderBytes = 22;
    private const int HeaderWords = 9;
    private const int RecordHeaderBytes = 6;
    private const uint SourceCopy = 0x00CC0020;

    private const ushort EndOfFile = 0x0000;
    private const ushort SetWindowOrg = 0x020B;
    private const ushort SetWindowExt = 0x020C;
    private const ushort StretchDib = 0x0F43;
    private const ushort DibStretchBlt = 0x0B41;
    private const ushort DibBitBlt = 0x0940;

    // Where a painting record's bitmap starts, after its raster operation and its rectangles.
    private const int StretchDibBitmapAt = 22;
    private const int DibStretchBltBitmapAt = 20;
    private const int DibBitBltBitmapAt = 16;

    private const int BmpFileHeaderBytes = 14;
    private const int InfoHeaderBytes = 40;
    private const int CoreHeaderBytes = 12;
    private const int BitFields = 3;
    private const int BitFieldMaskBytes = 12;
    private const int MaxPaletteBits = 8;

    /// <summary>Records that set the drawing state and paint nothing: mapping, colours, modes, objects.</summary>
    private static readonly HashSet<ushort> StateRecords = new()
    {
        0x0103, 0x020B, 0x020C, 0x020D, 0x020E, 0x0106, 0x0102, 0x0201, 0x0209, 0x0104, 0x0107, 0x012E, 0x001E,
        0x0127, 0x0626, 0x012D, 0x01F0, 0x02FA, 0x02FC, 0x02FB, 0x00F7, 0x0234, 0x0035, 0x0231, 0x0108, 0x020A,
    };

    /// <summary>The metafile's bitmap as a BMP file, or null when the bytes are no metafile of one whole bitmap.</summary>
    public static byte[]? TryReadAsBmp(byte[] d)
    {
        try { return Read(d); }
        catch (Exception e) when (e is IndexOutOfRangeException or ArgumentException or OverflowException) { return null; }
    }

    private static byte[]? Read(byte[] d)
    {
        if (d is null || d.Length < PlaceableHeaderBytes + HeaderWords * 2) return null;
        var at = U32(d, 0) == PlaceableKey ? PlaceableHeaderBytes : 0;
        if (U16(d, at) is not (1 or 2) || U16(d, at + 2) != HeaderWords) return null;
        at += HeaderWords * 2;

        byte[]? bitmap = null;
        (int X, int Y)? origin = null;
        (int W, int H)? extent = null;
        (int X, int Y, int W, int H) target = default;
        while (at + RecordHeaderBytes <= d.Length)
        {
            var bytes = checked((int)U32(d, at) * 2);
            var kind = (ushort)U16(d, at + 4);
            if (kind == EndOfFile) break;
            if (bytes < RecordHeaderBytes || at + bytes > d.Length) return null;
            var body = at + RecordHeaderBytes;
            if (kind == SetWindowOrg) origin = (I16(d, body + 2), I16(d, body));
            else if (kind == SetWindowExt) extent = (I16(d, body + 2), I16(d, body));
            else if (kind is StretchDib or DibStretchBlt or DibBitBlt)
            {
                // A second picture, or one combined with what lies under it, is drawing.
                if (bitmap is not null || U32(d, body) != SourceCopy) return null;
                bitmap = WholeBitmap(d, kind, body, at + bytes, out target);
                if (bitmap is null) return null;
            }
            else if (!StateRecords.Contains(kind)) return null;
            at += bytes;
        }
        if (bitmap is null) return null;
        // A bitmap placed over part of the frame leaves the rest to be painted: not a bitmap in a wrapper.
        if (extent is { } frame && (target.W != frame.W || target.H != frame.H
            || target.X != (origin?.X ?? 0) || target.Y != (origin?.Y ?? 0))) return null;
        return bitmap;
    }

    /// <summary>The bitmap of a painting record that shows all of it, as a BMP file; where it is placed.</summary>
    private static byte[]? WholeBitmap(byte[] d, ushort kind, int body, int end, out (int X, int Y, int W, int H) target)
    {
        target = default;
        int dib;
        (int X, int Y, int W, int H) source;
        if (kind == DibBitBlt)
        {
            dib = body + DibBitBltBitmapAt;
            source = (I16(d, body + 6), I16(d, body + 4), I16(d, body + 10), I16(d, body + 8));
            target = (I16(d, body + 14), I16(d, body + 12), source.W, source.H);
        }
        else
        {
            // The colour table of a StretchDIBits record may hold palette indices; only real colours are read.
            var rects = body + 4;
            if (kind == StretchDib)
            {
                if (U16(d, rects) != 0) return null;
                rects += 2;
            }
            dib = body + (kind == StretchDib ? StretchDibBitmapAt : DibStretchBltBitmapAt);
            source = (I16(d, rects + 6), I16(d, rects + 4), I16(d, rects + 2), I16(d, rects));
            target = (I16(d, rects + 14), I16(d, rects + 12), I16(d, rects + 10), I16(d, rects + 8));
        }
        if (dib + CoreHeaderBytes > end) return null;

        var headerBytes = checked((int)U32(d, dib));
        int width, height, bitCount, colours = 0, compression = 0, paletteEntry = 4;
        if (headerBytes == CoreHeaderBytes)
        {
            width = U16(d, dib + 4); height = U16(d, dib + 6); bitCount = U16(d, dib + 10); paletteEntry = 3;
        }
        else if (headerBytes >= InfoHeaderBytes && dib + InfoHeaderBytes <= end)
        {
            width = (int)U32(d, dib + 4); height = Math.Abs((int)U32(d, dib + 8)); bitCount = U16(d, dib + 14);
            compression = (int)U32(d, dib + 16); colours = (int)U32(d, dib + 32);
        }
        else return null;
        if (source.X != 0 || source.Y != 0 || source.W != width || source.H != height) return null;

        var palette = bitCount <= MaxPaletteBits ? (colours > 0 ? colours : 1 << bitCount) * paletteEntry : colours * paletteEntry;
        if (compression == BitFields && headerBytes == InfoHeaderBytes) palette += BitFieldMaskBytes;
        var pixelsAt = BmpFileHeaderBytes + headerBytes + palette;
        var bmp = new byte[BmpFileHeaderBytes + (end - dib)];
        if (pixelsAt > bmp.Length) return null;
        bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BitConverter.GetBytes(bmp.Length).CopyTo(bmp, 2);
        BitConverter.GetBytes(pixelsAt).CopyTo(bmp, 10);
        Array.Copy(d, dib, bmp, BmpFileHeaderBytes, end - dib);
        return bmp;
    }

    private static int U16(byte[] d, int at) => d[at] | d[at + 1] << 8;
    private static int I16(byte[] d, int at) => (short)U16(d, at);
    private static uint U32(byte[] d, int at) => (uint)(d[at] | d[at + 1] << 8 | d[at + 2] << 16 | d[at + 3] << 24);
}
