namespace Aspose.Pdf.Scripting;

// The engine's values are plain CLR objects: JsUndefined.Value for undefined, null for null, bool,
// double (every number), string, and JsObject (plain objects, arrays, functions, errors, dates,
// regular expressions and the host objects a caller supplies).

/// <summary>JavaScript's <c>undefined</c>; a CLR null stands for JavaScript's <c>null</c>.</summary>
internal sealed class JsUndefined
{
    public static readonly JsUndefined Value = new();

    private JsUndefined() { }

    public override string ToString() => "undefined";
}

/// <summary>How far an engine lets the scripts it runs go: a run that passes one of these is stopped
/// (<see cref="JsLimitExceededException"/>), and no script can catch that.</summary>
internal sealed class JsLimits
{
    private const long DefaultMaxSteps = 10_000_000;
    private const int DefaultMaxCallDepth = 128;
    private const int DefaultMaxNesting = 160;
    private const int DefaultMaxStringLength = 1 << 24;
    private const int DefaultMaxArrayLength = 1 << 22;

    public static readonly JsLimits Default = new();

    /// <summary>Statements, loop turns and calls one run may take.</summary>
    public long MaxSteps { get; init; } = DefaultMaxSteps;

    /// <summary>Calls one inside another before a RangeError.</summary>
    public int MaxCallDepth { get; init; } = DefaultMaxCallDepth;

    /// <summary>Brackets, blocks and operators one inside another that the parser reads.</summary>
    public int MaxNesting { get; init; } = DefaultMaxNesting;

    /// <summary>Characters a string may grow to.</summary>
    public int MaxStringLength { get; init; } = DefaultMaxStringLength;

    /// <summary>Elements an array may grow to.</summary>
    public int MaxArrayLength { get; init; } = DefaultMaxArrayLength;
}

// The engine's exceptions stay internal: a host inside the library catches them, nothing outside sees them.
#pragma warning disable S3871
/// <summary>A value a script threw (or an error the engine raised for it), carried up the CLR stack
/// until a script's catch takes it or it leaves the run.</summary>
internal sealed class JsThrowException : Exception
{
    public JsThrowException(object? value, string message) : base(message) { Value = value; }

    /// <summary>The thrown value.</summary>
    public object? Value { get; }
}

/// <summary>A run stopped because it passed one of its <see cref="JsLimits"/>.</summary>
internal sealed class JsLimitExceededException : Exception
{
    public JsLimitExceededException(string message) : base(message) { }
}

/// <summary>Source text that is not a program the parser reads.</summary>
internal sealed class JsSyntaxException : Exception
{
    public JsSyntaxException(string message, int line) : base(message + " (line " + line + ")") { Line = line; }

    /// <summary>The line the parser stopped on, from 1.</summary>
    public int Line { get; }
}

#pragma warning restore S3871

/// <summary>A getter and a setter standing for one property's value.</summary>
internal sealed class JsAccessor
{
    public JsFunction? Getter;
    public JsFunction? Setter;

    public object? Get(object? receiver) => Getter is null ? JsUndefined.Value : Getter.Call(receiver, Array.Empty<object?>());

    public void Set(object? receiver, object? value) => Setter?.Call(receiver, new[] { value });
}
