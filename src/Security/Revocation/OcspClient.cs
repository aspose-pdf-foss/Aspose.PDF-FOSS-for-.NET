using System.Globalization;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Aspose.Pdf.Security;

/// <summary>An OCSP exchange (RFC 6960) for one certificate: the request names the certificate by the SHA-1 of
/// its issuer's name and key and its serial; the answer is read only when the responder signed it as the
/// issuer, or with a certificate the issuer signed, and its validity window holds now.</summary>
internal static class OcspClient
{
    public enum Status { Good, Revoked, Unknown }

    private const string Sha1Oid = "1.3.14.3.2.26", BasicResponseOid = "1.3.6.1.5.5.7.48.1.1";
    private const int EnumeratedTag = 0x0A, GeneralizedTimeTag = 0x18;
    private const int GoodTag = 0x80, RevokedTag = 0xA1, ContextConstructed0 = 0xA0;
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    /// <summary>The certificate's status from the responder at <paramref name="url"/>, or the reason none was
    /// had: null for a connection or timeout failure, text for an answer that cannot be trusted.</summary>
    public static (Status? status, string? failure) Check(X509Certificate2 cert, X509Certificate2 issuer, string url, int timeoutMs)
    {
        var (status, failure, _) = Ask(cert, issuer, url, timeoutMs);
        return (status, failure);
    }

    /// <summary>As <see cref="Check"/>, with the responder's answer as it gave it - what a document stores for a
    /// later check - beside a status read from it.</summary>
    internal static (Status? status, string? failure, byte[]? answer) Ask(X509Certificate2 cert, X509Certificate2 issuer, string url, int timeoutMs)
    {
        var certId = CertId(cert, issuer);
        var request = new Asn1Writer();
        request.WriteSequence(ocsp => ocsp.WriteSequence(tbs => tbs.WriteSequence(list =>
            list.WriteSequence(req => req.WriteRaw(certId)))));
        var answer = RevocationHttp.Fetch(url, request.ToArray(), "application/ocsp-request", timeoutMs);
        if (answer is null) return (null, null, null);
        try
        {
            var (status, failure) = ReadResponse(answer, certId, issuer, current: true);
            return (status, failure, status is null ? null : answer);
        }
        catch (Exception)
        {
            return (null, "OCSP check failed, the responder's answer could not be read.", null);
        }
    }

    /// <summary>Whether a stored answer is the issuer's word that the certificate was good, whenever it was given:
    /// its validity window is not held against now.</summary>
    internal static bool SaysGood(byte[] answer, X509Certificate2 cert, X509Certificate2 issuer)
    {
        try
        {
            return ReadResponse(answer, CertId(cert, issuer), issuer, current: false).status == Status.Good;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>CertID ::= SEQUENCE { hashAlgorithm sha1, issuerNameHash, issuerKeyHash, serialNumber }.</summary>
    private static byte[] CertId(X509Certificate2 cert, X509Certificate2 issuer)
    {
        using var sha1 = SHA1.Create();
        var nameHash = sha1.ComputeHash(issuer.SubjectName.RawData);
        var keyHash = sha1.ComputeHash(issuer.GetPublicKey());
        var w = new Asn1Writer();
        w.WriteSequence(id =>
        {
            id.WriteSequence(alg => { alg.WriteOid(Sha1Oid); alg.WriteNull(); });
            id.WriteOctetString(nameHash);
            id.WriteOctetString(keyHash);
            id.WriteIntegerBytes(SerialBytes(cert));
        });
        return w.ToArray();
    }

    /// <summary>The serial's magnitude, big-endian without leading zeros (the writer adds the sign byte an INTEGER needs).</summary>
    internal static byte[] SerialBytes(X509Certificate2 cert)
    {
        var hex = cert.SerialNumber;
        var bytes = new byte[hex.Length / 2];
        for (var i = 0; i < bytes.Length; i++) bytes[i] = byte.Parse(hex.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return Magnitude(bytes);
    }

    /// <summary>The bytes without their leading zeros, one zero for a zero value.</summary>
    internal static byte[] Magnitude(byte[] bytes)
    {
        var start = 0;
        while (start < bytes.Length - 1 && bytes[start] == 0) start++;
        return bytes.Skip(start).ToArray();
    }

    private static (Status? status, string? failure) ReadResponse(byte[] answer, byte[] certId, X509Certificate2 issuer, bool current)
    {
        // OCSPResponse ::= SEQUENCE { responseStatus ENUMERATED, responseBytes [0] EXPLICIT { responseType OID, response OCTET STRING } }
        var outer = new Asn1Reader(answer).ReadSequence();
        var (statusTag, statusValue) = outer.ReadTlv();
        if (statusTag != EnumeratedTag || statusValue.Length != 1 || statusValue[0] != 0)
            return (null, $"OCSP check failed, the responder answered with status {(statusValue.Length > 0 ? statusValue[0] : -1)}.");
        var bytes = outer.ReadContextConstructed(0).ReadSequence();
        if (bytes.ReadOid() != BasicResponseOid) return (null, "OCSP check failed, the responder's answer is of an unknown type.");
        var basic = new Asn1Reader(bytes.ReadOctetString()).ReadSequence();
        var tbsRaw = basic.ReadRawTlv();
        var signatureOid = basic.ReadSequence().ReadOid();
        var signature = basic.ReadBitString();
        var responderCerts = new List<X509Certificate2>();
        if (basic.HasData && basic.PeekTag() == ContextConstructed0)
        {
            var certs = basic.ReadContextConstructed(0).ReadSequence();
            while (certs.HasData) responderCerts.Add(Compat.LoadCertificate(certs.ReadRawTlv()));
        }
        if (!SignedByIssuerOrDelegate(tbsRaw, signatureOid, signature, issuer, responderCerts))
            return (null, "OCSP check failed, the responder's answer is not signed by the certificate's issuer.");
        return ReadSingleResponse(new Asn1Reader(tbsRaw).ReadSequence(), certId, current);
    }

    /// <summary>The answer's signer is the issuer itself, or one of the answer's own certificates that the issuer signed.</summary>
    private static bool SignedByIssuerOrDelegate(byte[] tbs, string signatureOid, byte[] signature,
        X509Certificate2 issuer, List<X509Certificate2> responderCerts)
    {
        if (SignerChainTrust.VerifiesWith(issuer, tbs, signatureOid, signature)) return true;
        foreach (var candidate in responderCerts)
            if (SignerChainTrust.SignatureVerifies(candidate, issuer) && SignerChainTrust.VerifiesWith(candidate, tbs, signatureOid, signature))
                return true;
        return false;
    }

    /// <summary>ResponseData ::= SEQUENCE { version [0] OPTIONAL, responderID, producedAt, responses SEQUENCE OF SingleResponse }.</summary>
    private static (Status? status, string? failure) ReadSingleResponse(Asn1Reader tbs, byte[] certId, bool current)
    {
        if (tbs.PeekTag() == ContextConstructed0) tbs.ReadContextConstructed(0);
        tbs.ReadTlv();   // responderID, by name or by key
        tbs.ReadTlv();   // producedAt
        var responses = tbs.ReadSequence();
        var now = DateTime.UtcNow;
        while (responses.HasData)
        {
            // SingleResponse ::= SEQUENCE { certID, certStatus, thisUpdate, nextUpdate [0] OPTIONAL, singleExtensions [1] OPTIONAL }
            var single = responses.ReadSequence();
            var id = single.ReadRawTlv();
            var (statusTag, _) = single.ReadTlv();
            var (_, thisUpdate) = single.ReadTlv();
            byte[]? nextUpdate = null;
            if (single.HasData && single.PeekTag() == ContextConstructed0) nextUpdate = single.ReadContextConstructed(0).ReadTlv().value;
            if (!id.AsSpan().SequenceEqual(certId)) continue;
            if (current && (GeneralizedTime(thisUpdate) > now + ClockSkew || (nextUpdate is not null && GeneralizedTime(nextUpdate) < now - ClockSkew)))
                return (null, "OCSP check failed, the responder's answer is out of its validity window.");
            return (statusTag switch { GoodTag => Status.Good, RevokedTag => Status.Revoked, _ => Status.Unknown }, null);
        }
        return (null, "OCSP check failed, the responder did not answer for the certificate.");
    }

    private static DateTime GeneralizedTime(byte[] value)
    {
        var text = System.Text.Encoding.ASCII.GetString(value).TrimEnd('Z');
        var dot = text.IndexOf('.');
        if (dot >= 0) text = text.Substring(0, dot);
        return DateTime.ParseExact(text, "yyyyMMddHHmmss", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);
    }
}
