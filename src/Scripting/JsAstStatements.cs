namespace Aspose.Pdf.Scripting;

/// <summary>How a statement ended: normally, or jumping out with a break, continue or return
/// (the jump's label and the returned value wait on the engine).</summary>
internal enum JsCompletion { Normal, Break, Continue, Return }

internal abstract class JsStmt
{
    public int Line;

    public abstract JsCompletion Execute(JsScope scope);
}

/// <summary>A function's (or the program's) statements with what its scope declares before they
/// run: every var name and the function declarations at its top level.</summary>
internal sealed class JsFunctionBody
{
    public readonly List<JsStmt> Statements = new();
    public readonly List<string> VarNames = new();
    public readonly List<JsFunctionDeclStmt> Functions = new();
    public bool IsArrow;
    public bool UsesArguments;

    public void Instantiate(JsScope scope)
    {
        for (int i = 0; i < VarNames.Count; i++) scope.DeclareVar(VarNames[i]);
        for (int i = 0; i < Functions.Count; i++)
        {
            var function = Functions[i].Function;
            scope.DeclareFunction(function.Name, new JsScriptFunction(scope.Engine, function, scope));
        }
    }

    /// <summary>The same for a call's scope, each name at the place the function's layout keeps it.</summary>
    public void Instantiate(JsScope scope, JsScopeLayout layout)
    {
        var vars = layout.Vars;
        for (int i = 0; i < vars.Length; i++) scope.DeclareVarAt(vars[i]);
        var functions = layout.Functions;
        for (int i = 0; i < functions.Length; i++) scope.DeclareAt(functions[i], new JsScriptFunction(scope.Engine, Functions[i].Function, scope));
    }
}

internal sealed class JsParameter
{
    public string Name = "";
    public JsExpr? Default;
    public bool IsRest;
}

/// <summary>A function's parsed form, shared by every closure made from it.</summary>
internal sealed class JsFunctionNode
{
    public string Name = "";

    /// <summary>A named function expression's own name, bound inside it.</summary>
    public string? SelfName;

    public readonly List<JsParameter> Parameters = new();
    public JsFunctionBody Body = new();

    /// <summary>An arrow function's body when it is an expression.</summary>
    public JsExpr? ExpressionBody;

    public bool IsArrow;
    public bool IsMethod;

    private JsScopeLayout? _layout;

    /// <summary>Where a call keeps each name the function declares.</summary>
    public JsScopeLayout Layout => _layout ??= new JsScopeLayout(this);

    /// <summary>Function.length: the parameters before the first default or rest one.</summary>
    public int Length
    {
        get
        {
            int n = 0;
            while (n < Parameters.Count && Parameters[n].Default is null && !Parameters[n].IsRest) n++;
            return n;
        }
    }
}

internal sealed class JsExpressionStmt : JsStmt
{
    public JsExpr Expression = default!;

    public override JsCompletion Execute(JsScope scope)
    {
        scope.Engine.CompletionValue = Expression.Evaluate(scope);
        return JsCompletion.Normal;
    }
}

internal sealed class JsEmptyStmt : JsStmt
{
    public override JsCompletion Execute(JsScope scope) => JsCompletion.Normal;
}

internal enum JsDeclarationKind { Var, Let, Const }

internal sealed class JsDeclarator
{
    public string Name = "";
    public JsExpr? Init;

    /// <summary>A var's name as the assignment of its initial value reaches it.</summary>
    public JsIdentifierExpr? Variable;
}

internal sealed class JsVarDeclStmt : JsStmt
{
    public JsDeclarationKind Kind;
    public readonly List<JsDeclarator> Declarations = new();

    public override JsCompletion Execute(JsScope scope)
    {
        foreach (var d in Declarations)
        {
            if (Kind == JsDeclarationKind.Var)
            {
                if (d.Init is not null) d.Variable!.Assign(scope, d.Init.Evaluate(scope));
                continue;
            }
            var value = d.Init is null ? JsUndefined.Value : d.Init.Evaluate(scope);
            scope.Declare(d.Name, value, Kind == JsDeclarationKind.Const);
        }
        return JsCompletion.Normal;
    }

    public IEnumerable<string> Names => Declarations.Select(d => d.Name);
}

/// <summary>A function declaration: it is bound before its scope's statements run; one inside a
/// block also sets the enclosing function's var of its name when the block reaches it.</summary>
internal sealed class JsFunctionDeclStmt : JsStmt
{
    public JsFunctionNode Function = default!;
    public bool InBlock;

    public override JsCompletion Execute(JsScope scope)
    {
        if (InBlock && scope.TryGet(Function.Name, out var value)) scope.VarScope.Assign(Function.Name, value);
        return JsCompletion.Normal;
    }
}

/// <summary>with (object) statement: the statement runs in a scope whose names are the object's properties,
/// before the names of the scopes around it.</summary>
internal sealed class JsWithStmt : JsStmt
{
    public JsExpr Subject = default!;
    public JsStmt Body = default!;

    public override JsCompletion Execute(JsScope scope)
    {
        var subject = Subject.Evaluate(scope);
        if (subject is null or JsUndefined) throw scope.Engine.TypeError("Cannot convert undefined or null to object");
        return Body.Execute(new JsScope(scope.Engine, scope, isVarScope: false, scope.Engine.ToObject(subject)) { IsWith = true });
    }
}

internal sealed class JsBlockStmt : JsStmt
{
    public readonly List<JsStmt> Body = new();
    public readonly List<JsFunctionDeclStmt> Functions = new();

    /// <summary>The block declares let, const or functions, so it runs in a scope of its own.</summary>
    public bool NeedsScope;

    public override JsCompletion Execute(JsScope scope) => Run(Body, NeedsScope ? Enter(scope, Functions) : scope);

    public static JsScope Enter(JsScope scope, List<JsFunctionDeclStmt> functions)
    {
        var inner = new JsScope(scope.Engine, scope, isVarScope: false);
        foreach (var function in functions.Select(f => f.Function)) inner.Declare(function.Name, new JsScriptFunction(scope.Engine, function, inner));
        return inner;
    }

    public static JsCompletion Run(List<JsStmt> statements, JsScope scope)
    {
        var engine = scope.Engine;
        foreach (var statement in statements)
        {
            engine.Step();
            engine.CurrentLine = statement.Line;
            var completion = statement.Execute(scope);
            if (completion != JsCompletion.Normal) return completion;
        }
        return JsCompletion.Normal;
    }
}

internal sealed class JsIfStmt : JsStmt
{
    public JsExpr Test = default!;
    public JsStmt Then = default!;
    public JsStmt? Else;

    public override JsCompletion Execute(JsScope scope)
    {
        if (JsEngine.ToBoolean(Test.Evaluate(scope))) return Then.Execute(scope);
        return Else is null ? JsCompletion.Normal : Else.Execute(scope);
    }
}

internal sealed class JsReturnStmt : JsStmt
{
    public JsExpr? Value;

    public override JsCompletion Execute(JsScope scope)
    {
        scope.Engine.ReturnValue = Value is null ? JsUndefined.Value : Value.Evaluate(scope);
        return JsCompletion.Return;
    }
}

internal sealed class JsJumpStmt : JsStmt
{
    public bool IsContinue;
    public string? Label;

    public override JsCompletion Execute(JsScope scope)
    {
        scope.Engine.JumpLabel = Label;
        return IsContinue ? JsCompletion.Continue : JsCompletion.Break;
    }
}

internal sealed class JsThrowStmt : JsStmt
{
    public JsExpr Value = default!;

    public override JsCompletion Execute(JsScope scope) => throw scope.Engine.Throw(Value.Evaluate(scope));
}

internal sealed class JsTryStmt : JsStmt
{
    public JsBlockStmt Block = default!;
    public string? CatchName;
    public JsBlockStmt? Handler;
    public JsBlockStmt? Finalizer;

    public override JsCompletion Execute(JsScope scope)
    {
        JsCompletion completion;
        JsThrowException? pending = null;
        try
        {
            completion = Block.Execute(scope);
        }
        catch (JsThrowException thrown)
        {
            completion = JsCompletion.Normal;
            if (Handler is null) pending = thrown;
            else pending = RunHandler(scope, thrown, out completion);
        }
        if (Finalizer is not null)
        {
            var engine = scope.Engine;
            var savedReturn = engine.ReturnValue;
            var savedLabel = engine.JumpLabel;
            var after = Finalizer.Execute(scope);
            // A finally that jumps out wins over what the try was doing, a pending throw included.
            if (after != JsCompletion.Normal) return after;
            engine.ReturnValue = savedReturn;
            engine.JumpLabel = savedLabel;
        }
        if (pending is not null) throw pending;
        return completion;
    }

    private JsThrowException? RunHandler(JsScope scope, JsThrowException thrown, out JsCompletion completion)
    {
        var inner = new JsScope(scope.Engine, scope, isVarScope: false);
        if (CatchName is not null) inner.Declare(CatchName, thrown.Value);
        try
        {
            completion = Handler!.Execute(inner);
            return null;
        }
        catch (JsThrowException again)
        {
            completion = JsCompletion.Normal;
            return again;
        }
    }
}

internal sealed class JsSwitchStmt : JsStmt
{
    public JsExpr Discriminant = default!;
    public readonly List<(JsExpr? Test, List<JsStmt> Body)> Cases = new();
    public readonly List<JsFunctionDeclStmt> Functions = new();
    public bool NeedsScope;
    public List<string>? Labels;

    public override JsCompletion Execute(JsScope scope)
    {
        var value = Discriminant.Evaluate(scope);
        var inner = NeedsScope ? JsBlockStmt.Enter(scope, Functions) : scope;
        int start = Cases.FindIndex(c => c.Test is not null && JsEngine.StrictEquals(value, c.Test.Evaluate(inner)));
        if (start < 0) start = Cases.FindIndex(c => c.Test is null);
        if (start < 0) return JsCompletion.Normal;
        var engine = scope.Engine;
        for (int i = start; i < Cases.Count; i++)
        {
            var completion = JsBlockStmt.Run(Cases[i].Body, inner);
            if (completion == JsCompletion.Normal) continue;
            if (completion == JsCompletion.Break && (engine.JumpLabel is null || Labels?.Contains(engine.JumpLabel) == true))
            {
                engine.JumpLabel = null;
                return JsCompletion.Normal;
            }
            return completion;
        }
        return JsCompletion.Normal;
    }
}

/// <summary>A labelled statement that is not a loop (a loop keeps its own labels).</summary>
internal sealed class JsLabeledStmt : JsStmt
{
    public string Label = "";
    public JsStmt Body = default!;

    public override JsCompletion Execute(JsScope scope)
    {
        var completion = Body.Execute(scope);
        if (completion != JsCompletion.Break || scope.Engine.JumpLabel != Label) return completion;
        scope.Engine.JumpLabel = null;
        return JsCompletion.Normal;
    }
}
