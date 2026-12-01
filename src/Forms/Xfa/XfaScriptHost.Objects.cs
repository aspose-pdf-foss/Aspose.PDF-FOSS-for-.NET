using System.Xml;
using Aspose.Pdf.Scripting;

namespace Aspose.Pdf.Forms.Xfa;

// The objects of the XFA world a script reaches: the xfa root, the form's nodes, the data's nodes, and the
// Acrobat objects a form script may also use (global, app, console, util).
internal sealed partial class XfaScriptHost
{
    /// <summary>The geometry properties a script may set on a node (kept for the layout to read).</summary>
    private static readonly HashSet<string> GeometryProperties = new(StringComparer.Ordinal) { "w", "h", "x", "y", "minW", "minH", "maxW", "maxH" };

    private void InstallGlobals()
    {
        var g = _engine.Global;
        var xfa = new XfaRootObject(this);
        g.DefineHidden("xfa", xfa);
        g.DefineHidden("global", _engine.NewObject());
        var app = _engine.NewObject();
        _engine.Method(app, "alert", 1, (_, _) => 1.0);
        _engine.Method(app, "beep", 0, (_, _) => JsUndefined.Value);
        g.DefineHidden("app", app);
        var console = _engine.NewObject();
        _engine.Method(console, "println", 1, (_, _) => JsUndefined.Value);
        g.DefineHidden("console", console);
    }

    private JsObject FormVariable(string text)
    {
        var variable = _engine.NewObject();
        variable.SetOwn("value", text);
        return variable;
    }

    /// <summary>The xfa object: the form (and its record), the data, the layout (whose page answers differ from
    /// page to page, so a script that asks them decides nothing here), and resolveNode(s) from the root.</summary>
    private sealed class XfaRootObject : JsObject
    {
        private readonly XfaScriptHost _host;

        public XfaRootObject(XfaScriptHost host) : base(host._engine.ObjectPrototype)
        {
            _host = host;
            var root = host._model.Root;
            host._engine.Method(this, "resolveNode", 1, (_, a) => host.ResolveNode(root, a));
            host._engine.Method(this, "resolveNodes", 1, (_, a) => host.ResolveNodes(root, a));
        }

        public override bool TryGetOwn(string key, out object? value)
        {
            var model = _host._model;
            switch (key)
            {
                case "form" or "record": value = _host.Wrap(model.Root); return true;
                case "data": value = model.Data is { } data ? new DataObject(_host, data) : _host.Unknown(); return true;
                case "datasets": value = model.Data?.ParentNode is XmlElement sets ? new DataObject(_host, sets) : _host.Unknown(); return true;
                case "layout" or "host" or "event" or "connectionSet" or "signature": value = _host.Unknown(); return true;
            }
            return base.TryGetOwn(key, out value);
        }
    }

    /// <summary>A node of the form as a script sees it: its value, presence and access, its name, parent and
    /// children, its instance manager and caption, and resolveNode(s) from it. A member the host does not model
    /// reads as undefined and leaves the run undecided.</summary>
    private sealed class NodeObject : JsObject
    {
        private readonly XfaScriptHost _host;

        public NodeObject(XfaScriptHost host, XfaNode node) : base(host._engine.ObjectPrototype)
        {
            _host = host;
            Node = node;
            host._engine.Method(this, "resolveNode", 1, (_, a) => host.ResolveNode(node, a));
            host._engine.Method(this, "resolveNodes", 1, (_, a) => host.ResolveNodes(node, a));
            // A conversion does not click: the scripts of a user event stay unfired.
            host._engine.Method(this, "execEvent", 1, (_, _) => JsUndefined.Value);
        }

        public XfaNode Node { get; }

        public override string ClassName => "XFAObject";

        public override bool TryGetOwn(string key, out object? value)
        {
            if (base.TryGetOwn(key, out value)) return true;
            value = Member(key);
            if (value is not JsUndefined) return true;
            // A built-in of every object (toString, hasOwnProperty) is no gap in the model.
            if (Prototype?.HasProperty(key) == true) return false;
            value = _host.Unknown();
            return true;
        }

        private object? Member(string key)
        {
            var n = Node;
            switch (key)
            {
                case "rawValue" or "value": return RawValue();
                case "isNull": return RawValue() is null;
                case "formattedValue": return RawValue() ?? "";
                case "presence": return _host.TryPending(n, "presence", out var p) ? p : n.Presence;
                case "access": return _host.TryPending(n, "access", out var a) ? a : n.Access;
                case "name" or "somExpression": return n.Name;
                case "className": return n.Kind;
                case "parent": return _host.WrapOrNull(n.Parent);
                case "instanceManager": return _host.InstanceManager(n);
                case "caption": return new CaptionObject(_host, n);
                case "locale": return XfaScriptRunner.LocaleOfNode(n) ?? _host.Unknown();
                case "index": return (double)XfaScriptRunner.SameNamed(n).IndexOf(n);
                case "all": return _host._engine.NewArray(XfaScriptRunner.SameNamed(n).Select(x => (object?)_host.Wrap(x)));
            }
            if (n.Child(key) is { } child) return _host.Wrap(child);
            return _host.InstanceManagerOf(n, key, upward: false) ?? JsUndefined.Value;
        }

        private string? RawValue() => _host.TryPending(Node, "rawValue", out var pending) ? pending : Node.RawValue;

        public override bool HasOwn(string key) => base.HasOwn(key) || Member(key) is not JsUndefined;

        public override void SetOwn(string key, object? value)
        {
            switch (key)
            {
                case "rawValue" or "value": _host.Write(Node, "rawValue", value); return;
                case "presence" or "access": _host.Write(Node, key, value); return;
            }
            if (GeometryProperties.Contains(key)) { _host.Write(Node, key, value); return; }
            // parent.child = v sets the child field's value, as a form script writes it.
            if (Node.Child(key) is { } child) { _host.Write(child, "rawValue", value); return; }
            base.SetOwn(key, value);
        }
    }

    /// <summary>A node's caption: any of its value, text or #text reads as the caption again, and setting one sets its text.</summary>
    private sealed class CaptionObject : JsObject
    {
        private readonly XfaScriptHost _host;
        private readonly XfaNode _node;

        public CaptionObject(XfaScriptHost host, XfaNode node) : base(host._engine.ObjectPrototype)
        {
            _host = host;
            _node = node;
        }

        public override bool TryGetOwn(string key, out object? value)
        {
            if (key is "value" or "text" or "#text")
            {
                value = this;
                return true;
            }
            return base.TryGetOwn(key, out value);
        }

        public override void SetOwn(string key, object? value)
        {
            if (key is "value" or "text" or "#text") _host.Write(_node, "caption", value);
            else base.SetOwn(key, value);
        }

        public override string ClassName => "caption";
    }

    /// <summary>A node of the merged data: the text of a leaf, its name, its parent and its children by name;
    /// the value of a group and a child the data lacks leave the run undecided.</summary>
    private sealed class DataObject : JsObject
    {
        private readonly XfaScriptHost _host;
        private readonly XmlElement _element;

        public DataObject(XfaScriptHost host, XmlElement element) : base(host._engine.ObjectPrototype)
        {
            _host = host;
            _element = element;
        }

        public override bool TryGetOwn(string key, out object? value)
        {
            var e = _element;
            switch (key)
            {
                case "value" or "rawValue": value = e.ChildNodes.OfType<XmlElement>().Any() ? _host.Unknown() : e.InnerText; return true;
                case "isNull": value = e.InnerText.Length == 0; return true;
                case "name": value = e.LocalName; return true;
                case "parent": value = e.ParentNode is XmlElement parent ? new DataObject(_host, parent) : _host.Unknown(); return true;
            }
            if (base.TryGetOwn(key, out value)) return true;
            var child = e.ChildNodes.OfType<XmlElement>().FirstOrDefault(c => c.LocalName == key);
            if (child is not null) { value = new DataObject(_host, child); return true; }
            if (Prototype?.HasProperty(key) == true) return false;
            value = _host.Unknown();
            return true;
        }
    }
}
