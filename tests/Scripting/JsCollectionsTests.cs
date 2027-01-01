using Aspose.Pdf.Scripting;
using Xunit;

namespace Aspose.Pdf.Tests.Scripting;

/// <summary>The keyed collections, proxies and property descriptors a script library asks the engine for:
/// each case is a program and the string its last expression converts to.</summary>
public class JsCollectionsTests
{
    private static string Eval(string source)
    {
        var engine = new JsEngine();
        return engine.ToString(engine.Execute(source));
    }

    [Theory]
    [InlineData("var m = new Map(); m.set('a', 1).set('b', 2); m.get('a') + m.get('b') + ':' + m.size", "3:2")]
    [InlineData("var m = new Map([['a', 1], ['b', 2]]); m.set('a', 5); [m.size, m.get('a'), m.has('b'), m.has('c'), m.get('c')].join()", "2,5,true,false,")]
    [InlineData("var o = {}, p = {}, m = new Map(); m.set(o, 'o'); m.set(p, 'p'); m.get(o) + m.get(p) + m.has({})", "opfalse")]
    [InlineData("var m = new Map(); m.set(NaN, 'n'); m.set(-0, 'z'); m.set(1, 'one'); m.set('1', 'text'); [m.get(NaN), m.get(0), m.get(1), m.get('1'), m.size].join()", "n,z,one,text,4")]
    [InlineData("var m = new Map(); m.set(null, 'n'); m.set(undefined, 'u'); m.get(null) + m.get(undefined) + m.size", "nu2")]
    [InlineData("var m = new Map([[1, 'a'], [2, 'b'], [3, 'c']]); [m.delete(2), m.delete(2), m.size, Array.from(m.keys()).join('')].join()", "true,false,2,13")]
    [InlineData("var m = new Map([[1, 'a']]); m.clear(); m.size + ':' + m.has(1)", "0:false")]
    [InlineData("var m = new Map([['x', 1], ['y', 2]]), s = ''; m.forEach(function (v, k, all) { s += k + v + (all === m); }); s", "x1truey2true")]
    [InlineData("var m = new Map([['x', 1], ['y', 2]]), s = ''; for (var e of m) s += e[0] + e[1]; s", "x1y2")]
    [InlineData("var m = new Map([['x', 1], ['y', 2]]); Array.from(m.values()).join() + '|' + Array.from(m.entries()).join(';') + '|' + [...m.keys()].join()", "1,2|x,1;y,2|x,y")]
    [InlineData("var it = new Map([['x', 1]]).keys(), a = it.next(), b = it.next(); [a.value, a.done, b.value, b.done].join()", "x,false,,true")]
    [InlineData("Object.prototype.toString.call(new Map()) + Object.prototype.toString.call(new Set()) + (new Map() instanceof Map) + (typeof Map)", "[object Map][object Set]truefunction")]
    public void AMap_KeepsItsEntriesInTheOrderTheyWereAdded_AKeyIsFoundByItsValueOrItsIdentity(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var s = new Set([3, 1, 3, 2, 1]); s.size + ':' + Array.from(s).join('')", "3:312")]
    [InlineData("var s = new Set(); s.add('a').add('b').add('a'); [s.size, s.has('a'), s.has('c'), s.delete('a'), s.size].join()", "2,true,false,true,1")]
    [InlineData("var s = new Set('hello'), t = ''; s.forEach(function (v, k) { t += v + k; }); t + [...s].join('')", "hheelloohelo")]
    [InlineData("var s = new Set([1, 2]), t = ''; for (var v of s) t += v; s.clear(); t + s.size", "120")]
    [InlineData("var s = new Set([1, 2, 3]), seen = []; s.forEach(function (v) { seen.push(v); if (v === 1) { s.delete(2); s.add(4); } }); seen.join()", "1,3,4")]
    [InlineData("Array.from(new Set([NaN, NaN, 0, -0])).length", "2")]
    public void ASet_HoldsEachValueOnce_AWalkGoesOnPastWhatIsTakenOutAndReachesWhatIsAdded(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var k = {}, w = new WeakMap(); w.set(k, 7); [w.get(k), w.has(k), w.has({}), w.delete(k), w.has(k)].join()", "7,true,false,true,false")]
    [InlineData("var k = function () {}, w = new WeakSet(); w.add(k); w.has(k) + ':' + w.has(1) + ':' + (typeof w.forEach) + (typeof w.size)", "true:false:undefinedundefined")]
    [InlineData("try { new WeakMap().set('text', 1); 'set' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("try { Map() } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("try { new Map([1]) } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("try { Map.prototype.get.call({}, 1) } catch (e) { e instanceof TypeError }", "true")]
    public void AWeakCollection_TakesObjectsOnly_AndIsNeitherCountedNorWalked_AMisuseIsATypeError(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var d = Object.getOwnPropertyDescriptor({ a: 1 }, 'a'); [d.value, d.writable, d.enumerable, d.configurable].join()", "1,true,true,true")]
    [InlineData("var runs = 0, o = {}; Object.defineProperty(o, 'x', { get: function () { runs++; return 5; } }); var d = Object.getOwnPropertyDescriptor(o, 'x'); [typeof d.get, d.enumerable, 'value' in d, runs].join()", "function,false,false,0")]
    [InlineData("typeof Object.getOwnPropertyDescriptor({}, 'missing') + ':' + typeof Object.getOwnPropertyDescriptor(Object.create({ a: 1 }), 'a')", "undefined:undefined")]
    [InlineData("var d = Object.getOwnPropertyDescriptors({ a: 1, b: 2 }); Object.keys(d).join() + d.b.value", "a,b2")]
    [InlineData("Object.getOwnPropertySymbols({ a: 1 }).length + ':' + Array.isArray(Object.getOwnPropertySymbols({}))", "0:true")]
    public void APropertyDescriptor_SaysWhatAnOwnPropertyIs_AnAccessorIsDescribedNotRun(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var p = new Proxy({ a: 1 }, { get: function (t, k) { return k in t ? t[k] : 'none:' + k; } }); p.a + ',' + p.b", "1,none:b")]
    [InlineData("var log = [], p = new Proxy({}, { set: function (t, k, v) { log.push(k + '=' + v); t[k] = v * 2; return true; } }); p.x = 4; log.join() + ':' + p.x", "x=4:8")]
    [InlineData("var p = new Proxy({ a: 1 }, { has: function (t, k) { return k === 'ghost'; } }); ('ghost' in p) + ':' + ('a' in p)", "true:false")]
    [InlineData("var gone = [], t = { a: 1 }, p = new Proxy(t, { deleteProperty: function (o, k) { gone.push(k); return delete o[k]; } }); delete p.a; gone.join() + ':' + ('a' in t)", "a:false")]
    [InlineData("var p = new Proxy({ a: 1, b: 2 }, { ownKeys: function () { return ['b']; } }); Object.keys(p).join()", "b")]
    [InlineData("var t = { a: 1 }, p = new Proxy(t, {}); p.b = 2; [p.a, t.b, 'b' in p, Object.keys(p).join('')].join()", "1,2,true,ab")]
    [InlineData("try { new Proxy(1, {}) } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("var o = {}; o.constructor === Object", "true")]
    public void AProxy_SendsReadsWritesTestsDeletesAndListingsToItsHandler_AndToItsTargetWhereTheHandlerHasNoTrap(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}
