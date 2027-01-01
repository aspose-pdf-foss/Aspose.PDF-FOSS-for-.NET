namespace Aspose.Pdf.Text;

public partial class FontRepository
{
    /// <summary>The cache a face lookup of <paramref name="name"/> reads and fills (see
    /// <see cref="DocumentFaces.CacheFor"/>): the process-wide one unless the document being worked on declares the
    /// name's family itself.</summary>
    internal static T FaceCache<T>(T processCache, string name) where T : class, new()
    {
        var cache = DocumentFaces.Current?.CacheFor(processCache, name) ?? processCache;
        if (ReferenceEquals(cache, processCache)) StartOverWhenTheSourcesChanged(processCache, Sources.Version);
        return cache;
    }

    // The font sources' version each process-wide face cache was filled under.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<object, System.Runtime.CompilerServices.StrongBox<int>> FaceCacheVersions = new();

    /// <summary>A process-wide face cache holds what the font sources answered when it was filled: once the caller
    /// adds, removes or clears a source it starts over, so a family the new sources resolve - or no longer do - is
    /// looked up again. <paramref name="version"/> is the sources' version now.</summary>
    internal static void StartOverWhenTheSourcesChanged(object processCache, int version)
    {
        var filledUnder = FaceCacheVersions.GetValue(processCache, _ => new System.Runtime.CompilerServices.StrongBox<int>(version));
        if (filledUnder.Value == version || processCache is not System.Collections.IDictionary entries) return;
        lock (FaceCacheVersions)
        {
            if (filledUnder.Value == version) return;
            entries.Clear();
            filledUnder.Value = version;
        }
    }

    /// <summary>The font programs a document declares for itself (a converted page's @font-face faces). While the
    /// table is entered - the conversion, and the layout of what it leaves to the save - a family the document
    /// declares resolves to the document's own program, ahead of the installed faces and the standard ones, and a
    /// family it does not declare resolves as before. Entering is local to the flow that enters (asynchronous
    /// local), so documents worked on side by side never see each other's faces.</summary>
    internal sealed class DocumentFaces
    {
        private static readonly AsyncLocal<DocumentFaces?> Active = new();
        private readonly Dictionary<string, FontData> _byName = new(StringComparer.Ordinal);
        private readonly HashSet<string> _families = new(StringComparer.Ordinal);
        private readonly System.Collections.Concurrent.ConcurrentDictionary<object, object> _caches = new();
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> _declares = new(StringComparer.Ordinal);

        /// <summary>The table entered on this flow, or null.</summary>
        internal static DocumentFaces? Current => Active.Value;

        /// <summary>A table over <paramref name="faces"/> (family, bold, italic, TrueType program); the first face
        /// declared for a family and style stands.</summary>
        internal DocumentFaces(IEnumerable<(string Family, bool Bold, bool Italic, byte[] Program)> faces)
        {
            foreach (var (family, bold, italic, program) in faces)
            {
                var fam = Key(family);
                if (fam.Length == 0) continue;
                _families.Add(fam);
                // (named by the family the document declares, as the styled lookups spell it: a face read back by
                //  its name - a grid cell's - is found again here, whatever its program calls itself)
                var data = new FontData(family.Trim().Trim('"', '\'') + (bold, italic) switch
                {
                    (true, true) => "-BoldItalic",
                    (true, false) => "-Bold",
                    (false, true) => "-Italic",
                    _ => "",
                }, FontType.TrueType);
                data.SetTtfData(program);
                foreach (var suffix in StyleSuffixes(bold, italic))
                    _byName.TryAdd(fam + suffix, data);
            }
        }

        /// <summary>Makes the table the one lookups on this flow consult until the returned handle is disposed (the
        /// table entered before it is consulted again then).</summary>
        internal IDisposable Enter() => new Entered(this);

        /// <summary>Takes the entered table out of the lookups until the returned handle is disposed: what the
        /// installed faces alone decide (a converter's choice of flow) is decided as without the document's own.</summary>
        internal static IDisposable Suspend() => new Entered(null);

        /// <summary>The document's own face a name asks for - a family, or a family with a style word in any of the
        /// spellings the lookups use ("OpenSans-Bold", "OpenSans Bold", "OpenSansBoldItalic") - or null.</summary>
        internal FontData? Find(string name) => _byName.TryGetValue(Key(name), out var data) ? data : null;

        /// <summary>True when <paramref name="name"/> names a family the document declares, bare or with a style
        /// word: a cache keyed by face name keeps such a name's answer with the document, not process-wide.</summary>
        internal bool Declares(string name)
            => _declares.GetOrAdd(name, n =>
            {
                var key = Key(n);
                return _families.Any(f => key.StartsWith(f, StringComparison.Ordinal));
            });

        /// <summary>The cache a face lookup of <paramref name="name"/> reads and fills: the document's own twin of
        /// <paramref name="processCache"/> for a name the document declares, else the process-wide one.</summary>
        internal T CacheFor<T>(T processCache, string name) where T : class, new()
            => Declares(name) ? (T)_caches.GetOrAdd(processCache, _ => new T()) : processCache;

        private static string Key(string name)
        {
            var sb = new System.Text.StringBuilder(name.Length);
            foreach (var c in name.Trim().Trim('"', '\''))
                if (c is not (' ' or '-' or '_' or ',')) sb.Append(char.ToLowerInvariant(c));
            return sb.ToString();
        }

        private static string[] StyleSuffixes(bool bold, bool italic) => (bold, italic) switch
        {
            (true, true) => ["bolditalic", "boldoblique", "italicbold"],
            (true, false) => ["bold"],
            (false, true) => ["italic", "oblique"],
            _ => ["", "regular", "normal", "roman", "book"],
        };

        private sealed class Entered : IDisposable
        {
            private readonly DocumentFaces? _outer = Active.Value;
            private bool _done;

            internal Entered(DocumentFaces? table) => Active.Value = table;

            public void Dispose()
            {
                if (_done) return;
                _done = true;
                Active.Value = _outer;
            }
        }
    }
}
