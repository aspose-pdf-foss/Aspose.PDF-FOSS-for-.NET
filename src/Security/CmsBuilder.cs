namespace Aspose.Pdf.Security;

/// <summary>
/// Builds PKCS#7/CMS SignedData structures (RFC 5652) for PDF digital signatures.
/// Replaces System.Security.Cryptography.Pkcs.SignedCms.
/// </summary>
internal static partial class CmsBuilder
{


    private const string OidSignedData = "1.2.840.113549.1.7.2";
    private const string OidData = "1.2.840.113549.1.7.1";
    private const string OidSha1 = "1.3.14.3.2.26";
    private const string OidSha256 = "2.16.840.1.101.3.4.2.1";
    private const string OidSha384 = "2.16.840.1.101.3.4.2.2";
    private const string OidSha512 = "2.16.840.1.101.3.4.2.3";
    // id-aa-signatureTimeStampToken (RFC 3161 appendix A): an unsigned attribute of the
    // SignerInfo holding a TSA token over the signature value.
    private const string OidSignatureTimeStampToken = "1.2.840.113549.1.9.16.2.14";

    /// <summary>Hash <paramref name="data"/> with the algorithm named by a CMS
    /// digest OID (SHA-256/384/512), falling back to SHA-1 for the legacy OID or
    /// anything unrecognised. Verification must use the same digest the signer
    /// used, so SHA-384/512 signatures no longer fail against a SHA-1 fallback.</summary>
    private static byte[] HashByOid(string digestOid, byte[] data) => digestOid switch
    {
        OidSha256 => ShaDigest.Sha256(data),
        OidSha384 => ShaDigest.Sha384(data),
        OidSha512 => ShaDigest.Sha512(data),
        "2.16.840.1.101.3.4.2.8" => new Sha3_256().ComputeHash(data),
        "2.16.840.1.101.3.4.2.9" => new Sha3_384().ComputeHash(data),
        "2.16.840.1.101.3.4.2.10" => new Sha3_512().ComputeHash(data),
        // Some signers put the signatureAlgorithm OID (sha*WithRSAEncryption) in
        // the signerInfo digestAlgorithm field; map those to their digest too.
        "1.2.840.113549.1.1.11" => ShaDigest.Sha256(data), // sha256WithRSA
        "1.2.840.113549.1.1.12" => ShaDigest.Sha384(data), // sha384WithRSA
        "1.2.840.113549.1.1.13" => ShaDigest.Sha512(data), // sha512WithRSA
        _ => HmacSha.Sha1Hash(data),
    };
    private const string OidRsaEncryption = "1.2.840.113549.1.1.1";
    private const string OidEcPublicKey = "1.2.840.10045.2.1";
    private const string OidEcdsaWithSha1 = "1.2.840.10045.4.1";
    private const string OidEcdsaWithSha256 = "1.2.840.10045.4.3.2";
    private const string OidEcdsaWithSha384 = "1.2.840.10045.4.3.3";
    private const string OidEcdsaWithSha512 = "1.2.840.10045.4.3.4";
    private const string OidDsa = "1.2.840.10040.4.1";
    private const string OidDsaWithSha1 = "1.2.840.10040.4.3";
    private const string OidDsaWithSha256 = "2.16.840.1.101.3.4.3.2";

    private const string OidEcdsaWithSha3_256 = "2.16.840.1.101.3.4.3.10";
    private const string OidEcdsaWithSha3_384 = "2.16.840.1.101.3.4.3.11";
    private const string OidEcdsaWithSha3_512 = "2.16.840.1.101.3.4.3.12";

    private static string DigestOid(DigestHashAlgorithm digest) => digest switch
    {
        DigestHashAlgorithm.Sha1 => OidSha1,
        DigestHashAlgorithm.Sha384 => OidSha384,
        DigestHashAlgorithm.Sha512 => OidSha512,
        DigestHashAlgorithm.Sha3_256 => "2.16.840.1.101.3.4.2.8",
        DigestHashAlgorithm.Sha3_384 => "2.16.840.1.101.3.4.2.9",
        DigestHashAlgorithm.Sha3_512 => "2.16.840.1.101.3.4.2.10",
        _ => OidSha256,
    };

    /// <summary>Settle on the digest a signature is actually made with, and refuse
    /// the combinations that have no signature-algorithm to carry them. Which
    /// digests are usable depends on the key: PKCS#1 v1.5 has no SHA-3 assignment,
    /// ECDSA has no reason to fall back to SHA-1, and the DSA path here reaches
    /// only DSA-with-SHA-1. <see cref="DigestHashAlgorithm.Auto"/> resolves to the
    /// key's natural default — the /SubFilter's digest for everything but DSA.</summary>
    public static DigestHashAlgorithm ResolveDigest(
        SignatureKeyKind keyKind, DigestHashAlgorithm requested, DigestHashAlgorithm subFilterDefault)
    {
        var digest = requested;
        if (digest == DigestHashAlgorithm.Auto)
            digest = keyKind == SignatureKeyKind.Dsa ? DigestHashAlgorithm.Sha1 : subFilterDefault;

        var supported = keyKind switch
        {
            SignatureKeyKind.Ecdsa => digest is DigestHashAlgorithm.Sha256 or DigestHashAlgorithm.Sha384
                or DigestHashAlgorithm.Sha512 or DigestHashAlgorithm.Sha3_256
                or DigestHashAlgorithm.Sha3_384 or DigestHashAlgorithm.Sha3_512,
            SignatureKeyKind.Dsa => digest == DigestHashAlgorithm.Sha1,
            _ => digest is DigestHashAlgorithm.Sha1 or DigestHashAlgorithm.Sha256
                or DigestHashAlgorithm.Sha384 or DigestHashAlgorithm.Sha512,
        };
        if (!supported)
            throw new System.NotSupportedException(
                $"Digest algorithm {digest} is not supported for {keyKind} PKCS#7 signing.");
        return digest;
    }

    /// <summary>The platform hash name for the digest, used when the signature is
    /// produced by a platform key (RSA/ECDSA).</summary>
    private static System.Security.Cryptography.HashAlgorithmName HashName(DigestHashAlgorithm digest) => digest switch
    {
        DigestHashAlgorithm.Sha1 => System.Security.Cryptography.HashAlgorithmName.SHA1,
        DigestHashAlgorithm.Sha384 => System.Security.Cryptography.HashAlgorithmName.SHA384,
        DigestHashAlgorithm.Sha512 => System.Security.Cryptography.HashAlgorithmName.SHA512,
        _ => System.Security.Cryptography.HashAlgorithmName.SHA256,
    };

    /// <summary>
    /// Create a PKCS#7 detached signature over a SHA-256 hash.
    /// Returns DER-encoded ContentInfo containing SignedData. When
    /// <paramref name="timestamp"/> is given it is handed the signature value and returns
    /// an RFC 3161 token over it, carried as the signer's signature-timestamp attribute.
    /// When <paramref name="encapsulatedContent"/> is given it is carried as the eContent
    /// (and <paramref name="hash"/> is its digest): the enveloping adbe.pkcs7.sha1 form.
    /// </summary>
    public static byte[] CreateDetachedSignature(byte[] hash, PdfCertificate certificate,
        DigestHashAlgorithm digest = DigestHashAlgorithm.Sha256, Forms.SignHash? signer = null,
        Func<byte[], byte[]>? timestamp = null, byte[]? encapsulatedContent = null, bool includeChain = true)
    {
        // Sign the hash (SHA-256 by default, SHA-1 for adbe.pkcs7.sha1). RSA uses the
        // hand-rolled PKCS#1 v1.5 path; DSA/ECDSA delegate to the platform key (r,s emitted
        // as an RFC 3279 DER SEQUENCE, which is what CMS expects). The signatureAlgorithm
        // OID identifies which. An external signer takes the key's place over the same hash.
        var (signature, sigAlgOid, sigAlgHasNullParams) = signer is null
            ? SignHash(hash, certificate, digest)
            : SignHashExternally(hash, certificate, digest, signer);
        var digestOid = DigestOid(digest);
        var token = timestamp?.Invoke(signature);

        var w = new Asn1Writer();
        // ContentInfo { contentType: signedData, content: [0] SignedData }
        w.WriteSequence(ci =>
        {
            ci.WriteOid(OidSignedData);
            ci.WriteContextConstructed(0, ctx =>
            {
                // SignedData
                ctx.WriteSequence(sd =>
                {
                    // version: 1
                    sd.WriteInteger(1);

                    // digestAlgorithms: SET { AlgorithmIdentifier { digest, NULL } }
                    sd.WriteSet(algos =>
                    {
                        algos.WriteSequence(algo =>
                        {
                            algo.WriteOid(digestOid);
                            algo.WriteNull();
                        });
                    });

                    // encapContentInfo: ContentInfo { contentType: data, [0] EXPLICIT content }
                    // (no content in a detached signature)
                    sd.WriteSequence(eci =>
                    {
                        eci.WriteOid(OidData);
                        if (encapsulatedContent is not null)
                            eci.WriteContextConstructed(0, content => content.WriteOctetString(encapsulatedContent));
                    });

                    // certificates: [0] IMPLICIT SET { the signer's certificate, then the chain its PFX carried } -
                    // a verifier builds the chain from the signature itself, with no store or fetch to reach the issuer.
                    sd.WriteContextConstructed(0, certs =>
                    {
                        certs.WriteRaw(certificate.CertificateDer);
                        if (includeChain)
                            foreach (var der in certificate.ChainDer) certs.WriteRaw(der);
                    });

                    // signerInfos: SET { SignerInfo }
                    WriteSignerInfos(sd, certificate, digestOid, sigAlgOid, sigAlgHasNullParams, signature, token);
                });
            });
        });

        return w.ToArray();
    }

    /// <summary>The /Contents of an adbe.x509.rsa_sha1 signature: the bare RSA PKCS#1 v1.5
    /// signature of <paramref name="sha1Hash"/>, as a DER OCTET STRING (ISO 32000-1 12.8.3.2).
    /// An external signer takes the key's place over the same hash.</summary>
    public static byte[] CreateRsaSha1Signature(byte[] sha1Hash, PdfCertificate certificate, Forms.SignHash? signer)
    {
        var signature = signer is null
            ? SignHashWithKey(sha1Hash, certificate, DigestHashAlgorithm.Sha1)
            : signer(sha1Hash, DigestHashAlgorithm.Sha1);
        var w = new Asn1Writer();
        w.WriteOctetString(signature);
        return w.ToArray();
    }

    /// <summary>signerInfos: SET { SignerInfo } - version 1, the issuer-and-serial sid, the
    /// digest and signature algorithm identifiers, the signature itself and, when a timestamp
    /// token is given, the unsigned attribute carrying it.</summary>
    private static void WriteSignerInfos(Asn1Writer sd, PdfCertificate certificate, string digestOid,
        string sigAlgOid, bool sigAlgHasNullParams, byte[] signature, byte[]? timestampToken)
    {
        sd.WriteSet(infos =>
        {
            infos.WriteSequence(si =>
            {
                // version: 1
                si.WriteInteger(1);

                // sid: IssuerAndSerialNumber
                si.WriteSequence(iasn =>
                {
                    iasn.WriteRaw(certificate.IssuerDer);
                    iasn.WriteIntegerBytes(certificate.SerialNumber);
                });

                // digestAlgorithm
                si.WriteSequence(algo =>
                {
                    algo.WriteOid(digestOid);
                    algo.WriteNull();
                });

                // signatureAlgorithm
                si.WriteSequence(algo =>
                {
                    algo.WriteOid(sigAlgOid);
                    // RSA carries an explicit NULL parameter; the ECDSA/DSA
                    // "-with-SHA256" identifiers take absent parameters (RFC 5758).
                    if (sigAlgHasNullParams) algo.WriteNull();
                });

                // signature
                si.WriteOctetString(signature);

                // unsignedAttrs: [1] IMPLICIT SET { Attribute { signatureTimeStampToken, SET { token } } }
                if (timestampToken is not null)
                    si.WriteContextConstructed(1, attrs => attrs.WriteSequence(attr =>
                    {
                        attr.WriteOid(OidSignatureTimeStampToken);
                        attr.WriteSet(values => values.WriteRaw(timestampToken));
                    }));
            });
        });
    }

    /// <summary>Sign a hash with the certificate's private key, returning the signature
    /// bytes, the CMS signatureAlgorithm OID, and whether that algorithm identifier carries
    /// an explicit NULL parameter (RSA does; ECDSA/DSA don't).</summary>
    private static (byte[] signature, string oid, bool hasNullParams) SignHash(
        byte[] hash, PdfCertificate certificate, DigestHashAlgorithm digest = DigestHashAlgorithm.Sha256)
    {
        var (oid, hasNullParams) = SignatureAlgorithm(certificate.KeyKind, digest);
        return (SignHashWithKey(hash, certificate, digest), oid, hasNullParams);
    }

    /// <summary>The signature value from an external signer: it signs the same hash the key
    /// would, in the certificate's key algorithm, and the envelope names that algorithm as if
    /// the key had been at hand.</summary>
    private static (byte[] signature, string oid, bool hasNullParams) SignHashExternally(
        byte[] hash, PdfCertificate certificate, DigestHashAlgorithm digest, Forms.SignHash signer)
    {
        var (oid, hasNullParams) = SignatureAlgorithm(certificate.KeyKind, digest);
        return (signer(hash, digest), oid, hasNullParams);
    }

    /// <summary>The CMS signatureAlgorithm for a key kind and digest, and whether its
    /// identifier carries an explicit NULL parameter (RSA does; ECDSA and DSA do not).</summary>
    private static (string oid, bool hasNullParams) SignatureAlgorithm(SignatureKeyKind kind, DigestHashAlgorithm digest)
        => kind switch
        {
            SignatureKeyKind.Ecdsa => (digest switch
            {
                DigestHashAlgorithm.Sha1 => OidEcdsaWithSha1,
                DigestHashAlgorithm.Sha384 => OidEcdsaWithSha384,
                DigestHashAlgorithm.Sha512 => OidEcdsaWithSha512,
                DigestHashAlgorithm.Sha3_256 => OidEcdsaWithSha3_256,
                DigestHashAlgorithm.Sha3_384 => OidEcdsaWithSha3_384,
                DigestHashAlgorithm.Sha3_512 => OidEcdsaWithSha3_512,
                _ => OidEcdsaWithSha256,
            }, false),
            SignatureKeyKind.Dsa => (digest == DigestHashAlgorithm.Sha1 ? OidDsaWithSha1 : OidDsaWithSha256, false),
            _ => (OidRsaEncryption, true),
        };

    private static byte[] SignHashWithKey(byte[] hash, PdfCertificate certificate, DigestHashAlgorithm digest)
    {
        switch (certificate.KeyKind)
        {
            case SignatureKeyKind.Ecdsa:
            {
                using var ec = System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions.GetECDsaPrivateKey(certificate.DotNetCert!)
                    ?? throw new InvalidOperationException("Certificate has no ECDSA private key.");
                return Compat.SignHashDer(ec, hash);
            }
            case SignatureKeyKind.Dsa:
            {
                using var dsa = System.Security.Cryptography.X509Certificates.DSACertificateExtensions.GetDSAPrivateKey(certificate.DotNetCert!)
                    ?? throw new InvalidOperationException("Certificate has no DSA private key.");
                return Compat.CreateSignatureDer(dsa, hash);
            }
            default:
                // RSA: the hand-rolled key when the PKCS#12 parser produced one,
                // otherwise the platform key (a PFX whose encoding the hand-rolled
                // parser rejected and which fell back to X509Certificate2).
                if (certificate.PrivateKey is not null)
                    return digest switch
                    {
                        DigestHashAlgorithm.Sha1 => certificate.PrivateKey.SignSha1(hash),
                        DigestHashAlgorithm.Sha384 => certificate.PrivateKey.SignSha384(hash),
                        DigestHashAlgorithm.Sha512 => certificate.PrivateKey.SignSha512(hash),
                        _ => certificate.PrivateKey.SignSha256(hash),
                    };
                using (var rsa = System.Security.Cryptography.X509Certificates
                           .RSACertificateExtensions.GetRSAPrivateKey(certificate.DotNetCert!)
                       ?? throw new InvalidOperationException("Certificate has no RSA private key."))
                    return rsa.SignHash(hash, HashName(digest),
                        System.Security.Cryptography.RSASignaturePadding.Pkcs1);
        }
    }

    /// <summary>Verify a DSA/ECDSA signature (RFC 3279 DER r,s) over <paramref name="hash"/>
    /// against the signer certificate's public key: an EC key on a NIST prime curve in
    /// managed code (<see cref="EcdsaVerifier"/>), any other key by the platform. Returns
    /// false on any decode/verify failure.</summary>
    private static bool VerifyDsaOrEcdsa(byte[] certDer, string keyAlgOid, byte[] hash, byte[] sig)
    {
        try
        {
            if (keyAlgOid == OidEcPublicKey && EcdsaVerifier.Verify(certDer, hash, sig) is { } managed)
                return managed;
            using var cert = Compat.LoadCertificate(certDer);
            if (keyAlgOid == OidEcPublicKey)
            {
                using var ec = System.Security.Cryptography.X509Certificates.ECDsaCertificateExtensions.GetECDsaPublicKey(cert);
                return ec is not null && Compat.VerifyHashDer(ec, hash, sig);
            }
            if (keyAlgOid == OidDsa)
            {
                using var dsa = System.Security.Cryptography.X509Certificates.DSACertificateExtensions.GetDSAPublicKey(cert);
                if (dsa is null) return false;
                var qLen = dsa.ExportParameters(false).Q!.Length;
                var p1363 = SignatureEncoding.DerToP1363(sig, qLen);
                // DSA operates on the leftmost N bits of the digest (FIPS 186-4 §4.6).
                // VerifySignature takes the raw hash without truncating, so feed it the
                // leftmost q-sized slice to match how CreateSignature reduced the hash.
                var z = hash.Length > qLen ? hash[..qLen] : hash;
                return dsa.VerifySignature(z, p1363);
            }
        }
        catch { /* a signature that does not verify cleanly is invalid - false */ }
        return false;
    }

    /// <summary>Verify a raw RSA PKCS#1 v1.5 signature (the adbe.x509.rsa_sha1
    /// handler, whose /Contents is a bare RSA signature and whose certificate
    /// lives in the signature dictionary's /Cert entry, not in a CMS). Recovers
    /// the DigestInfo hash from <paramref name="signature"/> using the cert's
    /// public key and compares it to <paramref name="expectedHash"/>. DSA/ECDSA
    /// certs delegate to the platform. Returns false on any failure.</summary>
    public static bool VerifyRsaPkcs1(byte[] certDer, byte[] expectedHash, byte[] signature)
    {
        try
        {
            var cert = new Asn1Reader(certDer).ReadSequence();
            var tbs = cert.ReadSequence();
            tbs.TryReadContextConstructed(0); // version
            tbs.Skip(); // serial
            tbs.Skip(); // signature algo
            tbs.Skip(); // issuer
            tbs.Skip(); // validity
            tbs.Skip(); // subject
            var spki = tbs.ReadSequence();          // SubjectPublicKeyInfo
            var spkiAlgo = spki.ReadSequence();     // AlgorithmIdentifier
            var keyAlgOid = spkiAlgo.ReadOid();

            if (keyAlgOid == OidEcPublicKey || keyAlgOid == OidDsa)
                return VerifyDsaOrEcdsa(certDer, keyAlgOid, expectedHash, signature);

            var pubKeyBits = spki.ReadBitString();
            var pkReader = new Asn1Reader(pubKeyBits).ReadSequence();
            var modulus = pkReader.ReadIntegerBytes();
            var exponent = pkReader.ReadIntegerBytes();

            var n = Compat.BigIntegerFromUnsignedBigEndian(modulus);
            var e = Compat.BigIntegerFromUnsignedBigEndian(exponent);
            var s = Compat.BigIntegerFromUnsignedBigEndian(signature);
            var decrypted = Compat.ToUnsignedBigEndian(System.Numerics.BigInteger.ModPow(s, e, n));
            if (decrypted.Length < modulus.Length)
            {
                var padded = new byte[modulus.Length];
                Array.Copy(decrypted, 0, padded, modulus.Length - decrypted.Length, decrypted.Length);
                decrypted = padded;
            }

            // PKCS#1 v1.5: 00 01 FF..FF 00 DigestInfo
            if (decrypted.Length < 11 || decrypted[0] != 0x00 || decrypted[1] != 0x01) return false;
            var i = 2;
            while (i < decrypted.Length && decrypted[i] == 0xFF) i++;
            if (i >= decrypted.Length || decrypted[i] != 0x00) return false;
            i++;

            var di = new Asn1Reader(decrypted[i..]).ReadSequence();
            di.Skip(); // digest algorithm
            var recoveredHash = di.ReadOctetString();
            return recoveredHash.AsSpan().SequenceEqual(expectedHash);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Verify a CMS/PKCS#7 detached signature over content bytes.
    /// Handles RSA (hand-rolled) and DSA/ECDSA (delegated to the platform key).
    /// </summary>
    public static bool VerifyDetached(byte[] content, byte[] signatureDer)
    {
        try
        {
            // The PDF /Contents value is zero-padded to a fixed reserved size, so
            // signatureDer carries trailing zero bytes after the DER structure. The
            // ASN.1 reader reads the ContentInfo by its declared length and ignores
            // the padding — do NOT strip trailing zeros here, since a CMS whose final
            // byte (the low byte of the RSA signature) is legitimately 0x00 would lose
            // real signature bytes and fail to verify (~1 in 256 signatures).
            var r = new Asn1Reader(signatureDer).ReadSequence(); // ContentInfo
            var contentType = r.ReadOid();
            if (contentType != OidSignedData) return false;

            var sdCtx = r.ReadContextConstructed(0);
            var sd = sdCtx.ReadSequence(); // SignedData
            sd.ReadInteger(); // version
            sd.Skip(); // digestAlgorithms
            sd.Skip(); // encapContentInfo

            // certificates [0] — may contain multiple certs (chain)
            var certDers = new List<byte[]>();
            var certCtx = sd.TryReadContextConstructed(0);
            if (certCtx is not null)
            {
                while (certCtx.HasData)
                    certDers.Add(certCtx.ReadRawTlv());
            }

            // crls [1] — optional revocation info (CAdES producers often emit it,
            // sometimes as an empty element); skip it so signerInfos parses.
            sd.TryReadContextConstructed(1);

            // signerInfos
            var siSet = sd.ReadSet();
            var si = siSet.ReadSequence();
            si.ReadInteger(); // version
            si.Skip(); // sid

            // Read digest algorithm from signerInfo
            var siDigestAlgoSeq = si.ReadSequence();
            var siDigestOid = siDigestAlgoSeq.ReadOid();

            // Read signed attributes if present (context [0])
            byte[]? signedAttrsForHash = null;
            byte[]? messageDigest = null;
            if (si.PeekTag() == 0xA0)
            {
                (signedAttrsForHash, messageDigest) = ReadSignedAttributes(si);
            }

            si.Skip(); // signatureAlgorithm
            var sig = si.ReadOctetString();

            if (certDers.Count == 0) return false;

            // Determine which hash algorithm to use
            var contentHash = HashByOid(siDigestOid, content);

            // If signed attributes present, verify message-digest and hash attributes instead
            byte[] expectedHash;
            if (signedAttrsForHash is not null)
            {
                // Verify message-digest attribute matches content hash
                if (messageDigest is not null && !messageDigest.AsSpan().SequenceEqual(contentHash))
                    return false;

                // The RSA signature is over the hash of the DER-encoded SignedAttributes
                expectedHash = HashByOid(siDigestOid, signedAttrsForHash);
            }
            else
            {
                expectedHash = contentHash;
            }

            // Try each certificate in the chain to find the signer's cert
            foreach (var certDer in certDers)
            {
                try
                {
                    if (VerifySignerCert(certDer, expectedHash, sig)) return true;
                }
                catch
                {
                    // Try next certificate
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }
}
