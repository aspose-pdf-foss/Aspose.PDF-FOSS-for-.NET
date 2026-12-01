using System.Security.Cryptography;
using Aspose.Pdf.IO;

namespace Aspose.Pdf.Security;

public sealed partial class PdfSigner
{
    /// <summary>
    /// Signs a document read where it lies and returns only the revision the signature appends.
    ///
    /// A signature is an incremental update: the signed file is the original, byte for byte, with a
    /// short revision after it. For a large original the two are kept apart - the original stays in
    /// its file, is hashed from there in pieces, and whoever saves the result copies it from there
    /// and writes the returned bytes after it - so signing holds neither the original nor the
    /// signed file in memory.
    /// </summary>
    /// <param name="original">The document to sign, as its file holds it.</param>
    /// <param name="appearance">The visible signature to draw, or null for an invisible one.</param>
    internal static byte[] SignAppending(PdfSource original, PdfCertificate certificate,
        SignatureOptions? options, SignatureAppearance? appearance)
    {
        if (appearance is null)
        {
            var sg = new SignFlowState { original = original };
            RunSignFlow(sg, certificate, options);
            return sg.fileBytes;
        }
        var sa = new SignAppearanceState { original = original };
        RunSignAppearanceFlow(sa, certificate, options, appearance);
        return sa.fileBytes;
    }

    /// <summary>The document a signing flow reads: the given bytes, or the original read where it lies.</summary>
    private static Document OpenSigned(byte[] pdfData, PdfSource? original, string? password)
        => original is null ? OpenDoc(pdfData, password) : Document.OpenSharing(original, password);

    /// <summary>The stream a signing flow writes: the whole signed file, or - over an original left in
    /// its file - the appended revision alone, at the positions it has in the signed file.</summary>
    private static MemoryStream OpenSignedOutput(PdfSource? original)
        => original is null ? new MemoryStream() : new RevisionStream(original.Length);

    /// <summary>The startxref offset of the document being signed.</summary>
    private static long OriginalStartXref(byte[] pdfData, PdfSource? original)
    {
        const int StartXrefReach = 1024;
        return XRefTable.FindStartXref(original is null
            ? pdfData
            : original.ReadBytes(Math.Max(0, original.Length - StartXrefReach), StartXrefReach));
    }

    /// <summary>
    /// A stream holding a revision appended to a file it does not hold: its position counts from
    /// the start of that file, so the offsets written into the revision are those of the whole
    /// signed file, while <see cref="MemoryStream.ToArray"/> gives the revision alone. The length
    /// stays the stream's own: the base class sizes its buffer by it.
    /// </summary>
    private sealed class RevisionStream(long precedingLength) : MemoryStream
    {
        public override long Position
        {
            get => precedingLength + base.Position;
            set => base.Position = value - precedingLength;
        }
    }

    /// <summary>
    /// The bytes a signature covers - everything but its own /Contents value - of a signed file
    /// held whole, or held as an original left in its file plus the appended revision.
    /// </summary>
    private sealed class SignedRanges
    {
        private const int Piece = 256 * 1024;

        private readonly PdfSource? _original;
        private readonly byte[] _held;
        private readonly long[] _byteRange;
        private byte[]? _whole;

        /// <param name="held">The signed file, or the appended revision when <paramref name="original"/> is given.</param>
        /// <param name="byteRange">The signature's /ByteRange in the signed file.</param>
        internal SignedRanges(PdfSource? original, byte[] held, long[] byteRange)
        {
            _original = original;
            _held = held;
            _byteRange = byteRange;
        }

        /// <summary>The covered bytes as one array: how a file held whole is hashed, and the way out
        /// for a digest that cannot be fed in pieces.</summary>
        private byte[] Whole()
        {
            if (_whole is not null) return _whole;
            var before = _original?.Length ?? 0;
            var whole = new byte[checked((int)(_byteRange[1] + _byteRange[3]))];
            if (_original is not null && _original.Read(0, whole, 0, (int)before) != before)
                throw new IOException("The document being signed could not be read to its end.");
            Array.Copy(_held, 0, whole, before, _byteRange[1] - before);
            Array.Copy(_held, _byteRange[2] - before, whole, _byteRange[1], _byteRange[3]);
            return _whole = whole;
        }

        /// <summary>The digest of the covered bytes.</summary>
        internal byte[] Hash(DigestHashAlgorithm digest)
        {
            if (_original is null || PieceWise(digest) is not { } name) return HashData(Whole(), digest);

            using var hash = IncrementalHash.CreateHash(name);
            var piece = new byte[Piece];
            for (long at = 0; at < _original.Length;)
            {
                var got = _original.Read(at, piece, 0, piece.Length);
                if (got <= 0) throw new IOException("The document being signed could not be read to its end.");
                hash.AppendData(piece, 0, got);
                at += got;
            }
            var before = _original.Length;
            hash.AppendData(_held, 0, (int)(_byteRange[1] - before));
            hash.AppendData(_held, (int)(_byteRange[2] - before), (int)_byteRange[3]);
            return hash.GetHashAndReset();
        }

        /// <summary>The SHA-1 of the covered bytes, which an adbe.pkcs7.sha1 signature encapsulates.</summary>
        internal byte[] Sha1() => Hash(DigestHashAlgorithm.Sha1);

        private static HashAlgorithmName? PieceWise(DigestHashAlgorithm digest) => digest switch
        {
            DigestHashAlgorithm.Sha1 => HashAlgorithmName.SHA1,
            DigestHashAlgorithm.Sha256 or DigestHashAlgorithm.Auto => HashAlgorithmName.SHA256,
            DigestHashAlgorithm.Sha384 => HashAlgorithmName.SHA384,
            DigestHashAlgorithm.Sha512 => HashAlgorithmName.SHA512,
            _ => null,
        };
    }
}
