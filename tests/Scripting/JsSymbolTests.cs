using Aspose.Pdf.Scripting;
using Xunit;

namespace Aspose.Pdf.Tests.Scripting;

/// <summary>Symbols and the iteration they key: each case is a program and the string its last expression
/// converts to.</summary>
public class JsSymbolTests
{
    private static string Eval(string source)
    {
        var engine = new JsEngine();
        return engine.ToString(engine.Execute(source));
    }

    /// <summary>A symbol is a value of its own type, unlike every other symbol but the one a registry key names; it has a
    /// description, converts to a string only when asked to by name and to a number never, and is not written to JSON.</summary>
    [Theory]
    [InlineData("typeof Symbol() + ':' + typeof Symbol.iterator + ':' + typeof Object(Symbol())", "symbol:symbol:object")]
    [InlineData("Symbol('a').toString() + Symbol().toString() + String(Symbol('b'))", "Symbol(a)Symbol()Symbol(b)")]
    [InlineData("var s = Symbol('d'); [s.description, Symbol().description, s === s, Symbol('d') === Symbol('d'), s == s].join()", "d,,true,false,true")]
    [InlineData("[Symbol.for('k') === Symbol.for('k'), Symbol.keyFor(Symbol.for('k')), Symbol.keyFor(Symbol('k')), Symbol.for('k') === Symbol('k')].join()", "true,k,,false")]
    [InlineData("try { new Symbol(); 'made' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("try { Symbol() + ''; 'joined' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("try { +Symbol(); 'a number' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("var s = Symbol('x'); [!!s, s ? 1 : 2, Object(s) == s, Object(s) === s, Object(s) instanceof Symbol, s.valueOf() === s].join()", "true,1,true,false,true,true")]
    [InlineData("Object.prototype.toString.call(Symbol()) + Symbol.prototype[Symbol.toStringTag]", "[object Symbol]Symbol")]
    [InlineData("JSON.stringify({ a: Symbol('q'), b: [Symbol('r')] }) + JSON.stringify(Symbol('s'))", "{\"b\":[null]}undefined")]
    [InlineData("[Symbol.iterator.toString(), Symbol.asyncIterator.description, Symbol.hasInstance.toString(), typeof Symbol.species, Symbol.keyFor(Symbol.iterator)].join()", "Symbol(Symbol.iterator),Symbol.asyncIterator,Symbol(Symbol.hasInstance),symbol,")]
    public void ASymbol_IsAValueOfItsOwnKind(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A property keyed by a symbol is read, written, deleted, inherited and copied as any other, and is listed only
    /// where symbols are asked for: not among the keys, the names, the entries or a for-in's turns.</summary>
    [Theory]
    [InlineData("var s = Symbol('k'), o = {}; o[s] = 1; o.a = 2; [o[s], Object.keys(o).join(), JSON.stringify(o), s in o, o.hasOwnProperty(s), Object.getOwnPropertyNames(o).join()].join('|')", "1|a|{\"a\":2}|true|true|a")]
    [InlineData("var s = Symbol('k'), o = {}; o[s] = 1; var n = 0; for (var k in o) n++; [n, Object.getOwnPropertySymbols(o).length, Object.getOwnPropertySymbols(o)[0] === s].join()", "0,1,true")]
    [InlineData("var s = Symbol('k'), o = {}; o[s] = 1; delete o[s]; [s in o, Object.getOwnPropertySymbols(o).length].join()", "false,0")]
    [InlineData("var a = Symbol('a'), b = Symbol('a'), o = {}; o[a] = 1; o[b] = 2; [o[a], o[b], Object.getOwnPropertySymbols(o).length].join()", "1,2,2")]
    [InlineData("var s = Symbol('k'), o = { a: 1 }; o[s] = 2; var c = Object.assign({}, o); [c[s], c.a].join()", "2,1")]
    [InlineData("var s = Symbol('k'), o = {}; Object.defineProperty(o, s, { value: 5, enumerable: false }); var c = Object.assign({}, o); [o[s], c[s], Object.getOwnPropertySymbols(o).length].join()", "5,,1")]
    [InlineData("var s = Symbol('k'); function P() {} P.prototype[s] = 'up'; [new P()[s], s in new P(), new P().hasOwnProperty(s)].join()", "up,true,false")]
    [InlineData("var s = Symbol('m'), o = { v: 3 }; o[s] = function () { return this.v; }; o[s]()", "3")]
    [InlineData("var s = Symbol('k'), o = {}; o[s] = 1; Object.entries(o).length + ':' + Object.values(o).length", "0:0")]
    [InlineData("var s = Symbol.for('k'), o = {}; o[s] = 7; o[Symbol.for('k')]", "7")]
    [InlineData("var s = Symbol('k'), o = { [s]: 4, ['a' + 1]: 5 }; [o[s], o.a1].join()", "4,5")]
    [InlineData("var o = {}; o[Symbol('z')] = 1; Object.freeze(o); o[Object.getOwnPropertySymbols(o)[0]] = 2; o[Object.getOwnPropertySymbols(o)[0]]", "1")]
    public void ASymbol_KeysAPropertyNoNameReaches(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>What is walked - by a for-of, a spread, Array.from, a set's or a typed array's making - is walked through
    /// the method its iterator symbol keys: arrays, strings, maps, sets and typed arrays have one, an iterator is its
    /// own, and an object given one is walked as it says.</summary>
    [Theory]
    [InlineData("var it = [1, 2][Symbol.iterator](); [it.next().value, it.next().value, it.next().done, it[Symbol.iterator]() === it].join()", "1,2,true,true")]
    [InlineData("var it = 'ab'[Symbol.iterator](); it.next().value + it.next().value + it.next().done", "abtrue")]
    [InlineData("var m = new Map([[1, 'a'], [2, 'b']]); var it = m[Symbol.iterator](); it.next().value.join() + '|' + [m[Symbol.iterator] === m.entries, new Set()[Symbol.iterator] === Set.prototype.values, Array.prototype[Symbol.iterator] === Array.prototype.values].join()", "1,a|true,true,true")]
    [InlineData("var o = {}; o[Symbol.iterator] = function () { var i = 0; return { next: function () { return i < 3 ? { value: i++ * 2, done: false } : { value: undefined, done: true }; } }; }; Array.from(o).join()", "0,2,4")]
    [InlineData("var o = {}; o[Symbol.iterator] = function () { var i = 0; return { next: function () { return i < 3 ? { value: i++ * 2, done: false } : { value: undefined, done: true }; } }; }; var s = ''; for (var v of o) s += v; s", "024")]
    [InlineData("var o = {}; o[Symbol.iterator] = function () { var i = 0; return { next: function () { return i < 3 ? { value: i++ * 2, done: false } : { value: undefined, done: true }; } }; }; new Set(o).size + ':' + new Uint8Array(o).join()", "3:0,2,4")]
    [InlineData("var o = {}; o[Symbol.iterator] = function () { var i = 0; return { next: function () { return i < 3 ? { value: i++ * 2, done: false } : { value: undefined, done: true }; } }; }; Math.max(...o) + ':' + [...o, 9].length", "4:4")]
    [InlineData("var a = [3, 4]; var ks = a.keys(), es = a.entries(); [ks.next().value, es.next().value.join(), Array.from(a.entries()).join('|')].join(';')", "0;0,3;0,3|1,4")]
    [InlineData("var it = new Map([['k', 'v']]).keys(); [typeof it.next, it[Symbol.iterator]() === it, it.next().value, it.next().done].join()", "function,true,k,true")]
    [InlineData("var o = { length: 2, 0: 'x', 1: 'y' }; Array.from(o).join()", "x,y")]
    [InlineData("var o = {}; o[Symbol.iterator] = function () { return [7, 8][Symbol.iterator](); }; Array.from(o).join()", "7,8")]
    [InlineData("var t = new Uint8Array([5, 6]); var it = t[Symbol.iterator](); [it.next().value, Array.from(t.entries()).join('|'), t[Symbol.iterator] === t.values].join(';')", "5;0,5|1,6;true")]
    [InlineData("var o = {}; o[Symbol.iterator] = 5; try { Array.from(o); 'made' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("var s = new Set([1, 2]); var n = 0; for (var v of s) n += v; for (var e of new Map([[3, 4]])) n += e[0] + e[1]; for (var c of 'ab') n += c; n", "10ab")]
    public void AnObjectWithAnIteratorMethod_IsWalkedByIt(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>The tag in an object's default string, the conversion to a primitive value and the instanceof test ask the
    /// object for the method or value its well-known symbol keys.</summary>
    [Theory]
    [InlineData("function T() {} T.prototype[Symbol.toStringTag] = 'Tagged'; Object.prototype.toString.call(new T()) + String(new T())", "[object Tagged][object Tagged]")]
    [InlineData("var o = {}; o[Symbol.toPrimitive] = function (hint) { return hint === 'number' ? 42 : hint === 'string' ? 'str' : 'def'; }; [+o, `${o}`, o + '', o * 2, String(o)].join()", "42,str,def,84,str")]
    [InlineData("Object.prototype.toString.call(new Map()) + Object.prototype.toString.call(new Set()) + Object.prototype.toString.call(Symbol.iterator)", "[object Map][object Set][object Symbol]")]
    [InlineData("var C = {}; C[Symbol.hasInstance] = function (v) { return v === 1; }; (1 instanceof C) + ':' + (2 instanceof C)", "true:false")]
    [InlineData("var C = {}; Object.defineProperty(C, Symbol.hasInstance, { value: function (v) { return v > 1; } }); (2 instanceof C) + ':' + (1 instanceof C)", "true:false")]
    [InlineData("function F() {} var o = { [Symbol.hasInstance]: function () { return true; } }; [null instanceof o, new F() instanceof F, {} instanceof F].join()", "true,true,false")]
    [InlineData("try { 1 instanceof {}; 'asked' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("var own = Function.prototype[Symbol.hasInstance]; [typeof own, own.call(Array, []), own.call(Array, {}), own.call({}, []), Symbol.hasInstance in Function.prototype, Object.keys(Function.prototype).length].join()", "function,true,false,false,true,0")]
    [InlineData("function A() {} function B() {} B.prototype = Object.create(A.prototype); var bound = A.bind(null); [new B() instanceof A, new A() instanceof B, new B() instanceof bound, 1 instanceof A].join()", "true,false,true,false")]
    public void AWellKnownSymbol_IsAskedForWhereTheLanguageSaysSo(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}
