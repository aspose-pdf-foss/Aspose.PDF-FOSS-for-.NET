using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Aspose.Pdf.Core;
using Aspose.Pdf.Facades;
using Aspose.Pdf.Forms;
using Aspose.Pdf.Security;
using Aspose.Pdf.Tests.Helpers;
using Xunit;

namespace Aspose.Pdf.Tests.Security;

/// <summary>
/// A signature asked to last (UseLtv) stored its own certificate and nothing else, and the document then called
/// itself LTV enabled - while a reader, finding no word from the authority that could revoke that certificate,
/// reported "not LTV enabled". The signer stores the chain and, for each certificate under an authority, that
/// authority's OCSP answer or revocation list; and the document says it is LTV enabled only when they are there.
/// </summary>
public class LongTermValidationTests
{
    /// <summary>A one-page document signed with the PFX and UseLtv, the network standing in as given.</summary>
    private static byte[] SignedForTheLongTerm(byte[] pfx, Func<string, byte[]?, byte[]?>? network)
    {
        var before = RevocationHttp.Exchange;
        RevocationHttp.Exchange = network ?? ((url, _) => throw new InvalidOperationException("the network was asked: " + url));
        try
        {
            using var signature = new PdfFileSignature();
            signature.BindPdf(new MemoryStream(PdfBuilder.BuildMinimal()));
            signature.Sign(1, "reason", string.Empty, "location", true, new System.Drawing.Rectangle(100, 100, 200, 100),
                new PKCS7(new MemoryStream(pfx), TestAuthority.Password) { UseLtv = true });
            var saved = new MemoryStream();
            signature.Save(saved);
            return saved.ToArray();
        }
        finally
        {
            RevocationHttp.Exchange = before;
        }
    }

    /// <summary>How many streams the document's security store lists under each of its keys.</summary>
    private static (int Certs, int Ocsps, int Crls) Stored(byte[] file)
    {
        using var document = new Document(new MemoryStream(file));
        var reader = document.Reader;
        var store = reader.ResolveDict(reader.Catalog.Get("DSS"));
        int Count(string key) => store is not null && reader.Resolve(store.Get(key)) is PdfArray listed ? listed.Count : 0;
        return (Count("Certs"), Count("OCSPs"), Count("CRLs"));
    }

    private static (bool Ltv, bool Verifies) Checked(byte[] file)
    {
        using var check = new PdfFileSignature();
        check.BindPdf(new MemoryStream(file));
        return (check.IsLtvEnabled, check.VerifySignature(Assert.Single(check.GetSignNames())));
    }

    private static byte[] SelfIssuedPfx()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Own Authority", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var cert = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(1));
        return cert.Export(X509ContentType.Pfx, TestAuthority.Password)!;
    }

    [Fact]
    public void ASignatureUnderAnAuthorityStoresItsChainAndTheAuthoritysOcspAnswer()
    {
        using var authority = new TestAuthority();
        var pfx = authority.IssueSignerPfx(namesResponder: true, namesList: true, out var signer);

        var file = SignedForTheLongTerm(pfx, authority.Exchange());

        Assert.Equal((2, 1, 0), Stored(file));
        Assert.Equal(new[] { TestAuthority.OcspUrl }, authority.Asked);
        Assert.Equal((true, true), Checked(file));
        signer.Dispose();
    }

    [Fact]
    public void WhereNoResponderIsNamedTheAuthoritysRevocationListIsStored()
    {
        using var authority = new TestAuthority();
        var pfx = authority.IssueSignerPfx(namesResponder: false, namesList: true, out var signer);

        var file = SignedForTheLongTerm(pfx, authority.Exchange());

        Assert.Equal((2, 0, 1), Stored(file));
        Assert.Equal((true, true), Checked(file));
        signer.Dispose();
    }

    [Fact]
    public void WithNoWordFromTheAuthorityTheDocumentIsNotCalledLtvEnabled()
    {
        // No network: the signature is made, with its chain, and the document does not claim what a reader will deny.
        using var authority = new TestAuthority();
        var pfx = authority.IssueSignerPfx(namesResponder: true, namesList: true, out var signer);

        var file = SignedForTheLongTerm(pfx, (_, _) => null);

        Assert.Equal((2, 0, 0), Stored(file));
        Assert.Equal((false, true), Checked(file));
        signer.Dispose();
    }

    [Fact]
    public void ACertificateThatNamesNoSourceNeedsNoneStored()
    {
        // Its authority publishes no standing for it - no responder, no list: there is nothing to ask for and
        // nothing that could be stored, at signing or ever; the chain is the whole of its evidence.
        using var authority = new TestAuthority();
        var pfx = authority.IssueSignerPfx(namesResponder: false, namesList: false, out var signer);

        var file = SignedForTheLongTerm(pfx, authority.Exchange());

        Assert.Equal((2, 0, 0), Stored(file));
        Assert.Empty(authority.Asked);
        Assert.Equal((true, true), Checked(file));
        signer.Dispose();
    }

    [Fact]
    public void AChainOfAnOldCertificateToolIsWalkedToItsRoot()
    {
        // A root that signed itself with MD5 and whose key the platform's reader refuses (its modulus written as
        // a negative number), a signer signed under the older name of SHA-1 with RSA, no source named by either:
        // the chain was not built at all - the signer's signature was not read, the root not seen as one - so the
        // store held the signer alone and the document was not called LTV enabled.
        var pfx = TestAuthority.OldStylePfx(out var signer, out var root);
        // The root's modulus as written: its first byte has the top bit set - a negative number by the rules,
        // which one platform's reader refuses and another's lets through.
        var modulusAsWritten = new Asn1Reader(root.GetPublicKey()).ReadSequence().ReadTlv().value;
        Assert.True((modulusAsWritten[0] & 0x80) != 0);

        var file = SignedForTheLongTerm(pfx, network: null);

        Assert.True(SignerChainTrust.SignatureVerifies(signer, root));
        Assert.True(SignerChainTrust.EndsItsChain(root));
        Assert.False(SignerChainTrust.EndsItsChain(signer));
        Assert.Equal((2, 0, 0), Stored(file));
        Assert.True(Checked(file).Ltv);
        signer.Dispose();
        root.Dispose();
    }

    [Fact]
    public void AnAnswerThatTheCertificateIsRevokedIsNoEvidenceAndTheListThatNamesItNeither()
    {
        using var authority = new TestAuthority();
        var pfx = authority.IssueSignerPfx(namesResponder: true, namesList: true, out var signer);

        var file = SignedForTheLongTerm(pfx, authority.Exchange(good: false, listNamesSigner: true));

        Assert.Equal((2, 0, 0), Stored(file));
        Assert.False(Checked(file).Ltv);
        signer.Dispose();
    }

    [Fact]
    public void ASelfIssuedCertificateNeedsNoWordFromAnyone()
    {
        // Nobody stands above it to revoke it: nothing is asked of the network, and its store is complete.
        var file = SignedForTheLongTerm(SelfIssuedPfx(), network: null);

        Assert.Equal((1, 0, 0), Stored(file));
        Assert.Equal((true, true), Checked(file));
    }

    [Fact]
    public void StoredEvidenceCountsWhenItsOwnValidityHasPassed()
    {
        // The point of storing it: an answer given at signing clears the certificate for good. Read as a live
        // check it is as any answer - fresh now; read from the store its window is not held against the clock.
        using var authority = new TestAuthority();
        var pfx = authority.IssueSignerPfx(namesResponder: true, namesList: false, out var signer);
        byte[]? answer = null;
        var network = authority.Exchange();
        SignedForTheLongTerm(pfx, (url, posted) => answer = network(url, posted));

        Assert.NotNull(answer);
        Assert.True(OcspClient.SaysGood(answer!, signer, authority.Certificate));
        Assert.True(LtvEvidence.Clears(signer.RawData, new List<byte[]> { authority.Certificate.RawData }, new List<byte[]> { answer! }, new List<byte[]>()));
        // Another authority's answer clears nothing.
        using var other = new TestAuthority();
        Assert.False(OcspClient.SaysGood(answer!, signer, other.Certificate));
        signer.Dispose();
    }

    [Fact]
    public void ADocumentWithNoStoreIsNotLtvEnabled()
    {
        using var signature = new PdfFileSignature();
        signature.BindPdf(new MemoryStream(PdfBuilder.BuildMinimal()));
        signature.Sign(1, "reason", string.Empty, "location", true, new System.Drawing.Rectangle(100, 100, 200, 100),
            new PKCS7(new MemoryStream(SelfIssuedPfx()), TestAuthority.Password));
        var saved = new MemoryStream();
        signature.Save(saved);

        Assert.False(Checked(saved.ToArray()).Ltv);
    }
}
