using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Aspose.Pdf.Security;

namespace Aspose.Pdf.Tests.Helpers;

/// <summary>A certificate authority for tests, with what it publishes held in memory: it issues a signer's
/// certificate that names an OCSP responder and a revocation list, answers for it as an OCSP responder does, and
/// issues its revocation list - no network, no machine store.</summary>
internal sealed class TestAuthority : IDisposable
{
    public const string OcspUrl = "http://ocsp.authority.test/";
    public const string CrlUrl = "http://crl.authority.test/list.crl";
    public const string Password = "test";

    private const string Sha256WithRsa = "1.2.840.113549.1.1.11";
    private const string AuthorityInfoAccess = "1.3.6.1.5.5.7.1.1", OcspAccess = "1.3.6.1.5.5.7.48.1", CrlDistributionPoints = "2.5.29.31";
    private const string BasicOcspResponse = "1.3.6.1.5.5.7.48.1.1";
    private const int UriName = 6;

    private readonly RSA _key = RSA.Create(2048);

    public X509Certificate2 Certificate { get; }

    /// <summary>The requests made of the authority, by URL.</summary>
    public List<string> Asked { get; } = new();

    public TestAuthority()
    {
        var request = new CertificateRequest("CN=Test Authority", _key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        Certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(2));
    }

    /// <summary>A PFX of a signer the authority issued and the authority's own certificate; the signer's certificate
    /// names the responder, the revocation list, or both.</summary>
    public byte[] IssueSignerPfx(bool namesResponder, bool namesList, out X509Certificate2 signer)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Test Signer", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        if (namesResponder)
        {
            var access = new Asn1Writer();
            access.WriteSequence(list => list.WriteSequence(entry =>
            {
                entry.WriteOid(OcspAccess);
                entry.WriteContextImplicit(UriName, System.Text.Encoding.ASCII.GetBytes(OcspUrl));
            }));
            request.CertificateExtensions.Add(new X509Extension(AuthorityInfoAccess, access.ToArray(), false));
        }
        if (namesList)
        {
            var points = new Asn1Writer();
            points.WriteSequence(list => list.WriteSequence(point => point.WriteContextConstructed(0, name =>
                name.WriteContextConstructed(0, full => full.WriteContextImplicit(UriName, System.Text.Encoding.ASCII.GetBytes(CrlUrl))))));
            request.CertificateExtensions.Add(new X509Extension(CrlDistributionPoints, points.ToArray(), false));
        }
        var serial = new byte[] { 0x21, 0x43, 0x65, 0x07 };
        using var issued = request.Create(Certificate, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), serial);
        using var withKey = issued.CopyWithPrivateKey(key);
        signer = Compat.LoadCertificate(issued.RawData);
        var bag = new X509Certificate2Collection { withKey, Compat.LoadCertificate(Certificate.RawData) };
        return bag.Export(X509ContentType.Pfx, Password)!;
    }

    /// <summary>The exchange that stands for the network: an OCSP answer for a request posted to the responder,
    /// the revocation list for a GET of its URL, nothing for anything else.</summary>
    public Func<string, byte[]?, byte[]?> Exchange(bool good = true, bool listNamesSigner = false) => (url, posted) =>
    {
        Asked.Add(url);
        if (url == OcspUrl && posted is not null) return OcspAnswer(posted, good);
        if (url == CrlUrl && posted is null) return RevocationList(listNamesSigner ? new byte[] { 0x21, 0x43, 0x65, 0x07 } : null);
        return null;
    };

    /// <summary>A chain as a certificate tool of the 2000s made it: a root that signs itself with MD5 and writes its
    /// key's modulus without the leading zero that keeps it positive, and a signer it signs under the older name of
    /// SHA-1 with RSA, neither naming a responder or a list. The PFX of the signer and the root, and the two
    /// certificates.</summary>
    public static byte[] OldStylePfx(out X509Certificate2 signer, out X509Certificate2 root)
    {
        const string md5WithRsa = "1.2.840.113549.1.1.4", olderSha1WithRsa = "1.3.14.3.2.29";
        using var rootKey = RSA.Create(2048);
        var rootRequest = new CertificateRequest("CN=Old Root", rootKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        rootRequest.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        using var modernRoot = rootRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-2), DateTimeOffset.UtcNow.AddYears(2));
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Old Signer", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var modernSigner = request.Create(modernRoot, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(1), new byte[] { 0x44, 0x01 });

        root = Compat.LoadCertificate(SignedAgain(modernRoot.RawData, rootKey, md5WithRsa, HashAlgorithmName.MD5, unpaddedModulus: true));
        signer = Compat.LoadCertificate(SignedAgain(modernSigner.RawData, rootKey, olderSha1WithRsa, HashAlgorithmName.SHA1));
        using var withKey = signer.CopyWithPrivateKey(key);
        return new X509Certificate2Collection { withKey, Compat.LoadCertificate(root.RawData) }.Export(X509ContentType.Pfx, Password)!;
    }

    /// <summary>The certificate with its signature algorithm named <paramref name="oid"/> and signed afresh with
    /// <paramref name="issuerKey"/>: Certificate { TBSCertificate { [0] version, serial, algorithm, ... }, algorithm, signature }.</summary>
    private static byte[] SignedAgain(byte[] certificate, RSA issuerKey, string oid, HashAlgorithmName hash, bool unpaddedModulus = false)
    {
        const int explicitVersion = 0xA0, fieldsBeforeTheKey = 3;
        var fields = new Asn1Reader(certificate).ReadSequence().ReadSequence();
        var rebuilt = new Asn1Writer();
        rebuilt.WriteSequence(tbs =>
        {
            if (fields.PeekTag() == explicitVersion) tbs.WriteRaw(fields.ReadRawTlv());
            tbs.WriteRaw(fields.ReadRawTlv());                                  // the serial
            fields.Skip();                                                      // the algorithm it was made with
            tbs.WriteSequence(alg => { alg.WriteOid(oid); alg.WriteNull(); });
            for (var i = 0; i < fieldsBeforeTheKey; i++) tbs.WriteRaw(fields.ReadRawTlv());   // issuer, validity, subject
            var keyInfo = fields.ReadRawTlv();
            tbs.WriteRaw(unpaddedModulus ? WithUnpaddedModulus(keyInfo) : keyInfo);
            while (fields.HasData) tbs.WriteRaw(fields.ReadRawTlv());
        });
        var body = rebuilt.ToArray();
        var whole = new Asn1Writer();
        whole.WriteSequence(outer =>
        {
            outer.WriteRaw(body);
            outer.WriteSequence(alg => { alg.WriteOid(oid); alg.WriteNull(); });
            outer.WriteBitString(issuerKey.SignData(body, hash, RSASignaturePadding.Pkcs1));
        });
        return whole.ToArray();
    }

    /// <summary>SubjectPublicKeyInfo { algorithm, BIT STRING RSAPublicKey { modulus, exponent } } with the modulus
    /// written as its bare bytes - top bit set, so read by the rules a negative number.</summary>
    private static byte[] WithUnpaddedModulus(byte[] keyInfo)
    {
        const byte integerTag = 0x02;
        var info = new Asn1Reader(keyInfo).ReadSequence();
        var algorithm = info.ReadRawTlv();
        var key = new Asn1Reader(info.ReadBitString()).ReadSequence();
        var modulus = key.ReadIntegerBytes();
        var exponent = key.ReadRawTlv();
        var bare = new List<byte> { integerTag, 0x82, (byte)(modulus.Length >> 8), (byte)modulus.Length };
        bare.AddRange(modulus);
        var rsaKey = new Asn1Writer();
        rsaKey.WriteSequence(k => { k.WriteRaw(bare.ToArray()); k.WriteRaw(exponent); });
        var rebuilt = new Asn1Writer();
        rebuilt.WriteSequence(i => { i.WriteRaw(algorithm); i.WriteBitString(rsaKey.ToArray()); });
        return rebuilt.ToArray();
    }

    private static void WriteAlgorithm(Asn1Writer w) => w.WriteSequence(alg => { alg.WriteOid(Sha256WithRsa); alg.WriteNull(); });

    private byte[] Signed(byte[] tbs) => _key.SignData(tbs, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

    /// <summary>OCSPResponse { successful, [0] { basic, OCTET STRING BasicOCSPResponse { ResponseData, algorithm, signature } } }
    /// for the certificate the request names: good, or revoked a day ago.</summary>
    private byte[] OcspAnswer(byte[] request, bool good)
    {
        var certId = new Asn1Reader(request).ReadSequence().ReadSequence().ReadSequence().ReadSequence().ReadRawTlv();
        var now = DateTime.UtcNow;
        var data = new Asn1Writer();
        data.WriteSequence(tbs =>
        {
            using var sha1 = SHA1.Create();
            tbs.WriteContextConstructed(2, id => id.WriteOctetString(sha1.ComputeHash(Certificate.GetPublicKey())));
            tbs.WriteGeneralizedTime(now);
            tbs.WriteSequence(responses => responses.WriteSequence(single =>
            {
                single.WriteRaw(certId);
                if (good) single.WriteContextImplicit(0, Array.Empty<byte>());
                else single.WriteContextConstructed(1, revoked => revoked.WriteGeneralizedTime(now.AddDays(-1)));
                single.WriteGeneralizedTime(now.AddMinutes(-1));
                single.WriteContextConstructed(0, next => next.WriteGeneralizedTime(now.AddDays(1)));
            }));
        });
        var tbsData = data.ToArray();
        var basic = new Asn1Writer();
        basic.WriteSequence(b =>
        {
            b.WriteRaw(tbsData);
            WriteAlgorithm(b);
            b.WriteBitString(Signed(tbsData));
        });
        var answer = new Asn1Writer();
        answer.WriteSequence(outer =>
        {
            outer.WriteRaw(new byte[] { 0x0A, 0x01, 0x00 });
            outer.WriteContextConstructed(0, bytes => bytes.WriteSequence(typed =>
            {
                typed.WriteOid(BasicOcspResponse);
                typed.WriteOctetString(basic.ToArray());
            }));
        });
        return answer.ToArray();
    }

    /// <summary>CertificateList { TBSCertList { v2, algorithm, issuer, thisUpdate, nextUpdate, revoked? }, algorithm, signature }.</summary>
    private byte[] RevocationList(byte[]? revokedSerial)
    {
        var now = DateTime.UtcNow;
        var list = new Asn1Writer();
        list.WriteSequence(tbs =>
        {
            tbs.WriteInteger(1);
            WriteAlgorithm(tbs);
            tbs.WriteRaw(Certificate.SubjectName.RawData);
            tbs.WriteUtcTime(now.AddMinutes(-1));
            tbs.WriteUtcTime(now.AddDays(7));
            if (revokedSerial is not null)
                tbs.WriteSequence(revoked => revoked.WriteSequence(entry =>
                {
                    entry.WriteIntegerBytes(revokedSerial);
                    entry.WriteUtcTime(now.AddDays(-1));
                }));
        });
        var tbsList = list.ToArray();
        var signed = new Asn1Writer();
        signed.WriteSequence(outer =>
        {
            outer.WriteRaw(tbsList);
            WriteAlgorithm(outer);
            outer.WriteBitString(Signed(tbsList));
        });
        return signed.ToArray();
    }

    public void Dispose()
    {
        Certificate.Dispose();
        _key.Dispose();
    }
}
