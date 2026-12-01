namespace Aspose.Pdf.Scripting;

internal sealed partial class JsParser
{
    private JsExpr ParseObjectLiteral()
    {
        Expect("{");
        var o = new JsObjectExpr();
        while (!Eat("}"))
        {
            o.Properties.Add(ParseProperty());
            if (!IsPunct("}")) Expect(",");
        }
        return o;
    }

    private static bool IsPropertyKeyStart(JsToken t)
        => t.Kind is JsTokenKind.Identifier or JsTokenKind.String or JsTokenKind.Number || t.IsPunct("[");

    private JsPropertyNode ParseProperty()
    {
        if (Eat("...")) return new JsPropertyNode { Kind = JsPropertyKind.Spread, Value = ParseAssignment(allowIn: true) };
        if ((IsWord("get") || IsWord("set")) && IsPropertyKeyStart(PeekToken()))
        {
            var accessor = new JsPropertyNode { Kind = Next().Text == "get" ? JsPropertyKind.Getter : JsPropertyKind.Setter };
            ParsePropertyKey(accessor);
            accessor.Value = new JsFunctionExpr { Function = ParseFunctionRest(accessor.Key ?? "", isMethod: true) };
            return accessor;
        }
        if (IsWord("async") && IsPropertyKeyStart(PeekToken())) throw Unsupported("An async method");
        var keyToken = Cur;
        var node = new JsPropertyNode { Kind = JsPropertyKind.Value };
        ParsePropertyKey(node);
        if (IsPunct("("))
        {
            node.Value = new JsFunctionExpr { Function = ParseFunctionRest(node.Key ?? "", isMethod: true) };
            return node;
        }
        if (Eat(":"))
        {
            node.Value = ParseAssignment(allowIn: true);
            return node;
        }
        // {name}: the shorthand for {name: name}
        if (keyToken.Kind != JsTokenKind.Identifier || Reserved.Contains(keyToken.Text) || node.ComputedKey is not null) throw Unexpected();
        if (keyToken.Text == "arguments") MarkArguments();
        node.Value = new JsIdentifierExpr { Name = keyToken.Text };
        return node;
    }

    private void ParsePropertyKey(JsPropertyNode node)
    {
        var t = Cur;
        switch (t.Kind)
        {
            case JsTokenKind.Identifier or JsTokenKind.String:
                Next();
                node.Key = t.Text;
                return;
            case JsTokenKind.Number:
                Next();
                node.Key = JsEngine.NumberToString(t.Number);
                return;
        }
        Expect("[");
        node.ComputedKey = ParseAssignment(allowIn: true);
        Expect("]");
    }

    /// <summary>After the keyword "function".</summary>
    private JsExpr ParseFunctionExpression()
    {
        if (IsPunct("*")) throw Unsupported("A generator");
        string? name = Cur.Kind == JsTokenKind.Identifier ? ExpectIdentifier() : null;
        var node = ParseFunctionRest(name ?? "", isMethod: false);
        node.SelfName = name;
        return new JsFunctionExpr { Function = node };
    }

    /// <summary>The parameters and body of a function or method.</summary>
    private JsFunctionNode ParseFunctionRest(string name, bool isMethod)
    {
        var node = new JsFunctionNode { Name = name, IsMethod = isMethod };
        _bodies.Add(node.Body);
        var saved = EnterContext(node.Body.Functions, inBlock: false);
        try
        {
            ParseParameters(node);
            ParseFunctionBody(node);
        }
        finally
        {
            LeaveContext(saved);
            _bodies.RemoveAt(_bodies.Count - 1);
        }
        return node;
    }

    private void ParseParameters(JsFunctionNode node)
    {
        Expect("(");
        while (!Eat(")"))
        {
            var p = new JsParameter { IsRest = Eat("...") };
            if (IsPunct("[") || IsPunct("{")) throw Unsupported("Destructuring");
            p.Name = ExpectIdentifier();
            if (!p.IsRest && Eat("=")) p.Default = ParseAssignment(allowIn: true);
            node.Parameters.Add(p);
            if (!IsPunct(")")) Expect(",");
        }
    }

    private void ParseFunctionBody(JsFunctionNode node)
    {
        Expect("{");
        while (!Eat("}"))
        {
            if (Cur.Kind == JsTokenKind.Eof) throw Unexpected();
            node.Body.Statements.Add(ParseStatement());
        }
    }

    /// <summary>An arrow function starts here: a name, or a parenthesised list, followed by => on the same line.</summary>
    private bool IsArrowAhead()
    {
        var t = Cur;
        if (t.Kind == JsTokenKind.Identifier && !Reserved.Contains(t.Text))
        {
            var next = PeekToken();
            return next.IsPunct("=>") && !next.NewlineBefore;
        }
        if (!t.IsPunct("(")) return false;
        int depth = 0;
        for (int i = _p; i < _t.Count; i++)
        {
            var k = _t[i];
            if (k.Kind == JsTokenKind.Eof) return false;
            if (k.Kind != JsTokenKind.Punctuator) continue;
            if (k.Text is "(" or "[" or "{") depth++;
            else if (k.Text is ")" or "]" or "}" && --depth == 0)
            {
                var after = _t[Math.Min(i + 1, _t.Count - 1)];
                return after.IsPunct("=>") && !after.NewlineBefore;
            }
        }
        return false;
    }

    private JsExpr ParseArrow(bool allowIn)
    {
        var node = new JsFunctionNode { IsArrow = true };
        node.Body.IsArrow = true;
        _bodies.Add(node.Body);
        var saved = EnterContext(node.Body.Functions, inBlock: false);
        try
        {
            if (Cur.Kind == JsTokenKind.Identifier) node.Parameters.Add(new JsParameter { Name = Next().Text });
            else ParseParameters(node);
            Expect("=>");
            if (IsPunct("{")) ParseFunctionBody(node);
            else node.ExpressionBody = ParseAssignment(allowIn);
        }
        finally
        {
            LeaveContext(saved);
            _bodies.RemoveAt(_bodies.Count - 1);
        }
        return new JsFunctionExpr { Function = node };
    }
}
