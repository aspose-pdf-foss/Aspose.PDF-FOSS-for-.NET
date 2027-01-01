using System.Runtime.CompilerServices;
using Aspose.Pdf.Core;
using Aspose.Pdf.IO;
using Aspose.Pdf.Scripting;

namespace Aspose.Pdf.Forms;

/// <summary>The JavaScript world of one document's form: the objects an Acrobat field script reads
/// (the document as <c>this</c> with its getField, <c>event</c>, the AF built-ins the viewer's form
/// properties write, <c>util</c>, <c>app</c>, <c>console</c>, <c>global</c>) over the engine. One host
/// per document; its document-level scripts run once when it is made, as a viewer runs them on open.</summary>
internal sealed partial class AcroFormScriptHost
{
    /// <summary>A field script is a few lines: a run longer than this is a loop that never ends.</summary>
    private const long MaxScriptSteps = 1_000_000;

    private static readonly ConditionalWeakTable<PdfReader, AcroFormScriptHost> Hosts = new();

    private readonly PdfReader _reader;
    private readonly JsEngine _engine;
    private readonly JsObject _doc;
    private readonly Dictionary<string, JsFunctionBody?> _programs = new(StringComparer.Ordinal);
    private readonly HashSet<string> _calculating = new(StringComparer.Ordinal);
    private readonly object _gate = new();

    /// <summary>A field a running script asked for is not in the form.</summary>
    private bool _sourceMissing;

    private bool _documentScriptsRun;

    private AcroFormScriptHost(PdfReader reader)
    {
        _reader = reader;
        _engine = new JsEngine(new JsLimits { MaxSteps = MaxScriptSteps });
        _doc = _engine.NewObject();
        InstallDocument();
        InstallViewerObjects();
        InstallAcroFormFunctions();
        InstallFormatFunctions();
    }

    /// <summary>The document's host; its document-level scripts run on first use, once the host is registered,
    /// so a script that reads a calculated field reaches this same host.</summary>
    public static AcroFormScriptHost For(PdfReader reader)
    {
        var host = Hosts.GetValue(reader, r => new AcroFormScriptHost(r));
        lock (host._gate)
        {
            if (!host._documentScriptsRun)
            {
                host._documentScriptsRun = true;
                host.RunDocumentScripts();
            }
        }
        return host;
    }

    /// <summary>Runs a field's calculate script and returns the text its event.value ends as: null when the
    /// script does not run to its end, sets no value, sets one that is not a finite number or text, or read a
    /// field the form no longer holds while this field still holds a value of its own.</summary>
    public string? Calculate(PdfDictionary fieldDict, string fieldName, string script)
    {
        lock (_gate)
        {
            // The event starts from the value the field holds; while its script runs the field reads as that value.
            var start = ScriptValue(RawText(fieldDict) ?? string.Empty);
            if (Run("Calculate", fieldDict, fieldName, script, start) is not { } evt) return null;
            if (!evt.ValueSet || (evt.SourceMissing && !string.IsNullOrEmpty(RawText(fieldDict)))) return null;
            return ResultText(evt.Get("value"));
        }
    }

    /// <summary>Runs a field's format script on the value it holds and returns the text the field shows:
    /// what its event.value ends as; null when the script does not run to its end or changes nothing.</summary>
    public string? Format(PdfDictionary fieldDict, string fieldName, string script, string rawValue)
    {
        lock (_gate)
        {
            if (Run("Format", fieldDict, fieldName, script, rawValue) is not { ValueSet: true } evt) return null;
            return evt.Get("value") switch
            {
                string s => s,
                null or JsUndefined => string.Empty,
                var other => _engine.ToString(other),
            };
        }
    }

    /// <summary>One run of a field's script for an event; null when the script does not parse, throws or runs past its limits.</summary>
    private FieldEvent? Run(string eventName, PdfDictionary fieldDict, string fieldName, string script, object start)
    {
        if (Program(script) is not { } program) return null;
        var evt = new FieldEvent(_engine, eventName, FieldObject(fieldName, fieldDict), start);
        bool own = _calculating.Add(fieldName);
        var outerEvent = _engine.Global.Get("event");
        var outerMissing = _sourceMissing;
        _sourceMissing = false;
        _engine.Global.Set("event", evt);
        try
        {
            _engine.Execute(program, _doc);
            return evt;
        }
        catch (Exception e) when (e is JsThrowException or JsLimitExceededException)
        {
            return null;
        }
        finally
        {
            _engine.Global.Set("event", outerEvent);
            if (own) _calculating.Remove(fieldName);
            evt.SourceMissing = _sourceMissing;
            _sourceMissing = outerMissing;
        }
    }

    /// <summary>The parsed script, once per distinct text; null for one the parser does not read.</summary>
    private JsFunctionBody? Program(string script)
    {
        if (_programs.TryGetValue(script, out var program)) return program;
        try { program = _engine.Parse(script); }
        catch (JsSyntaxException) { program = null; }
        _programs[script] = program;
        return program;
    }

    /// <summary>The text a script's value puts in a field: a number as a calculated field reports it, text as it is.</summary>
    private string? ResultText(object? value) => value switch
    {
        double d => JsEngine.IsFiniteNumber(d) ? FieldCalculateScript.FormatNumber(d) : null,
        string s => s,
        null or JsUndefined => string.Empty,
        _ => _engine.ToString(value),
    };

    // ---- fields ----

    private string? RawText(PdfDictionary dict) => FieldCalculateScript.ReadRawValue(dict, _reader);

    /// <summary>A field's text as a script reads it: a calculated field's computed text (each field
    /// computed once along a chain, so a cycle ends), else the value it holds; empty when it holds none.</summary>
    private string FieldText(string name, PdfDictionary dict)
    {
        if (_calculating.Add(name))
        {
            try
            {
                if (FieldCalculateScript.ComputeValue(dict, _reader) is { } computed) return computed;
            }
            finally { _calculating.Remove(name); }
        }
        return RawText(dict) ?? string.Empty;
    }

    /// <summary>field.value: a number when the text reads as one, as the viewer hands it to scripts, else the text.</summary>
    private object FieldValue(string name, PdfDictionary dict) => ScriptValue(FieldText(name, dict));

    private static object ScriptValue(string text)
    {
        var trimmed = text.Trim();
        if (trimmed.Length == 0 || trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) return text;
        var number = JsEngine.StringToNumber(trimmed);
        return JsEngine.IsFiniteNumber(number) ? number : text;
    }

    private JsObject? FindField(string name)
    {
        var dict = FieldCalculateScript.FindFieldByName(_reader, name);
        if (dict is null)
        {
            _sourceMissing = true;
            return null;
        }
        return FieldObject(name, dict);
    }

    private JsObject FieldObject(string name, PdfDictionary dict) => new FieldHostObject(this, _engine.ObjectPrototype, name, dict);

    /// <summary>A form field as a script sees it: its name, type, value and text, read live from the document.</summary>
    private sealed class FieldHostObject : JsObject
    {
        private readonly AcroFormScriptHost _host;
        private readonly string _name;
        private readonly PdfDictionary _dict;

        public FieldHostObject(AcroFormScriptHost host, JsObject prototype, string name, PdfDictionary dict) : base(prototype)
        {
            _host = host;
            _name = name;
            _dict = dict;
        }

        public override string ClassName => "Field";

        public override bool TryGetOwn(string key, out object? value)
        {
            switch (key)
            {
                case "value": value = _host.FieldValue(_name, _dict); return true;
                case "valueAsString": value = _host.FieldText(_name, _dict); return true;
                case "name": value = _name; return true;
                case "type": value = _host.FieldType(_dict); return true;
                case "display": value = _host.FieldDisplay(_dict); return true;
                default: return base.TryGetOwn(key, out value);
            }
        }

        public override bool HasOwn(string key) => IsLive(key) || base.HasOwn(key);

        /// <summary>A script writing a field's value or how it shows changes nothing here: the document keeps what it holds.</summary>
        public override void SetOwn(string key, object? value)
        {
            if (IsLive(key)) return;
            base.SetOwn(key, value);
        }

        private static bool IsLive(string key) => key is "value" or "valueAsString" or "name" or "type" or "display";
    }

    /// <summary>The event a field script runs for: its value (what the script sets), its target field and its name.</summary>
    private sealed class FieldEvent : JsObject
    {
        public FieldEvent(JsEngine engine, string name, JsObject target, object? value) : base(engine.ObjectPrototype)
        {
            base.SetOwn("name", name);
            base.SetOwn("type", "Field");
            base.SetOwn("target", target);
            base.SetOwn("source", target);
            base.SetOwn("rc", true);
            base.SetOwn("willCommit", true);
            base.SetOwn("value", value);
        }

        /// <summary>The script assigned event.value.</summary>
        public bool ValueSet { get; private set; }

        /// <summary>The script asked for a field the form does not hold.</summary>
        public bool SourceMissing { get; set; }

        public override void SetOwn(string key, object? value)
        {
            if (key == "value") ValueSet = true;
            base.SetOwn(key, value);
        }
    }
}
