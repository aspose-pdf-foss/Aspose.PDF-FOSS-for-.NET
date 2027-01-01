using Aspose.Pdf.Scripting;
using Xunit;

namespace Aspose.Pdf.Tests.Scripting;

/// <summary>The buffers, typed arrays and data views a script library keeps its bytes and numbers in: each case is a
/// program and the string its last expression converts to.</summary>
public class JsTypedArrayTests
{
    private const int BufferLimit = 1024;

    private static string Eval(string source)
    {
        var engine = new JsEngine();
        return engine.ToString(engine.Execute(source));
    }

    /// <summary>Each kind of typed array stores a number its own way: a whole number wraps round the kind's range (the clamped
    /// byte stops at its ends), a float keeps its precision; an index past the end reads as undefined and is not written.</summary>
    [Theory]
    [InlineData("var a = new Uint8Array(4); a[0] = 257; a[1] = -1; a[2] = 3.9; a[3] = '7'; a.join()", "1,255,3,7")]
    [InlineData("var a = new Int8Array(3); a[0] = 200; a[1] = -129; a[2] = 127; a.join()", "-56,127,127")]
    [InlineData("var a = new Uint8ClampedArray(6); a[0] = 300; a[1] = -5; a[2] = 1.5; a[3] = 2.5; a[4] = NaN; a[5] = 254.6; a.join()", "255,0,2,2,0,255")]
    [InlineData("var a = new Int16Array(2); a[0] = 40000; a[1] = -40000; a.join()", "-25536,25536")]
    [InlineData("var a = new Uint16Array(2); a[0] = 70000; a[1] = -1; a.join()", "4464,65535")]
    [InlineData("var a = new Int32Array(2); a[0] = 4294967296 + 5; a[1] = 2147483648; a.join()", "5,-2147483648")]
    [InlineData("var a = new Uint32Array(2); a[0] = -1; a[1] = 4294967297; a.join()", "4294967295,1")]
    [InlineData("var a = new Float32Array(2); a[0] = 0.1; a[1] = 16777217; [a[0] === 0.1, a[0].toFixed(4), a[1]].join()", "false,0.1000,16777216")]
    [InlineData("var a = new Float64Array(2); a[0] = 0.1; a[1] = Infinity; [a[0] === 0.1, a[1]].join()", "true,Infinity")]
    [InlineData("[Int8Array, Uint8Array, Uint8ClampedArray, Int16Array, Uint16Array, Int32Array, Uint32Array, Float32Array, Float64Array].map(function (T) { return T.BYTES_PER_ELEMENT + ':' + new T(2).byteLength; }).join()", "1:2,1:2,1:2,2:4,2:4,4:8,4:8,4:8,8:16")]
    [InlineData("var a = new Uint8Array(3); a[5] = 9; a[-1] = 4; [a.length, a[5], a[3], 5 in a, 1 in a].join()", "3,,,false,true")]
    [InlineData("var a = new Uint8Array(2); a[0] = undefined; a[1] = { valueOf: function () { return 300; } }; a.join()", "0,44")]
    [InlineData("var a = new Uint8Array(2); a[0] += 255; a[0]++; a[1]--; a[1] |= 0x10f; a.join()", "0,255")]
    [InlineData("var a = new Float64Array(1); a[0] = '1e3'; a[0] / 4", "250")]
    [InlineData("var a = new Int16Array(3); a['1'] = 5; var s = ''; for (var k in a) s += k + '=' + a[k] + ';'; s + Object.keys(a).join()", "0=0;1=5;2=0;0,1,2")]
    public void AnElement_IsStoredAsItsArraysKindKeepsIt(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A typed array is made of so many zeros, of an array's, an iterable's or another typed array's values, or over
    /// a buffer's bytes from an offset the kind's size divides; the kinds share one constructor above them.</summary>
    [Theory]
    [InlineData("new Uint8Array().length + ':' + new Uint8Array(0).length + ':' + new Uint8Array(3.7).length", "0:0:3")]
    [InlineData("new Uint8Array([1, 2, 300]).join() + '|' + new Int16Array(['4', true, null, undefined, 2.9]).join()", "1,2,44|4,1,0,0,2")]
    [InlineData("var a = new Uint16Array([1, 2, 3]), b = new Uint8Array(a); b[0] = 9; a.join() + '|' + b.join() + '|' + (a.buffer === b.buffer)", "1,2,3|9,2,3|false")]
    [InlineData("new Float32Array(new Set([1, 2, 3])).join() + '|' + new Uint8Array({ length: 2, 0: 7, 1: 8 }).join()", "1,2,3|7,8")]
    [InlineData("var b = new ArrayBuffer(8), a = new Uint8Array(b), w = new Uint16Array(b, 2, 2); w[0] = 0x0102; [b.byteLength, a.length, w.length, w.byteOffset, w.byteLength, a[2], a[3], w.buffer === b].join()", "8,8,2,2,4,2,1,true")]
    [InlineData("var b = new ArrayBuffer(8), a = new Uint32Array(b, 4); a[0] = 0xffffffff; new Uint8Array(b).join()", "0,0,0,0,255,255,255,255")]
    [InlineData("var e = []; [function () { new Uint16Array(new ArrayBuffer(8), 1); }, function () { new Uint16Array(new ArrayBuffer(7)); }, function () { new Uint8Array(new ArrayBuffer(4), 2, 3); }, function () { new Uint8Array(-1); }, function () { new Uint8Array(new ArrayBuffer(4), 5); }].forEach(function (f) { try { f(); e.push('ok'); } catch (x) { e.push(x instanceof RangeError); } }); e.join()", "true,true,true,true,true")]
    [InlineData("var e = []; [function () { Uint8Array(2); }, function () { ArrayBuffer(2); }, function () { new (Object.getPrototypeOf(Uint8Array))(); }, function () { new DataView(1); }].forEach(function (f) { try { f(); e.push('ok'); } catch (x) { e.push(x instanceof TypeError); } }); e.join()", "true,true,true,true")]
    [InlineData("Uint8Array.from([1, 2, 3], function (v, i) { return v * 2 + i; }).join() + '|' + Int8Array.of(1, 200, 3).join() + '|' + Uint8Array.from('123').join() + '|' + Float64Array.from(new Uint8Array([4, 5])).join()", "2,5,8|1,-56,3|1,2,3|4,5")]
    [InlineData("var b = new ArrayBuffer(6); new Uint8Array(b).set([1, 2, 3, 4, 5, 6]); var c = b.slice(1, -2); [c.byteLength, new Uint8Array(c).join(), b.slice(4).byteLength, b.slice(5, 2).byteLength].join('|')", "3|2,3,4|2|0")]
    [InlineData("[ArrayBuffer.isView(new Uint8Array(1)), ArrayBuffer.isView(new DataView(new ArrayBuffer(1))), ArrayBuffer.isView(new ArrayBuffer(1)), ArrayBuffer.isView([])].join()", "true,true,false,false")]
    [InlineData("var T = Object.getPrototypeOf(Int8Array); [typeof T, T === Object.getPrototypeOf(Float64Array), T !== Function.prototype, Object.getPrototypeOf(Int8Array.prototype) === T.prototype, new Uint8Array(1) instanceof T, new Uint8Array(1) instanceof Uint8Array, new Uint8Array(1) instanceof Int8Array].join()", "function,true,true,true,true,true,false")]
    [InlineData("[Object.prototype.toString.call(new Uint8Array(1)), Object.prototype.toString.call(new Float32Array(1)), Object.prototype.toString.call(new ArrayBuffer(1)), Object.prototype.toString.call(new DataView(new ArrayBuffer(1))), typeof new Uint8Array(1), Array.isArray(new Uint8Array(1))].join()", "[object Uint8Array],[object Float32Array],[object ArrayBuffer],[object DataView],object,false")]
    [InlineData("var a = new Uint8Array([1, 2]); [a.hasOwnProperty(0), a.hasOwnProperty(2), a.hasOwnProperty('length'), 'length' in a, delete a[0], a[0], JSON.stringify(a)].join()", "true,false,false,true,false,1,{\"0\":1,\"1\":2}")]
    public void ATypedArray_IsMadeOfALengthOfValuesOrOverABuffer(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A subarray is a view of the same bytes and a slice a copy of them; set, copyWithin, fill, reverse and sort write
    /// in place, a set from the array's own bytes reading them all before it writes.</summary>
    [Theory]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4, 5, 6]), s = a.subarray(2, 5); s[0] = 30; a[4] = 50; [s.join(), a.join(), s.byteOffset, s.length, s.buffer === a.buffer].join('|')", "30,4,50|1,2,30,4,50,6|2|3|true")]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4, 5, 6]); [a.subarray(-2).join(), a.subarray(1, -1).join(), a.subarray(4, 2).length, a.subarray().length, a.subarray(2).subarray(1).join()].join('|')", "5,6|2,3,4,5|0|6|4,5,6")]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4, 5, 6]), s = a.slice(2, 5); s[0] = 30; [s.join(), a.join(), s.byteOffset, s.buffer === a.buffer, a.slice(-2).join(), a.slice().length].join('|')", "30,4,5|1,2,3,4,5,6|0|false|5,6|6")]
    [InlineData("var a = new Uint8Array(6); a.set([1, 2, 3]); a.set(new Uint8Array([7, 8]), 4); a.set([9], 3); a.join()", "1,2,3,9,7,8")]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4, 5, 6]); a.set(a.subarray(0, 4), 2); a.join()", "1,2,1,2,3,4")]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4, 5, 6]); a.set(a.subarray(2), 0); a.join()", "3,4,5,6,5,6")]
    [InlineData("var a = new Uint8Array(4); a.set(new Float32Array([1.9, 300, -1, 2])); var c = new Uint8ClampedArray(3); c.set(new Int16Array([300, -4, 7])); a.join() + '|' + c.join()", "1,44,255,2|255,0,7")]
    [InlineData("var e = []; [function () { new Uint8Array(2).set([1, 2, 3]); }, function () { new Uint8Array(2).set([1], 2); }, function () { new Uint8Array(2).set(new Uint8Array(1), -1); }].forEach(function (f) { try { f(); e.push('ok'); } catch (x) { e.push(x instanceof RangeError); } }); e.join()", "true,true,true")]
    [InlineData("var b = new ArrayBuffer(4), u = new Uint8Array(b), f = new Float32Array(b); f[0] = 1; u.join() + '|' + new Uint32Array(b)[0]", "0,0,128,63|1065353216")]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4, 5]); a.copyWithin(0, 3).join() + '|' + new Uint8Array([1, 2, 3, 4, 5]).copyWithin(1, 0, 3).join() + '|' + new Uint8Array([1, 2, 3, 4, 5]).copyWithin(-2, 0).join()", "4,5,3,4,5|1,1,2,3,5|1,2,3,1,2")]
    [InlineData("var a = new Uint16Array(5); a.fill(7).fill(9, 1, 3).fill(300.5, -1).join() + '|' + (a.fill(1) === a)", "7,9,9,7,300|true")]
    [InlineData("new Uint8Array([3, 1, 2]).reverse().join() + '|' + new Float32Array([1.5, -2]).reverse().join() + '|' + new Uint8Array(0).reverse().length", "2,1,3|-2,1.5|0")]
    [InlineData("new Uint8Array([10, 9, 100, 1]).sort().join() + '|' + new Float64Array([3, -1, NaN, 0.5, -Infinity]).sort().join() + '|' + new Int8Array([1, 3, 2]).sort(function (x, y) { return y - x; }).join()", "1,9,10,100|-Infinity,-1,0.5,3,NaN|3,2,1")]
    public void ArraysOverOneBuffer_SeeEachOthersWrites_ACopyDoesNot(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A typed array is searched by number, joined, walked with a callback that is handed the array itself, iterated
    /// and read by the generic array methods.</summary>
    [Theory]
    [InlineData("var a = new Uint8Array([5, 6, 7, 6]); [a.indexOf(6), a.indexOf(6, 2), a.indexOf(9), a.lastIndexOf(6), a.lastIndexOf(6, 2), a.lastIndexOf(6, -4), a.indexOf('6'), a.includes(7), a.includes(7, 3), a.includes('7')].join()", "1,3,-1,3,1,-1,-1,true,false,false")]
    [InlineData("var a = new Float32Array([1, NaN]); [a.indexOf(NaN), a.includes(NaN), a.at(-1), a.at(0), a.at(2)].join()", "-1,true,NaN,1,")]
    [InlineData("var a = new Uint8Array([1, 2, 3]); [a.join('-'), a.join(''), a.toString(), String(a), a + '', new Uint8Array(0).join()].join('|')", "1-2-3|123|1,2,3|1,2,3|1,2,3|")]
    [InlineData("var a = new Uint8Array([1, 2, 3]), s = ''; a.forEach(function (v, i, all) { s += v * i + (all === a ? 'y' : 'n'); }); s", "0y2y6y")]
    [InlineData("var a = new Uint8Array([1, 2, 3]), m = a.map(function (v) { return v * 100; }), f = a.filter(function (v) { return v % 2; }); [m.join(), m instanceof Uint8Array, f.join(), f.length, f instanceof Uint8Array].join('|')", "100,200,44|true|1,3|2|true")]
    [InlineData("var a = new Int16Array([1, -2, 3]); [a.some(function (v) { return v < 0; }), a.every(function (v) { return v < 0; }), a.find(function (v) { return v > 1; }), a.find(function (v) { return v > 5; }), a.findIndex(function (v) { return v < 0; }), a.findIndex(function (v) { return v > 5; })].join()", "true,false,3,,1,-1")]
    [InlineData("var a = new Uint8Array([1, 2, 3, 4]); [a.reduce(function (s, v) { return s + v; }), a.reduce(function (s, v) { return s + v; }, 10), a.reduceRight(function (s, v) { return s + v; }, ''), a.reduce(function (s, v, i) { return s + i; }, 0)].join()", "10,20,4321,6")]
    [InlineData("var a = new Uint8Array([7, 8]), s = ''; for (var v of a) s += v; s + [...a].join() + Array.from(a.keys()).join() + Array.from(a.entries()).join(';') + Array.from(a.values()).join()", "787,80,10,7;1,87,8")]
    [InlineData("var a = new Uint8Array([104, 105]); String.fromCharCode.apply(null, a) + Array.prototype.slice.call(a, 1).join() + Array.from(a).length + Array.prototype.map.call(a, function (v) { return v + 1; }).join()", "hi1052105,106")]
    [InlineData("var a = new Uint8Array(3), n = 0; for (var i = 0; i < a.length; i++) { a[i] = i * 2; n += a[i]; } n + ':' + a.length + ':' + a.byteLength + ':' + a.byteOffset", "6:3:3:0")]
    [InlineData("Math.max.apply(null, new Int8Array([3, -9, 5])) + ':' + [].concat(Array.from(new Uint8Array([1, 2]))).length", "5:2")]
    public void ATypedArray_IsSearchedJoinedAndWalkedAsAnArrayIs(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A data view reads and writes each kind of number at any byte of its stretch of a buffer, the high byte first
    /// unless the script asks for the low one first.</summary>
    [Theory]
    [InlineData("var b = new ArrayBuffer(8), v = new DataView(b); v.setUint16(0, 0x0102); v.setUint16(2, 0x0102, true); v.setInt32(4, -2); new Uint8Array(b).join()", "1,2,2,1,255,255,255,254")]
    [InlineData("var v = new DataView(new Uint8Array([1, 2, 3, 4, 255, 254, 253, 252]).buffer); [v.getUint8(0), v.getInt8(4), v.getUint16(0), v.getUint16(0, true), v.getInt16(4), v.getInt16(4, true), v.getUint32(0), v.getUint32(0, true), v.getInt32(4), v.getInt32(4, true)].join()", "1,-1,258,513,-2,-257,16909060,67305985,-66052,-50462977")]
    [InlineData("var v = new DataView(new ArrayBuffer(12)); v.setFloat32(0, 1.5); v.setFloat64(4, -0.1, true); [v.getFloat32(0), v.getFloat64(4, true), v.getUint8(0), v.getUint8(1), v.getFloat32(0, true) === 1.5].join()", "1.5,-0.1,63,192,false")]
    [InlineData("var b = new ArrayBuffer(8), v = new DataView(b, 2, 4); v.setUint8(0, 9); [v.byteOffset, v.byteLength, v.buffer === b, new Uint8Array(b)[2], new DataView(b, 3).byteLength, new DataView(b).byteLength].join()", "2,4,true,9,5,8")]
    [InlineData("var v = new DataView(new ArrayBuffer(4), 1, 2), e = []; [function () { v.getUint16(1); }, function () { v.getUint8(2); }, function () { v.setUint32(0, 1); }, function () { v.getInt8(-1); }, function () { new DataView(new ArrayBuffer(2), 3); }, function () { new DataView(new ArrayBuffer(2), 1, 2); }].forEach(function (f) { try { f(); e.push('ok'); } catch (x) { e.push(x instanceof RangeError); } }); e.join() + v.getUint16(0)", "true,true,true,true,true,true0")]
    [InlineData("var v = new DataView(new ArrayBuffer(4)); v.setUint8(0, 257); v.setInt8(1, 200); v.setUint16(2, 70000); [v.getUint8(0), v.getInt8(1), v.getUint16(2)].join()", "1,-56,4464")]
    public void ADataView_ReadsAndWritesAnyKindAtAnyByteInEitherByteOrder(string source, string expected) =>
        Assert.Equal(expected, Eval(source));

    /// <summary>A buffer past the engine's limit stops the run, and the script cannot catch that.</summary>
    [Theory]
    [InlineData("try { new ArrayBuffer(2000); } catch (e) { }")]
    [InlineData("try { new Float64Array(200); } catch (e) { }")]
    [InlineData("try { new Uint8Array(1024).map(function (v) { return v; }); new Uint8Array(1025); } catch (e) { }")]
    public void ABufferPastTheLimit_StopsTheRun(string source)
    {
        var engine = new JsEngine(new JsLimits { MaxBufferLength = BufferLimit });
        Assert.Throws<JsLimitExceededException>(() => engine.Execute(source));
    }
}
