namespace Aspose.Pdf.Scripting;

internal abstract class JsExpr
{
    public abstract object? Evaluate(JsScope scope);

    /// <summary>Evaluates a list of arguments or array items, spreading the spread ones.</summary>
    public static object?[] EvaluateList(List<JsExpr> list, JsScope scope)
    {
        if (!list.Exists(e => e is JsSpreadExpr))
        {
            var values = new object?[list.Count];
            for (int i = 0; i < values.Length; i++) values[i] = list[i].Evaluate(scope);
            return values;
        }
        var all = new List<object?>();
        foreach (var e in list)
        {
            if (e is JsSpreadExpr spread) all.AddRange(scope.Engine.IterateValues(spread.Argument.Evaluate(scope)));
            else all.Add(e.Evaluate(scope));
        }
        return all.ToArray();
    }
}

internal sealed class JsLiteralExpr : JsExpr
{
    public object? Value;

    public override object? Evaluate(JsScope scope) => Value;
}

internal sealed class JsIdentifierExpr : JsExpr
{
    public string Name = "";

    public override object? Evaluate(JsScope scope)
    {
        if (scope.TryGet(Name, out var value)) return value;
        throw scope.Engine.ReferenceError(Name + " is not defined");
    }
}

internal sealed class JsThisExpr : JsExpr
{
    public override object? Evaluate(JsScope scope) => scope.ThisValue;
}

/// <summary>`a${b}c`: the texts with the expressions' strings between them.</summary>
internal sealed class JsTemplateExpr : JsExpr
{
    public readonly List<string> Texts = new();
    public readonly List<JsExpr> Expressions = new();

    public override object? Evaluate(JsScope scope)
    {
        var engine = scope.Engine;
        var sb = new System.Text.StringBuilder(Texts[0]);
        for (int i = 0; i < Expressions.Count; i++)
        {
            sb.Append(engine.ToString(Expressions[i].Evaluate(scope)));
            sb.Append(Texts[i + 1]);
            engine.CheckStringLength(sb.Length);
        }
        return sb.ToString();
    }
}

/// <summary>...x in a call's arguments or an array literal.</summary>
internal sealed class JsSpreadExpr : JsExpr
{
    public JsExpr Argument = default!;

    public override object? Evaluate(JsScope scope) => throw scope.Engine.SyntaxError("Unexpected spread");
}

internal sealed class JsArrayExpr : JsExpr
{
    /// <summary>The items; a hole reads as undefined.</summary>
    public readonly List<JsExpr> Items = new();

    public override object? Evaluate(JsScope scope) => scope.Engine.NewArray(EvaluateList(Items, scope));
}

internal enum JsPropertyKind { Value, Getter, Setter, Spread }

internal sealed class JsPropertyNode
{
    public JsPropertyKind Kind;
    public string? Key;
    public JsExpr? ComputedKey;
    public JsExpr Value = default!;
}

internal sealed class JsObjectExpr : JsExpr
{
    public readonly List<JsPropertyNode> Properties = new();

    public override object? Evaluate(JsScope scope)
    {
        var engine = scope.Engine;
        var o = engine.NewObject();
        foreach (var p in Properties)
        {
            if (p.Kind == JsPropertyKind.Spread) { engine.CopyOwnProperties(o, p.Value.Evaluate(scope)); continue; }
            var key = p.Key ?? engine.ToPropertyKey(p.ComputedKey!.Evaluate(scope));
            var value = p.Value.Evaluate(scope);
            if (p.Kind == JsPropertyKind.Value)
            {
                if (key == "__proto__" && p.Key is not null) o.Prototype = value as JsObject;
                else o.SetOwn(key, value);
                continue;
            }
            var accessor = o.TryGetOwn(key, out var existing) && existing is JsAccessor a ? a : new JsAccessor();
            if (p.Kind == JsPropertyKind.Getter) accessor.Getter = value as JsFunction;
            else accessor.Setter = value as JsFunction;
            o.SetOwn(key, accessor);
        }
        return o;
    }
}

internal sealed class JsFunctionExpr : JsExpr
{
    public JsFunctionNode Function = default!;

    public override object? Evaluate(JsScope scope) => new JsScriptFunction(scope.Engine, Function, scope);
}

internal sealed class JsRegexExpr : JsExpr
{
    public string Pattern = "";
    public string Flags = "";

    public override object? Evaluate(JsScope scope) => scope.Engine.NewRegExp(Pattern, Flags);
}

internal sealed class JsSequenceExpr : JsExpr
{
    public readonly List<JsExpr> Expressions = new();

    public override object? Evaluate(JsScope scope)
    {
        object? last = JsUndefined.Value;
        foreach (var e in Expressions) last = e.Evaluate(scope);
        return last;
    }
}

internal sealed class JsConditionalExpr : JsExpr
{
    public JsExpr Test = default!, Then = default!, Else = default!;

    public override object? Evaluate(JsScope scope)
        => JsEngine.ToBoolean(Test.Evaluate(scope)) ? Then.Evaluate(scope) : Else.Evaluate(scope);
}

/// <summary>The end of a chain holding ?.: a link that met null or undefined made the whole chain undefined.</summary>
internal sealed class JsOptionalChainExpr : JsExpr
{
    /// <summary>What a link hands up the chain once it met null or undefined before a ?.</summary>
    public static readonly object Short = new();

    public JsExpr Chain = default!;

    public override object? Evaluate(JsScope scope)
    {
        var value = Chain.Evaluate(scope);
        return ReferenceEquals(value, Short) ? JsUndefined.Value : value;
    }
}

/// <summary>o.name or o[key].</summary>
internal sealed class JsMemberExpr : JsExpr
{
    public JsExpr Object = default!;
    public string? Name;
    public JsExpr? Key;
    public bool Optional;

    public override object? Evaluate(JsScope scope)
    {
        var target = Object.Evaluate(scope);
        if (ReferenceEquals(target, JsOptionalChainExpr.Short) || (Optional && target is null or JsUndefined)) return JsOptionalChainExpr.Short;
        return scope.Engine.GetProperty(target, KeyOf(scope));
    }

    public object? KeyOf(JsScope scope) => Name ?? Key!.Evaluate(scope);

    /// <summary>How an error message names the expression.</summary>
    public static string Describe(JsExpr e) => e switch
    {
        JsIdentifierExpr id => id.Name,
        JsThisExpr => "this",
        JsMemberExpr { Name: not null } m => Describe(m.Object) + "." + m.Name,
        JsMemberExpr m => Describe(m.Object) + "[...]",
        JsCallExpr c => Describe(c.Callee) + "(...)",
        _ => "expression",
    };
}

internal sealed class JsCallExpr : JsExpr
{
    public JsExpr Callee = default!;
    public readonly List<JsExpr> Arguments = new();
    public bool Optional;

    public override object? Evaluate(JsScope scope)
    {
        var engine = scope.Engine;
        object? receiver = JsUndefined.Value;
        object? callee;
        if (Callee is JsMemberExpr member)
        {
            receiver = member.Object.Evaluate(scope);
            if (ReferenceEquals(receiver, JsOptionalChainExpr.Short) || (member.Optional && receiver is null or JsUndefined)) return JsOptionalChainExpr.Short;
            callee = engine.GetProperty(receiver, member.KeyOf(scope));
        }
        else callee = Callee.Evaluate(scope);
        if (ReferenceEquals(callee, JsOptionalChainExpr.Short) || (Optional && callee is null or JsUndefined)) return JsOptionalChainExpr.Short;
        var args = EvaluateList(Arguments, scope);
        if (callee is not JsFunction function) throw engine.TypeError(JsMemberExpr.Describe(Callee) + " is not a function");
        if (ReferenceEquals(function, engine.EvalFunction) && Callee is JsIdentifierExpr) return engine.DirectEval(args, scope);
        return function.Call(receiver, args);
    }
}

internal sealed class JsNewExpr : JsExpr
{
    public JsExpr Callee = default!;
    public readonly List<JsExpr> Arguments = new();

    public override object? Evaluate(JsScope scope)
    {
        var callee = Callee.Evaluate(scope);
        var args = EvaluateList(Arguments, scope);
        if (callee is not JsFunction { IsConstructor: true } function)
            throw scope.Engine.TypeError(JsMemberExpr.Describe(Callee) + " is not a constructor");
        return function.Construct(args);
    }
}
