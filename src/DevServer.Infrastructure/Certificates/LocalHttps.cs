using System.Formats.Asn1;
using System.IO;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Certificates;

/// <summary>A certificate authority for this user's local sites, and the certificates it issues (CR-55).</summary>
/// <remarks>
/// <para>
/// A trusted authority is a real risk: whoever holds its key can pretend to be any site to this
/// computer. So the key is kept by Windows and marked as not exportable, and the certificate
/// carries name constraints, which browsers and Windows enforce: local names only.
/// </para>
/// <para>
/// The key is named after the data directory, so two copies of the application with different
/// data never use or delete each other's.
/// </para>
/// </remarks>
internal sealed class LocalHttps : ILocalHttps
{
    private const string Component = "LocalHttps";
    private const string AuthorityName = "CN=DevServer local sites";
    private const string ServerAuthentication = "1.3.6.1.5.5.7.3.1";
    private const string NameConstraints = "2.5.29.30";

    /// <summary>The names the authority may vouch for, each with everything below it. Both are reserved for local use.</summary>
    private static readonly string[] PermittedNames = ["localhost", "test"];

    private static readonly TimeSpan CertificateLife = TimeSpan.FromDays(365);
    private static readonly TimeSpan RenewBefore = TimeSpan.FromDays(60);

    private readonly string _authorityFile;
    private readonly string _keyName;
    private readonly ICertificateTrust _trust;
    private readonly IClock _clock;
    private readonly ILogger<LocalHttps> _log;

    public LocalHttps(IAppPaths paths, ICertificateTrust trust, IClock clock, ILogger<LocalHttps> log)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _authorityFile = Path.Combine(paths.DataDirectory, "https", "authority.cer");
        _keyName = KeyNameFor(paths);
        _trust = trust;
        _clock = clock;
        _log = log;
    }

    internal static string KeyNameFor(IAppPaths paths) => "DevServer local sites " + Convert.ToHexString(
        SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(paths.DataDirectory).ToUpperInvariant())))[..16];

    /// <inheritdoc />
    public bool IsOn
    {
        get
        {
            try
            {
                return CngKey.Exists(_keyName) && File.Exists(_authorityFile) && _trust.IsTrusted(File.ReadAllBytes(_authorityFile));
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                _log.LogWarning(ex, "Whether local HTTPS is on could not be read");
                return false;
            }
        }
    }

    /// <inheritdoc />
    public Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            if (IsOn)
            {
                return OperationResult.Success();
            }

            try
            {
                // An authority left by an attempt that did not finish. One that is still trusted
                // is removed properly rather than forgotten in the user's list of roots.
                if (File.Exists(_authorityFile) && _trust.IsTrusted(File.ReadAllBytes(_authorityFile)) &&
                    !_trust.Distrust(File.ReadAllBytes(_authorityFile)))
                {
                    return OperationResult.Cancelled();
                }

                Forget();

                var authority = CreateAuthority();
                Directory.CreateDirectory(Path.GetDirectoryName(_authorityFile)!);
                File.WriteAllBytes(_authorityFile, authority);

                if (!_trust.Trust(authority))
                {
                    Forget();
                    return OperationResult.Cancelled();
                }

                _log.LogInformation("Local HTTPS is on");
                return OperationResult.Success();
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                _log.LogError(ex, "Local HTTPS could not be turned on");
                return OperationResult.Failure(Problem.Error(ProblemCodes.LocalHttpsFailed, Component, ex.GetType().Name));
            }
        },
        cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> TurnOffAsync(bool mayAsk = true, CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            try
            {
                if (mayAsk && File.Exists(_authorityFile))
                {
                    var authority = File.ReadAllBytes(_authorityFile);

                    if (_trust.IsTrusted(authority) && !_trust.Distrust(authority))
                    {
                        return OperationResult.Cancelled();
                    }
                }

                Forget();
                _log.LogInformation("Local HTTPS is off");
                return OperationResult.Success();
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                _log.LogError(ex, "Local HTTPS could not be turned off");
                return OperationResult.Failure(Problem.Error(ProblemCodes.LocalHttpsFailed, Component, ex.GetType().Name));
            }
        },
        cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<bool>> CertifyAsync(
        string certificateFile,
        string keyFile,
        IReadOnlyCollection<string> hosts,
        CancellationToken cancellationToken = default) => Task.Run(
        () =>
        {
            try
            {
                using var authority = X509CertificateLoader.LoadCertificate(File.ReadAllBytes(_authorityFile));

                if (StillServes(certificateFile, keyFile, hosts, authority))
                {
                    return OperationResult<bool>.Success(false);
                }

                using var signer = CngKey.Open(_keyName);
                using var signing = new ECDsaCng(signer);
                using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
                using var certificate = Issue(authority, signing, key, hosts);

                File.WriteAllText(keyFile, key.ExportPkcs8PrivateKeyPem() + "\n");
                File.WriteAllText(certificateFile, certificate.ExportCertificatePem() + "\n");

                return OperationResult<bool>.Success(true);
            }
            catch (Exception ex) when (IsExpected(ex))
            {
                _log.LogError(ex, "No certificate could be written to {File}", certificateFile);
                return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.LocalHttpsFailed, Component, ex.GetType().Name));
            }
        },
        cancellationToken);

    private byte[] CreateAuthority()
    {
        using var key = CngKey.Create(
            CngAlgorithm.ECDsaP256,
            _keyName,
            new CngKeyCreationParameters { ExportPolicy = CngExportPolicies.None, KeyUsage = CngKeyUsages.Signing });

        using var signing = new ECDsaCng(key);
        var request = new CertificateRequest(AuthorityName, signing, HashAlgorithmName.SHA256);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthentication)], critical: false));
        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, critical: false));
        request.CertificateExtensions.Add(new X509Extension(NameConstraints, LocalNamesOnly(), critical: true));

        using var authority = request.CreateSelfSigned(_clock.UtcNow.AddDays(-1), _clock.UtcNow.AddYears(10));

        return authority.Export(X509ContentType.Cert);
    }

    /// <summary>
    /// RFC 5280 §4.2.1.10. Naming the permitted hosts leaves addresses unrestricted, so every
    /// IPv4 and IPv6 address is excluded as well.
    /// </summary>
    private static byte[] LocalNamesOnly()
    {
        var writer = new AsnWriter(AsnEncodingRules.DER);

        using (writer.PushSequence())
        {
            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 0)))
            {
                foreach (var name in PermittedNames)
                {
                    using (writer.PushSequence())
                    {
                        writer.WriteCharacterString(UniversalTagNumber.IA5String, name, new Asn1Tag(TagClass.ContextSpecific, 2));
                    }
                }
            }

            using (writer.PushSequence(new Asn1Tag(TagClass.ContextSpecific, 1)))
            {
                // An address and its mask, all zero: everything.
                foreach (var length in new[] { 8, 32 })
                {
                    using (writer.PushSequence())
                    {
                        writer.WriteOctetString(new byte[length], new Asn1Tag(TagClass.ContextSpecific, 7));
                    }
                }
            }
        }

        return writer.Encode();
    }

    private X509Certificate2 Issue(X509Certificate2 authority, ECDsa signing, ECDsa key, IReadOnlyCollection<string> hosts)
    {
        var request = new CertificateRequest("CN=DevServer local site", key, HashAlgorithmName.SHA256);
        var names = new SubjectAlternativeNameBuilder();

        foreach (var host in hosts)
        {
            names.AddDnsName(host);
        }

        request.CertificateExtensions.Add(names.Build());
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, critical: true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthentication)], critical: false));
        request.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromCertificate(authority, true, false));

        return request.Create(
            authority.SubjectName,
            X509SignatureGenerator.CreateForECDsa(signing),
            _clock.UtcNow.AddDays(-1),
            _clock.UtcNow + CertificateLife,
            RandomNumberGenerator.GetBytes(16));
    }

    private bool StillServes(string certificateFile, string keyFile, IReadOnlyCollection<string> hosts, X509Certificate2 authority)
    {
        if (!File.Exists(certificateFile) || !File.Exists(keyFile))
        {
            return false;
        }

        try
        {
            // Throws when the key is not the certificate's own.
            using var current = X509Certificate2.CreateFromPemFile(certificateFile, keyFile);

            var issuer = current.Extensions.OfType<X509AuthorityKeyIdentifierExtension>().Single().KeyIdentifier;
            var ours = authority.Extensions.OfType<X509SubjectKeyIdentifierExtension>().Single().SubjectKeyIdentifierBytes;
            var names = current.Extensions.OfType<X509SubjectAlternativeNameExtension>().Single().EnumerateDnsNames();

            return issuer is { } identifier && identifier.Span.SequenceEqual(ours.Span) &&
                names.ToHashSet(StringComparer.Ordinal).SetEquals(hosts) &&
                current.NotAfter.ToUniversalTime() > (_clock.UtcNow + RenewBefore).UtcDateTime;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidOperationException)
        {
            return false;
        }
    }

    private void Forget()
    {
        if (CngKey.Exists(_keyName))
        {
            using var key = CngKey.Open(_keyName);
            key.Delete();
        }

        if (File.Exists(_authorityFile))
        {
            File.Delete(_authorityFile);
        }
    }

    private static bool IsExpected(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or CryptographicException;
}
