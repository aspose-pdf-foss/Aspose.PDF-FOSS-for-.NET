namespace Aspose.Pdf.Scripting;

internal enum JsBinaryOp
{
    Add, Subtract, Multiply, Divide, Modulo, Power,
    ShiftLeft, ShiftRight, ShiftRightUnsigned, BitAnd, BitOr, BitXor,
    Equal, NotEqual, StrictEqual, StrictNotEqual, Less, Greater, LessEqual, GreaterEqual,
    In, InstanceOf,
}

internal enum JsLogicalOp { And, Or, Coalesce }

internal sealed class JsBinaryExpr : JsExpr
{
    public JsBinaryOp Op;
    public JsExpr Left = default!, Right = default!;

    public override object? Evaluate(JsScope scope)
    {
        var left = Left.Evaluate(scope);
        var right = Right.Evaluate(scope);
        return scope.Engine.Binary(Op, left, right);
    }
}

internal sealed class JsLogicalExpr : JsExpr
{
    public JsLogicalOp Op;
    public JsExpr Left = default!, Right = default!;

    public override object? Evaluate(JsScope scope)
    {
        var left = Left.Evaluate(scope);
        return KeepsLeft(Op, left) ? left : Right.Evaluate(scope);
    }

    /// <summary>Whether the operator's value is its left operand without evaluating the right one.</summary>
    public static bool KeepsLeft(JsLogicalOp op, object? left) => op switch
    {
        JsLogicalOp.And => !JsEngine.ToBoolean(left),
        JsLogicalOp.Or => JsEngine.ToBoolean(left),
        _ => left is not (null or JsUndefined),
    };
}

internal sealed class JsUnaryExpr : JsExpr
{
    public string Op = "";
    public JsExpr Operand = default!;

    public override object? Evaluate(JsScope scope)
    {
        var engine = scope.Engine;
        switch (Op)
        {
            case "typeof":
                if (Operand is JsIdentifierExpr id && !scope.TryGet(id.Name, out _)) return "undefined";
                return JsEngine.TypeOf(Operand.Evaluate(scope));
            case "delete":
                return Delete(scope);
            case "void":
                Operand.Evaluate(scope);
                return JsUndefined.Value;
        }
        var value = Operand.Evaluate(scope);
        return Op switch
        {
            "!" => !JsEngine.ToBoolean(value),
            "-" => -engine.ToNumber(value),
            "+" => engine.ToNumber(value),
            _ => (double)~engine.ToInt32(value),
        };
    }

    private bool Delete(JsScope scope)
    {
        if (Operand is JsIdentifierExpr) return false;
        if (Operand is not JsMemberExpr member) { Operand.Evaluate(scope); return true; }
        var engine = scope.Engine;
        var target = member.Object.Evaluate(scope);
        if (target is null or JsUndefined) throw engine.TypeError("Cannot delete a property of " + JsEngine.TypeOf(target));
        var key = engine.ToPropertyKey(member.KeyOf(scope));
        return target is not JsObject o || o.DeleteOwn(key);
    }
}

/// <summary>++x, x++, --x, x--.</summary>
internal sealed class JsUpdateExpr : JsExpr
{
    public JsExpr Target = default!;
    public double Delta;
    public bool Prefix;

    public override object? Evaluate(JsScope scope)
    {
        var engine = scope.Engine;
        if (Target is JsMemberExpr member)
        {
            var target = member.Object.Evaluate(scope);
            var key = member.KeyOf(scope);
            var old = engine.ToNumber(engine.GetProperty(target, key));
            engine.SetProperty(target, key, old + Delta);
            return Prefix ? old + Delta : old;
        }
        var name = ((JsIdentifierExpr)Target).Name;
        var before = engine.ToNumber(Target.Evaluate(scope));
        scope.Assign(name, before + Delta);
        return Prefix ? before + Delta : before;
    }
}

/// <summary>x = v, and the compound forms (x += v, x ||= v, ...).</summary>
internal sealed class JsAssignExpr : JsExpr
{
    public JsExpr Target = default!;
    public JsExpr Value = default!;

    /// <summary>The operator of a compound assignment.</summary>
    public JsBinaryOp? Op;

    /// <summary>The operator of a logical assignment (&amp;&amp;=, ||=, ??=).</summary>
    public JsLogicalOp? Logical;

    public override object? Evaluate(JsScope scope)
    {
        var engine = scope.Engine;
        if (Target is JsIdentifierExpr id)
        {
            object? value;
            if (Op is null && Logical is null) value = Value.Evaluate(scope);
            else
            {
                var old = id.Evaluate(scope);
                if (Logical is { } logical && JsLogicalExpr.KeepsLeft(logical, old)) return old;
                value = Combine(engine, old, scope);
            }
            scope.Assign(id.Name, value);
            return value;
        }
        var member = (JsMemberExpr)Target;
        var target = member.Object.Evaluate(scope);
        var key = member.KeyOf(scope);
        object? result;
        if (Op is null && Logical is null) result = Value.Evaluate(scope);
        else
        {
            var old = engine.GetProperty(target, key);
            if (Logical is { } logical && JsLogicalExpr.KeepsLeft(logical, old)) return old;
            result = Combine(engine, old, scope);
        }
        engine.SetProperty(target, key, result);
        return result;
    }

    private object? Combine(JsEngine engine, object? old, JsScope scope)
        => Op is { } op ? engine.Binary(op, old, Value.Evaluate(scope)) : Value.Evaluate(scope);

    /// <summary>Stores a value into an assignment target (a for-in or for-of head).</summary>
    public static void Store(JsExpr target, JsScope scope, object? value)
    {
        if (target is JsIdentifierExpr id) { scope.Assign(id.Name, value); return; }
        var member = (JsMemberExpr)target;
        var o = member.Object.Evaluate(scope);
        scope.Engine.SetProperty(o, member.KeyOf(scope), value);
    }
}
