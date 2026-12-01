namespace Aspose.Pdf.Scripting;

internal sealed partial class JsParser
{
    private static readonly Dictionary<string, JsBinaryOp> CompoundAssignments = new(StringComparer.Ordinal)
    {
        ["+="] = JsBinaryOp.Add, ["-="] = JsBinaryOp.Subtract, ["*="] = JsBinaryOp.Multiply, ["/="] = JsBinaryOp.Divide,
        ["%="] = JsBinaryOp.Modulo, ["**="] = JsBinaryOp.Power, ["<<="] = JsBinaryOp.ShiftLeft, [">>="] = JsBinaryOp.ShiftRight,
        [">>>="] = JsBinaryOp.ShiftRightUnsigned, ["&="] = JsBinaryOp.BitAnd, ["|="] = JsBinaryOp.BitOr, ["^="] = JsBinaryOp.BitXor,
    };

    private static readonly Dictionary<string, JsLogicalOp> LogicalAssignments = new(StringComparer.Ordinal)
    {
        ["&&="] = JsLogicalOp.And, ["||="] = JsLogicalOp.Or, ["??="] = JsLogicalOp.Coalesce,
    };

    private static readonly Dictionary<string, JsBinaryOp> BinaryOperators = new(StringComparer.Ordinal)
    {
        ["+"] = JsBinaryOp.Add, ["-"] = JsBinaryOp.Subtract, ["*"] = JsBinaryOp.Multiply, ["/"] = JsBinaryOp.Divide,
        ["%"] = JsBinaryOp.Modulo, ["**"] = JsBinaryOp.Power, ["<<"] = JsBinaryOp.ShiftLeft, [">>"] = JsBinaryOp.ShiftRight,
        [">>>"] = JsBinaryOp.ShiftRightUnsigned, ["&"] = JsBinaryOp.BitAnd, ["|"] = JsBinaryOp.BitOr, ["^"] = JsBinaryOp.BitXor,
        ["=="] = JsBinaryOp.Equal, ["!="] = JsBinaryOp.NotEqual, ["==="] = JsBinaryOp.StrictEqual, ["!=="] = JsBinaryOp.StrictNotEqual,
        ["<"] = JsBinaryOp.Less, [">"] = JsBinaryOp.Greater, ["<="] = JsBinaryOp.LessEqual, [">="] = JsBinaryOp.GreaterEqual,
        ["in"] = JsBinaryOp.In, ["instanceof"] = JsBinaryOp.InstanceOf,
    };

    private JsExpr ParseExpression(bool allowIn = true)
    {
        var first = ParseAssignment(allowIn);
        if (!IsPunct(",")) return first;
        var sequence = new JsSequenceExpr();
        sequence.Expressions.Add(first);
        while (Eat(",")) sequence.Expressions.Add(ParseAssignment(allowIn));
        return sequence;
    }

    private JsExpr ParseAssignment(bool allowIn)
    {
        Enter();
        try
        {
            if (IsArrowAhead()) return ParseArrow(allowIn);
            int line = Cur.Line;
            var left = ParseConditional(allowIn);
            if (Cur.Kind != JsTokenKind.Punctuator) return left;
            var op = Cur.Text;
            bool compound = CompoundAssignments.TryGetValue(op, out var binary);
            bool logical = LogicalAssignments.TryGetValue(op, out var logicalOp);
            if (op != "=" && !compound && !logical) return left;
            if (left is not (JsIdentifierExpr or JsMemberExpr)) throw new JsSyntaxException("Invalid assignment target", line);
            Next();
            var assign = new JsAssignExpr { Target = left, Value = ParseAssignment(allowIn) };
            if (compound) assign.Op = binary;
            else if (logical) assign.Logical = logicalOp;
            return assign;
        }
        finally { Leave(); }
    }

    private JsExpr ParseConditional(bool allowIn)
    {
        var test = ParseBinary(0, allowIn);
        if (!Eat("?")) return test;
        var then = ParseAssignment(allowIn: true);
        Expect(":");
        return new JsConditionalExpr { Test = test, Then = then, Else = ParseAssignment(allowIn) };
    }

    private int BinaryPrecedence(bool allowIn)
    {
        var t = Cur;
        if (t.Kind == JsTokenKind.Identifier) return t.Text == "instanceof" || (allowIn && t.Text == "in") ? 8 : -1;
        if (t.Kind != JsTokenKind.Punctuator) return -1;
        return t.Text switch
        {
            "??" => 1,
            "||" => 2,
            "&&" => 3,
            "|" => 4,
            "^" => 5,
            "&" => 6,
            "==" or "!=" or "===" or "!==" => 7,
            "<" or ">" or "<=" or ">=" => 8,
            "<<" or ">>" or ">>>" => 9,
            "+" or "-" => 10,
            "*" or "/" or "%" => 11,
            "**" => 12,
            _ => -1,
        };
    }

    private JsExpr ParseBinary(int minPrecedence, bool allowIn)
    {
        var left = ParseUnary();
        while (true)
        {
            int precedence = BinaryPrecedence(allowIn);
            if (precedence < 0 || precedence < minPrecedence) return left;
            var op = Next().Text;
            // ** groups to the right, the rest to the left
            var right = ParseBinary(op == "**" ? precedence : precedence + 1, allowIn);
            left = op switch
            {
                "&&" => new JsLogicalExpr { Op = JsLogicalOp.And, Left = left, Right = right },
                "||" => new JsLogicalExpr { Op = JsLogicalOp.Or, Left = left, Right = right },
                "??" => new JsLogicalExpr { Op = JsLogicalOp.Coalesce, Left = left, Right = right },
                _ => new JsBinaryExpr { Op = BinaryOperators[op], Left = left, Right = right },
            };
        }
    }

    private JsExpr ParseUnary()
    {
        Enter();
        try
        {
            var t = Cur;
            bool prefix = (t.Kind == JsTokenKind.Punctuator && t.Text is "!" or "-" or "+" or "~")
                || (t.Kind == JsTokenKind.Identifier && t.Text is "typeof" or "void" or "delete");
            if (prefix)
            {
                Next();
                return new JsUnaryExpr { Op = t.Text, Operand = ParseUnary() };
            }
            if (t.IsPunct("++") || t.IsPunct("--"))
            {
                Next();
                return new JsUpdateExpr { Target = UpdateTarget(ParseUnary()), Delta = t.Text == "++" ? 1 : -1, Prefix = true };
            }
            var e = ParseLeftHandSide();
            if ((IsPunct("++") || IsPunct("--")) && !Cur.NewlineBefore)
                return new JsUpdateExpr { Target = UpdateTarget(e), Delta = Next().Text == "++" ? 1 : -1 };
            return e;
        }
        finally { Leave(); }
    }

    private JsExpr UpdateTarget(JsExpr e)
        => e is JsIdentifierExpr or JsMemberExpr ? e : throw new JsSyntaxException("Invalid update target", Cur.Line);

    private JsExpr ParseLeftHandSide() => ParseTail(IsWord("new") ? ParseNew() : ParsePrimary(), allowCall: true);

    private JsExpr ParseNew()
    {
        Next();
        if (IsPunct(".")) throw Unsupported("new.target");
        Enter();
        try
        {
            var callee = ParseTail(IsWord("new") ? ParseNew() : ParsePrimary(), allowCall: false);
            var node = new JsNewExpr { Callee = callee };
            if (IsPunct("(")) node.Arguments.AddRange(ParseArguments());
            return node;
        }
        finally { Leave(); }
    }

    /// <summary>The member accesses and calls after a primary; a chain holding ?. is wrapped so it ends as one.</summary>
    private JsExpr ParseTail(JsExpr e, bool allowCall)
    {
        bool optional = false;
        while (true)
        {
            if (Eat(".")) e = new JsMemberExpr { Object = e, Name = ExpectPropertyName() };
            else if (allowCall && Eat("?."))
            {
                optional = true;
                e = ParseOptionalLink(e);
            }
            else if (Eat("["))
            {
                var key = ParseExpression();
                Expect("]");
                e = new JsMemberExpr { Object = e, Key = key };
            }
            else if (allowCall && IsPunct("("))
            {
                var call = new JsCallExpr { Callee = e };
                call.Arguments.AddRange(ParseArguments());
                e = call;
            }
            else if (Cur.Kind == JsTokenKind.Template && Cur.TemplateHead) throw Unsupported("A tagged template");
            else break;
        }
        return optional ? new JsOptionalChainExpr { Chain = e } : e;
    }

    private JsExpr ParseOptionalLink(JsExpr e)
    {
        if (IsPunct("("))
        {
            var call = new JsCallExpr { Callee = e, Optional = true };
            call.Arguments.AddRange(ParseArguments());
            return call;
        }
        if (!Eat("[")) return new JsMemberExpr { Object = e, Name = ExpectPropertyName(), Optional = true };
        var key = ParseExpression();
        Expect("]");
        return new JsMemberExpr { Object = e, Key = key, Optional = true };
    }

    private string ExpectPropertyName()
    {
        if (Cur.Kind != JsTokenKind.Identifier) throw Unexpected();
        return Next().Text;
    }

    private List<JsExpr> ParseArguments()
    {
        Expect("(");
        var list = new List<JsExpr>();
        while (!Eat(")"))
        {
            list.Add(Eat("...") ? new JsSpreadExpr { Argument = ParseAssignment(allowIn: true) } : ParseAssignment(allowIn: true));
            if (!IsPunct(")")) Expect(",");
        }
        return list;
    }

    private JsExpr ParsePrimary()
    {
        var t = Cur;
        switch (t.Kind)
        {
            case JsTokenKind.Number:
                Next();
                return new JsLiteralExpr { Value = t.Number };
            case JsTokenKind.String:
                Next();
                return new JsLiteralExpr { Value = t.Text };
            case JsTokenKind.Template:
                return ParseTemplate();
            case JsTokenKind.Regex:
                Next();
                return new JsRegexExpr { Pattern = t.Text, Flags = t.Flags };
            case JsTokenKind.Identifier:
                return ParseWordPrimary();
            case JsTokenKind.Punctuator when t.Text == "(":
                Next();
                var inner = ParseExpression();
                Expect(")");
                return inner;
            case JsTokenKind.Punctuator when t.Text == "[":
                return ParseArrayLiteral();
            case JsTokenKind.Punctuator when t.Text == "{":
                return ParseObjectLiteral();
            default:
                throw Unexpected();
        }
    }

    private JsExpr ParseWordPrimary()
    {
        var t = Cur;
        switch (t.Text)
        {
            case "function": Next(); return ParseFunctionExpression();
            case "this": Next(); return new JsThisExpr();
            case "null": Next(); return new JsLiteralExpr { Value = null };
            case "true": Next(); return new JsLiteralExpr { Value = true };
            case "false": Next(); return new JsLiteralExpr { Value = false };
            case "class" or "super" or "import": throw Unsupported("'" + t.Text + "'");
            case "async" when PeekToken().IsWord("function"): throw Unsupported("An async function");
        }
        if (Reserved.Contains(t.Text)) throw Unexpected();
        Next();
        if (t.Text == "arguments") MarkArguments();
        return new JsIdentifierExpr { Name = t.Text };
    }

    private JsExpr ParseTemplate()
    {
        var t = Next();
        var node = new JsTemplateExpr();
        node.Texts.Add(t.Text);
        while (!t.TemplateTail)
        {
            node.Expressions.Add(ParseExpression());
            t = Cur;
            if (t.Kind != JsTokenKind.Template || t.TemplateHead) throw Unexpected();
            Next();
            node.Texts.Add(t.Text);
        }
        return node;
    }

    private JsExpr ParseArrayLiteral()
    {
        Expect("[");
        var array = new JsArrayExpr();
        while (!Eat("]"))
        {
            if (Eat(","))
            {
                array.Items.Add(new JsLiteralExpr { Value = JsUndefined.Value });
                continue;
            }
            array.Items.Add(Eat("...") ? new JsSpreadExpr { Argument = ParseAssignment(allowIn: true) } : ParseAssignment(allowIn: true));
            if (!IsPunct("]")) Expect(",");
        }
        return array;
    }
}
