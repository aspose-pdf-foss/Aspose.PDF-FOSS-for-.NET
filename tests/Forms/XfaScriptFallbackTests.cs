using System.Linq;
using System.Xml;
using Aspose.Pdf.Forms.Xfa;
using Xunit;

namespace Aspose.Pdf.Tests.Forms;

/// <summary>A render's XFA script the runner gives up on is read again on the JavaScript engine: it decides when it
/// runs to its end over what the host models, and a script that reads what the host does not model still decides
/// nothing.</summary>
public class XfaScriptFallbackTests
{
    /// <summary>The value field <paramref name="field"/> holds after a render's script run of a form whose fields
    /// carry the given initialize scripts.</summary>
    private static string? ValueAfterRender(string field, params (string Name, string Script)[] fields)
    {
        var body = string.Concat(fields.Select(f =>
            $"<field name=\"{f.Name}\"><ui><textEdit/></ui><event activity=\"initialize\">"
            + $"<script contentType=\"application/x-javascript\"><![CDATA[{f.Script}]]></script></event></field>"));
        var doc = new XmlDocument();
        doc.LoadXml($"<template xmlns=\"http://www.xfa.org/schema/xfa-template/2.8/\"><subform name=\"form1\">{body}</subform></template>");
        var root = (XmlElement)doc.DocumentElement!.FirstChild!;
        var model = XfaFormModel.BuildForRender(root, root, _ => null);
        XfaScriptRunner.RunForRender(model);
        return model.FindByName(field)!.RawValue;
    }

    [Fact]
    public void AScriptThatUsesTheGlobalObjectDecides()
        => Assert.Equal("10", ValueAfterRender("b", ("b", "global.total = 5; this.rawValue = global.total * 2;")));

    [Fact]
    public void AScriptWithAnObjectLiteralAndAForInLoopDecides()
        => Assert.Equal("xy", ValueAfterRender("b", ("b", "var o = { x: 1, y: 2 }; var s = ''; for (var k in o) s += k; this.rawValue = s;")));

    [Fact]
    public void AScriptReadingAnotherFieldByNameSeesItsValue()
        => Assert.Equal("A!", ValueAfterRender("b", ("a", "this.rawValue = 'A';"), ("b", "var o = { tail: '!' }; this.rawValue = a.rawValue + o.tail;")));

    [Fact]
    public void AScriptThatReadsWhatTheHostDoesNotModelStillDecidesNothing()
        => Assert.Null(ValueAfterRender("b", ("b", "var o = {}; var v = this.mysteryProperty; this.rawValue = 'x' + o;")));

    [Fact]
    public void AScriptTheRunnerReadsWholeIsLeftToTheRunner()
        => Assert.Equal("plain", ValueAfterRender("b", ("b", "this.rawValue = 'plain';")));
}
