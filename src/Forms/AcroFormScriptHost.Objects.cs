using System.Globalization;
using System.Text;
using Aspose.Pdf.Annotations.JavascriptExtensions;
using Aspose.Pdf.Core;
using Aspose.Pdf.Scripting;

namespace Aspose.Pdf.Forms;

// The objects of a form's JavaScript world: the document, the viewer's app, console, global and util,
// and the AF built-ins a field's calculate script calls.
internal sealed partial class AcroFormScriptHost
{
    /// <summary>A name tree deeper than this is a loop in the file, not a tree.</summary>
    private const int MaxNameTreeDepth = 32;

    /// <summary>The field flags that tell the button and choice kinds apart (PDF 32000-1, tables 226 and 230).</summary>
    private const int RadioFlag = 1 << 15;
    private const int PushButtonFlag = 1 << 16;
    private const int ComboFlag = 1 << 17;

    /// <summary>The digits %f prints when the format gives no precision.</summary>
    private const int DefaultPrintfDigits = 6;

    /// <summary>What app.viewerVersion answers: a current full viewer.</summary>
    private const double ViewerVersion = 24;

    private void InstallDocument()
    {
        JsNative getField = (_, a) => FindField(_engine.ToString(JsEngine.Arg(a, 0)));
        _engine.Method(_doc, "getField", 1, getField);
        _engine.Method(_engine.Global, "getField", 1, getField);
        _engine.Method(_doc, "calculateNow", 0, (_, _) => JsUndefined.Value);
        _engine.Method(_doc, "resetForm", 0, (_, _) => JsUndefined.Value);
    }

    private void InstallViewerObjects()
    {
        var app = _engine.NewObject();
        _engine.Method(app, "alert", 1, (_, _) => 1.0);
        _engine.Method(app, "beep", 0, (_, _) => JsUndefined.Value);
        _engine.Method(app, "response", 1, (_, _) => null);
        app.SetOwn("viewerType", "Exchange-Pro");
        app.SetOwn("viewerVariation", "Full");
        app.SetOwn("viewerVersion", ViewerVersion);
        app.SetOwn("platform", "WIN");
        app.SetOwn("language", "ENU");
        _engine.Global.DefineHidden("app", app);
        var console = _engine.NewObject();
        foreach (var name in new[] { "println", "show", "hide", "clear" }) _engine.Method(console, name, 1, (_, _) => JsUndefined.Value);
        _engine.Global.DefineHidden("console", console);
        var global = _engine.NewObject();
        _engine.Method(global, "setPersistent", 2, (_, _) => JsUndefined.Value);
        _engine.Global.DefineHidden("global", global);
        var util = _engine.NewObject();
        _engine.Method(util, "printf", 1, (_, a) => Printf(a));
        _engine.Global.DefineHidden("util", util);
        var display = _engine.NewObject();
        display.SetOwn("visible", (double)DisplayVisible);
        display.SetOwn("hidden", (double)DisplayHidden);
        display.SetOwn("noPrint", (double)DisplayNoPrint);
        display.SetOwn("noView", (double)DisplayNoView);
        _engine.Global.DefineHidden("display", display);
    }

    /// <summary>The viewer's display constants a script shows or hides a field with.</summary>
    private const int DisplayVisible = 0;
    private const int DisplayHidden = 1;
    private const int DisplayNoPrint = 2;
    private const int DisplayNoView = 3;

    /// <summary>The annotation flags field.display reads (PDF 32000-1, table 165).</summary>
    private const int HiddenFlag = 1 << 1;
    private const int PrintFlag = 1 << 2;
    private const int NoViewFlag = 1 << 5;

    /// <summary>field.display: how the field's widget shows, read from its annotation flags.</summary>
    private double FieldDisplay(PdfDictionary dict)
    {
        var flags = _reader.Resolve(dict.Get("F")) is PdfInteger f ? (int)f.Value : 0;
        if ((flags & HiddenFlag) != 0) return DisplayHidden;
        if ((flags & NoViewFlag) != 0) return DisplayNoView;
        return (flags & PrintFlag) != 0 ? DisplayVisible : DisplayNoPrint;
    }

    private void InstallAcroFormFunctions()
    {
        _engine.Method(_engine.Global, "AFMakeNumber", 1, (_, a) => MakeNumber(JsEngine.Arg(a, 0)));
        _engine.Method(_engine.Global, "AFSimple_Calculate", 2, SimpleCalculate);
    }

    /// <summary>AFMakeNumber: a number as it is; text as the number it holds once its currency and grouping
    /// marks are dropped; null for a blank or a text that holds none.</summary>
    private static object? MakeNumber(object? value) => value switch
    {
        double d => d,
        string s => FieldCalculateScript.ParseNumber(s) is { } n ? n : null,
        _ => null,
    };

    /// <summary>AFSimple_Calculate(op, fields): the sum, average, product, minimum or maximum of the numbers the
    /// named fields hold (a blank or a text that is no number skipped) set as the event's value.</summary>
    private object? SimpleCalculate(object? thisValue, object?[] args)
    {
        var op = _engine.ToString(JsEngine.Arg(args, 0)).ToUpperInvariant();
        var names = JsEngine.Arg(args, 1) switch
        {
            JsArray array => array.Items.Select(_engine.ToString),
            var list => _engine.ToString(list).Split(',').Select(n => n.Trim()),
        };
        var values = new List<double>();
        foreach (var field in names.Select(FindField))
        {
            if (field is not null && MakeNumber(field.Get("value")) is double n && !double.IsNaN(n)) values.Add(n);
        }
        double result = values.Count == 0 ? EmptyAggregate(op) : op switch
        {
            "SUM" => values.Sum(),
            "AVG" => values.Average(),
            "PRD" => values.Aggregate(1.0, (a, b) => a * b),
            "MIN" => values.Min(),
            "MAX" => values.Max(),
            _ => 0,
        };
        if (_engine.Global.Get("event") is JsObject evt) evt.Set("value", result);
        return JsUndefined.Value;
    }

    /// <summary>The aggregate of no numbers: the product is 1, as the viewer's built-in leaves it; the rest 0.</summary>
    private static double EmptyAggregate(string op) => op == "PRD" ? 1 : 0;

    /// <summary>field.type from /FT (inherited from the parent) and the kind flags.</summary>
    private string FieldType(PdfDictionary dict)
    {
        string? ft = null;
        int flags = 0;
        var visited = new HashSet<PdfDictionary>();
        for (var d = dict; d is not null && visited.Add(d); d = _reader.ResolveDict(d.Get("Parent")))
        {
            ft ??= (_reader.Resolve(d.Get("FT")) as PdfName)?.Value;
            if (flags == 0 && _reader.Resolve(d.Get("Ff")) is PdfInteger ff) flags = (int)ff.Value;
        }
        return ft switch
        {
            "Tx" => "text",
            "Btn" when (flags & PushButtonFlag) != 0 => "button",
            "Btn" when (flags & RadioFlag) != 0 => "radiobutton",
            "Btn" => "checkbox",
            "Ch" => (flags & ComboFlag) != 0 ? "combobox" : "listbox",
            "Sig" => "signature",
            _ => "text",
        };
    }

    /// <summary>The document-level scripts (the catalog's JavaScript name tree), run once in name order as a
    /// viewer runs them on open: the functions they define are what many field scripts call. One that fails is skipped.</summary>
    private void RunDocumentScripts()
    {
        var names = _reader.ResolveDict(_reader.Catalog?.Get("Names"));
        var tree = names is null ? null : _reader.ResolveDict(names.Get("JavaScript"));
        if (tree is null) return;
        var scripts = new List<string>();
        CollectScripts(tree, scripts, 0);
        foreach (var script in scripts)
        {
            if (Program(script) is not { } program) continue;
            try { _engine.Execute(program, _doc); }
            catch (Exception e) when (e is JsThrowException or JsLimitExceededException) { /* the viewer goes on with the next script */ }
        }
    }

    private void CollectScripts(PdfDictionary node, List<string> scripts, int depth)
    {
        if (depth > MaxNameTreeDepth) return;
        if (_reader.Resolve(node.Get("Names")) is PdfArray leaf)
        {
            for (int i = 1; i < leaf.Count; i += 2)
            {
                if (ScriptOf(_reader.ResolveDict(leaf[i])) is { } script) scripts.Add(script);
            }
        }
        if (_reader.Resolve(node.Get("Kids")) is not PdfArray kids) return;
        foreach (var kid in kids)
        {
            if (_reader.ResolveDict(kid) is { } child) CollectScripts(child, scripts, depth + 1);
        }
    }

    private string? ScriptOf(PdfDictionary? action) => action is null ? null : _reader.Resolve(action.Get("JS")) switch
    {
        PdfString s => s.ToText(),
        PdfStream stream => Compat.Latin1.GetString(_reader.DecodeStream(stream)),
        _ => null,
    };

    /// <summary>util.printf: %d, %f, %s and %x with the viewer's ",N" separator style (0 "1,234.56", 1 "1234.56",
    /// 2 "1.234,56", 3 "1234,56", 4 "1'234.56"), a width and a precision; %% is a percent sign.</summary>
    private string Printf(object?[] args)
    {
        var format = _engine.ToString(JsEngine.Arg(args, 0));
        var sb = new StringBuilder();
        int next = 1, i = 0;
        while (i < format.Length)
        {
            if (format[i] != '%' || i + 1 >= format.Length)
            {
                sb.Append(format[i++]);
                continue;
            }
            if (format[i + 1] == '%')
            {
                sb.Append('%');
                i += 2;
                continue;
            }
            i = PrintfDirective(format, i + 1, JsEngine.Arg(args, next++), sb);
        }
        return sb.ToString();
    }

    /// <summary>One %-directive from <paramref name="i"/> (after the percent sign); returns the index after it.</summary>
    private int PrintfDirective(string format, int i, object? arg, StringBuilder sb)
    {
        int sepStyle = 1;
        if (i + 1 < format.Length && format[i] == ',' && char.IsDigit(format[i + 1]))
        {
            sepStyle = format[i + 1] - '0';
            i += 2;
        }
        bool plus = false, zeroPad = false;
        while (i < format.Length && format[i] is '+' or ' ' or '0' or '#')
        {
            plus |= format[i] == '+';
            zeroPad |= format[i] == '0';
            i++;
        }
        int width = ReadInt(format, ref i);
        int precision = -1;
        if (i < format.Length && format[i] == '.')
        {
            i++;
            precision = ReadInt(format, ref i);
        }
        char conversion = i < format.Length ? format[i++] : 's';
        var text = PrintfValue(conversion, arg, sepStyle, precision, plus);
        char pad = zeroPad && conversion is 'd' or 'f' ? '0' : ' ';
        sb.Append(text.Length < width ? text.PadLeft(width, pad) : text);
        return i;
    }

    private static int ReadInt(string s, ref int i)
    {
        int value = 0;
        while (i < s.Length && char.IsDigit(s[i])) value = value * 10 + (s[i++] - '0');
        return value;
    }

    private string PrintfValue(char conversion, object? arg, int sepStyle, int precision, bool plus)
    {
        switch (conversion)
        {
            case 'd' or 'f':
                var n = _engine.ToNumber(arg);
                if (!JsEngine.IsFiniteNumber(n)) return JsEngine.NumberToString(n);
                int digits = precision < 0 ? DefaultPrintfDigits : precision;
                if (conversion == 'd') digits = 0;
                var body = FieldNumberCurrencyFormatter.FormatAbsNumber(Math.Abs(conversion == 'd' ? Math.Truncate(n) : n), digits, sepStyle);
                if (n < 0) return "-" + body;
                return plus ? "+" + body : body;
            case 'x':
                return ((long)_engine.ToNumber(arg)).ToString("x", CultureInfo.InvariantCulture);
            default:
                var s = _engine.ToString(arg);
                return precision >= 0 && precision < s.Length ? s.Substring(0, precision) : s;
        }
    }
}
