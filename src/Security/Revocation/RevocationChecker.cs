using System.Security.Cryptography.X509Certificates;

namespace Aspose.Pdf.Security;

/// <summary>The revocation standing of a signature's certificate under a <see cref="ValidationMethod"/>: OCSP
/// asks the certificate's responders, CRL reads its distribution points, Auto asks OCSP and falls back to the CRL,
/// All needs both. A check that cannot be made is a failure with its reason, not a verdict either way.</summary>
internal static class RevocationChecker
{
    public enum Outcome { Good, Revoked, Failed }

    private const string NoOcspUrl = "OCSP check failed, URL for OCSP is missing.";
    private const string OcspUnavailable = "OCSP check failed, server is not available. Try increasing the request timeout.";
    private const string NoIssuer = "OCSP check failed, the certificate's issuer is not available.";
    private const string NoCrl = "Failed to obtain certificate revocation list.";

    public static (Outcome outcome, string message) Check(IReadOnlyList<byte[]> certificatesDer, ValidationMethod method, int timeoutMs)
    {
        if (certificatesDer.Count == 0) return (Outcome.Failed, "no signer certificate");
        X509Certificate2 leaf;
        var embedded = new List<X509Certificate2>();
        try
        {
            foreach (var der in certificatesDer) embedded.Add(Compat.LoadCertificate(der));
            leaf = embedded[0];
        }
        catch (Exception ex)
        {
            return (Outcome.Failed, "unreadable certificate: " + ex.Message);
        }
        var issuer = SignerChainTrust.ResolveIssuer(leaf, embedded.Skip(1)) ?? FetchIssuer(leaf, timeoutMs);
        switch (method)
        {
            case ValidationMethod.Ocsp: return Ocsp(leaf, issuer, timeoutMs);
            case ValidationMethod.Crl: return Crl(leaf, issuer, timeoutMs);
            case ValidationMethod.All:
            {
                var o = Ocsp(leaf, issuer, timeoutMs);
                if (o.outcome == Outcome.Revoked) return o;
                var c = Crl(leaf, issuer, timeoutMs);
                if (c.outcome == Outcome.Revoked) return c;
                if (o.outcome == Outcome.Good && c.outcome == Outcome.Good) return o;
                return (Outcome.Failed, Joined(o, c));
            }
            default:
            {
                var o = Ocsp(leaf, issuer, timeoutMs);
                if (o.outcome != Outcome.Failed) return o;
                var c = Crl(leaf, issuer, timeoutMs);
                return c.outcome != Outcome.Failed ? c : (Outcome.Failed, Joined(o, c));
            }
        }
    }

    /// <summary>The issuer certificate fetched from where the certificate says it is published (a DER certificate
    /// or a PKCS#7 bundle), when it is neither embedded nor known to this host; only one whose key verifies the
    /// certificate counts.</summary>
    internal static X509Certificate2? FetchIssuer(X509Certificate2 leaf, int timeoutMs)
    {
        foreach (var url in CertificateUrls.CaIssuers(leaf))
        {
            var body = RevocationHttp.Fetch(url, null, null, timeoutMs);
            if (body is null) continue;
            var candidates = new List<X509Certificate2>();
            try { candidates.Add(Compat.LoadCertificate(body)); }
            catch (Exception)
            {
                try { foreach (var der in CmsParser.GetCertificatesDer(body)) candidates.Add(Compat.LoadCertificate(der)); }
                catch (Exception) { continue; }
            }
            foreach (var candidate in candidates)
                if (SignerChainTrust.SignatureVerifies(leaf, candidate)) return candidate;
        }
        return null;
    }

    private static string Joined((Outcome outcome, string message) o, (Outcome outcome, string message) c) =>
        o.outcome == Outcome.Failed && c.outcome == Outcome.Failed ? o.message + "\n" + c.message
        : o.outcome == Outcome.Failed ? o.message : c.message;

    private static (Outcome outcome, string message) Ocsp(X509Certificate2 leaf, X509Certificate2? issuer, int timeoutMs)
    {
        var urls = CertificateUrls.OcspResponders(leaf);
        if (urls.Count == 0) return (Outcome.Failed, NoOcspUrl);
        if (issuer is null) return (Outcome.Failed, NoIssuer);
        string? failure = null;
        foreach (var url in urls)
        {
            var (status, why) = OcspClient.Check(leaf, issuer, url, timeoutMs);
            switch (status)
            {
                case OcspClient.Status.Good: return (Outcome.Good, "verified by OCSP");
                case OcspClient.Status.Revoked: return (Outcome.Revoked, "The certificate is revoked (OCSP).");
                case OcspClient.Status.Unknown: failure = "OCSP check failed, the responder does not know the certificate."; break;
                default: failure ??= why; break;
            }
        }
        return (Outcome.Failed, failure ?? OcspUnavailable);
    }

    private static (Outcome outcome, string message) Crl(X509Certificate2 leaf, X509Certificate2? issuer, int timeoutMs)
    {
        var urls = CertificateUrls.CrlUrls(leaf);
        if (urls.Count == 0 || issuer is null) return (Outcome.Failed, NoCrl);
        var (revoked, why) = CrlClient.Check(leaf, issuer, urls, timeoutMs);
        return revoked switch
        {
            true => (Outcome.Revoked, "The certificate is revoked (CRL)."),
            false => (Outcome.Good, "verified by CRL"),
            _ => (Outcome.Failed, why ?? NoCrl),
        };
    }
}
