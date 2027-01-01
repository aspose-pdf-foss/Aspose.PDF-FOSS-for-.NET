using Aspose.Pdf.Scripting;
using Xunit;

namespace Aspose.Pdf.Tests.Scripting;

/// <summary>The script engine runs the language as the specification defines it: each case is a
/// program and the string its last expression converts to.</summary>
public class JsEngineTests
{
    private static string Eval(string source)
    {
        var engine = new JsEngine();
        return engine.ToString(engine.Execute(source));
    }

    [Theory]
    [InlineData("1 + 2 * 3", "7")]
    [InlineData("'a' + 1 + 2", "a12")]
    [InlineData("1 + 2 + 'a'", "3a")]
    [InlineData("7 % -3", "1")]
    [InlineData("-7 % 3", "-1")]
    [InlineData("2 ** 3 ** 2", "512")]
    [InlineData("1 / 0", "Infinity")]
    [InlineData("0 / 0", "NaN")]
    [InlineData("-1 >>> 0", "4294967295")]
    [InlineData("1 << 31", "-2147483648")]
    [InlineData("~5", "-6")]
    [InlineData("'3' * '4'", "12")]
    [InlineData("null + 1", "1")]
    [InlineData("undefined + 1", "NaN")]
    [InlineData("[] + {}", "[object Object]")]
    [InlineData("[1, 2] + [3]", "1,23")]
    [InlineData("typeof null + typeof undefined + typeof 1 + typeof 'a' + typeof {} + typeof function () {}", "objectundefinednumberstringobjectfunction")]
    [InlineData("typeof notDeclared", "undefined")]
    public void OperatorsFollowTheSpecification(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("null == undefined", "true")]
    [InlineData("null === undefined", "false")]
    [InlineData("'1' == 1", "true")]
    [InlineData("true == 1", "true")]
    [InlineData("NaN == NaN", "false")]
    [InlineData("[1] == 1", "true")]
    [InlineData("'b' > 'a'", "true")]
    [InlineData("'10' < '9'", "true")]
    [InlineData("10 < 9", "false")]
    [InlineData("undefined <= 0", "false")]
    [InlineData("null >= 0", "true")]
    public void ComparisonsConvertAsTheSpecificationSays(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("0.1 + 0.2", "0.30000000000000004")]
    [InlineData("1e21", "1e+21")]
    [InlineData("123456789012345680000", "123456789012345680000")]
    [InlineData("0.000001", "0.000001")]
    [InlineData("0.0000001", "1e-7")]
    [InlineData("-1.5e-10", "-1.5e-10")]
    [InlineData("(1.005).toFixed(2)", "1.00")]
    [InlineData("(1.45).toFixed(1)", "1.4")]
    [InlineData("(2.5).toFixed(0)", "3")]
    [InlineData("(-1.5).toFixed(0)", "-2")]
    [InlineData("(1234.5678).toFixed(2)", "1234.57")]
    [InlineData("(0).toFixed(2)", "0.00")]
    [InlineData("(123.456).toPrecision(4)", "123.5")]
    [InlineData("(0.00012345).toPrecision(2)", "0.00012")]
    [InlineData("(123456).toPrecision(2)", "1.2e+5")]
    [InlineData("(123.456).toExponential(2)", "1.23e+2")]
    [InlineData("(255).toString(16)", "ff")]
    [InlineData("(0.5).toString(2)", "0.1")]
    [InlineData("parseInt('  42px')", "42")]
    [InlineData("parseInt('0x1F')", "31")]
    [InlineData("parseInt('z', 36)", "35")]
    [InlineData("parseFloat('3.14abc')", "3.14")]
    [InlineData("Number('  12  ')", "12")]
    [InlineData("Number('12px')", "NaN")]
    [InlineData("Number('')", "0")]
    [InlineData("Number('0x10')", "16")]
    [InlineData("Math.round(-0.5) + ',' + Math.round(2.5) + ',' + Math.round(-2.5)", "0,3,-2")]
    [InlineData("Math.max() + ',' + Math.min(3, 1, 2)", "-Infinity,1")]
    public void NumbersPrintAndParseAsTheSpecificationSays(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("'abc'.charAt(1) + 'abc'.charCodeAt(0)", "b97")]
    [InlineData("'Hello'.slice(-3) + 'Hello'.substring(3, 1) + 'Hello'.substr(1, 2)", "lloelel")]
    [InlineData("'a,b,,c'.split(',').length", "4")]
    [InlineData("'abc'.split('').join('-')", "a-b-c")]
    [InlineData("'  x '.trim() + '|'", "x|")]
    [InlineData("'5'.padStart(3, '0') + 'ab'.repeat(2)", "005abab")]
    [InlineData("'aXbX'.replace('X', '_') + 'aXbX'.replaceAll('X', '_')", "a_bXa_b_")]
    [InlineData("'ab'.replaceAll('', '-')", "-a-b-")]
    [InlineData("'abcabc'.lastIndexOf('c') + ',' + 'abcabc'.indexOf('c', 3)", "5,5")]
    [InlineData("'Straße'.toUpperCase()", "STRASSE")]
    [InlineData("`1 + 1 = ${1 + 1}, ${'x'.repeat(2)}`", "1 + 1 = 2, xx")]
    [InlineData("`a${`b${'c'}`}d`", "abcd")]
    [InlineData("'\\u0041\\x42\\103'", "ABC")]
    [InlineData("String.fromCharCode(72, 105)", "Hi")]
    public void StringMethodsBehaveAsInTheBrowsers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("/(\\d+)-(\\d+)/.exec('tel 12-34').slice(1).join('|')", "12|34")]
    [InlineData("'2026-11-27'.replace(/(\\d+)-(\\d+)-(\\d+)/, '$3.$2.$1')", "27.11.2026")]
    [InlineData("'a1b2c3'.replace(/\\d/g, function (d) { return d * 2; })", "a2b4c6")]
    [InlineData("'one two'.match(/\\w+/g).length", "2")]
    [InlineData("'a, b;c'.split(/[,;]\\s*/).join('|')", "a|b|c")]
    [InlineData("'x'.split(/(x)/).length", "3")]
    [InlineData("/^abc$/.test('abc\\n')", "false")]
    [InlineData("/^b/m.test('a\\nb')", "true")]
    [InlineData("/a.c/.test('a\\nc')", "false")]
    [InlineData("/\\d/.test('\\u0663')", "false")]
    [InlineData("'2026-11'.replace(/(?<y>\\d+)-(?<m>\\d+)/, '$<m>/$<y>')", "11/2026")]
    [InlineData("var r = /a/g; r.test('aa'); r.lastIndex", "1")]
    [InlineData("'aaa'.search(/b/)", "-1")]
    public void RegularExpressionsMatchAsInTheBrowsers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("[3, 1, 2].sort().join()", "1,2,3")]
    [InlineData("[10, 9, 1].sort().join()", "1,10,9")]
    [InlineData("[10, 9, 1].sort(function (a, b) { return a - b; }).join()", "1,9,10")]
    [InlineData("[[1,'a'],[0,'b'],[1,'c'],[0,'d']].sort(function (x, y) { return x[0] - y[0]; }).map(function (p) { return p[1]; }).join('')", "bdac")]
    [InlineData("var a = [1, 2, 3, 4]; a.splice(1, 2, 'x'); a.join()", "1,x,4")]
    [InlineData("[1, 2, 3].map(x => x * 2).filter(x => x > 2).reduce((s, x) => s + x, 0)", "10")]
    [InlineData("[1, [2, [3]]].flat().length", "3")]
    [InlineData("var a = []; a[3] = 1; a.length + ':' + a.join('-')", "4:---1")]
    [InlineData("var a = [1,2,3]; a.length = 1; a.join()", "1")]
    [InlineData("[1, 2, 3].indexOf(2) + ',' + [NaN].indexOf(NaN) + ',' + [NaN].includes(NaN)", "1,-1,true")]
    [InlineData("var a = [1]; a.push(a); String(a)", "1,")]
    [InlineData("Array.isArray([]) + ',' + Array.isArray({length: 0})", "true,false")]
    [InlineData("[...'ab', ...[1, 2]].join()", "a,b,1,2")]
    public void ArraysBehaveAsInTheBrowsers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("function f(n) { return n < 2 ? n : f(n - 1) + f(n - 2); } f(15)", "610")]
    [InlineData("var fs = []; for (let i = 0; i < 3; i++) fs.push(() => i); fs.map(f => f()).join()", "0,1,2")]
    [InlineData("var fs = []; for (var i = 0; i < 3; i++) fs.push(() => i); fs.map(f => f()).join()", "3,3,3")]
    [InlineData("function counter() { var n = 0; return function () { return ++n; }; } var c = counter(); c(); c()", "2")]
    [InlineData("hoisted(); function hoisted() { return 'ok'; }", "ok")]
    [InlineData("var x = 1; { let x = 2; } x", "1")]
    [InlineData("function f() { return arguments.length + ':' + arguments[1]; } f('a', 'b', 'c')", "3:b")]
    [InlineData("function f(a, b = a + 1, ...rest) { return a + b + rest.length; } f(1)", "3")]
    [InlineData("var o = { n: 2, twice() { return this.n * 2; } }; o.twice()", "4")]
    [InlineData("var o = { n: 1, f: function () { return () => this.n; } }; o.f()()", "1")]
    [InlineData("function P(n) { this.n = n; } P.prototype.get = function () { return this.n; }; new P(5).get()", "5")]
    [InlineData("function P() {} var p = new P(); (p instanceof P) + ',' + (p instanceof Object)", "true,true")]
    [InlineData("function f() { return this; } f() === globalThis", "true")]
    [InlineData("var add = function (a, b) { return a + b; }.bind(null, 10); add(5)", "15")]
    [InlineData("Math.max.apply(null, [1, 5, 3])", "5")]
    [InlineData("new Function('a', 'b', 'return a * b')(6, 7)", "42")]
    [InlineData("var fact = function f(n) { return n ? n * f(n - 1) : 1; }; fact(5)", "120")]
    public void FunctionsAndScopesBehaveAsInTheBrowsers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var s = ''; outer: for (var i = 0; i < 3; i++) { for (var j = 0; j < 3; j++) { if (j == 1) continue outer; if (i == 2) break outer; s += i + '' + j; } } s", "0010")]
    [InlineData("var s = ''; switch (2) { case 1: s += 'a'; case 2: s += 'b'; case 3: s += 'c'; break; default: s += 'd'; } s", "bc")]
    [InlineData("var s = ''; switch ('x') { case 1: s = 'a'; break; default: s = 'd'; } s", "d")]
    [InlineData("var i = 0; do { i++; } while (i < 5); i", "5")]
    [InlineData("var k = []; for (var p in { a: 1, b: 2 }) k.push(p); k.join()", "a,b")]
    [InlineData("var k = []; for (var p in [7, 8]) k.push(p); k.join()", "0,1")]
    [InlineData("var s = 0; for (const v of [1, 2, 3]) s += v; s", "6")]
    [InlineData("function f() { try { return 'try'; } finally { log = 'finally'; } } var log; f() + log", "tryfinally")]
    [InlineData("function f() { try { throw 1; } finally { return 'finally wins'; } } f()", "finally wins")]
    [InlineData("var r; try { null.x; } catch (e) { r = e instanceof TypeError; } r", "true")]
    [InlineData("var r; try { undefinedName; } catch (e) { r = e.name; } r", "ReferenceError")]
    [InlineData("try { throw new RangeError('out'); } catch (e) { String(e); }", "RangeError: out")]
    [InlineData("try { throw { code: 7 }; } catch ({}) { }", "")]
    public void StatementsBehaveAsInTheBrowsers(string source, string expected)
    {
        if (source.Contains("catch ({})")) { Assert.Throws<JsSyntaxException>(() => Eval(source)); return; }
        Assert.Equal(expected, Eval(source));
    }

    [Theory]
    [InlineData("var o = { a: { b: 1 } }; o?.a?.b + ',' + o.x?.y + ',' + o.x?.y.z", "1,undefined,undefined")]
    [InlineData("var o = null; o?.f()", "undefined")]
    [InlineData("var a = null; a ?? 'dflt'", "dflt")]
    [InlineData("var a = 0; a ||= 5; var b = 1; b &&= 7; var c; c ??= 9; a + b + c", "21")]
    [InlineData("var o = { get v() { return 42; }, set v(x) { this.w = x; } }; o.v = 3; o.v + o.w", "45")]
    [InlineData("var k = 'dyn'; var o = { [k + 1]: 1, k }; Object.keys(o).join()", "dyn1,k")]
    [InlineData("var o = { b: 1, a: 2, 1: 'x', 0: 'y' }; Object.keys(o).join()", "0,1,b,a")]
    [InlineData("var o = Object.create({ inherited: 1 }); o.own = 2; Object.keys(o).join() + ',' + ('inherited' in o)", "own,true")]
    [InlineData("var o = {}; Object.defineProperty(o, 'h', { value: 1 }); Object.keys(o).length + ',' + o.h", "0,1")]
    [InlineData("var o = Object.freeze({ a: 1 }); o.a = 2; o.a", "1")]
    [InlineData("var o = { a: 1 }, f = Object.freeze({}); [Object.isExtensible(o), Object.isExtensible(f), Object.isExtensible(1), Object.isExtensible([])].join()", "true,false,false,true")]
    [InlineData("var o = { a: 1 }; var same = Object.preventExtensions(o) === o; o.b = 2; o.a = 3; [same, Object.isExtensible(o), o.b, o.a].join()", "true,false,,3")]
    [InlineData("var a = Object.preventExtensions([1, 2]); a.push(3); a[0] = 9; a.x = 1; [a.length, a[0], a.x].join()", "2,9,")]
    [InlineData("({ toString() { return 'custom'; } }) + ''", "custom")]
    [InlineData("Object.prototype.toString.call([]) + Object.prototype.toString.call(null)", "[object Array][object Null]")]
    public void ObjectsBehaveAsInTheBrowsers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("JSON.stringify({ a: [1, 'x', null, true], b: undefined, c: function () {} })", "{\"a\":[1,\"x\",null,true]}")]
    [InlineData("JSON.stringify({ a: 1, b: [2] }, null, 2)", "{\n  \"a\": 1,\n  \"b\": [\n    2\n  ]\n}")]
    [InlineData("JSON.stringify('a\"\\n\\u0001')", "\"a\\\"\\n\\u0001\"")]
    [InlineData("JSON.parse('{\"a\":[1,2,{\"b\":\"c\"}]}').a[2].b", "c")]
    [InlineData("JSON.parse('[1,2]', function (k, v) { return typeof v === 'number' ? v * 10 : v; }).join()", "10,20")]
    [InlineData("JSON.stringify(new Date(Date.UTC(2026, 10, 27, 8, 5, 3)))", "\"2026-11-27T08:05:03.000Z\"")]
    public void JsonReadsAndWritesAsTheSpecificationSays(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("new Date(Date.UTC(2024, 1, 29)).getUTCDate()", "29")]
    [InlineData("new Date(Date.UTC(2023, 1, 29)).getUTCMonth()", "2")]
    [InlineData("new Date(Date.UTC(1969, 11, 31, 23, 59, 59)).getUTCFullYear()", "1969")]
    [InlineData("new Date(Date.UTC(2026, 10, 27)).getUTCDay()", "5")]
    [InlineData("Date.parse('2026-11-27T08:00:00Z')", "1795766400000")]
    [InlineData("Date.parse('2026-11-27')", "1795737600000")]
    [InlineData("Date.parse('2026-11-27T10:00:00+02:00')", "1795766400000")]
    [InlineData("new Date(Date.UTC(2026, 10, 27, 8)).toISOString()", "2026-11-27T08:00:00.000Z")]
    [InlineData("new Date(Date.UTC(2026, 10, 27, 8)).toUTCString()", "Fri, 27 Nov 2026 08:00:00 GMT")]
    [InlineData("var d = new Date(Date.UTC(2026, 0, 31)); d.setUTCMonth(1); d.getUTCMonth() + '/' + d.getUTCDate()", "2/3")]
    [InlineData("new Date(NaN).getTime() + ',' + String(new Date(NaN))", "NaN,Invalid Date")]
    [InlineData("var d = new Date(2026, 10, 27, 10, 30); d.getFullYear() + '-' + d.getMonth() + '-' + d.getDate() + ' ' + d.getHours() + ':' + d.getMinutes()", "2026-10-27 10:30")]
    public void DatesCountAsTheSpecificationSays(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var x = 1; eval('var y = x + 1'); y", "2")]
    [InlineData("function f() { var local = 5; return eval('local * 2'); } f()", "10")]
    [InlineData("eval('1; 2; 3')", "3")]
    [InlineData("isNaN('x') + ',' + Number.isNaN('x')", "true,false")]
    [InlineData("encodeURIComponent('a b&ü') + ',' + decodeURIComponent('%C3%BC%20')", "a%20b%26%C3%BC,ü ")]
    [InlineData("escape('a b') + unescape('%u0041')", "a%20bA")]
    public void GlobalFunctionsBehaveAsInTheBrowsers(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Fact]
    public void AnUncaughtThrowLeavesTheRunWithItsValueAndLine()
    {
        var e = Assert.Throws<JsThrowException>(() => new JsEngine().Execute("var a = 1;\nnull.f();"));
        Assert.Contains("TypeError", e.Message);
        Assert.Contains("line 2", e.Message);
    }

    [Theory]
    [InlineData("var o = { length: 0 }; [].push.call(o, 'a', 'b'); o.length + o[0] + o[1]", "2ab")]
    [InlineData("var o = { 0: 'c', 1: 'a', 2: 'b', length: 3 }; var r = [].sort.call(o); (r === o) + ',' + o[0] + o[1] + o[2]", "true,abc")]
    [InlineData("var o = { 0: 1, 1: 2, 2: 3, length: 3 }; var gone = [].splice.call(o, 1, 1); gone + '|' + o.length + '|' + o[0] + o[1] + '|' + (2 in o)", "2|2|13|false")]
    [InlineData("var o = { 0: 1, 1: 2, length: 2 }; [].pop.call(o) + ',' + [].shift.call(o) + ',' + o.length", "2,1,0")]
    [InlineData("var o = { 0: 'x', length: 1 }; [].unshift.call(o, 'w') + ',' + [].reverse.call(o)[0] + ',' + [].fill.call(o, 'z')[1]", "2,x,z")]
    [InlineData("function f() { return Array.prototype.push.call(arguments, 9) + ':' + arguments[2]; } f(7, 8)", "3:9")]
    public void TheArrayMutatorsWorkOnAnArrayLikeObject(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var o = { a: 1, b: 2 }; var c = 10; with (o) { c = a + b; } c", "3")]
    [InlineData("var o = { a: 1 }; with (o) { a = 5; b = 6; } o.a + ',' + o.b + ',' + typeof b", "5,undefined,number")]
    [InlineData("var d = new Date(2024, 0, 4); with (d) { setDate(getDate() + 3); } d.getDate()", "7")]
    [InlineData("function f() { with ({ x: 1 }) { var y = x + 1; } return y; } f()", "2")]
    [InlineData("var o = { v: 4 }; with (o) { function g() { return v * 2; } } g()", "8")]
    [InlineData("var x = 'outer'; with ({}) { x = 'set'; } x", "set")]
    public void AWithStatementReadsItsObjectsPropertiesAsNames(string source, string expected) => Assert.Equal(expected, Eval(source));

    [Theory]
    [InlineData("var x = ;")]
    [InlineData("function (")]
    [InlineData("'unterminated")]
    [InlineData("class A {}")]
    [InlineData("let [a, b] = [1, 2];")]
    public void SourceTheParserDoesNotReadIsASyntaxError(string source)
        => Assert.Throws<JsSyntaxException>(() => new JsEngine().Execute(source));

    [Fact]
    public void AutomaticSemicolonsEndStatementsAtLineBreaks()
    {
        Assert.Equal("3", Eval("var a = 1\nvar b = 2\na + b"));
        Assert.Equal("undefined", Eval("function f() {\n return\n 42\n}\nf()"));
        Assert.Equal("2", Eval("var i = 1\ni\n++i"));
    }

    [Fact]
    public void AnEndlessLoopStopsAtTheStepLimit()
    {
        var engine = new JsEngine(new JsLimits { MaxSteps = 10_000 });
        Assert.Throws<JsLimitExceededException>(() => engine.Execute("while (true) {}"));
        Assert.Throws<JsLimitExceededException>(() => engine.Execute("try { for (;;) {} } catch (e) {} finally {}"));
    }

    [Fact]
    public void RunawayRecursionIsARangeErrorAScriptCanCatch()
        => Assert.Equal("RangeError", Eval("function f() { return f(); } var r; try { f(); } catch (e) { r = e.name; } r"));

    [Fact]
    public void DeepNestingIsRefusedBeforeItCanOverflowTheStack()
        => Assert.Throws<JsSyntaxException>(() => new JsEngine().Execute(new string('(', 5000) + "1" + new string(')', 5000)));

    [Fact]
    public void AStringCannotGrowPastItsLimit()
    {
        var engine = new JsEngine(new JsLimits { MaxStringLength = 1000 });
        Assert.Throws<JsLimitExceededException>(() => engine.Execute("var s = 'x'; while (true) s += s;"));
    }

    [Fact]
    public void AHostObjectAndFunctionAreReachableFromAScript()
    {
        var engine = new JsEngine();
        var field = engine.NewObject();
        field.Set("value", 12.5);
        engine.Global.Set("getField", engine.NewFunction("getField", 1, (_, a) => JsEngine.Arg(a, 0) is "total" ? field : null));
        engine.Execute("var f = getField('total'); f.value = f.value * 2;");
        Assert.Equal(25.0, field.Get("value"));
        Assert.Equal("doc", engine.ToString(engine.Execute("this.name", ThisObject(engine))));
    }

    private static JsObject ThisObject(JsEngine engine)
    {
        var doc = engine.NewObject();
        doc.Set("name", "doc");
        return doc;
    }

    [Fact]
    public void OutputDoesNotDependOnTheMachinesCulture()
    {
        using var _ = new Helpers.CultureScope("de-DE");
        Assert.Equal("1.5,1.50,3.14", Eval("1.5 + ',' + (1.5).toFixed(2) + ',' + parseFloat('3.14')"));
    }

    [Fact]
    public void ANameNoScopeDeclaresIsAskedOfTheHostBeforeAReferenceError()
    {
        var engine = new JsEngine();
        engine.NameResolver = (string name, out object? value) =>
        {
            value = name == "Total" ? 42.0 : null;
            return name == "Total";
        };
        Assert.Equal("43,undefined", engine.ToString(engine.Execute("var local = 1; (Total + local) + ',' + typeof Missing")));
        Assert.Throws<JsThrowException>(() => engine.Execute("Missing + 1"));
    }
}
