namespace Aspose.Pdf.Scripting;

/// <summary>Reads tokens into the statement and expression trees the engine runs: ES5 with let and
/// const, arrow functions, template literals, default and rest parameters, spread, optional
/// chaining and the logical assignments. Classes, generators, async functions, destructuring,
/// modules and with are not read: a script using them is a syntax error.</summary>
internal sealed partial class JsParser
{
    /// <summary>Words that never name a variable.</summary>
    private static readonly HashSet<string> Reserved = new(StringComparer.Ordinal)
    {
        "break", "case", "catch", "class", "const", "continue", "debugger", "default", "delete", "do", "else", "enum",
        "export", "extends", "false", "finally", "for", "function", "if", "import", "in", "instanceof", "new", "null",
        "return", "super", "switch", "this", "throw", "true", "try", "typeof", "var", "void", "while", "with",
    };

    private readonly JsLexer _lexer;

    /// <summary>The token being read.</summary>
    private JsToken _cur;
    private readonly int _maxNesting;
    private readonly List<JsFunctionBody> _bodies = new();
    private int _depth;

    /// <summary>Where the function declarations of the block being read go.</summary>
    private List<JsFunctionDeclStmt> _blockFunctions = new();

    /// <summary>The block being read declares let or const.</summary>
    private bool _blockLexical;

    /// <summary>The statements being read stand inside a block, not at a function's top level.</summary>
    private bool _inBlock;

    /// <summary>How many with statements the code being read stands inside: a call by a bare name there may
    /// be a method of the with object.</summary>
    private int _withDepth;

    private JsParser(string source, int maxNesting)
    {
        _lexer = new JsLexer(source);
        _cur = _lexer.Ahead(0);
        _maxNesting = maxNesting;
    }

    public static JsFunctionBody ParseProgram(string source, JsLimits limits)
        => new JsParser(source, limits.MaxNesting).Program();

    private JsFunctionBody Program()
    {
        var body = new JsFunctionBody();
        _bodies.Add(body);
        _blockFunctions = body.Functions;
        while (Cur.Kind != JsTokenKind.Eof) body.Statements.Add(ParseStatement());
        return body;
    }

    private ref readonly JsToken Cur => ref _cur;

    private JsToken PeekToken() => _lexer.Ahead(1);

    private JsToken Next()
    {
        var t = _cur;
        _lexer.Advance();
        _cur = _lexer.Ahead(0);
        return t;
    }

    private bool IsPunct(string p) => Cur.IsPunct(p);

    private bool IsWord(string w) => Cur.IsWord(w);

    private bool Eat(string p)
    {
        if (!IsPunct(p)) return false;
        Next();
        return true;
    }

    private void Expect(string p)
    {
        if (!Eat(p)) throw Unexpected();
    }

    private JsSyntaxException Unexpected()
        => new(Cur.Kind == JsTokenKind.Eof ? "Unexpected end of input" : "Unexpected token '" + Cur + "'", Cur.Line);

    private JsSyntaxException Unsupported(string what) => new(what + " is not supported", Cur.Line);

    /// <summary>A statement ends at a semicolon, or where one may be left out: before a closing
    /// brace, at the end, or at a line break.</summary>
    private void ConsumeSemicolon()
    {
        if (Eat(";") || IsPunct("}") || Cur.Kind == JsTokenKind.Eof || Cur.NewlineBefore) return;
        throw Unexpected();
    }

    private void Enter()
    {
        if (++_depth > _maxNesting) throw new JsSyntaxException("The script nests too deep", Cur.Line);
    }

    private void Leave() => _depth--;

    private string ExpectIdentifier()
    {
        if (Cur.Kind != JsTokenKind.Identifier || Reserved.Contains(Cur.Text)) throw Unexpected();
        return Next().Text;
    }

    private JsFunctionBody CurrentBody => _bodies[_bodies.Count - 1];

    private void AddVarName(string name)
    {
        var names = CurrentBody.VarNames;
        if (!names.Contains(name)) names.Add(name);
    }

    /// <summary>The function whose arguments object a use of "arguments" reads: the nearest one that is not an arrow.</summary>
    private void MarkArguments()
    {
        for (int i = _bodies.Count - 1; i > 0; i--)
        {
            if (_bodies[i].IsArrow) continue;
            _bodies[i].UsesArguments = true;
            return;
        }
    }

    private readonly struct BlockContext
    {
        public BlockContext(List<JsFunctionDeclStmt> functions, bool lexical, bool inBlock)
        {
            Functions = functions;
            Lexical = lexical;
            InBlock = inBlock;
        }

        public List<JsFunctionDeclStmt> Functions { get; }

        public bool Lexical { get; }

        public bool InBlock { get; }
    }

    private BlockContext EnterContext(List<JsFunctionDeclStmt> functions, bool inBlock)
    {
        var saved = new BlockContext(_blockFunctions, _blockLexical, _inBlock);
        _blockFunctions = functions;
        _blockLexical = false;
        _inBlock = inBlock;
        return saved;
    }

    private void LeaveContext(BlockContext saved)
    {
        _blockFunctions = saved.Functions;
        _blockLexical = saved.Lexical;
        _inBlock = saved.InBlock;
    }

    // ---- statements ----

    private JsStmt ParseStatement()
    {
        Enter();
        try
        {
            int line = Cur.Line;
            var statement = ParseStatementCore();
            statement.Line = line;
            return statement;
        }
        finally { Leave(); }
    }

    private JsStmt ParseStatementCore()
    {
        if (IsPunct("{")) return ParseBlock();
        if (Eat(";")) return new JsEmptyStmt();
        if (Cur.Kind == JsTokenKind.Identifier && ParseKeywordStatement() is { } keyword) return keyword;
        var expression = ParseExpression();
        ConsumeSemicolon();
        return new JsExpressionStmt { Expression = expression };
    }

    private JsStmt? ParseKeywordStatement()
    {
        switch (Cur.Text)
        {
            case "var": return ParseDeclarationStatement(JsDeclarationKind.Var);
            case "let" when StartsLetDeclaration(): return ParseDeclarationStatement(JsDeclarationKind.Let);
            case "const": return ParseDeclarationStatement(JsDeclarationKind.Const);
            case "function": return ParseFunctionDeclaration();
            case "if": return ParseIf();
            case "for": return ParseFor();
            case "while": return ParseWhile();
            case "do": return ParseDoWhile();
            case "return": return ParseReturn();
            case "break" or "continue": return ParseJump();
            case "throw": return ParseThrow();
            case "try": return ParseTry();
            case "switch": return ParseSwitch();
            case "debugger": Next(); ConsumeSemicolon(); return new JsEmptyStmt();
            case "with": return ParseWith();
            case "class" or "import" or "export": throw Unsupported("'" + Cur.Text + "'");
            case "async" when PeekToken().IsWord("function"): throw Unsupported("An async function");
        }
        if (!Reserved.Contains(Cur.Text) && PeekToken().IsPunct(":")) return ParseLabeled();
        return null;
    }

    private bool StartsLetDeclaration()
    {
        var next = PeekToken();
        return next.Kind == JsTokenKind.Identifier || next.IsPunct("[") || next.IsPunct("{");
    }

    private JsBlockStmt ParseBlock()
    {
        Expect("{");
        var block = new JsBlockStmt();
        var saved = EnterContext(block.Functions, inBlock: true);
        try
        {
            while (!Eat("}"))
            {
                if (Cur.Kind == JsTokenKind.Eof) throw Unexpected();
                block.Body.Add(ParseStatement());
            }
            block.NeedsScope = _blockLexical || block.Functions.Count > 0;
        }
        finally { LeaveContext(saved); }
        return block;
    }

    private JsVarDeclStmt ParseDeclarationStatement(JsDeclarationKind kind)
    {
        var declaration = ParseDeclarations(kind, allowIn: true, inForHead: false);
        ConsumeSemicolon();
        return declaration;
    }

    private JsVarDeclStmt ParseDeclarations(JsDeclarationKind kind, bool allowIn, bool inForHead)
    {
        Next();
        var declaration = new JsVarDeclStmt { Kind = kind };
        do
        {
            if (IsPunct("[") || IsPunct("{")) throw Unsupported("Destructuring");
            var d = new JsDeclarator { Name = ExpectIdentifier() };
            if (Eat("=")) d.Init = ParseAssignment(allowIn);
            else if (kind == JsDeclarationKind.Const && !inForHead) throw new JsSyntaxException("Missing initializer in const declaration", Cur.Line);
            declaration.Declarations.Add(d);
            if (kind == JsDeclarationKind.Var)
            {
                AddVarName(d.Name);
                d.Variable = new JsIdentifierExpr { Name = d.Name };
            }
            else _blockLexical = true;
        } while (Eat(","));
        return declaration;
    }

    private JsStmt ParseFunctionDeclaration()
    {
        Next();
        if (IsPunct("*")) throw Unsupported("A generator");
        var name = ExpectIdentifier();
        var statement = new JsFunctionDeclStmt { Function = ParseFunctionRest(name, isMethod: false), InBlock = _inBlock };
        _blockFunctions.Add(statement);
        if (_inBlock) AddVarName(name);
        return statement;
    }

    private JsIfStmt ParseIf()
    {
        Next();
        Expect("(");
        var statement = new JsIfStmt { Test = ParseExpression() };
        Expect(")");
        statement.Then = ParseStatement();
        if (IsWord("else"))
        {
            Next();
            statement.Else = ParseStatement();
        }
        return statement;
    }

    private JsStmt ParseWhile()
    {
        Next();
        Expect("(");
        var loop = new JsWhileStmt { Test = ParseExpression() };
        Expect(")");
        loop.Body = ParseStatement();
        return loop;
    }

    /// <summary>with (object) statement: the statement reads the object's properties as names.</summary>
    private JsStmt ParseWith()
    {
        Next();
        Expect("(");
        var statement = new JsWithStmt { Subject = ParseExpression() };
        Expect(")");
        _withDepth++;
        try { statement.Body = ParseStatement(); }
        finally { _withDepth--; }
        return statement;
    }

    private JsStmt ParseDoWhile()
    {
        Next();
        var loop = new JsWhileStmt { Body = ParseStatement(), TestAfter = true };
        if (!IsWord("while")) throw Unexpected();
        Next();
        Expect("(");
        loop.Test = ParseExpression();
        Expect(")");
        Eat(";");
        return loop;
    }

    private JsStmt ParseFor()
    {
        Next();
        if (IsWord("await")) throw Unsupported("for await");
        Expect("(");
        JsStmt? init = null;
        if (IsWord("var") || IsWord("const") || (IsWord("let") && StartsLetDeclaration()))
        {
            var kind = Cur.Text switch { "var" => JsDeclarationKind.Var, "let" => JsDeclarationKind.Let, _ => JsDeclarationKind.Const };
            var declaration = ParseDeclarations(kind, allowIn: false, inForHead: true);
            if ((IsWord("in") || IsWord("of")) && declaration.Declarations.Count == 1)
                return ParseForIn(new JsForInStmt { Kind = kind, Name = declaration.Declarations[0].Name });
            init = declaration;
        }
        else if (!IsPunct(";"))
        {
            var expression = ParseExpression(allowIn: false);
            if (IsWord("in") || IsWord("of"))
            {
                if (expression is not (JsIdentifierExpr or JsMemberExpr)) throw new JsSyntaxException("Invalid left-hand side in for loop", Cur.Line);
                return ParseForIn(new JsForInStmt { Target = expression });
            }
            init = new JsExpressionStmt { Expression = expression };
        }
        return ParseForRest(init);
    }

    private JsForStmt ParseForRest(JsStmt? init)
    {
        Expect(";");
        var loop = new JsForStmt { Init = init };
        if (!IsPunct(";")) loop.Test = ParseExpression();
        Expect(";");
        if (!IsPunct(")")) loop.Update = ParseExpression();
        Expect(")");
        if (init is JsVarDeclStmt { Kind: not JsDeclarationKind.Var } lexical) loop.LetNames = lexical.Names.ToList();
        loop.Body = ParseStatement();
        return loop;
    }

    private JsForInStmt ParseForIn(JsForInStmt loop)
    {
        loop.IsOf = Next().Text == "of";
        loop.Subject = loop.IsOf ? ParseAssignment(allowIn: true) : ParseExpression();
        Expect(")");
        loop.Body = ParseStatement();
        return loop;
    }

    private JsStmt ParseReturn()
    {
        Next();
        var statement = new JsReturnStmt();
        if (!IsPunct(";") && !IsPunct("}") && Cur.Kind != JsTokenKind.Eof && !Cur.NewlineBefore) statement.Value = ParseExpression();
        ConsumeSemicolon();
        return statement;
    }

    private JsStmt ParseJump()
    {
        var statement = new JsJumpStmt { IsContinue = Next().Text == "continue" };
        if (Cur.Kind == JsTokenKind.Identifier && !Cur.NewlineBefore && !Reserved.Contains(Cur.Text)) statement.Label = Next().Text;
        ConsumeSemicolon();
        return statement;
    }

    private JsStmt ParseThrow()
    {
        Next();
        if (Cur.NewlineBefore) throw new JsSyntaxException("Illegal newline after throw", Cur.Line);
        var statement = new JsThrowStmt { Value = ParseExpression() };
        ConsumeSemicolon();
        return statement;
    }

    private JsStmt ParseTry()
    {
        int line = Next().Line;
        var statement = new JsTryStmt { Block = ParseBlock() };
        if (IsWord("catch"))
        {
            Next();
            if (Eat("("))
            {
                statement.CatchName = ExpectIdentifier();
                Expect(")");
            }
            statement.Handler = ParseBlock();
        }
        if (IsWord("finally"))
        {
            Next();
            statement.Finalizer = ParseBlock();
        }
        if (statement.Handler is null && statement.Finalizer is null) throw new JsSyntaxException("Missing catch or finally after try", line);
        return statement;
    }

    private JsStmt ParseSwitch()
    {
        Next();
        Expect("(");
        var statement = new JsSwitchStmt { Discriminant = ParseExpression() };
        Expect(")");
        Expect("{");
        var saved = EnterContext(statement.Functions, inBlock: true);
        try
        {
            while (!Eat("}")) statement.Cases.Add(ParseCase());
            statement.NeedsScope = _blockLexical || statement.Functions.Count > 0;
        }
        finally { LeaveContext(saved); }
        return statement;
    }

    private (JsExpr? Test, List<JsStmt> Body) ParseCase()
    {
        JsExpr? test = null;
        if (IsWord("case"))
        {
            Next();
            test = ParseExpression();
        }
        else if (IsWord("default")) Next();
        else throw Unexpected();
        Expect(":");
        var body = new List<JsStmt>();
        while (!IsWord("case") && !IsWord("default") && !IsPunct("}"))
        {
            if (Cur.Kind == JsTokenKind.Eof) throw Unexpected();
            body.Add(ParseStatement());
        }
        return (test, body);
    }

    private JsStmt ParseLabeled()
    {
        var label = Next().Text;
        Expect(":");
        var body = ParseStatement();
        switch (body)
        {
            case JsLoopStmt loop:
                (loop.Labels ??= new List<string>()).Add(label);
                return loop;
            case JsSwitchStmt sw:
                (sw.Labels ??= new List<string>()).Add(label);
                return sw;
            default:
                return new JsLabeledStmt { Label = label, Body = body };
        }
    }
}
