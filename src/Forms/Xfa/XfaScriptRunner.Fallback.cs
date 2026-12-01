using System.Xml;

namespace Aspose.Pdf.Forms.Xfa;

// What the engine's second reading (XfaScriptHost) takes from the runner: the script texts, the record of a
// script the runner gave up on, and the runner's own ways of finding nodes.
internal sealed partial class XfaScriptRunner
{
    /// <summary>The source of each parsed script, for its second reading.</summary>
    private readonly Dictionary<List<IXStmt>, string> _sources = new();

    /// <summary>A statement of the running script failed and was skipped.</summary>
    private bool _failed;

    private XfaScriptHost? _fallback;

    private XfaScriptHost Fallback => _fallback ??= new XfaScriptHost(this, _model);

    internal static XfaNode? ResolveUnqualifiedNode(XfaNode from, string name) => ResolveUnqualified(from, name);

    internal static int OccurrencesOf(XfaNode node) => Occurrences(node);

    internal static string? LocaleOfNode(XfaNode node) => LocaleOf(node);

    /// <summary>The node and its same-named siblings, in order (a repeated subform's instances).</summary>
    internal static List<XfaNode> SameNamed(XfaNode node)
    {
        var all = new List<object?>();
        if (node.Parent is null) all.Add(node);
        else CollectNamed(node.Parent, node.Name, all);
        return all.OfType<XfaNode>().ToList();
    }

    /// <summary>The script object or form variable of that name the form's variables declare (the first one), or null.</summary>
    internal static XmlElement? NamedElement(XfaNode root, string name)
    {
        foreach (var variables in root.Template.GetElementsByTagName("variables").OfType<XmlElement>())
        {
            foreach (var v in variables.ChildNodes.OfType<XmlElement>())
            {
                if (v.GetAttribute("name") != name) continue;
                return v.LocalName != "script" || IsJavaScript(v) ? v : null;
            }
        }
        return null;
    }

    /// <summary>resolveNode as a render reads it, without marking the runner's own state: "$" is the node itself,
    /// and a bare name it does not hold is looked for in the containers around it; null when nothing matches.</summary>
    internal XfaNode? ResolveSomForHost(XfaNode baseNode, string som)
    {
        som = som.Trim();
        if (som == "$") return baseNode;
        var found = ResolveSom(baseNode, som);
        if (found is null && som.IndexOfAny(new[] { '.', '[', '#' }) < 0) found = ResolveUnqualified(baseNode, som);
        return found;
    }

    /// <summary>resolveNodes as a render reads it: a path ending in [*] gives every same-named node there; null when
    /// the path's container cannot be found.</summary>
    internal List<XfaNode>? ResolveNodesForHost(XfaNode baseNode, string som)
    {
        const string All = "[*]";
        som = som.Trim();
        if (!som.EndsWith(All, StringComparison.Ordinal))
            return ResolveSomForHost(baseNode, som) is { } one ? new List<XfaNode> { one } : new List<XfaNode>();
        var path = som.Substring(0, som.Length - All.Length);
        var dot = path.LastIndexOf('.');
        var parent = dot < 0 ? baseNode : ResolveSom(baseNode, path.Substring(0, dot));
        if (parent is null) return null;
        var found = new List<object?>();
        CollectNamed(parent, dot < 0 ? path : path.Substring(dot + 1), found);
        return found.OfType<XfaNode>().ToList();
    }
}
