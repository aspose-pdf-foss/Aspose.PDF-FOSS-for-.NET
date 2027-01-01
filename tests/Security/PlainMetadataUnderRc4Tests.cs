using System;
using System.IO;
using System.Text;
using Xunit;

namespace Aspose.Pdf.Tests.Security;

/// <summary>A file whose encryption dictionary says /EncryptMetadata false stores its metadata stream as it is,
/// whatever cipher its other streams take. Under RC4 named by a crypt filter the packet was decrypted all the same
/// and read as noise: no packet, no title.</summary>
public class PlainMetadataUnderRc4Tests
{
    // A blank page with a packet titled "Probe Title", encrypted by a crypt filter of method V2 (RC4, 128 bits),
    // empty user password, /EncryptMetadata false - written for this test.
    private const string File =
        "JVBERi0xLjUKJb/3ov4KMSAwIG9iago8PCAvTWV0YWRhdGEgMyAwIFIgL1BhZ2VzIDQgMCBSIC9UeXBlIC9DYXRhbG9nID4+CmVu" +
        "ZG9iagoyIDAgb2JqCjw8IC9UaXRsZSA8MWM0MWFkYWNiYTM3M2U0YzdhNThmZT4gPj4KZW5kb2JqCjMgMCBvYmoKPDwgL1N1YnR5" +
        "cGUgL1hNTCAvVHlwZSAvTWV0YWRhdGEgL0xlbmd0aCA0MDMgPj4Kc3RyZWFtCjw/eHBhY2tldCBiZWdpbj0i77u/IiBpZD0iVzVN" +
        "ME1wQ2VoaUh6cmVTek5UY3prYzlkIj8+Cjx4OnhtcG1ldGEgeG1sbnM6eD0iYWRvYmU6bnM6bWV0YS8iIHg6eG1wdGs9InBpa2Vw" +
        "ZGYiPgogPHJkZjpSREYgeG1sbnM6cmRmPSJodHRwOi8vd3d3LnczLm9yZy8xOTk5LzAyLzIyLXJkZi1zeW50YXgtbnMjIj4KIDxy" +
        "ZGY6RGVzY3JpcHRpb24gcmRmOmFib3V0PSIiPjxkYzp0aXRsZSB4bWxuczpkYz0iaHR0cDovL3B1cmwub3JnL2RjL2VsZW1lbnRz" +
        "LzEuMS8iPjxyZGY6QWx0PjxyZGY6bGkgeG1sOmxhbmc9IngtZGVmYXVsdCI+UHJvYmUgVGl0bGU8L3JkZjpsaT48L3JkZjpBbHQ+" +
        "PC9kYzp0aXRsZT48L3JkZjpEZXNjcmlwdGlvbj48L3JkZjpSREY+CjwveDp4bXBtZXRhPgoKPD94cGFja2V0IGVuZD0idyI/PgoK" +
        "ZW5kc3RyZWFtCmVuZG9iago0IDAgb2JqCjw8IC9Db3VudCAxIC9LaWRzIFsgNSAwIFIgXSAvVHlwZSAvUGFnZXMgPj4KZW5kb2Jq" +
        "CjUgMCBvYmoKPDwgL0NvbnRlbnRzIDYgMCBSIC9NZWRpYUJveCBbIDAgMCAzMDAgMjAwIF0gL1BhcmVudCA0IDAgUiAvUmVzb3Vy" +
        "Y2VzIDw8ID4+IC9UeXBlIC9QYWdlID4+CmVuZG9iago2IDAgb2JqCjw8IC9MZW5ndGggMCAvRmlsdGVyIC9GbGF0ZURlY29kZSA+" +
        "PgpzdHJlYW0KCmVuZHN0cmVhbQplbmRvYmoKNyAwIG9iago8PCAvQ0YgPDwgL1N0ZENGIDw8IC9BdXRoRXZlbnQgL0RvY09wZW4g" +
        "L0NGTSAvVjIgL0xlbmd0aCAxNiA+PiA+PiAvRW5jcnlwdE1ldGFkYXRhIGZhbHNlIC9GaWx0ZXIgL1N0YW5kYXJkIC9MZW5ndGgg" +
        "MTI4IC9PIDw1NjZmYTg3M2VlMzNjNzk3Y2QzYjkwNGZkYWRmODE0YWZhMzRkZjlhMzhmNmVkNDFiOTg0ZTJjNmRhMmFhNmY1PiAv" +
        "T0UgPD4gL1AgLTEwMjggL1IgNCAvU3RtRiAvU3RkQ0YgL1N0ckYgL1N0ZENGIC9VIDxjY2JjMzIzOTQ5ZGNjZDM1ZTM5ZjRiN2Q1" +
        "YTg4MWZhYTAwMjE0NDY5OTBiOWU0MTE0MDcxYTRkOTEwNDk4NGMxPiAvVUUgPD4gL1YgNCA+PgplbmRvYmoKeHJlZgowIDgKMDAw" +
        "MDAwMDAwMCA2NTUzNSBmIAowMDAwMDAwMDE1IDAwMDAwIG4gCjAwMDAwMDAwODAgMDAwMDAgbiAKMDAwMDAwMDEzMyAwMDAwMCBu" +
        "IAowMDAwMDAwNjE3IDAwMDAwIG4gCjAwMDAwMDA2NzYgMDAwMDAgbiAKMDAwMDAwMDc4MiAwMDAwMCBuIAowMDAwMDAwODUyIDAw" +
        "MDAwIG4gCnRyYWlsZXIgPDwgL0luZm8gMiAwIFIgL1Jvb3QgMSAwIFIgL1NpemUgOCAvSUQgWzxlYTU5MWE5NjQ1MjU2MTgxYmNi" +
        "M2U5YzQ1MDc0OGEyNz48ZWE1OTFhOTY0NTI1NjE4MWJjYjNlOWM0NTA3NDhhMjc+XSAvRW5jcnlwdCA3IDAgUiA+PgpzdGFydHhy" +
        "ZWYKMTE4OAolJUVPRgo=";

    [Fact]
    public void TheMetadataStoredPlainIsReadAsItIs()
    {
        using var document = new Document(new MemoryStream(Convert.FromBase64String(File)));
        using var packet = new MemoryStream();
        document.GetXmpMetadata(packet);
        var xmp = Encoding.UTF8.GetString(packet.ToArray());
        Assert.Contains("<?xpacket", xmp);
        Assert.Contains("Probe Title", xmp);
        // The strings of the same file are encrypted, and still read.
        Assert.Equal("Probe Title", document.Info.Title);
    }
}
