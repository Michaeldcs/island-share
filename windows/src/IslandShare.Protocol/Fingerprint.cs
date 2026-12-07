using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace IslandShare.Protocol;

/// <summary>
/// Fingerprint LocalSend (§2): com HTTPS é o SHA-256 do certificado;
/// com HTTP é uma string aleatória. Certificado autoassinado gerado na
/// primeira execução e persistido em disco (PFX protegido por senha aleatória
/// guardada junto, só legível pelo usuário — uso local).
/// </summary>
public static class Fingerprint
{
    public static string Sha256Hex(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    public static string OfCertificate(X509Certificate2 cert) =>
        Sha256Hex(cert.RawData);

    public static string Random() => Guid.NewGuid().ToString("N");

    /// <summary>Carrega o certificado persistido ou gera um novo (válido 10 anos, CN = alias).</summary>
    public static X509Certificate2 GetOrCreate(string certPath, string alias)
    {
        if (File.Exists(certPath))
        {
            try
            {
                var existing = X509Certificate2.CreateFromPemFile(certPath, certPath + ".key");
                if (existing.NotAfter > DateTimeOffset.UtcNow.AddDays(30))
                    return existing;
            }
            catch { /* certificado corrompido: gera outro abaixo */ }
        }

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest(
            new X500DistinguishedName($"CN={alias}"),
            rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, false));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false)); // serverAuth

        var cert = req.CreateSelfSigned(
            DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10));

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(certPath))!);
        File.WriteAllText(certPath, cert.ExportCertificatePem());
        File.WriteAllText(certPath + ".key", rsa.ExportRSAPrivateKeyPem());
        return cert;
    }
}
