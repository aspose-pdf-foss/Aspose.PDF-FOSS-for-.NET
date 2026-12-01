namespace Aspose.Pdf.IO;

/// <summary>
/// The bytes of a PDF file read where they lie - on disk or in the caller's stream - instead of in
/// one array holding the whole file.
///
/// A large file is mostly stream data that a save carries over unchanged. Read through a source,
/// only the objects asked for are parsed, each from a small window, and a stream's data stays in
/// the file until something needs it; a save copies it from the file to the output in pieces.
/// </summary>
internal sealed class PdfSource : IDisposable
{
    /// <summary>A file at least this long is read through a source rather than loaded whole.</summary>
    internal const long LargeFileThreshold = 64L * 1024 * 1024;

    /// <summary>The largest file that can still be loaded whole: one array holds no more.</summary>
    internal const long LargestWholeFile = 0x7FFFFFC7;

    private const int BlockSize = 64 * 1024;
    private const int CopyChunk = 256 * 1024;

    private readonly object _gate = new();
    private Stream _stream;
    private readonly bool _ownsStream;
    private readonly long _origin;
    private readonly byte[] _block = new byte[BlockSize];
    private long _blockStart = -1;
    private int _blockLength;
    private string? _asideFile;
    private bool _roomMade;
    private bool _closed;

    private PdfSource(Stream stream, bool ownsStream, string? path)
    {
        _stream = stream;
        _ownsStream = ownsStream;
        _origin = 0;
        Length = stream.Length;
        Path = path;
    }

    /// <summary>The file this source reads, when it reads a file it opened itself.</summary>
    internal string? Path { get; private set; }

    /// <summary>The length of the PDF in bytes.</summary>
    internal long Length { get; }

    /// <summary>True when <paramref name="length"/> bytes are read through a source.</summary>
    internal static bool IsLarge(long length) => length >= LargeFileThreshold;

    /// <summary>Opens a file for shared reading; the file stays open until the source is disposed.</summary>
    internal static PdfSource OpenFile(string path)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read,
            FileShare.Read | FileShare.Delete, BlockSize, FileOptions.RandomAccess);
        return new PdfSource(stream, ownsStream: true, System.IO.Path.GetFullPath(path));
    }

    /// <summary>Reads the caller's seekable stream in place; the caller keeps it open while the document lives.</summary>
    internal static PdfSource OverStream(Stream stream) => new(stream, ownsStream: false, path: null);

    /// <summary>Reads up to <paramref name="count"/> bytes at <paramref name="offset"/>; fewer only at the end of the file.</summary>
    internal int Read(long offset, byte[] buffer, int index, int count)
    {
        if (offset < 0 || offset >= Length || count <= 0) return 0;
        count = (int)Math.Min(count, Length - offset);
        lock (_gate)
        {
            if (count > BlockSize) return ReadDirect(offset, buffer, index, count);
            var done = 0;
            while (done < count)
            {
                var at = offset + done;
                if (_blockStart < 0 || at < _blockStart || at >= _blockStart + _blockLength)
                {
                    _blockStart = at - at % BlockSize;
                    _blockLength = ReadDirect(_blockStart, _block, 0, BlockSize);
                    if (_blockLength <= at - _blockStart) break;
                }
                var inBlock = (int)(at - _blockStart);
                var take = Math.Min(count - done, _blockLength - inBlock);
                Buffer.BlockCopy(_block, inBlock, buffer, index + done, take);
                done += take;
            }
            return done;
        }
    }

    private int ReadDirect(long offset, byte[] buffer, int index, int count)
    {
        // Content left in the file cannot be read once the file is closed: said plainly, not answered with nothing.
        if (_closed)
            throw new ObjectDisposedException(nameof(Document),
                "The document was disposed and its file closed; content that was left in the file can no longer be read.");
        try
        {
            _stream.Position = _origin + offset;
            var done = 0;
            while (done < count)
            {
                var got = _stream.Read(buffer, index + done, count - done);
                if (got <= 0) break;
                done += got;
            }
            return done;
        }
        catch (ObjectDisposedException) when (!_ownsStream)
        {
            throw new ObjectDisposedException(nameof(Stream),
                "The stream the document was opened from has been closed. A document opened from a stream of "
                + "64 MB or more reads its content from the stream while it is in use: keep the stream open "
                + "until the document is disposed.");
        }
    }

    /// <summary>A copy of the bytes from <paramref name="offset"/>, as many of <paramref name="count"/> as the file has.</summary>
    internal byte[] ReadBytes(long offset, int count)
    {
        if (offset < 0 || offset >= Length || count <= 0) return [];
        var bytes = new byte[(int)Math.Min(count, Length - offset)];
        var got = Read(offset, bytes, 0, bytes.Length);
        if (got != bytes.Length) Array.Resize(ref bytes, got);
        return bytes;
    }

    /// <summary>The whole file as one array, for the work that still needs it that way.</summary>
    internal byte[] ReadWhole()
    {
        if (Length > LargestWholeFile)
            throw new NotSupportedException(
                "The file is larger than 2 GB; this operation needs the whole file in memory.");
        return ReadBytes(0, (int)Length);
    }

    /// <summary>Copies <paramref name="count"/> bytes from <paramref name="offset"/> to <paramref name="output"/> in pieces.</summary>
    internal void CopyTo(Stream output, long offset, long count)
    {
        var chunk = new byte[(int)Math.Min(CopyChunk, Math.Max(count, 1))];
        while (count > 0)
        {
            int got;
            lock (_gate) got = ReadDirect(offset, chunk, 0, (int)Math.Min(chunk.Length, count));
            if (got <= 0) break;
            output.Write(chunk, 0, got);
            offset += got;
            count -= got;
        }
    }

    /// <summary>The offset of the first <paramref name="needle"/> at or after <paramref name="from"/> and before <paramref name="limit"/>, -1 when none.</summary>
    internal long IndexOf(ReadOnlySpan<byte> needle, long from, long limit)
    {
        limit = Math.Min(limit, Length);
        var chunk = new byte[BlockSize + needle.Length];
        while (from + needle.Length <= limit)
        {
            var got = Read(from, chunk, 0, (int)Math.Min(chunk.Length, limit - from));
            if (got < needle.Length) return -1;
            var found = chunk.AsSpan(0, got).IndexOf(needle);
            if (found >= 0) return from + found;
            from += got - needle.Length + 1;
        }
        return -1;
    }

    /// <summary>True when <paramref name="path"/> names the file this source reads.</summary>
    internal bool Reads(string path) =>
        Path is not null && string.Equals(Path, System.IO.Path.GetFullPath(path),
            Compat.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    /// <summary>
    /// Makes room for a save onto the file being read, the source going on reading the file's bytes
    /// as they were. Where an open file outlives its name, the name is removed; on Windows, where it
    /// does not, the bytes are copied aside and read from there, the copy removed when the source is
    /// disposed. No rename: the WebAssembly hosts answer a closed list of file calls.
    /// </summary>
    internal void MakeRoomForSave()
    {
        if (Path is null || _roomMade) return;
        if (Compat.IsWindows()) ReadFromCopy();
        else File.Delete(Path);
        _roomMade = true;
    }

    private void ReadFromCopy()
    {
        var aside = Path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var copy = new FileStream(aside, FileMode.CreateNew, FileAccess.Write))
                CopyTo(copy, 0, Length);
            var reopened = new FileStream(aside, FileMode.Open, FileAccess.Read,
                FileShare.Read | FileShare.Delete, BlockSize, FileOptions.RandomAccess);
            lock (_gate)
            {
                _stream.Dispose();
                _stream = reopened;
            }
        }
        catch
        {
            TryDelete(aside);
            throw;
        }
        _asideFile = aside;
    }

    /// <summary>
    /// After a save onto the file being read failed, puts the file's bytes back at its path: when the
    /// save opened the file, or when its name was removed to make room.
    /// </summary>
    internal void PutBack(bool outputOpened, Exception saveFailure)
    {
        if (Path is null || !_roomMade || (!outputOpened && File.Exists(Path))) return;
        try
        {
            using var file = new FileStream(Path, FileMode.Create, FileAccess.Write);
            CopyTo(file, 0, Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            var kept = _asideFile;
            _asideFile = null; // a copy of the bytes is kept rather than removed on dispose
            throw new IOException(kept is null
                ? $"The save onto '{Path}' failed and the file's bytes could not be put back."
                : $"The save onto '{Path}' failed and the file's bytes could not be put back; they are kept in '{kept}'.",
                saveFailure);
        }
    }

    private static void TryDelete(string file)
    {
        try { File.Delete(file); } catch (IOException) { /* left behind rather than failing the caller */ }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_ownsStream) _stream.Dispose();
            _stream = Stream.Null;
            _blockStart = -1;
            _closed = true;
        }
        if (_asideFile is null) return;
        TryDelete(_asideFile);
        _asideFile = null;
    }
}
