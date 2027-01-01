using System.Collections.Generic;
using System.IO;
using System.Text;
using Aspose.Pdf;
using Aspose.Pdf.Annotations;
using Xunit;

namespace Aspose.Pdf.Tests;

/// <summary>A rich media annotation shown by a player keeps two assets, the player and the film the player's
/// Flash variables name as their source: its content is the film, its custom player the player.</summary>
public sealed class RichMediaPlayedSourceTests
{
    private static Document Media(string flashVars)
    {
        var objects = new[]
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Annots [4 0 R] >>",
            "<< /Type /Annot /Subtype /RichMedia /Rect [36 200 386 460] /NM (RM1) /RichMediaContent 5 0 R >>",
            "<< /Assets << /Names [(My film.flv) 8 0 R (Player.swf) 9 0 R] >> /Configurations [6 0 R] >>",
            "<< /Subtype /Video /Instances [7 0 R] >>",
            $"<< /Asset 9 0 R /Params << /FlashVars ({flashVars}) >> >>",
            "<< /Type /Filespec /F (My film.flv) /UF (My film.flv) /EF << /F 10 0 R >> >>",
            "<< /Type /Filespec /F (Player.swf) /UF (Player.swf) /EF << /F 11 0 R >> >>",
            "<< /Length 4 >>\nstream\nFILM\nendstream",
            "<< /Length 6 >>\nstream\nPLAYER\nendstream",
        };
        var pdf = new StringBuilder("%PDF-1.7\n");
        var offsets = new List<int>();
        for (var i = 0; i < objects.Length; i++)
        {
            offsets.Add(pdf.Length);
            pdf.Append($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        var xref = pdf.Length;
        pdf.Append($"xref\n0 {objects.Length + 1}\n0000000000 65535 f \n");
        foreach (var offset in offsets) pdf.Append($"{offset:D10} 00000 n \n");
        pdf.Append($"trailer\n<< /Size {objects.Length + 1} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF");
        return new Document(new MemoryStream(Encoding.ASCII.GetBytes(pdf.ToString())));
    }

    private static string Text(Stream? stream) => stream is null ? "(none)" : new StreamReader(stream).ReadToEnd();

    [Fact]
    public void TheContentIsTheFilmThePlayersVariablesName()
    {
        using var doc = Media("source=My%20film.flv&volume=1.00");
        var media = (RichMediaAnnotation)doc.Pages[1].Annotations[1];
        Assert.Equal("FILM", Text(media.Content));
        Assert.Equal("PLAYER", Text(media.CustomPlayer));
        Assert.Equal("source=My%20film.flv&volume=1.00", media.CustomFlashVariables);
    }

    [Fact]
    public void AnInstanceThatNamesNoSourceIsItsOwnAsset()
    {
        using var doc = Media("volume=1.00");
        var media = (RichMediaAnnotation)doc.Pages[1].Annotations[1];
        Assert.Equal("PLAYER", Text(media.Content));
        Assert.Equal("(none)", Text(media.CustomPlayer));
    }
}
