using System.Collections.Generic;
using System.IO;
using System.Text;

namespace Aspose.Pdf.Tests.Helpers;

/// <summary>Small XFA forms written out as PDF files, for the tests that lay them out or read them.</summary>
internal static class XfaFormFile
{
    internal const string TemplateNamespace = "http://www.xfa.org/schema/xfa-template/2.8/";

    /// <summary>One Letter page area with a content area of the given height, 540 points wide.</summary>
    internal static string PageSet(int contentHeight) =>
        "<pageSet><pageArea name=\"Page\"><medium short=\"612pt\" long=\"792pt\"/>"
        + $"<contentArea x=\"36pt\" y=\"36pt\" w=\"540pt\" h=\"{contentHeight}pt\"/></pageArea></pageSet>";

    /// <summary>
    /// A dynamic form: the catalog asks its reader to build the pages, and the one page the file carries is the
    /// notice to wait - tagged as a paragraph when <paramref name="taggedNotice"/>, as a designer writes it.
    /// </summary>
    internal static byte[] Dynamic(string body, string record = "", string? pageSet = null, bool taggedNotice = false)
    {
        var template = $"<template xmlns=\"{TemplateNamespace}\"><subform name=\"form1\" layout=\"tb\">"
            + (pageSet ?? PageSet(700)) + body + "</subform></template>";
        var datasets = "<xfa:datasets xmlns:xfa=\"http://www.xfa.org/schema/xfa-data/1.0/\"><xfa:data><form1>" + record
            + "</form1></xfa:data></xfa:datasets>";
        var content = taggedNotice
            ? "/P <</MCID 0>> BDC BT /F1 12 Tf 72 700 Td (Please wait...) Tj ET EMC"
            : "BT /F1 12 Tf 72 700 Td (Please wait...) Tj ET";
        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R /NeedsRendering true /AcroForm 6 0 R"
                + (taggedNotice ? " /MarkInfo << /Marked true >> /StructTreeRoot 9 0 R" : "") + " >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >>"
                + (taggedNotice ? " /StructParents 0" : "") + " >>",
            Stream(content),
            "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
            "<< /Fields [] /XFA [(template) 7 0 R (datasets) 8 0 R] >>",
            Stream(template),
            Stream(datasets),
        };
        if (taggedNotice)
        {
            objects.Add("<< /Type /StructTreeRoot /K 10 0 R /ParentTree << /Nums [0 [11 0 R]] >> >>");
            objects.Add("<< /Type /StructElem /S /Document /P 9 0 R /K 11 0 R >>");
            objects.Add("<< /Type /StructElem /S /P /P 10 0 R /Pg 3 0 R /K 0 >>");
        }
        return File(objects);
    }

    internal static string Stream(string data) =>
        $"<< /Length {Encoding.UTF8.GetByteCount(data)} >>\nstream\n{data}\nendstream";

    /// <summary>A PDF file of the objects given, numbered from 1, the first being the catalog.</summary>
    internal static byte[] File(IReadOnlyList<string> objects)
    {
        using var ms = new MemoryStream();
        void Write(string s) { var bytes = Encoding.UTF8.GetBytes(s); ms.Write(bytes, 0, bytes.Length); }
        Write("%PDF-1.7\n");
        var offsets = new long[objects.Count];
        for (var i = 0; i < objects.Count; i++)
        {
            offsets[i] = ms.Position;
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = ms.Position;
        Write($"xref\n0 {objects.Count + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) Write($"{offset:D10} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return ms.ToArray();
    }
}
