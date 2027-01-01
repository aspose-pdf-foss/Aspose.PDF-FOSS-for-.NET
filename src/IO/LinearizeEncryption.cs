using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aspose.Pdf.Core;
using Aspose.Pdf.Security;

namespace Aspose.Pdf.IO;

internal static partial class PdfLinearizer
{
    /// <summary>
    /// How a linearized file is encrypted. The body the linearizer is given is written plain: it renumbers every
    /// object, and an object's key follows its number, so the cipher is applied here, under the new numbers.
    /// <paramref name="EncryptObjectNumber"/> is the encryption dictionary among the body's objects, written as it
    /// is and named by the first-page trailer; <paramref name="PlainObjects"/> are the objects the cipher leaves
    /// alone (the metadata stream of a file that does not encrypt its metadata).
    /// </summary>
    internal sealed record Encryption(PdfEncryptor Encryptor, int EncryptObjectNumber, IReadOnlyCollection<int> PlainObjects);

    /// <summary>
    /// The linearized, encrypted rendering of a plainly written body - or, when the body cannot be linearized, the
    /// same body encrypted as it lies. What is returned is always encrypted: a body that cannot be read is an error,
    /// never a plain file.
    /// </summary>
    public static byte[] LinearizeEncrypted(byte[] plainPdf, Encryption encryption)
    {
        byte[]? linearized;
        try { linearized = LinearizeCore(plainPdf, useObjectStreams: false, encryption); }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or KeyNotFoundException)
        {
            linearized = null;
        }
        return linearized ?? EncryptedAsItLies(plainPdf, encryption);
    }

    /// <summary>Every object written again through a writer that encrypts it under its new number - the writer's own
    /// rules for strings, streams and what stays plain - its references still the numbers of the plain body, which
    /// the emit rewrites as for any object. Lengths, hint tables and offsets are then computed from these bytes.</summary>
    private static void EncryptObjects(LinearizeState lz)
    {
        var encryption = lz.enc!;
        foreach (var o in lz.objs.Values.Where(o => o.Num != encryption.EncryptObjectNumber))
        {
            var buffer = new MemoryStream();
            var writer = new PdfWriter(buffer, encryption.Encryptor);
            if (encryption.PlainObjects.Contains(o.Num)) writer.ExcludeFromEncryption(o.NewNum);
            writer.WriteIndirectObject(o.NewNum, ObjectOf(lz, o));
            var wantKeys = o.Keys is not null;
            o.Buf = buffer.ToArray();
            o.Start = 0;
            o.End = LastEndObj(o.Buf, 0, o.Buf.Length);
            o.BodyStart = BodyStartOf(o.Buf, 0, o.End);
            ScanObject(o, wantKeys);
        }
    }

    /// <summary>The object a span of bytes holds: a stream from the plain body's reader, which knows where its data
    /// ends, anything else parsed from the bytes themselves - the page tree's objects are edited copies by now.</summary>
    private static PdfObject ObjectOf(LinearizeState lz, RawObject o)
    {
        if (o.IsStream)
        {
            if (lz.reader.Resolve(new PdfIndirectRef(o.Num, 0)) is not PdfStream stream)
                throw new InvalidDataException($"object {o.Num} is no stream");
            // The data goes out as the plain save wrote it: a stream that save left uncompressed - a metadata
            // packet a reader finds by its text - is not compressed on its way through the cipher.
            if (stream.Dict.Get("Filter") is null) stream.DoNotCompress = true;
            return stream;
        }
        var (from, to) = TrimmedBody(o);
        var body = new byte[to - from];
        Array.Copy(o.Buf, from, body, 0, body.Length);
        return new PdfParser(body).ParseObject();
    }

    /// <summary>The plain body encrypted where its objects lie, under their own numbers: the save of an encrypted
    /// document whose body the linearizer could not lay out.</summary>
    private static byte[] EncryptedAsItLies(byte[] plainPdf, Encryption encryption)
    {
        var reader = PdfReader.FromBytes(plainPdf);
        var output = new MemoryStream();
        var writer = new PdfWriter(output, encryption.Encryptor);
        writer.WriteHeader(HeaderVersion(plainPdf));
        writer.ExcludeFromEncryption(encryption.EncryptObjectNumber);
        foreach (var plain in encryption.PlainObjects) writer.ExcludeFromEncryption(plain);
        foreach (var entry in reader.XRefTable.Entries.Values.Where(e => e.InUse && e.ObjectNumber > 0).OrderBy(e => e.ObjectNumber))
        {
            var value = reader.Resolve(new PdfIndirectRef(entry.ObjectNumber, entry.Generation))
                ?? throw new InvalidDataException($"object {entry.ObjectNumber} does not resolve");
            writer.WriteIndirectObject(entry.ObjectNumber, value);
        }
        var trailer = new PdfDictionary();
        foreach (var key in new[] { "Root", "Info", "ID" })
            if (reader.Trailer.Get(key) is { } value) trailer.Set(key, value);
        trailer.Set("Encrypt", new PdfIndirectRef(encryption.EncryptObjectNumber, 0));
        writer.WriteXRefAndTrailer(trailer);
        return output.ToArray();
    }
}
