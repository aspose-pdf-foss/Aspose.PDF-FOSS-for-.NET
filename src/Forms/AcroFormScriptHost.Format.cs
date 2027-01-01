using Aspose.Pdf.Core;
using Aspose.Pdf.Scripting;

namespace Aspose.Pdf.Forms;

// The AF built-ins a field's format action calls (the viewer's field-properties formats). Each reads the
// event's value and, when the value reads as its kind, sets the formatted text; a value it cannot read is
// left as it is. The keystroke built-ins check typing, which no conversion does: they accept everything.
internal sealed partial class AcroFormScriptHost
{
    private static readonly string[] KeystrokeFunctions =
    {
        "AFNumber_Keystroke", "AFPercent_Keystroke", "AFDate_Keystroke", "AFDate_KeystrokeEx", "AFTime_Keystroke",
        "AFTime_KeystrokeEx", "AFSpecial_Keystroke", "AFSpecial_KeystrokeEx",
    };

    private void InstallFormatFunctions()
    {
        var g = _engine.Global;
        _engine.Method(g, "AFNumber_Format", 6, (_, a) => SetFormatted(raw => FieldFormatScript.TryFormatNumber(
            Int(a, 0), Int(a, 1), Int(a, 2), a.Length > 4 ? _engine.ToString(a[4]) : string.Empty, JsEngine.ToBoolean(JsEngine.Arg(a, 5)), raw)));
        _engine.Method(g, "AFPercent_Format", 2, (_, a) => SetFormatted(raw => FieldFormatScript.TryFormatPercent(Int(a, 0), Int(a, 1), raw)));
        _engine.Method(g, "AFDate_FormatEx", 1, (_, a) => SetFormatted(raw => FieldFormatScript.TryFormatDate(_engine.ToString(JsEngine.Arg(a, 0)), raw)));
        _engine.Method(g, "AFTime_FormatEx", 1, (_, a) => SetFormatted(raw => FieldFormatScript.TryFormatDate(_engine.ToString(JsEngine.Arg(a, 0)), raw)));
        _engine.Method(g, "AFDate_Format", 1, (_, a) => SetFormatted(raw => FieldFormatScript.TryFormatDate(FieldFormatScript.BuiltInDatePattern(Int(a, 0)), raw)));
        _engine.Method(g, "AFTime_Format", 1, (_, a) => SetFormatted(raw => FieldFormatScript.TryFormatDate(FieldFormatScript.BuiltInTimePattern(Int(a, 0)), raw)));
        foreach (var name in KeystrokeFunctions) _engine.Method(g, name, 1, (_, _) => JsUndefined.Value);
    }

    private int Int(object?[] args, int index) => (int)_engine.ToInteger(JsEngine.Arg(args, index));

    /// <summary>A built-in format of the running script could not read the value it was given.</summary>
    private bool _formatRejected;

    /// <summary>Whether the field's format script accepts a value: false when one of the viewer's built-in formats it
    /// calls cannot read the value as its kind (text that is no date under a date format). A script that does not run
    /// to its end, or formats with no built-in, accepts any value.</summary>
    public bool Accepts(PdfDictionary fieldDict, string fieldName, string script, string rawValue)
    {
        lock (_gate)
        {
            _formatRejected = false;
            var ran = Run("Format", fieldDict, fieldName, script, rawValue) is not null;
            return !(ran && _formatRejected);
        }
    }

    /// <summary>Formats the event's value; an empty value, or one the format cannot read, stays as it is.</summary>
    private object? SetFormatted(Func<string, string?> format)
    {
        if (_engine.Global.Get("event") is not JsObject evt) return JsUndefined.Value;
        var raw = _engine.ToString(evt.Get("value"));
        if (raw.Length == 0) return JsUndefined.Value;
        if (format(raw) is { } formatted) evt.Set("value", formatted);
        else _formatRejected = true;
        return JsUndefined.Value;
    }
}
