using System.Security.Cryptography.X509Certificates;

namespace Aspose.Pdf.Security;

/// <summary>Where a certificate says its revocation status is published: the OCSP responders of its authority
/// information access extension and the HTTP distribution points of its CRL distribution points extension
/// (RFC 5280 4.2.2.1 and 4.2.1.13).</summary>
internal static class CertificateUrls
{
    private const string AuthorityInfoAccess = "1.3.6.1.5.5.7.1.1", CrlDistributionPoints = "2.5.29.31";
    private const string AccessMethodOcsp = "1.3.6.1.5.5.7.48.1", AccessMethodCaIssuers = "1.3.6.1.5.5.7.48.2";
    private const int UriGeneralNameTag = 0x86;   // [6] IMPLICIT IA5String, primitive
    private const int ContextConstructed0 = 0xA0;

    /// <summary>The certificate's OCSP responder URLs, in the order the extension lists them.</summary>
    public static List<string> OcspResponders(X509Certificate2 cert) => AccessLocations(cert, AccessMethodOcsp);

    /// <summary>Where the certificate's issuer certificate is published (the caIssuers access method).</summary>
    public static List<string> CaIssuers(X509Certificate2 cert) => AccessLocations(cert, AccessMethodCaIssuers);

    private static List<string> AccessLocations(X509Certificate2 cert, string accessMethod)
    {
        var urls = new List<string>();
        var ext = Extension(cert, AuthorityInfoAccess);
        if (ext is null) return urls;
        try
        {
            // SEQUENCE OF AccessDescription ::= SEQUENCE { accessMethod OID, accessLocation GeneralName }
            var list = new Asn1Reader(ext).ReadSequence();
            while (list.HasData)
            {
                var description = list.ReadSequence();
                var method = description.ReadOid();
                var (tag, value) = description.ReadTlv();
                if (method == accessMethod && tag == UriGeneralNameTag) AddHttp(urls, value);
            }
        }
        catch
        {
            // a malformed extension names no responder
        }
        return urls;
    }

    /// <summary>The certificate's CRL distribution point URLs (full names only; HTTP and HTTPS).</summary>
    public static List<string> CrlUrls(X509Certificate2 cert)
    {
        var urls = new List<string>();
        var ext = Extension(cert, CrlDistributionPoints);
        if (ext is null) return urls;
        try
        {
            // SEQUENCE OF DistributionPoint ::= SEQUENCE { distributionPoint [0] { fullName [0] GeneralNames } ... }
            var list = new Asn1Reader(ext).ReadSequence();
            while (list.HasData)
            {
                var point = list.ReadSequence();
                if (point.PeekTag() != ContextConstructed0) continue;
                var name = point.ReadContextConstructed(0);
                if (name.PeekTag() != ContextConstructed0) continue;
                var names = name.ReadContextConstructed(0);
                while (names.HasData)
                {
                    var (tag, value) = names.ReadTlv();
                    if (tag == UriGeneralNameTag) AddHttp(urls, value);
                }
            }
        }
        catch
        {
            // a malformed extension names no distribution point
        }
        return urls;
    }

    private static void AddHttp(List<string> urls, byte[] ia5)
    {
        var url = System.Text.Encoding.ASCII.GetString(ia5).Trim();
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            urls.Add(url);
    }

    private static byte[]? Extension(X509Certificate2 cert, string oid)
    {
        foreach (var ext in cert.Extensions)
            if (ext.Oid?.Value == oid) return ext.RawData;
        return null;
    }
}
