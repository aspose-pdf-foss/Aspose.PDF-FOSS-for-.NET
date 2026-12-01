namespace Aspose.Pdf.Scripting;

/// <summary>A loop and the labels a break or continue may name it by.</summary>
internal abstract class JsLoopStmt : JsStmt
{
    public List<string>? Labels;
    public JsStmt Body = default!;

    /// <summary>Whether the loop stops after its body ended with <paramref name="completion"/>, and how it ends then.</summary>
    protected bool Exits(JsEngine engine, JsCompletion completion, out JsCompletion result)
    {
        result = JsCompletion.Normal;
        if (completion == JsCompletion.Normal) return false;
        if (completion == JsCompletion.Return) { result = JsCompletion.Return; return true; }
        bool mine = engine.JumpLabel is null || (Labels is not null && Labels.Contains(engine.JumpLabel));
        if (!mine) { result = completion; return true; }
        engine.JumpLabel = null;
        return completion == JsCompletion.Break;
    }
}

internal sealed class JsWhileStmt : JsLoopStmt
{
    public JsExpr Test = default!;
    public bool TestAfter;

    public override JsCompletion Execute(JsScope scope)
    {
        var engine = scope.Engine;
        bool first = TestAfter;
        while (first || JsEngine.ToBoolean(Test.Evaluate(scope)))
        {
            first = false;
            engine.Step();
            if (Exits(engine, Body.Execute(scope), out var result)) return result;
        }
        return JsCompletion.Normal;
    }
}

internal sealed class JsForStmt : JsLoopStmt
{
    public JsStmt? Init;
    public JsExpr? Test;
    public JsExpr? Update;

    /// <summary>The let names of the head: each turn of the loop gets its own copy of them.</summary>
    public List<string>? LetNames;

    public override JsCompletion Execute(JsScope scope)
    {
        var engine = scope.Engine;
        var iteration = LetNames is null ? scope : new JsScope(engine, scope, isVarScope: false);
        Init?.Execute(iteration);
        // A closure the body makes keeps its turn's copy; the update runs on the next turn's.
        if (LetNames is not null) iteration = CopyTurn(scope, iteration);
        while (true)
        {
            engine.Step();
            if (Test is not null && !JsEngine.ToBoolean(Test.Evaluate(iteration))) return JsCompletion.Normal;
            if (Exits(engine, Body.Execute(iteration), out var result)) return result;
            if (LetNames is not null) iteration = CopyTurn(scope, iteration);
            Update?.Evaluate(iteration);
        }
    }

    private JsScope CopyTurn(JsScope outer, JsScope previous)
    {
        var next = new JsScope(outer.Engine, outer, isVarScope: false);
        foreach (var name in LetNames!)
        {
            previous.TryGet(name, out var value);
            next.Declare(name, value);
        }
        return next;
    }
}

/// <summary>for (x in o) over the enumerable keys, for (x of a) over an array's or a string's items.</summary>
internal sealed class JsForInStmt : JsLoopStmt
{
    public bool IsOf;

    /// <summary>The declaration of the head (var, let or const x), or null when the head assigns <see cref="Target"/>.</summary>
    public JsDeclarationKind? Kind;
    public string Name = "";
    public JsExpr? Target;
    public JsExpr Subject = default!;

    public override JsCompletion Execute(JsScope scope)
    {
        var engine = scope.Engine;
        var subject = Subject.Evaluate(scope);
        var items = IsOf ? engine.IterateValues(subject) : engine.ForInKeys(subject).Cast<object?>();
        foreach (var item in items)
        {
            engine.Step();
            var turn = Bind(scope, item);
            if (Exits(engine, Body.Execute(turn), out var result)) return result;
        }
        return JsCompletion.Normal;
    }

    private JsScope Bind(JsScope scope, object? item)
    {
        switch (Kind)
        {
            case JsDeclarationKind.Let or JsDeclarationKind.Const:
                var turn = new JsScope(scope.Engine, scope, isVarScope: false);
                turn.Declare(Name, item, Kind == JsDeclarationKind.Const);
                return turn;
            case JsDeclarationKind.Var:
                scope.Assign(Name, item);
                return scope;
            default:
                JsAssignExpr.Store(Target!, scope, item);
                return scope;
        }
    }
}
