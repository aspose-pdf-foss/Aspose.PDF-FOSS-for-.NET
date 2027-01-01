using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Aspose.Pdf.Security;

/// <summary>
/// Resolves a signer's certificate chain to a trusted root for
/// <see cref="ValidationOptions.CheckCertificateChain"/>.
/// </summary>
/// <remarks>
/// The walk uses ONLY the certificates the signature carries plus the machine-wide
/// stores: LocalMachine intermediates for the links, and the LocalMachine /
/// CurrentUser root stores for the anchor. Nothing is downloaded (no AIA fetching)
/// and the CurrentUser intermediate store is deliberately ignored — it is where
/// Windows caches certificates fetched during earlier online validations, a
/// transient artefact rather than a statement of trust. Probed against the
/// reference validator: it reports a leaf-only signature Undefined on a machine
/// where the platform chain engine completes the same chain from exactly such
/// cached intermediates, so a faithful resolver cannot consult them.
/// Every link is verified cryptographically (the child's signature against the
/// issuer's public key); a subject/issuer name match alone is not a link.
/// Validity is judged at the SIGNING time: a certificate that has expired since
/// the document was signed still validates (Valid is reported for a
/// signature whose leaf expired months before the check).
/// </remarks>
internal static class SignerChainTrust
{
    private const int MaxChainLength = 16;

    /// <summary>Null when <paramref name="certificatesDer"/>[0] (the signer) chains
    /// to a trusted root under the rules above; otherwise the first failure, named
    /// for diagnostics.</summary>
    public static string? UntrustedReason(IReadOnlyList<byte[]> certificatesDer, DateTime verificationTime)
    {
        if (certificatesDer.Count == 0) { return "no signer certificate"; }

        var embedded = new List<X509Certificate2>();
        try
        {
            foreach (var der in certificatesDer) embedded.Add(Load(der));
        }
        catch (Exception ex)
        {
            return "unreadable certificate: " + ex.Message;
        }

        // Certificate validity bounds surface as local-kind DateTimes while the
        // signing time is UTC; DateTime comparison ignores Kind, so normalise both.
        var at = verificationTime.Kind == DateTimeKind.Local ? verificationTime.ToUniversalTime() : verificationTime;
        var current = embedded[0];
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var depth = 0; depth < MaxChainLength; depth++)
        {
            if (!visited.Add(current.Thumbprint)) { return "certificate loop"; }
            if (at < current.NotBefore.ToUniversalTime() || at > current.NotAfter.ToUniversalTime())
            {
                return $"'{current.Subject}' not valid at the signing time";
            }

            if (IsSelfSigned(current))
            {
                if (InRootStores(current.Thumbprint)) return null;
                return $"self-signed '{current.Subject}' is not a trusted root";
            }

            // A trusted root that directly issued the current certificate anchors
            // the chain; an intermediate continues it.
            var root = FindIssuer(current, RootStoreCertificates());
            if (root is not null) return null;

            var issuer = FindIssuer(current, embedded.Where(c => !ReferenceEquals(c, current)))
                         ?? FindIssuer(current, MachineIntermediates());
            if (issuer is null)
            {
                return $"no issuer found for '{current.Subject}' (partial chain)";
            }
            current = issuer;
        }
        return "chain too long";
    }

    /// <summary>The certificate that issued <paramref name="leaf"/> - itself when self-signed, else the one of the
    /// signature's own certificates, this host's intermediates or its roots whose key verifies it; null when none does.</summary>
    internal static X509Certificate2? ResolveIssuer(X509Certificate2 leaf, IEnumerable<X509Certificate2> embedded)
    {
        if (IsSelfSigned(leaf)) return leaf;
        return FindIssuer(leaf, embedded) ?? FindIssuer(leaf, MachineIntermediates()) ?? FindIssuer(leaf, RootStoreCertificates());
    }

    private static X509Certificate2? FindIssuer(X509Certificate2 child, IEnumerable<X509Certificate2> candidates)
    {
        foreach (var c in candidates)
        {
            if (!string.Equals(c.Subject, child.Issuer, StringComparison.Ordinal)) continue;
            if (SignatureVerifies(child, c)) return c;
        }
        return null;
    }

    internal static bool IsSelfSigned(X509Certificate2 cert)
        => string.Equals(cert.Subject, cert.Issuer, StringComparison.Ordinal) && SignatureVerifies(cert, cert);

    private const string Md5WithRsa = "1.2.840.113549.1.1.4", RsaEncryption = "1.2.840.113549.1.1.1";

    /// <summary>The certificate's RSA public key, or null for a key of another kind. A modulus written without the
    /// leading zero that keeps an ASN.1 INTEGER positive - certificate tools of the 1990s wrote their roots so - is
    /// refused by the platform's reader as a negative number; it is read here as the unsigned number it stands for,
    /// as the operating system's own verifier reads it.</summary>
    private static RSA? RsaPublicKey(X509Certificate2 cert)
    {
        try
        {
            return cert.GetRSAPublicKey();
        }
        catch (Exception)
        {
            if (cert.PublicKey.Oid.Value != RsaEncryption) return null;
            var key = new Asn1Reader(cert.GetPublicKey()).ReadSequence();
            var parameters = new RSAParameters
            {
                Modulus = OcspClient.Magnitude(key.ReadIntegerBytes()),
                Exponent = OcspClient.Magnitude(key.ReadIntegerBytes()),
            };
            var rsa = RSA.Create();
            rsa.ImportParameters(parameters);
            return rsa;
        }
    }

    /// <summary>Whether a certificate is the end of its chain: self-signed, an old root that signed itself with MD5
    /// included. A root's own signature vouches for nothing - trust in it comes from the store that holds it - so
    /// this says only that nobody stands above the certificate; whether it is trusted is asked elsewhere.</summary>
    internal static bool EndsItsChain(X509Certificate2 cert)
    {
        if (!string.Equals(cert.Subject, cert.Issuer, StringComparison.Ordinal)) return false;
        if (SignatureVerifies(cert, cert)) return true;
        try
        {
            var outer = new Asn1Reader(cert.RawData).ReadSequence();
            var tbs = outer.ReadRawTlv();
            if (outer.ReadSequence().ReadOid() != Md5WithRsa) return false;
            var signature = outer.ReadBitString();
            return RsaPublicKey(cert) is { } rsa && rsa.VerifyData(tbs, signature, HashAlgorithmName.MD5, RSASignaturePadding.Pkcs1);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Verify <paramref name="child"/>'s signature with <paramref name="issuer"/>'s
    /// public key: Certificate ::= SEQUENCE { tbsCertificate, signatureAlgorithm, signature }.</summary>
    internal static bool SignatureVerifies(X509Certificate2 child, X509Certificate2 issuer)
    {
        try
        {
            var outer = new Asn1Reader(child.RawData).ReadSequence();
            var tbs = outer.ReadRawTlv();
            var sigAlgOid = outer.ReadSequence().ReadOid();
            var signature = outer.ReadBitString();
            return VerifiesWith(issuer, tbs, sigAlgOid, signature);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>Whether <paramref name="signer"/>'s public key verifies <paramref name="signature"/> over
    /// <paramref name="data"/> under the signature algorithm <paramref name="sigAlgOid"/> (RSA PKCS#1 or ECDSA).</summary>
    internal static bool VerifiesWith(X509Certificate2 signer, byte[] data, string sigAlgOid, byte[] signature)
    {
        try
        {
            var hash = HashFor(sigAlgOid);
            if (hash is null) return false;
            if (RsaPublicKey(signer) is { } rsa)
                return rsa.VerifyData(data, signature, hash.Value, RSASignaturePadding.Pkcs1);
            if (signer.GetECDsaPublicKey() is { } ec)
                return Compat.VerifyDataDer(ec, data, signature, hash.Value);
            return false;
        }
        catch
        {
            return false;
        }
    }

    private static HashAlgorithmName? HashFor(string sigAlgOid) => sigAlgOid switch
    {
        // 1.3.14.3.2.29 is the older name of SHA-1 with RSA, as test certificate tools of the 2000s wrote it.
        "1.2.840.113549.1.1.5" or "1.3.14.3.2.29" or "1.2.840.10045.4.1" => HashAlgorithmName.SHA1,
        "1.2.840.113549.1.1.11" or "1.2.840.10045.4.3.2" => HashAlgorithmName.SHA256,
        "1.2.840.113549.1.1.12" or "1.2.840.10045.4.3.3" => HashAlgorithmName.SHA384,
        "1.2.840.113549.1.1.13" or "1.2.840.10045.4.3.4" => HashAlgorithmName.SHA512,
        _ => null,
    };

    private static bool InRootStores(string thumbprint)
    {
        return RootStoreCertificates().Any(c => string.Equals(c.Thumbprint, thumbprint, StringComparison.OrdinalIgnoreCase));
    }

    private static IEnumerable<X509Certificate2> RootStoreCertificates()
    {
        foreach (var c in StoreCertificates(StoreName.Root, StoreLocation.LocalMachine)) yield return c;
        foreach (var c in StoreCertificates(StoreName.AuthRoot, StoreLocation.LocalMachine)) yield return c;
        foreach (var c in StoreCertificates(StoreName.Root, StoreLocation.CurrentUser)) yield return c;
    }

    /// <summary>The intermediate CAs this host knows, machine-wide and per-user. The
    /// per-user store matters as much as the machine one: it is where a user without
    /// administrator rights installs an intermediate, and away from Windows it is the only
    /// one that can be written at all - the machine store maps to a read-only system
    /// bundle. Reading just the machine store left a chain that had every certificate it
    /// needed sitting in the user's own store reported as a partial chain. The root walk
    /// has consulted CurrentUser all along; this is the matching half.</summary>
    private static IEnumerable<X509Certificate2> MachineIntermediates()
    {
        foreach (var c in StoreCertificates(StoreName.CertificateAuthority, StoreLocation.LocalMachine))
            yield return c;
        foreach (var c in StoreCertificates(StoreName.CertificateAuthority, StoreLocation.CurrentUser))
            yield return c;
    }

    private static IEnumerable<X509Certificate2> StoreCertificates(StoreName name, StoreLocation location)
    {
        X509Certificate2Collection certs;
        try
        {
            using var store = new X509Store(name, location);
            store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            certs = store.Certificates;
        }
        catch
        {
            // A store that does not exist on this platform contributes nothing.
            yield break;
        }
        foreach (var c in certs) yield return c;
    }

    private static X509Certificate2 Load(byte[] der) => Compat.LoadCertificate(der);
}
