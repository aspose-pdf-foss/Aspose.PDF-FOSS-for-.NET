using System.IO;
using System.Linq;
using System.Text;
using Aspose.Pdf.Core;
using Xunit;

namespace Aspose.Pdf.Tests.Optimization;

/// <summary>A PDF/A conversion repairs the integers and names past the implementation limits (ISO 19005-1 6.1.12,
/// 19005-2 6.1.13): an integer beyond ±2^31 takes the nearest value within the range, and a resource name longer
/// than 127 bytes is renamed with every use of it in the content, where the conversion reported success and the
/// file kept both. A long name it cannot rename is logged as a problem it does not repair.</summary>
public class PdfALimitRepairTests
{
    private static readonly string LongName = "C" + new string('0', 130) + "3";

    /// <summary>A page that paints in a colour space named <paramref name="spaceName"/>, with a link whose
    /// destination zooms by <paramref name="zoom"/> and a catalog entry of <paramref name="catalogExtra"/>.</summary>
    private static Document Build(string spaceName, string zoom = "1", string catalogExtra = "")
    {
        var content = $"q /{spaceName} cs 0 0 0 scn 72 700 100 50 re f Q";
        var objects = new[]
        {
            $"<< /Type /Catalog /Pages 2 0 R /OpenAction 6 0 R {catalogExtra} >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 612 792] /Contents 4 0 R /Resources << /ColorSpace << /{spaceName} 5 0 R >> >> >>",
            $"<< /Length {content.Length} >>\nstream\n{content}\nendstream",
            "[/CalRGB << /WhitePoint [0.9505 1 1.089] >>]",
            $"<< /Type /Action /S /GoTo /D [3 0 R /XYZ null null {zoom}] >>",
        };
        var body = new StringBuilder("%PDF-1.4\n");
        var offsets = new int[objects.Length];
        for (var i = 0; i < objects.Length; i++)
        {
            offsets[i] = body.Length;
            body.Append(i + 1).Append(" 0 obj\n").Append(objects[i]).Append("\nendobj\n");
        }
        var xref = body.Length;
        body.Append("xref\n0 ").Append(objects.Length + 1).Append("\n0000000000 65535 f \n");
        foreach (var offset in offsets) body.Append(offset.ToString("D10")).Append(" 00000 n \n");
        body.Append("trailer\n<< /Size ").Append(objects.Length + 1).Append(" /Root 1 0 R >>\nstartxref\n")
            .Append(xref).Append("\n%%EOF\n");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(body.ToString())));
    }

    private static (Document Converted, string Log, bool Verdict) Convert(Document document)
    {
        using var log = new MemoryStream();
        var verdict = document.Convert(new PdfFormatConversionOptions(log, PdfFormat.PDF_A_1B, ConvertErrorAction.Delete));
        var saved = new MemoryStream();
        document.Save(saved);
        return (new Document(new MemoryStream(saved.ToArray())), Encoding.UTF8.GetString(log.ToArray()), verdict);
    }

    [Fact]
    public void ALongResourceNameIsRenamedWithItsUses()
    {
        using var source = Build(LongName);
        var (converted, log, verdict) = Convert(source);
        using (converted)
        {
            var page = converted.Pages[1];
            var spaces = converted.Reader.ResolveDict(converted.Reader.ResolveDict(page.Dict.Get("Resources"))!.Get("ColorSpace"))!;
            var key = Assert.Single(spaces.Keys);
            Assert.True(key.Length <= 127, key);
            var content = Encoding.ASCII.GetString(page.GetContentStreamBytes()!);
            Assert.Contains("/" + key + " cs", content);
            Assert.DoesNotContain(LongName, content);
        }
        Assert.True(verdict, log);
        Assert.Contains("Name object with a length greater than 127 bytes", log);
    }

    [Fact]
    public void AnIntegerPastTheRangeTakesItsLimit()
    {
        using var source = Build("CS0", zoom: "2147483648");
        var (converted, log, verdict) = Convert(source);
        using (converted)
        {
            var reader = converted.Reader;
            var action = reader.ResolveDict(reader.Catalog.Get("OpenAction"))!;
            var destination = (PdfArray)reader.Resolve(action.Get("D"))!;
            Assert.Equal(int.MaxValue, ((PdfInteger)destination[4]).Value);
        }
        Assert.True(verdict, log);
        Assert.Contains("Integer value is out of range", log);
    }

    [Fact]
    public void ALongNameOutsideTheResourcesIsReportedNotRenamed()
    {
        using var source = Build("CS0", catalogExtra: "/PageMode /" + LongName);
        var (converted, log, verdict) = Convert(source);
        converted.Dispose();
        Assert.False(verdict);
        Assert.Contains("Convertable=\"False\">Name object with a length greater than 127 bytes", log);
    }

    [Fact]
    public void AFileWithinTheLimitsIsLeftAsItIs()
    {
        using var source = Build("CS0");
        var (converted, log, _) = Convert(source);
        using (converted)
            Assert.Equal(["CS0"], converted.Reader.ResolveDict(converted.Reader.ResolveDict(converted.Pages[1].Dict.Get("Resources"))!.Get("ColorSpace"))!.Keys.ToArray());
        Assert.DoesNotContain("ImplementationLimits", log);
        Assert.DoesNotContain("out of range", log);
    }
}
