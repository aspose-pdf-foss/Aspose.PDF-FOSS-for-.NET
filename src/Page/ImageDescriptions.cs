using System.Runtime.CompilerServices;

namespace Aspose.Pdf;

/// <summary>What the pictures a conversion is drawing are said to show: the descriptions stated for a picture's
/// bytes where they are loaded - the `alt` of each image of the markup that names that source, in the markup's
/// order - are found again where those bytes are drawn, however many layout paths lie between, and go into the
/// page with the picture: the first drawing of the bytes takes the first description, the next the next. Held
/// for the conversion running on this thread only.</summary>
internal static class ImageDescriptions
{
    /// <summary>The descriptions of one source's drawings, and how many of them have been drawn. One instance a
    /// source: the source may be loaded more than once, into different bytes, and the count runs across them.</summary>
    internal sealed class Stated
    {
        public List<string> Texts { get; } = new();
        public int Drawn { get; set; }
    }

    [ThreadStatic] private static ConditionalWeakTable<byte[], Stated>? _byData;

    /// <summary>Open a table for a conversion; disposing the scope puts back the one that was open before it.</summary>
    internal static IDisposable Enter()
    {
        var outer = _byData;
        _byData = new ConditionalWeakTable<byte[], Stated>();
        return new Scope(outer);
    }

    /// <summary>State what the drawings of a picture show, one text a drawing (an empty one says nothing);
    /// the first statement for the same bytes stands.</summary>
    internal static void Describe(byte[] data, Stated stated)
    {
        if (_byData is not { } table || stated.Texts.Count == 0 || table.TryGetValue(data, out _)) return;
        table.Add(data, stated);
    }

    /// <summary>What was stated for the next drawing of these bytes, or null when nothing was (or no more).</summary>
    internal static string? NextOf(byte[]? data)
    {
        if (data is null || _byData is not { } table || !table.TryGetValue(data, out var stated) || stated.Drawn >= stated.Texts.Count) return null;
        var text = stated.Texts[stated.Drawn++];
        return text.Length > 0 ? text : null;
    }

    private sealed class Scope(ConditionalWeakTable<byte[], Stated>? outer) : IDisposable
    {
        public void Dispose() => _byData = outer;
    }
}
