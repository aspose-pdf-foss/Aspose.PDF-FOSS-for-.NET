using Aspose.Pdf.Scripting;
using Xunit;

namespace Aspose.Pdf.Tests.Scripting;

/// <summary>The paths the engine takes to run a library fast - a call's variables kept by place, an object's properties
/// side by side, the tokens read as the parser asks for them - give what the language says: each case is a program and
/// the string its last expression converts to.</summary>
public class JsScopeAndStorageTests
{
    private const int ManyStatements = 2000;

    private static string Eval(string source)
    {
        var engine = new JsEngine();
        return engine.ToString(engine.Execute(source));
    }

    /// <summary>A function's parameters, vars, inner functions and own name live in each call; a default value, an eval, a with
    /// statement, a closure and a block reach them the way the language says.</summary>
    [Theory]
    [InlineData("function f(a, b) { var c = a + b; function g() { return c * 2; } return g() + c; } f(1, 2)", "9")]
    [InlineData("var x = 'outer'; function f(a = x) { var x = 'inner'; return a + x; } f()", "outerinner")]
    [InlineData("function f() { eval('var y = 5'); return y + 1; } f()", "6")]
    [InlineData("var f = function fact(n) { return n < 2 ? 1 : n * fact(n - 1); }; f(5)", "120")]
    [InlineData("function f(a, a) { return a; } f(1, 2)", "2")]
    [InlineData("function f(a) { function a() { return 1; } return typeof a; } f(5)", "function")]
    [InlineData("function f(a) { var a; return a; } f(7)", "7")]
    [InlineData("function f() { var n = 0; for (var i = 0; i < 5; i++) { n += i; } i++; return n + ':' + i; } f()", "10:6")]
    [InlineData("function f() { var fs = []; for (var i = 0; i < 3; i++) fs.push(function () { return i; }); return fs.map(function (g) { return g(); }).join(); } f()", "3,3,3")]
    [InlineData("function f() { try { throw 1; } catch (e) { var v = e + 1; } return v; } f()", "2")]
    [InlineData("function f(o) { with (o) { var r = a + 1; a = 10; } return r + ':' + o.a; } f({ a: 1 })", "2:10")]
    [InlineData("function f(o, a) { a++; with (o) { a = 10; } return a + ':' + o.a; } f({ a: 1 }, 5)", "6:10")]
    [InlineData("function f() { const k = 1; try { k = 2; } catch (e) { return e instanceof TypeError; } } f()", "true")]
    [InlineData("function f() { return typeof q; } f()", "undefined")]
    [InlineData("function outer() { var n = 1; function inc() { n++; return n; } inc(); return inc(); } outer()", "3")]
    [InlineData("function f() { let a = 1; { let a = 2; a++; } return a; } f()", "1")]
    [InlineData("function fib(n) { return n < 2 ? n : fib(n - 1) + fib(n - 2); } fib(15)", "610")]
    [InlineData("function f(n) { var t = 0; while (n > 0) { t += n; n--; } return t + ':' + n; } f(4) + '|' + f(2)", "10:0|3:0")]
    [InlineData("function f(a) { a += 1; a *= 2; var b = a--; return a + ':' + b; } f(1)", "3:4")]
    [InlineData("function f(a) { return function () { return typeof a + (a = 2) + a; }; } f()()", "undefined22")]
    public void ANameAFunctionDeclares_IsTheCallsOwn_WhateverElseSharesItsNameOrReachesItFromOutside(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A parenthesis opens an arrow function's parameters or an expression: told apart by what follows it and its end.</summary>
    [Theory]
    [InlineData("function f() { var a = [1, 2, 3], k = 10; return a.map(x => x * k).join(); } f()", "10,20,30")]
    [InlineData("var g = (a, b = 2, ...r) => a + b + r.length; g(1) + ':' + g(1, 1, 1, 1)", "3:4")]
    [InlineData("var h = () => 7; h()", "7")]
    [InlineData("(function () { return (1, 2); })()", "2")]
    [InlineData("var q = (a => a * 2)(4); q", "8")]
    [InlineData("var a = 1, b = 2; (a, b)", "2")]
    [InlineData("var a = 5; (a) + 1", "6")]
    [InlineData("var a = 1; (a = 3) + a", "6")]
    [InlineData("var o = { v: 3 }; (o.v) * 2", "6")]
    [InlineData("var a = 2, f = (a) => a * a; (a) + f(3)", "11")]
    [InlineData("[1, 2].map((v, i) => v + i).join() + ((...r) => r.length)(1, 2, 3)", "1,33")]
    public void AParenthesis_OpensAnArrowFunctionsParameters_OnlyWhereAnArrowFollowsItsEnd(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>An object lists its keys in the order they were added (indices first), few or many, through deletes; a for-in adds
    /// the keys of the prototypes that the objects below do not have.</summary>
    [Theory]
    [InlineData("var o = {}; for (var i = 0; i < 12; i++) o['k' + i] = i; delete o.k3; delete o.k0; o.k3 = 'again'; Object.keys(o).join()", "k1,k2,k4,k5,k6,k7,k8,k9,k10,k11,k3")]
    [InlineData("var o = { a: 1, b: 2, c: 3 }; delete o.b; o.d = 4; o.a = 9; Object.keys(o).join() + ':' + o.a + ('b' in o)", "a,c,d:9false")]
    [InlineData("var o = { b: 1, 2: 'two', a: 2, 1: 'one' }; Object.keys(o).join()", "1,2,b,a")]
    [InlineData("function P() { this.own = 1; } P.prototype.inherited = 2; P.prototype.own = 3; var s = []; for (var k in new P()) s.push(k); s.join()", "own,inherited")]
    [InlineData("var base = { a: 1, b: 2 }; var o = Object.create(base); o.b = 3; Object.defineProperty(o, 'a', { value: 5, enumerable: false }); var s = []; for (var k in o) s.push(k); s.join()", "b")]
    [InlineData("var o = {}; for (var i = 0; i < 20; i++) o['p' + i] = i; var t = 0; for (var k in o) t += o[k]; delete o.p19; t + ':' + Object.keys(o).length + ':' + o.p18 + ':' + o.p19", "190:19:18:undefined")]
    [InlineData("var o = Object.freeze({ a: 1 }); o.a = 2; o.b = 3; delete o.a; Object.keys(o).join() + o.a", "a1")]
    [InlineData("var o = Object.preventExtensions({ a: 1 }); o.a = 2; o.b = 3; Object.keys(o).join() + o.a", "a2")]
    [InlineData("var o = { a: 1 }; Object.defineProperty(o, 'h', { value: 2, enumerable: false }); o.z = 3; delete o.a; Object.keys(o).join() + ':' + Object.getOwnPropertyNames(o).join() + ':' + o.h", "z:h,z:2")]
    [InlineData("var o = {}; for (var i = 0; i < 10; i++) o['n' + i] = i; for (var i = 0; i < 10; i += 2) delete o['n' + i]; o.n0 = 'back'; Object.keys(o).join() + ':' + o.n7 + o.n0 + o.n2", "n1,n3,n5,n7,n9,n0:7backundefined")]
    [InlineData("var a = { x: 1 }, b = Object.create(a), c = Object.create(b); b.y = 2; c.z = 3; var s = []; for (var k in c) s.push(k); s.join()", "z,y,x")]
    [InlineData("var s = []; for (var k in 'ab') s.push(k); for (var k in [7, 8]) s.push(k); s.join()", "0,1,0,1")]
    public void AnObject_KeepsItsKeysInTheOrderTheyWereAdded_ThroughDeletesAndPastAFewProperties(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A comparison and a negation give the booleans, whatever they are then compared or joined with.</summary>
    [Theory]
    [InlineData("[1 < 2, 1 > 2, 1 == 1, 'a' === 'b', !0, !!'', 'x' in { x: 1 }, [] instanceof Array, typeof (1 < 2), (1 < 2) === true, String(2 > 1)].join()", "true,false,true,false,true,false,true,true,boolean,true,true")]
    [InlineData("var t = 1 < 2, u = !t; [t === true, u === false, t == 1, t + 1, JSON.stringify({ t: t, u: u })].join()", "true,true,true,2,{\"t\":true,\"u\":false}")]
    public void AComparison_IsABoolean(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A script far longer than the lexer keeps tokens for is read to its end: what a token may be still
    /// depends on the one before it (a slash after a value divides, after an operator starts a pattern).</summary>
    [Fact]
    public void AScriptLongerThanTheTokenWindow_IsReadToItsEnd()
    {
        var source = "var s = 0; " + string.Concat(Enumerable.Repeat("s += 1; ", ManyStatements))
                     + "var f = (a, b) => a / b; var r = /a+/.test('caat'); f(s, 4) + ':' + r";
        Assert.Equal("500:true", Eval(source));
    }

    /// <summary>A parenthesised list too long for the token window is still read whole to see that no arrow follows it.</summary>
    [Fact]
    public void AParenthesisedListLongerThanTheTokenWindow_IsAnExpression_AndAnArrowsParametersWhenAnArrowFollows()
    {
        var items = string.Concat(Enumerable.Repeat("a, ", ManyStatements));
        Assert.Equal("2", Eval("var a = 0; var v = (" + items + "2); v"));
        Assert.Equal("7", Eval("var a = 0; var f = (a, b = [" + items + "7]) => b[b.length - 1]; f(1)"));
    }
}
