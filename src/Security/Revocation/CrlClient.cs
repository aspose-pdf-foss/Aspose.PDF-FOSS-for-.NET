using System.Globalization;
using System.Security.Cryptography.X509Certificates;

namespace Aspose.Pdf.Security;

/// <summary>A certificate's standing in its issuer's CRL (RFC 5280 5): the list fetched from a distribution
/// point, read only when the issuer signed it and it is current, the certificate's serial looked up in it.</summary>
internal static class CrlClient
{
    private const int IntegerTag = 0x02, SequenceTag = 0x30, UtcTimeTag = 0x17, GeneralizedTimeTag = 0x18;
    private const string PemHeader = "-----BEGIN";
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>Whether the certificate is listed as revoked by the first list of <paramref name="urls"/> that can be
    /// had and trusted; null with a reason when none can.</summary>
    public static (bool? revoked, string? failure) Check(X509Certificate2 cert, X509Certificate2 issuer, IReadOnlyList<string> urls, int timeoutMs)
    {
        var (revoked, failure, _) = Fetch(cert, issuer, urls, timeoutMs);
        return (revoked, failure);
    }

    /// <summary>As <see cref="Check"/>, with the list the verdict was read from, DER - what a document stores for a
    /// later check.</summary>
    internal static (bool? revoked, string? failure, byte[]? list) Fetch(X509Certificate2 cert, X509Certificate2 issuer, IReadOnlyList<string> urls, int timeoutMs)
    {
        string? failure = null;
        foreach (var url in urls)
        {
            var body = RevocationHttp.Fetch(url, null, null, timeoutMs);
            if (body is null) continue;
            try
            {
                var der = Der(body);
                var (revoked, why) = Read(der, cert, issuer, current: true);
                if (revoked is not null) return (revoked, null, der);
                failure = why;
            }
            catch (Exception)
            {
                failure = "Failed to obtain certificate revocation list.";
            }
        }
        return (null, failure ?? "Failed to obtain certificate revocation list.", null);
    }

    /// <summary>Whether a stored list is the issuer's and does not name the certificate, whenever it was issued:
    /// its expiry is not held against now.</summary>
    internal static bool ClearsCertificate(byte[] der, X509Certificate2 cert, X509Certificate2 issuer)
    {
        try
        {
            return Read(der, cert, issuer, current: false).revoked == false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static byte[] Der(byte[] body)
    {
        if (body.Length < PemHeader.Length || System.Text.Encoding.ASCII.GetString(body, 0, PemHeader.Length) != PemHeader) return body;
        var text = System.Text.Encoding.ASCII.GetString(body);
        var start = text.IndexOf('\n', text.IndexOf(PemHeader, StringComparison.Ordinal)) + 1;
        var end = text.IndexOf("-----END", start, StringComparison.Ordinal);
        return Convert.FromBase64String(text.Substring(start, end - start).Replace("\r", "").Replace("\n", ""));
    }

    /// <summary>CertificateList ::= SEQUENCE { tbsCertList, signatureAlgorithm, signatureValue }; TBSCertList ::=
    /// SEQUENCE { version OPTIONAL, signature, issuer, thisUpdate, nextUpdate OPTIONAL, revokedCertificates OPTIONAL, ... }.</summary>
    private static (bool? revoked, string? failure) Read(byte[] der, X509Certificate2 cert, X509Certificate2 issuer, bool current)
    {
        var outer = new Asn1Reader(der).ReadSequence();
        var tbsRaw = outer.ReadRawTlv();
        var signatureOid = outer.ReadSequence().ReadOid();
        var signature = outer.ReadBitString();
        if (!SignerChainTrust.VerifiesWith(issuer, tbsRaw, signatureOid, signature))
            return (null, "Failed to obtain certificate revocation list: the list is not signed by the certificate's issuer.");
        var tbs = new Asn1Reader(tbsRaw).ReadSequence();
        if (tbs.PeekTag() == IntegerTag) tbs.ReadInteger();
        tbs.Skip();   // the signature algorithm
        var issuerName = tbs.ReadRawTlv();
        if (!issuerName.AsSpan().SequenceEqual(issuer.SubjectName.RawData))
            return (null, "Failed to obtain certificate revocation list: the list is another issuer's.");
        tbs.ReadTlv();   // thisUpdate
        var now = DateTime.UtcNow;
        if (tbs.HasData && tbs.PeekTag() is UtcTimeTag or GeneralizedTimeTag)
        {
            var (tag, value) = tbs.ReadTlv();
            if (current && Time(tag, value) < now - ClockSkew)
                return (null, "Failed to obtain certificate revocation list: the list has expired.");
        }
        var serial = OcspClient.SerialBytes(cert);
        if (tbs.HasData && tbs.PeekTag() == SequenceTag)
        {
            var revoked = tbs.ReadSequence();
            while (revoked.HasData)
            {
                var entry = revoked.ReadSequence();
                if (OcspClient.Magnitude(entry.ReadIntegerBytes()).AsSpan().SequenceEqual(serial)) return (true, null);
            }
        }
        return (false, null);
    }

    private static DateTime Time(int tag, byte[] value)
    {
        var text = System.Text.Encoding.ASCII.GetString(value).TrimEnd('Z');
        var format = tag == UtcTimeTag ? "yyMMddHHmmss" : "yyyyMMddHHmmss";
        return DateTime.ParseExact(text, format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }
}
