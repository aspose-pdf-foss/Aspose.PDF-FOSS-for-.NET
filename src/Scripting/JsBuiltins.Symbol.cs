namespace Aspose.Pdf.Scripting;

// Symbol, and the protocols its well-known symbols name: an object's own iterator, its tag, its conversion.
internal sealed partial class JsEngine
{
    private static readonly string[] WellKnownSymbols =
    {
        "iterator", "asyncIterator", "hasInstance", "toStringTag", "toPrimitive", "species", "unscopables", "isConcatSpreadable",
        "match", "matchAll", "replace", "search", "split",
    };

    /// <summary>Every symbol made, by the key text objects keep its property under.</summary>
    private readonly Dictionary<string, JsSymbol> _symbols = new(StringComparer.Ordinal);

    /// <summary>The symbols Symbol.for hands out, one per key.</summary>
    private readonly Dictionary<string, JsSymbol> _sharedSymbols = new(StringComparer.Ordinal);

    internal JsObject SymbolPrototype { get; private set; } = null!;

    /// <summary>Symbol.iterator: the method that makes an object's iterator.</summary>
    internal JsSymbol IteratorSymbol { get; private set; } = null!;

    /// <summary>Symbol.toStringTag: the name Object.prototype.toString gives an object.</summary>
    internal JsSymbol ToStringTagSymbol { get; private set; } = null!;

    /// <summary>Symbol.toPrimitive: the method that converts an object to a primitive value.</summary>
    internal JsSymbol ToPrimitiveSymbol { get; private set; } = null!;

    /// <summary>Symbol.hasInstance: the method that answers instanceof for the object on its right.</summary>
    internal JsSymbol HasInstanceSymbol { get; private set; } = null!;

    /// <summary>Function.prototype[Symbol.hasInstance]: the answer every function gives unless it has its own.</summary>
    internal JsFunction OrdinaryHasInstance { get; private set; } = null!;

    /// <summary>Whether a script has used Symbol.hasInstance as a property key. Until one has, no object can
    /// answer instanceof itself, and the operator does not look for the method.</summary>
    internal bool HasInstanceKeyed { get; private set; }

    /// <summary>The key text an object keeps a symbol's property under.</summary>
    private string KeyOf(JsSymbol symbol)
    {
        if (ReferenceEquals(symbol, HasInstanceSymbol)) HasInstanceKeyed = true;
        return symbol.Key;
    }

    private void InstallSymbol()
    {
        SymbolPrototype = new JsObject(ObjectPrototype);
        var ctor = Constructor("Symbol", 0, SymbolPrototype, (_, a) => NewSymbol(Arg(a, 0) is JsUndefined ? null : ToString(Arg(a, 0))), null);
        foreach (var name in WellKnownSymbols) ctor.DefineHidden(name, NewSymbol("Symbol." + name));
        IteratorSymbol = (JsSymbol)ctor.Get("iterator")!;
        ToStringTagSymbol = (JsSymbol)ctor.Get("toStringTag")!;
        ToPrimitiveSymbol = (JsSymbol)ctor.Get("toPrimitive")!;
        HasInstanceSymbol = (JsSymbol)ctor.Get("hasInstance")!;
        OrdinaryHasInstance = NewFunction("[Symbol.hasInstance]", 1, (t, a) => JsBoolean.Of(IsInstanceOf(Arg(a, 0), t)));
        FunctionPrototype.DefineHidden(HasInstanceSymbol.Key, OrdinaryHasInstance);
        Method(ctor, "for", 1, (_, a) =>
        {
            var key = ToString(Arg(a, 0));
            if (!_sharedSymbols.TryGetValue(key, out var shared)) _sharedSymbols[key] = shared = NewSymbol(key);
            return shared;
        });
        Method(ctor, "keyFor", 1, (_, a) =>
        {
            if (Arg(a, 0) is not JsSymbol symbol) throw TypeError(ToString(Arg(a, 0)) + " is not a symbol");
            return _sharedSymbols.ContainsValue(symbol) ? symbol.Description : JsUndefined.Value;
        });
        Method(SymbolPrototype, "toString", 0, (t, _) => ThisSymbol(t).ToString());
        Method(SymbolPrototype, "valueOf", 0, (t, _) => ThisSymbol(t));
        Getter(SymbolPrototype, "description", t => ThisSymbol(t).Description ?? (object)JsUndefined.Value);
        SymbolPrototype.DefineHidden(ToStringTagSymbol.Key, "Symbol");
    }

    internal JsSymbol NewSymbol(string? description)
    {
        var symbol = new JsSymbol(description, _symbols.Count);
        _symbols[symbol.Key] = symbol;
        return symbol;
    }

    private JsSymbol ThisSymbol(object? thisValue) => thisValue switch
    {
        JsSymbol symbol => symbol,
        JsPrimitiveObject { Primitive: JsSymbol boxed } => boxed,
        _ => throw TypeError("Symbol.prototype method called on a value that is not a symbol"),
    };

    /// <summary>The name Object.prototype.toString gives an object: its tag when it has one, else its kind.</summary>
    private string TagOf(JsObject o) => o.Get(ToStringTagSymbol.Key) as string ?? o.ClassName;

    /// <summary>An object a for-of, a spread and Array.from can walk: one that makes an iterator for itself.</summary>
    private bool IsIterable(JsObject o) => o.Get(IteratorSymbol.Key) switch
    {
        JsFunction => true,
        null or JsUndefined => false,
        _ => throw TypeError("The Symbol.iterator property is not a function"),
    };

    /// <summary>What the iterator an object makes for itself yields: its next() is asked until it says done.</summary>
    private IEnumerable<object?> IterateByProtocol(JsObject subject, JsFunction method)
    {
        if (method.Call(subject, Array.Empty<object?>()) is not JsObject iterator) throw TypeError("Result of the Symbol.iterator method is not an object");
        if (iterator.Get("next") is not JsFunction next) throw TypeError("The iterator has no next method");
        while (true)
        {
            if (next.Call(iterator, Array.Empty<object?>()) is not JsObject step) throw TypeError("Iterator result is not an object");
            if (ToBoolean(step.Get("done"))) yield break;
            yield return step.Get("value");
        }
    }
}
