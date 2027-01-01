using Aspose.Pdf.Scripting;
using Xunit;

namespace Aspose.Pdf.Tests.Scripting;

/// <summary>Arrays with holes: each case is a program and the string its last expression
/// converts to.</summary>
public class JsArrayHoleTests
{
    private static string Eval(string source)
    {
        var engine = new JsEngine();
        return engine.ToString(engine.Execute(source));
    }

    /// <summary>An index an array has no element at - left out of a literal, skipped by an assignment past the end,
    /// deleted, never filled after new Array(n) or a longer length - reads as undefined and counts in the length,
    /// but is no property: no key is listed for it, and in and hasOwnProperty say no.</summary>
    [Theory]
    [InlineData("var a = []; a[5] = 'x'; a[9] = 'y'; var k = []; for (var i in a) k.push(i); k.join() + ':' + a.length", "5,9:10")]
    [InlineData("var a = []; a[5] = 'x'; [Object.keys(a).join(), 2 in a, 5 in a, a.hasOwnProperty(2), a.hasOwnProperty(5), a[2] === undefined, typeof a[2]].join()", "5,false,true,false,true,true,undefined")]
    [InlineData("var a = [1, , 3]; [a.length, Object.keys(a).join(), 1 in a, String(a[1])].join()", "3,0,2,false,undefined")]
    [InlineData("var a = [1, 2, 3]; delete a[1]; [a.length, Object.keys(a).join(), 1 in a, a.join('-')].join()", "3,0,2,false,1--3")]
    [InlineData("var a = new Array(4); a[2] = 'z'; var k = []; for (var i in a) k.push(i); [k.join(), a.length, Object.keys(new Array(3)).length].join()", "2,4,0")]
    [InlineData("var a = [1, 2]; a.length = 5; [Object.keys(a).join(), a.length, 4 in a].join()", "0,1,5,false")]
    [InlineData("var a = [undefined, , 1]; [0 in a, 1 in a, Object.keys(a).join()].join()", "true,false,0,2")]
    [InlineData("var a = [1, , 3]; var b = a[1]; var c = [b]; [0 in c, Object.keys(c).join(), c.length].join()", "true,0,1")]
    [InlineData("var a = [1, , ]; [a.length, 1 in a, Object.keys(a).join()].join()", "2,false,0")]
    [InlineData("var a = [, 1]; a[0] = undefined; [0 in a, Object.keys(a).join()].join()", "true,0,1")]
    [InlineData("JSON.stringify([1, , 3]) + JSON.stringify(Object.getOwnPropertyNames([, 1]))", "[1,null,3][\"1\",\"length\"]")]
    [InlineData("var a = [, 'b']; Object.entries(a).join('|') + ':' + Object.values(a).length", "1,b:1")]
    public void AHole_IsNoPropertyOfItsArray(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>forEach, map, filter, some, every, reduce, indexOf and flat pass over the holes; find, findIndex, includes,
    /// an iteration, a spread and an argument list take a hole as undefined.</summary>
    [Theory]
    [InlineData("var a = []; a[5] = 'x'; a[9] = 'y'; var f = []; a.forEach(function (v, i) { f.push(i + v); }); f.join()", "5x,9y")]
    [InlineData("var a = [1, , 3]; var m = a.map(function (v) { return v * 2; }); [m.length, Object.keys(m).join(), 1 in m, m.join('-')].join()", "3,0,2,false,2--6")]
    [InlineData("var a = [1, , 3, , 5]; [a.filter(function () { return true; }).length, a.some(function (v) { return v === undefined; }), a.every(function (v) { return v > 0; })].join()", "3,false,true")]
    [InlineData("var a = [, 2, , 4]; [a.reduce(function (s, v) { return s + v; }), a.reduceRight(function (s, v) { return s + '>' + v; }), a.reduce(function (s, v, i) { return s + i; }, '')].join()", "6,4>2,13")]
    [InlineData("try { [, , ].reduce(function (s, v) { return s + v; }); 'reduced' } catch (e) { e instanceof TypeError }", "true")]
    [InlineData("var a = [, undefined, 1]; [a.indexOf(undefined), a.lastIndexOf(undefined), a.includes(undefined), [, 1].includes(undefined), [, 1].indexOf(undefined)].join()", "1,1,true,true,-1")]
    [InlineData("var a = [, 'b']; var seen = []; [a.find(function (v, i) { seen.push(i); return false; }), seen.join(), a.findIndex(function (v) { return v === undefined; })].join()", ",0,1,0")]
    [InlineData("var a = [, 1]; var seen = []; for (var v of a) seen.push(String(v)); [seen.join(), [...a].length, 0 in [...a], Array.from(a).hasOwnProperty(0)].join()", "undefined,1,2,true,true")]
    [InlineData("var a = [1, , 3]; [a.flat().length, [[1, , 2], , [3]].flat().join()].join()", "2,1,2,3")]
    [InlineData("var a = [1, , 3]; var f = a.flatMap(function (v) { return [v, v]; }); [f.length, f.join()].join()", "4,1,1,3,3")]
    [InlineData("function count() { return arguments.length + ':' + (arguments[1] === undefined); } count.apply(null, [1, , 3])", "3:true")]
    public void AHole_IsPassedOverByTheWalksThatVisitElements(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>concat, slice, splice, reverse, shift and unshift carry the holes along; a sort puts them last, after the
    /// undefined elements; a fill and an assignment fill them.</summary>
    [Theory]
    [InlineData("var a = [1, , 3]; var c = a.concat([, 5]); [c.length, Object.keys(c).join()].join()", "5,0,2,4")]
    [InlineData("var a = [1, , 3, , 5]; var s = a.slice(1, 4); [s.length, Object.keys(s).join()].join()", "3,1")]
    [InlineData("var a = [3, , 1, undefined, 2]; a.sort(); [a.length, Object.keys(a).join(), a.join('-')].join()", "5,0,1,2,3,1-2-3--")]
    [InlineData("var a = [3, , 1]; a.sort(function (x, y) { return y - x; }); [Object.keys(a).join(), a.join('-')].join()", "0,1,3-1-")]
    [InlineData("var a = [1, , 3]; a.reverse(); [Object.keys(a).join(), a.join('-')].join()", "0,2,3--1")]
    [InlineData("var a = [, 2, 3]; var first = a.shift(); [String(first), a.length, Object.keys(a).join()].join()", "undefined,2,0,1")]
    [InlineData("var a = [1, , ]; var last = a.pop(); [String(last), a.length, Object.keys(a).join()].join()", "undefined,1,0")]
    [InlineData("var a = [1, , 3]; a.unshift(0); [a.length, Object.keys(a).join()].join()", "4,0,1,3")]
    [InlineData("var a = [1, , 3, 4]; var r = a.splice(1, 2); [r.length, Object.keys(r).join(), Object.keys(a).join()].join()", "2,1,0,1")]
    [InlineData("var a = [1, , 3]; a.fill(7); [Object.keys(a).join(), a.join('-')].join()", "0,1,2,7-7-7")]
    [InlineData("var a = new Array(3); a.push('x'); [a.length, Object.keys(a).join(), a.join('-')].join()", "4,3,---x")]
    [InlineData("var a = new Array(3); for (var i = 0; i < a.length; i++) a[i] = i * i; [Object.keys(a).join(), a.join()].join('|')", "0,1,2|0,1,4")]
    [InlineData("var a = Array.apply(null, new Array(3)); [a.length, Object.keys(a).join(), a.map(function (v, i) { return i; }).join()].join('|')", "3|0,1,2|0,1,2")]
    [InlineData("var a = [, 1]; var o = { length: 0 }; Array.prototype.push.call(o, a[0], a[1]); [o.length, '0' in o, o[0] === undefined, o[1]].join()", "2,true,true,1")]
    public void AHole_MovesWithTheElementsRoundIt(string source, string expected) =>
        Assert.Equal(expected, Eval(source));
}
