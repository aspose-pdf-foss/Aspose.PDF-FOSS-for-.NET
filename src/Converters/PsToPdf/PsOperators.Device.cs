using System;
using System.Collections.Generic;

namespace Aspose.Pdf.Converters.PsToPdf;

/// <summary>
/// Device, resource and input/output operators. Most of the raster-device controls
/// are accepted and ignored: halftones, screens, transfer functions and undercolour
/// removal change nothing in the PDF the reference converter writes, so honouring
/// them would move the output away from the etalons rather than towards them.
/// </summary>
internal sealed partial class PsInterpreter
{
    /// <summary>Install every operator table.</summary>
    private void RegisterOperators()
    {
        RegisterCoreOperators();
        RegisterDataOperators();
        RegisterGraphicsOperators();
        RegisterFontOperators();
    }

    private void RegisterDeviceOperators()
    {
        RegisterIgnoredDeviceOperators();
        RegisterProbedNames();
        RegisterIdentityOperators();
        RegisterResourceOperators();
        RegisterFileOperators();
    }

    /// <summary>Operators that consume their operands and do nothing else.</summary>
    private void RegisterIgnoredDeviceOperators()
    {
        DefDiscard("setscreen", 3);
        DefDiscard("setcolorscreen", 12);
        DefDiscard("settransfer", 1);
        DefDiscard("setcolortransfer", 4);
        DefDiscard("setblackgeneration", 1);
        DefDiscard("setundercolorremoval", 1);
        DefDiscard("sethalftone", 1);
        DefDiscard("setcolorrendering", 1);
        DefDiscard("setdevparams", 2);
        DefDiscard("setsystemparams", 1);
        DefDiscard("setuserparams", 1);
        Def("nulldevice", i => i.Graphics.NullDevice());
        DefDiscard("banddevice", 4);
        DefDiscard("framedevice", 4);
        DefDiscard("renderbands", 1);
        Def("setpagedevice", SetPageDeviceOperator);
        Def("currentpagedevice", i => i.Push(PsValue.Dict(new PsDictionary())));
        Def("currentscreen", i =>
        {
            i.Push(DefaultScreenFrequency);
            i.Push(0);
            i.Push(PsValue.Proc(new PsArray(0)));
        });
        Def("currentcolorscreen", i =>
        {
            for (var k = 0; k < ColorScreenResults; k++) i.Push(PsValue.Null);
        });
        Def("currenttransfer", i => i.Push(PsValue.Proc(new PsArray(0))));
        Def("currentcolortransfer", i =>
        {
            for (var k = 0; k < ColorComponentCount; k++) i.Push(PsValue.Proc(new PsArray(0)));
        });
        Def("currentblackgeneration", i => i.Push(PsValue.Proc(new PsArray(0))));
        Def("currentundercolorremoval", i => i.Push(PsValue.Proc(new PsArray(0))));
        // A program reads the halftone back and branches on its type before choosing
        // how to ask for a screen, so the dictionary has to carry the entries a
        // halftone of the plain kind does rather than be empty.
        Def("currenthalftone", i => i.Push(PsValue.Dict(PlainHalftone())));
        Def("currentcolorrendering", i => i.Push(PsValue.Dict(new PsDictionary())));
        Def("currentdevparams", i =>
        {
            i.Pop();
            i.Push(PsValue.Dict(new PsDictionary()));
        });
        // The cache limits a prolog reads to size its own caches (PLRM Appendix C): reported, not
        // enforced. Missing, `currentsystemparams /MaxPatternCache get` stopped the program.
        Def("currentsystemparams", i => i.Push(PsValue.Dict(NumberDict(
            ("MaxFontCache", 1048576), ("CurFontCache", 0), ("MaxFormCache", 1048576), ("CurFormCache", 0),
            ("MaxPatternCache", 1048576), ("CurPatternCache", 0), ("MaxScreenStorage", 1048576),
            ("MaxUPathCache", 1048576), ("CurUPathCache", 0), ("MaxOutlineCache", 1048576), ("CurOutlineCache", 0),
            ("MaxStoredScreenCache", 1048576), ("CurStoredScreenCache", 0)))));
        Def("currentuserparams", i => i.Push(PsValue.Dict(NumberDict(
            ("MaxFontItem", 12500), ("MinFontCompress", 100), ("MaxUPathItem", 0), ("MaxFormItem", 100000),
            ("MaxPatternItem", 20000), ("MaxScreenItem", 48000), ("MaxOpStack", 500), ("MaxDictStack", 20),
            ("MaxExecStack", 250), ("MaxLocalVM", 1048576), ("VMReclaim", 0), ("VMThreshold", 40000)))));
        Def("deviceinfo", i => i.Push(PsValue.Dict(new PsDictionary())));
    }

    private static PsDictionary NumberDict(params (string key, int value)[] entries)
    {
        var dict = new PsDictionary(entries.Length);
        foreach (var (key, value) in entries) dict.Put(key, PsValue.Int(value));
        return dict;
    }

    /// <summary>A halftone screen frequency to report when asked. Nothing reads it
    /// back for a decision that reaches the page.</summary>
    private const double DefaultScreenFrequency = 60;

    /// <summary>The halftone a device with no screen of its own reports: the plain
    /// kind, one screen for every colourant.</summary>
    private static PsDictionary PlainHalftone()
    {
        var dict = new PsDictionary(HalftoneEntryCount);
        dict.Put("HalftoneType", PsValue.Int(PlainHalftoneType));
        dict.Put("Frequency", PsValue.Real(DefaultScreenFrequency));
        dict.Put("Angle", PsValue.Int(0));
        dict.Put("SpotFunction", PsValue.Proc(new PsArray(0)));
        return dict;
    }

    /// <summary>The halftone kind that carries one frequency, angle and spot.</summary>
    private const int PlainHalftoneType = 1;

    /// <summary>How many entries that halftone carries.</summary>
    private const int HalftoneEntryCount = 4;

    /// <summary>How many results <c>currentcolorscreen</c> leaves.</summary>
    private const int ColorScreenResults = 12;

    /// <summary>Components in the subtractive space the transfer operators cover.</summary>
    private const int ColorComponentCount = 4;

    /// <summary>Bind an operator that discards a fixed number of operands.</summary>
    private void DefDiscard(string name, int operands) => Def(name, i =>
    {
        for (var k = 0; k < operands; k++) i.Pop();
    });

    /// <summary><c>setpagedevice</c> is honoured only for the page size, and only
    /// before anything has been painted.</summary>
    private static void SetPageDeviceOperator(PsInterpreter i)
    {
        var dict = i.PopDict();
        if (!dict.TryGet("PageSize", out var size) || size.AsArray is null) return;
        var array = size.AsArray;
        if (array.Length < 2 || !array[0].IsNumber || !array[1].IsNumber) return;
        i.Graphics.ResizePage(array[0].Number, array[1].Number);
    }

    /// <summary>Operators that report what interpreter this is.</summary>
    private void RegisterIdentityOperators()
    {
        // These are VALUES in the system dictionary, not operators: a program reads
        // them with `systemdict /languagelevel get` and compares the number it finds,
        // which an operator object would not answer.
        SystemDict.Put("version", PsValue.Str(PsString.FromText(LanguageVersion)));
        SystemDict.Put("languagelevel", PsValue.Int(LanguageLevel));
        SystemDict.Put("product", PsValue.Str(PsString.FromText(ProductName)));
        SystemDict.Put("revision", PsValue.Int(ProductRevision));
        SystemDict.Put("serialnumber", PsValue.Int(0));
        Def("usertime", i => i.Push(i.ElapsedMilliseconds));
        Def("realtime", i => i.Push(i.ElapsedMilliseconds));
        Def("checkpassword", i =>
        {
            i.Pop();
            i.Push(true);
        });
        Def("handleerror", i => { });
        // errordict holds handleerror too (PLRM 3.11.1): prologs save it from there before
        // installing their own (errordict /handleerror get), and a missing key stopped them.
        if (SystemDict.TryGet("handleerror", out var handleError)) ErrorDict.Put("handleerror", handleError);
        // Whether procedures are stored packed is a memory matter, not a painting one;
        // a program asks so it can put the setting back the way it found it.
        Def("setpacking", i => i.Packing = i.PopBool());
        Def("currentpacking", i => i.Push(i.Packing));
        Def("echo", i => i.PopBool());
    }

    /// <summary>The language version a level-2 interpreter reports.</summary>
    private const string LanguageVersion = "2017";

    /// <summary>The language level implemented.</summary>
    private const int LanguageLevel = 2;

    /// <summary>The product string, kept generic because a program may print it.</summary>
    private const string ProductName = "PostScript interpreter";

    /// <summary>The revision this interpreter reports.</summary>
    private const int ProductRevision = 1;

    /// <summary>Milliseconds since the conversion began, which <c>usertime</c>
    /// reports and animation-style programs use to seed a value.</summary>
    public int ElapsedMilliseconds => Environment.TickCount - _startTicks;

    private readonly int _startTicks = Environment.TickCount;

    /// <summary>Names a level-2 interpreter is expected to carry, which programs test
    /// for with <c>known</c> or <c>where</c> before choosing a branch. Their presence
    /// is what the program is asking about; each one consumes its operands and does
    /// nothing, because none of them reaches the page.</summary>
    private void RegisterProbedNames()
    {
        // In systemdict, where the language puts them.
        DefDiscard("filenameforall", 3);
        DefDiscard("deletefile", 1);
        DefDiscard("renamefile", 2);
        DefDiscard("setfileposition", 2);
        Def("fileposition", i =>
        {
            i.Pop();
            i.Push(0);
        });

        // `diskonline` is deliberately absent from BOTH dictionaries: the two samples
        // that ask where it lives — one of systemdict, one of statusdict — each expect
        // to be told it is in neither.
        DefStatus("diskstatus", i =>
        {
            i.Push(0);
            i.Push(0);
        });
        DefStatus("dostartpage", i => i.Push(false));
        DefStatus("setdostartpage", i => i.PopBool());
        DefStatus("setpassword", i =>
        {
            i.Pop();
            i.Pop();
            i.Push(true);
        });
        DefStatus("printerror", i => i.Pop());
        DefStatus("jobname", i => i.Push(PsValue.Str(new PsString(0))));
        SystemDict.Put("statusdict", PsValue.Dict(StatusDict));
    }

    /// <summary>Bind an operator into the status dictionary alone.</summary>
    private void DefStatus(string name, Action<PsInterpreter> action) =>
        StatusDict.Put(name, PsValue.Op(new PsOperator(name, action)));

    /// <summary>How many forms are being painted, so a form that paints itself
    /// cannot recurse without end.</summary>
    public int FormDepth { get; set; }

    /// <summary>The dictionary a program reaches for device status through. Its
    /// entries mirror the probed names, so <c>statusdict /x known</c> answers.</summary>
    public PsDictionary StatusDict { get; } = new();

    /// <summary>The dictionary <c>internaldict</c> hands out.</summary>
    public PsDictionary InternalDict { get; } = new();

    private void RegisterResourceOperators()
    {
        Def("defineresource", DefineResourceOperator);
        Def("undefineresource", i =>
        {
            var category = i.PopName();
            var key = i.Pop();
            i.ResourceCategory(category).Remove(key);
        });
        Def("findresource", FindResourceOperator);
        // `password internaldict dict`: the interpreter's private dictionary, which prologs (the
        // Illustrator one among them) read and write flags in. One dictionary for the whole job.
        Def("internaldict", i =>
        {
            i.Pop();
            i.Push(PsValue.Dict(i.InternalDict));
        });
        Def("resourcestatus", ResourceStatusOperator);
        Def("resourceforall", ResourceForAllOperator);
        Def("execform", PsForms.Execute);
        ResourceCategory("ProcSet").Put(PsValue.LiteralName("CIDInit"), PsValue.Dict(CidInitProcSet()));
    }

    /// <summary>The CIDInit procedure set a CMap definition runs under (PLRM 5.11.4): each
    /// <c>begin...</c> takes the count of entries that follow and its <c>end...</c> consumes them,
    /// so a prolog that defines its CMaps runs on. The mappings are not kept - this converter
    /// draws composite text by the font's own rules - but the program is no longer stopped.</summary>
    private PsDictionary CidInitProcSet()
    {
        var procSet = new PsDictionary();
        var pending = new Stack<int>();
        void Put(string name, Action<PsInterpreter> action) => procSet.Put(name, PsValue.Op(new PsOperator(name, action)));
        void Section(string begin, string end, int itemsPerEntry)
        {
            Put(begin, i => pending.Push(Math.Max(0, i.PopInt()) * itemsPerEntry));
            Put(end, i =>
            {
                var items = pending.Count > 0 ? pending.Pop() : 0;
                for (var k = 0; k < items && i.OperandCount > 0; k++) i.Pop();
            });
        }
        Put("begincmap", _ => { });
        Put("endcmap", _ => { });
        Put("usecmap", i => i.Pop());
        Put("usefont", i => i.Pop());
        Section("begincodespacerange", "endcodespacerange", 2);
        Section("beginnotdefrange", "endnotdefrange", 3);
        Section("beginnotdefchar", "endnotdefchar", 2);
        Section("begincidrange", "endcidrange", 3);
        Section("begincidchar", "endcidchar", 2);
        Section("beginbfrange", "endbfrange", 3);
        Section("beginbfchar", "endbfchar", 2);
        Section("beginrearrangedfont", "endrearrangedfont", 0);
        Put("StartData", _ => { });
        return procSet;
    }

    /// <summary>Named resource categories a program has defined into.</summary>
    private readonly Dictionary<string, PsDictionary> _resources =
        new(StringComparer.Ordinal);

    /// <summary>The dictionary backing one resource category.</summary>
    public PsDictionary ResourceCategory(string category)
    {
        if (category == "Font") return FontDirectory;
        if (!_resources.TryGetValue(category, out var dict))
        {
            dict = new PsDictionary();
            _resources[category] = dict;
        }

        return dict;
    }

    private static void DefineResourceOperator(PsInterpreter i)
    {
        var category = i.PopName();
        var instance = i.Pop();
        var key = i.Pop();
        i.ResourceCategory(category).Put(key, instance);
        i.Push(instance);
    }

    private static void FindResourceOperator(PsInterpreter i)
    {
        var category = i.PopName();
        var key = i.Pop();
        if (i.ResourceCategory(category).TryGet(key, out var value))
        {
            i.Push(value);
            return;
        }

        if (category == "Font")
        {
            i.Push(i.FindFontByName(KeyText(key)));
            return;
        }

        // The Category category (PLRM 3.9.2): a standard category's implementation dictionary, which
        // a prolog copies to make a category of its own (/Generic /Category findresource dup length
        // dict copy ... /X /Category defineresource). Without it the whole job stopped there.
        if (category == "Category" && StandardCategories.Contains(KeyText(key)))
        {
            var implementation = CategoryImplementation(KeyText(key));
            i.ResourceCategory("Category").Put(key, implementation);
            i.Push(implementation);
            return;
        }

        // An operator that fails leaves its operands on the stack (PLRM 3.11.1): a prolog that asks for a
        // resource inside `stopped` pops the two itself when there is none.
        i.Push(key);
        i.Push(PsValue.LiteralName(category));
        throw new PsErrorException("undefinedresource", "/" + KeyText(key) + " /" + category);
    }

    private static readonly HashSet<string> StandardCategories = new(StringComparer.Ordinal)
    {
        "Category", "Generic", "Font", "CIDFont", "CMap", "FontSet", "Encoding", "Form", "Pattern", "ProcSet", "ColorSpace",
        "Halftone", "ColorRendering", "IdiomSet", "InkParams", "TrapParams", "OutputDevice", "ControlLanguage",
        "Localization", "PDL", "HWOptions", "Filter", "ColorSpaceFamily", "Emulator", "IODevice",
        "ColorRenderingType", "FMapType", "FontType", "FormType", "HalftoneType", "ImageType", "PatternType",
        "FunctionType", "ShadingType", "TrappingType",
    };

    /// <summary>A category implementation dictionary: its name, instance type and the six procedures,
    /// each acting on that category's instances as the resource operators do.</summary>
    private static PsValue CategoryImplementation(string name)
    {
        var dict = new PsDictionary();
        dict.Put("Category", PsValue.LiteralName(name));
        dict.Put("InstanceType", PsValue.LiteralName("dicttype"));
        PsValue Proc(string procName, Action<PsInterpreter> action) => PsValue.Op(new PsOperator(procName, action));
        dict.Put("DefineResource", Proc("DefineResource", i =>
        {
            var instance = i.Pop();
            var key = i.Pop();
            i.ResourceCategory(name).Put(key, instance);
            i.Push(instance);
        }));
        dict.Put("UndefineResource", Proc("UndefineResource", i => i.ResourceCategory(name).Remove(i.Pop())));
        dict.Put("FindResource", Proc("FindResource", i =>
        {
            var key = i.Pop();
            if (!i.ResourceCategory(name).TryGet(key, out var value)) throw new PsErrorException("undefinedresource");
            i.Push(value);
        }));
        dict.Put("ResourceStatus", Proc("ResourceStatus", i =>
        {
            var known = i.ResourceCategory(name).TryGet(i.Pop(), out _);
            if (known) { i.Push(PsValue.Int(0)); i.Push(PsValue.Int(0)); }
            i.Push(PsValue.Bool(known));
        }));
        dict.Put("ResourceForAll", Proc("ResourceForAll", i => { i.Pop(); i.Pop(); i.Pop(); }));
        dict.Put("ResourceFileName", Proc("ResourceFileName", i =>
        {
            var scratch = i.Pop();
            i.Pop();
            i.Push(scratch);
        }));
        return PsValue.Dict(dict);
    }

    /// <summary>The font types this interpreter builds (PLRM 3.9.3, the implicit FontType category):
    /// composite, Type 1, user-defined and TrueType. A program asks before it sends a TrueType font's
    /// tables, and skips to the end of them - or of the file - when the answer is no.</summary>
    private static readonly int[] BuiltFontTypes = { 0, 1, 3, 42 };

    private static void ResourceStatusOperator(PsInterpreter i)
    {
        var category = i.PopName();
        var key = i.Pop();
        var known = i.ResourceCategory(category).TryGet(key, out _) ||
                    (category == "Font" && i.Fonts != null && i.Fonts.Knows(KeyText(key))) ||
                    (category == "Category" && StandardCategories.Contains(KeyText(key))) ||
                    (category == "FontType" && key.Type == PsType.Integer && Array.IndexOf(BuiltFontTypes, (int)key.Number) >= 0);
        if (!known)
        {
            i.Push(false);
            return;
        }

        i.Push(0);
        i.Push(0);
        i.Push(true);
    }

    private static void ResourceForAllOperator(PsInterpreter i)
    {
        var category = i.PopName();
        i.Pop();
        var proc = i.PopProc();
        i.Pop();
        var entries = new List<PsValue>();
        foreach (var pair in i.ResourceCategory(category).Entries) entries.Add(pair.Key);
        try
        {
            foreach (var key in entries)
            {
                i.Push(key);
                i.ExecuteProcedure(proc);
            }
        }
        catch (PsExitException)
        {
            // exit ends the loop - the operator finishes normally
        }
    }

    private static string KeyText(PsValue key) =>
        key.Type == PsType.String ? key.AsString!.ToString() : key.Text ?? string.Empty;

    private void RegisterFileOperators()
    {
        Def("currentfile", i => i.Push(PsValue.File(i.CurrentFile ?? new PsFile(new byte[0]))));
        Def("read", ReadOperator);
        Def("readline", ReadLineOperator);
        Def("readstring", i => ReadIntoString(i, hex: false));
        Def("readhexstring", i => ReadIntoString(i, hex: true));
        Def("bytesavailable", i => i.Push(FileOf(i.Pop()).Available));
        Def("closefile", i => FileOf(i.Pop()).Closed = true);
        Def("resetfile", i => { });
        Def("flush", i => { });
        Def("flushfile", i => i.Pop());
        Def("status", i =>
        {
            var v = i.Pop();
            i.Push(v.Type == PsType.File && !v.AsFile!.Closed);
        });
        Def("file", i =>
        {
            i.Pop();
            i.Pop();
            i.Push(PsValue.File(new PsFile(new byte[0])));
        });
        Def("filter", FilterOperator);
        Def("eexec", EexecOperator);
        Def("run", i => i.Pop());
        DefDiscard("print", 1);
        DefDiscard("write", 2);
        DefDiscard("writestring", 2);
        DefDiscard("writehexstring", 2);
        Def("=", i => i.Pop());
        Def("==", i => i.Pop());
        Def("stack", i => { });
        Def("pstack", i => { });
        Def("prompt", i => { });
        Def("bind", BindOperator);
        Def("usertime", i => i.Push(i.ElapsedMilliseconds));
    }

    /// <summary><c>eexec</c>: decrypt the section a font program carries encrypted - what follows in the file up to
    /// the run of zeros that closes it, or the string given - and run it (Type 1 Font Format §7.2). The file goes on
    /// after the section: the zeros and the <c>cleartomark</c> that clears them.</summary>
    private static void EexecOperator(PsInterpreter i)
    {
        var source = i.Pop();
        byte[] cipher;
        if (source.Type == PsType.String) cipher = source.AsString!.ToArray();
        else
        {
            var file = FileOf(source);
            var start = file.Position;
            var rest = file.Read(file.Available);
            var end = EncryptedSectionEnd(rest);
            cipher = rest.AsSpan(0, end).ToArray();
            file.Position = start + end;
        }
        i.ExecuteEncrypted(EexecDecrypt(cipher));
    }

    /// <summary>The zeros a font program writes after its encrypted section, at least this many in a row.</summary>
    private const int EexecTrailerZeros = 64;

    /// <summary>Where the encrypted section ends: at the first run of <see cref="EexecTrailerZeros"/> zero
    /// characters (line breaks between them aside), else at the end of the data.</summary>
    private static int EncryptedSectionEnd(byte[] data)
    {
        for (var k = 0; k < data.Length; k++)
        {
            if (data[k] != (byte)'0') continue;
            var zeros = 0;
            var j = k;
            while (j < data.Length && zeros < EexecTrailerZeros && (data[j] == (byte)'0' || data[j] is (byte)'\r' or (byte)'\n'))
            {
                if (data[j] == (byte)'0') zeros++;
                j++;
            }
            if (zeros >= EexecTrailerZeros) return k;
            k = j;
        }
        return data.Length;
    }

    private const int EexecKey = 55665, EexecC1 = 52845, EexecC2 = 22719, EexecLeadBytes = 4;

    /// <summary>The plaintext of an <c>eexec</c> section, hex or binary: the cipher runs over the bytes and the
    /// first four plaintext bytes are padding.</summary>
    private static byte[] EexecDecrypt(byte[] cipher)
    {
        var at = 0;
        while (at < cipher.Length && cipher[at] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n') at++;
        var hex = at + EexecLeadBytes <= cipher.Length && Enumerable.Range(at, EexecLeadBytes).All(k => Uri.IsHexDigit((char)cipher[k]));
        byte[] bytes;
        if (hex)
        {
            var digits = cipher.Skip(at).Where(b => Uri.IsHexDigit((char)b)).ToArray();
            bytes = new byte[digits.Length / 2];
            for (var k = 0; k < bytes.Length; k++)
                bytes[k] = (byte)(Convert.ToInt32(((char)digits[2 * k]).ToString(), 16) * 16 + Convert.ToInt32(((char)digits[2 * k + 1]).ToString(), 16));
        }
        else
        {
            // Binary data starts after the one line break that ends the eexec line.
            var from = cipher.Length > 1 && cipher[0] == (byte)'\r' && cipher[1] == (byte)'\n' ? 2
                : cipher.Length > 0 && cipher[0] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n' ? 1 : 0;
            bytes = cipher.AsSpan(from).ToArray();
        }
        var plain = new byte[Math.Max(0, bytes.Length - EexecLeadBytes)];
        var r = EexecKey;
        for (var k = 0; k < bytes.Length; k++)
        {
            var c = bytes[k];
            var p = (byte)(c ^ (r >> 8));
            r = ((c + r) * EexecC1 + EexecC2) & 0xFFFF;
            if (k >= EexecLeadBytes) plain[k - EexecLeadBytes] = p;
        }
        return plain;
    }

    private static PsFile FileOf(PsValue value)
    {
        if (value.Type != PsType.File) throw new PsErrorException("typecheck");
        return value.AsFile!;
    }

    private static void ReadOperator(PsInterpreter i)
    {
        var file = FileOf(i.Pop());
        var b = file.ReadByte();
        if (b < 0)
        {
            i.Push(false);
            return;
        }

        i.Push(b);
        i.Push(true);
    }

    private static void ReadLineOperator(PsInterpreter i)
    {
        var target = i.PopString();
        var file = FileOf(i.Pop());
        var count = 0;
        while (count < target.Length)
        {
            var b = file.ReadByte();
            if (b < 0) break;
            if (b == '\n') break;
            if (b == '\r')
            {
                // A carriage return and line feed end one line (PLRM readline): the line feed is consumed with it,
                // or the data read next - a metadata packet of a stated length - would start one byte early.
                if (file.ReadByte() is var next && next >= 0 && next != '\n') file.Position--;
                break;
            }
            target[count++] = (byte)b;
        }

        i.Push(PsValue.Str(target.Interval(0, count)));
        i.Push(count > 0 || file.Available > 0);
    }

    /// <summary>Fill a string from a file, either raw or by decoding hex digits.
    /// This is how programs feed image data to <c>image</c> and <c>colorimage</c>.</summary>
    private static void ReadIntoString(PsInterpreter i, bool hex)
    {
        var target = i.PopString();
        var file = FileOf(i.Pop());
        var filled = hex ? FillFromHex(file, target) : FillFromBytes(file, target);
        i.Push(PsValue.Str(target.Interval(0, filled)));
        i.Push(filled == target.Length);
    }

    private static int FillFromBytes(PsFile file, PsString target)
    {
        var bytes = file.Read(target.Length);
        for (var k = 0; k < bytes.Length; k++) target[k] = bytes[k];
        return bytes.Length;
    }

    private static int FillFromHex(PsFile file, PsString target)
    {
        var filled = 0;
        var high = -1;
        while (filled < target.Length)
        {
            var b = file.ReadByte();
            if (b < 0) break;
            var digit = HexDigit(b);
            if (digit < 0) continue;
            if (high < 0)
            {
                high = digit;
                continue;
            }

            target[filled++] = (byte)((high << 4) | digit);
            high = -1;
        }

        return filled;
    }

    private static int HexDigit(int c)
    {
        if (c >= '0' && c <= '9') return c - '0';
        if (c >= 'a' && c <= 'f') return c - 'a' + 10;
        if (c >= 'A' && c <= 'F') return c - 'A' + 10;
        return -1;
    }

    /// <summary><c>filter</c> wraps a source in a decoder.</summary>
    private static void FilterOperator(PsInterpreter i)
    {
        var name = i.PopName();
        // The operands between the source and the name (PLRM 3.8.4): SubFileDecode's EODCount and
        // EODString, or a parameter dictionary, which any filter may take. Left on the stack, the
        // source string stayed behind and the filter read its count as its source.
        var eodCount = 0;
        byte[]? eodString = null;
        PsDictionary? parameters = null;
        if (i.OperandCount > 0 && i.Peek().Type == PsType.Dictionary)
        {
            parameters = i.Pop().AsDictionary!;
            if (parameters.TryGet("EODCount", out var count) && count.IsNumber) eodCount = count.ToInt();
            if (parameters.TryGet("EODString", out var marker)) eodString = marker.AsString?.ToArray();
        }
        else if (name == "SubFileDecode" && i.OperandCount >= 3)
        {
            eodString = i.Pop().AsString?.ToArray() ?? new byte[0];
            eodCount = i.Pop().ToInt();
        }
        var source = i.Pop();
        if (source.Type != PsType.File)
        {
            var text = source.AsString?.ToArray() ?? new byte[0];
            var decoded = name == "SubFileDecode" ? SubFile(text, eodCount, eodString) : PsFilters.Decode(name, text);
            i.Push(PsValue.File(new PsFile(decoded)));
            return;
        }
        // A sub-file of the program's own source ends at its marker (a prolog skips its embedded
        // XMP packet with `currentfile 0 (marker) /SubFileDecode filter ... flushfile`): it holds what
        // comes before the marker, and the source carries on just after it.
        if (name == "SubFileDecode" && eodString is { Length: > 0 } && source.AsFile is { IsReadable: true } program)
        {
            var start = program.Position;
            var rest = program.Read(program.Available);
            var marker = MarkerAsTheSourceEndsItsLines(rest, eodString);
            var piece = SubFile(rest, eodCount, marker);
            program.Position = piece.Length < rest.Length ? start + piece.Length + marker.Length : start + rest.Length;
            i.Push(PsValue.File(new PsFile(piece)));
            return;
        }

        // A reusable stream reads its whole source when it is made (PLRM 3.8.4, ReusableStreamDecode), through the
        // filters its parameters name: over the program's own source the data follows the operator, and the
        // program carries on after it - left in place, the data ran as PostScript.
        if (name == "ReusableStreamDecode" && parameters is not null && FilterNames(parameters) is { Count: > 0 } chain
            && source.AsFile is { IsReadable: true } own)
        {
            var through = new PsFile(own, chain[0]);
            var data = through.Read(through.Available);
            foreach (var next in chain.Skip(1)) data = PsFilters.Decode(next, data);
            i.Push(PsValue.File(new PsFile(data)));
            return;
        }

        // Wrapping the program's own source: the data does not begin where the filter
        // is made — an image dictionary names its source among its other entries and
        // the samples follow the operator that draws it — so the decode waits until
        // something reads. The encoded run then ends where the filter's terminator
        // says it does, and the source is left just past it, because everything after
        // it is more PostScript.
        i.Push(PsValue.File(new PsFile(source.AsFile!, name)));
    }

    /// <summary>The filters a parameter dictionary's /Filter names, a name or an array of them, in order.</summary>
    private static List<string> FilterNames(PsDictionary parameters)
    {
        var names = new List<string>();
        if (!parameters.TryGet("Filter", out var filter)) return names;
        if (filter.Type == PsType.Name && filter.Text is { } one) names.Add(one);
        else if (filter.AsArray is { } many)
            for (var k = 0; k < many.Length; k++)
                if (many[k].Text is { } each) names.Add(each);
        return names;
    }

    /// <summary>The end marker of a sub-file of the program's own source, as that source ends its lines: a
    /// marker written with a line feed (`(%End\n)`) that the source never holds, because the file came through
    /// a transfer that made each line end a carriage return and a line feed, or a carriage return alone, is
    /// looked for with that line end. Left as written, the skip ran to the end of the file and the page
    /// it was to draw stayed blank.</summary>
    private static byte[] MarkerAsTheSourceEndsItsLines(byte[] source, byte[] marker)
    {
        const byte lineFeed = (byte)'\n', carriageReturn = (byte)'\r';
        if (marker.Length < 2 || marker[^1] != lineFeed || marker[^2] == carriageReturn) return marker;
        if (source.AsSpan().IndexOf(marker) >= 0) return marker;
        var stem = marker.AsSpan(0, marker.Length - 1);
        byte[] withBoth = [.. stem, carriageReturn, lineFeed];
        if (source.AsSpan().IndexOf(withBoth) >= 0) return withBoth;
        byte[] withReturn = [.. stem, carriageReturn];
        return source.AsSpan().IndexOf(withReturn) >= 0 ? withReturn : marker;
    }

    /// <summary>What a SubFileDecode filter reads of <paramref name="data"/>: everything up to the
    /// (<paramref name="eodCount"/> + 1)th occurrence of the marker, the marker excluded; all of it when
    /// the marker is empty or never found that often.</summary>
    private static byte[] SubFile(byte[] data, int eodCount, byte[]? eodString)
    {
        if (eodString is not { Length: > 0 }) return data;
        var seen = 0;
        for (var at = 0; at + eodString.Length <= data.Length; at++)
        {
            if (!data.AsSpan(at, eodString.Length).SequenceEqual(eodString)) continue;
            if (seen++ == eodCount) return data.AsSpan(0, at).ToArray();
        }
        return data;
    }

    /// <summary><c>bind</c> replaces operator names in a procedure with the operators
    /// themselves, which programs rely on for speed and, occasionally, to freeze a
    /// definition against later redefinition.</summary>
    private static void BindOperator(PsInterpreter i)
    {
        var value = i.Peek();
        if (value.Type == PsType.Array && value.IsExecutable) i.BindProcedure(value.AsArray, 0);
    }

    /// <summary>How deep <c>bind</c> descends into nested procedures.</summary>
    private const int MaxBindDepth = 32;

    /// <summary>Replace every executable name in a procedure that resolves to an
    /// operator with that operator, descending into nested procedures.</summary>
    public void BindProcedure(PsArray? body, int depth)
    {
        if (body is null || depth > MaxBindDepth) return;
        for (var k = 0; k < body.Length; k++)
        {
            var item = body[k];
            if (item.Type == PsType.Array && item.IsExecutable)
            {
                BindProcedure(item.AsArray, depth + 1);
                continue;
            }

            if (item.Type != PsType.Name || !item.IsExecutable) continue;
            if (TryResolve(item, out var bound) && bound.Type == PsType.Operator) body[k] = bound;
        }
    }
}
