using System.Collections.Generic;
using System.IO;
using System.Text;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Tagged;

/// <summary>
/// The XML of a tagged document, where an element's content comes in more than one piece: each piece of marked
/// content is a <c>Text</c> child in its place - beside its sibling pieces and beside child elements - and inside
/// one piece a line that follows another continues after a space. The pieces used to be joined into one string,
/// so a paragraph marked line by line read with its line ends run together. And the XML of a form that asks its
/// reader to build the pages is that of the form laid out, not of the notice to wait the file carries.
/// </summary>
public class TaggedXmlPiecesTests
{
    private const string Content =
        "BT /F1 12 Tf 72 720 Td\n"
        + "/P <</MCID 0>> BDC (One piece, first line) Tj 0 -14 Td (second line of it) Tj EMC\n"
        + "0 -40 Td\n/P <</MCID 1>> BDC (Two pieces: the first) Tj EMC\n0 -14 Td\n/P <</MCID 2>> BDC (and the second) Tj EMC\n"
        + "0 -40 Td\n/P <</MCID 3>> BDC (Before a link ) Tj EMC\n/Link <</MCID 4>> BDC (the link text) Tj EMC\n/P <</MCID 5>> BDC ( after it) Tj EMC\n"
        + "0 -40 Td\n/P <</MCID 6>> BDC (kerned ) Tj (wo) Tj (rd) Tj 0 -14 Td (hyphen-) Tj 0 -14 Td (ated) Tj EMC\n"
        + "0 -60 Td\n/Span <</MCID 7>> BDC (a span) Tj EMC\n/P <</MCID 8>> BDC ( inside a paragraph) Tj EMC\nET\n";

    /// <summary>A tagged page of five paragraphs: one piece of two lines; two pieces; text round a link; one piece
    /// of kerned shows and three lines; a span and a piece.</summary>
    private static byte[] TaggedFile() => XfaFormFile.File(new List<string>
    {
        "<< /Type /Catalog /Pages 2 0 R /MarkInfo << /Marked true >> /StructTreeRoot 6 0 R >>",
        "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
        "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /Font << /F1 5 0 R >> >> /StructParents 0 >>",
        XfaFormFile.Stream(Content),
        "<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>",
        "<< /Type /StructTreeRoot /K 7 0 R /ParentTree << /Nums [0 [8 0 R 9 0 R 9 0 R 10 0 R 11 0 R 10 0 R 12 0 R 14 0 R 13 0 R]] >> >>",
        "<< /Type /StructElem /S /Document /P 6 0 R /K [8 0 R 9 0 R 10 0 R 12 0 R 13 0 R] >>",
        "<< /Type /StructElem /S /P /P 7 0 R /Pg 3 0 R /K 0 >>",
        "<< /Type /StructElem /S /P /P 7 0 R /Pg 3 0 R /K [1 2] >>",
        "<< /Type /StructElem /S /P /P 7 0 R /Pg 3 0 R /K [3 11 0 R 5] >>",
        "<< /Type /StructElem /S /Link /P 10 0 R /Pg 3 0 R /K 4 >>",
        "<< /Type /StructElem /S /P /P 7 0 R /Pg 3 0 R /K 6 >>",
        "<< /Type /StructElem /S /P /P 7 0 R /Pg 3 0 R /K [14 0 R 8] >>",
        "<< /Type /StructElem /S /Span /P 13 0 R /Pg 3 0 R /K 7 >>",
    });

    private static string Xml(byte[] file)
    {
        using var doc = new Document(new MemoryStream(file));
        var saved = new MemoryStream();
        doc.Save(saved, SaveFormat.Xml);
        return Encoding.UTF8.GetString(saved.ToArray());
    }

    [Fact]
    public void EachPieceOfAnElementsContentIsATextChildAndLinesWithinAPieceAreJoinedByASpace()
    {
        const string expected =
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n"
            + "<StructTreeRoot>\r\n"
            + "  <Document>\r\n"
            + "    <P>One piece, first line second line of it</P>\r\n"
            + "    <P>\r\n"
            + "      <Text>Two pieces: the first</Text>\r\n"
            + "      <Text>and the second</Text>\r\n"
            + "    </P>\r\n"
            + "    <P>\r\n"
            + "      <Text>Before a link </Text>\r\n"
            + "      <Link>the link text</Link>\r\n"
            + "      <Text> after it</Text>\r\n"
            + "    </P>\r\n"
            // Shows on one line stay as they are - a word kerned apart is still one word - and each new line
            // follows after a space.
            + "    <P>kerned word hyphen- ated</P>\r\n"
            + "    <P>\r\n"
            + "      <Span>a span</Span>\r\n"
            + "      <Text> inside a paragraph</Text>\r\n"
            + "    </P>\r\n"
            + "  </Document>\r\n"
            + "</StructTreeRoot>";

        Assert.Equal(expected, Xml(TaggedFile()));
    }

    private static byte[] DynamicForm() => XfaFormFile.Dynamic(
        "<subform name=\"body\" layout=\"tb\" w=\"540pt\">"
        + "<draw w=\"400pt\" h=\"30pt\"><value><text>Request for information</text></value><font typeface=\"Arial\" size=\"18pt\" weight=\"bold\"/></draw>"
        + "<draw w=\"400pt\" h=\"20pt\"><value><text>The system shall keep every form it is given.</text></value><font typeface=\"Arial\" size=\"10pt\"/></draw>"
        + "</subform>",
        taggedNotice: true);

    [Fact]
    public void TheXmlOfAFormThatAsksToBeLaidOutIsThatOfTheFormNotOfTheNoticeToWait()
    {
        var xml = Xml(DynamicForm());

        Assert.DoesNotContain("Please wait", xml);
        Assert.Contains("Request for information", xml);
        Assert.Contains("The system shall keep every form it is given.", xml);
    }

    [Fact]
    public void TheFormItselfStaysTheFormItWas()
    {
        using var doc = new Document(new MemoryStream(DynamicForm()));
        doc.Save(new MemoryStream(), SaveFormat.Xml);

        Assert.Equal(FormType.Dynamic, doc.Form.Type);
        Assert.True(doc.Form.HasXfa);
        var saved = new MemoryStream();
        doc.Save(saved);
        var text = Encoding.GetEncoding("ISO-8859-1").GetString(saved.ToArray());
        Assert.Contains("/NeedsRendering true", text);
        Assert.Contains("/StructTreeRoot", text);
    }
}
