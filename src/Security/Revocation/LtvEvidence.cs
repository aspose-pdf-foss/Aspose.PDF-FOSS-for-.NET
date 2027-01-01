using System.Security.Cryptography.X509Certificates;

namespace Aspose.Pdf.Security;

/// <summary>What a signature needs beside it to be checked long after its certificates have expired (ISO 32000-2
/// 12.8.4.3, the document security store): the certificates of the signer's chain, and for each of them that an
/// authority can revoke, that authority's word that it had not - the answer of its OCSP responder, or its
/// revocation list. A self-issued certificate needs none: nobody stands above it to revoke it. Nor does one that
/// names no responder and no list: its authority publishes no standing, so there is none to store, now or later.</summary>
internal sealed class LtvEvidence
{
    private const int LongestChain = 8;

    /// <summary>The signer's certificate and those above it, in that order, DER.</summary>
    public List<byte[]> Certificates { get; } = new();

    /// <summary>OCSP answers, each as its responder gave it.</summary>
    public List<byte[]> OcspAnswers { get; } = new();

    /// <summary>Revocation lists, DER.</summary>
    public List<byte[]> Crls { get; } = new();

    /// <summary>The streams the store holds.</summary>
    public int Count => Certificates.Count + OcspAnswers.Count + Crls.Count;

    /// <summary>Gathers the evidence for a signer: its chain from the certificates that came with it, this host's
    /// stores and where each certificate says its issuer is published, and for every certificate under an authority
    /// the answer of a responder that calls it good - failing that, a list of that authority which does not name it.
    /// What cannot be had - no network, no source named - is left out; the signature is made all the same.</summary>
    public static LtvEvidence Collect(byte[] signerDer, IReadOnlyList<byte[]> withIt, int timeoutMs)
    {
        var evidence = new LtvEvidence();
        X509Certificate2 current;
        var pool = new List<X509Certificate2>();
        try
        {
            current = Compat.LoadCertificate(signerDer);
            foreach (var der in withIt) pool.Add(Compat.LoadCertificate(der));
        }
        catch (Exception)
        {
            evidence.Certificates.Add(signerDer);
            return evidence;
        }
        for (var depth = 0; depth < LongestChain; depth++)
        {
            evidence.Certificates.Add(current.RawData);
            if (SignerChainTrust.EndsItsChain(current)) break;
            var issuer = SignerChainTrust.ResolveIssuer(current, pool) ?? RevocationChecker.FetchIssuer(current, timeoutMs);
            if (issuer is null) break;
            evidence.AddStanding(current, issuer, timeoutMs);
            current = issuer;
        }
        return evidence;
    }

    /// <summary>Whether the certificate says where its revocation standing is published: a responder or a list.</summary>
    private static bool NamesASource(X509Certificate2 cert) =>
        CertificateUrls.OcspResponders(cert).Count > 0 || CertificateUrls.CrlUrls(cert).Count > 0;

    private void AddStanding(X509Certificate2 cert, X509Certificate2 issuer, int timeoutMs)
    {
        foreach (var url in CertificateUrls.OcspResponders(cert))
        {
            var (status, _, answer) = OcspClient.Ask(cert, issuer, url, timeoutMs);
            if (status != OcspClient.Status.Good || answer is null) continue;
            OcspAnswers.Add(answer);
            return;
        }
        var lists = CertificateUrls.CrlUrls(cert);
        if (lists.Count == 0) return;
        var (revoked, _, list) = CrlClient.Fetch(cert, issuer, lists, timeoutMs);
        if (revoked == false && list is not null && !Crls.Exists(held => held.AsSpan().SequenceEqual(list))) Crls.Add(list);
    }

    /// <summary>Whether stored evidence clears a signer's whole chain: from its certificate up to a self-issued
    /// one, each certificate under an authority has, among <paramref name="ocspAnswers"/> and <paramref name="crls"/>,
    /// that authority's word for it - whenever it was given - unless it names no source such a word could come
    /// from. The chain is built from <paramref name="held"/>, the certificates the document carries, and this
    /// host's stores.</summary>
    public static bool Clears(byte[] signerDer, IReadOnlyList<byte[]> held, IReadOnlyList<byte[]> ocspAnswers, IReadOnlyList<byte[]> crls)
    {
        X509Certificate2 current;
        var pool = new List<X509Certificate2>();
        try
        {
            current = Compat.LoadCertificate(signerDer);
            foreach (var der in held) pool.Add(Compat.LoadCertificate(der));
        }
        catch (Exception)
        {
            return false;
        }
        for (var depth = 0; depth < LongestChain; depth++)
        {
            if (SignerChainTrust.EndsItsChain(current)) return true;
            var above = SignerChainTrust.ResolveIssuer(current, pool);
            if (above is null) return false;
            var (cert, issuer) = (current, above);
            if (NamesASource(cert)
                && !ocspAnswers.Any(answer => OcspClient.SaysGood(answer, cert, issuer))
                && !crls.Any(list => CrlClient.ClearsCertificate(list, cert, issuer)))
                return false;
            current = above;
        }
        return false;
    }
}
