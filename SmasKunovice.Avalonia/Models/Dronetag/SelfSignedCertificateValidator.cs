using System;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using MQTTnet;
using SmasKunovice.Avalonia.Extensions;

namespace SmasKunovice.Avalonia.Models.Dronetag;

public sealed class SelfSignedCertificateValidator : IDisposable
{
    private const string CommonNameOid = "2.5.4.3";

    private readonly byte[] _expectedRawData;
    private bool _disposed;

    public static string DefaultCertDirectory => Path.Combine(AppContext.BaseDirectory, "cert");

    public string ExpectedThumbprint { get; }

    public SelfSignedCertificateValidator(X509Certificate2 expectedCertificate)
    {
        ArgumentNullException.ThrowIfNull(expectedCertificate);

        _expectedRawData = expectedCertificate.RawData;
        ExpectedThumbprint = expectedCertificate.GetCertHashString(HashAlgorithmName.SHA256);
    }

    public static SelfSignedCertificateValidator FromCerFile(string cerFilePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(cerFilePath);

        using var cert = X509CertificateLoader.LoadCertificateFromFile(cerFilePath);
        return new SelfSignedCertificateValidator(cert);
    }

    public static SelfSignedCertificateValidator? FindForHost(string host, string? certDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(host))
            return null;

        var directory = certDirectory ?? DefaultCertDirectory;
        if (!Directory.Exists(directory))
            return null;

        var normalizedHost = host.Trim();

        foreach (var certFile in Directory.EnumerateFiles(directory, "*.cer", SearchOption.TopDirectoryOnly)
                     .OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            try
            {
                using var cert = X509CertificateLoader.LoadCertificateFromFile(certFile);
                var commonName = GetCommonName(cert);
                if (!string.IsNullOrWhiteSpace(commonName) &&
                    string.Equals(commonName, normalizedHost, StringComparison.OrdinalIgnoreCase))
                {
                    return new SelfSignedCertificateValidator(cert);
                }
            }
            catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
            {
                LogExtensions.LogWarning("Failed to load certificate file '{0}': {1}", null, certFile, ex.Message);
            }
        }

        return null;
    }

    public static string? GetCommonName(X509Certificate2 certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);

        foreach (var rdn in certificate.SubjectName.EnumerateRelativeDistinguishedNames())
        {
            if (!rdn.HasMultipleElements && rdn.GetSingleElementType().Value == CommonNameOid)
            {
                return rdn.GetSingleElementValue()?.Trim();
            }
        }

        return null;
    }

    public bool Validate(MqttClientCertificateValidationEventArgs eventArgs)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(eventArgs);

        if (eventArgs.Certificate is null)
        {
            LogExtensions.LogWarning("TLS validation failed: server did not provide a certificate.", this);
            return false;
        }

        const SslPolicyErrors fatalErrors =
            SslPolicyErrors.RemoteCertificateNotAvailable |
            SslPolicyErrors.RemoteCertificateNameMismatch;

        if ((eventArgs.SslPolicyErrors & fatalErrors) != SslPolicyErrors.None)
        {
            LogExtensions.LogWarning(
                "TLS validation failed with SSL policy errors: {0}",
                this,
                eventArgs.SslPolicyErrors);
            return false;
        }

        X509Certificate2? loadedCert = null;
        try
        {
            X509Certificate2 serverCert = eventArgs.Certificate as X509Certificate2
                ?? (loadedCert = X509CertificateLoader.LoadCertificate(eventArgs.Certificate.GetRawCertData()));

            byte[] actualRawData = serverCert.RawData;
            if (!CryptographicOperations.FixedTimeEquals(_expectedRawData, actualRawData))
            {
                LogExtensions.LogWarning(
                    "TLS validation failed: certificate mismatch. Expected SHA-256 '{0}', got '{1}'.",
                    this,
                    ExpectedThumbprint,
                    serverCert.GetCertHashString(HashAlgorithmName.SHA256));
                return false;
            }

            DateTime nowUtc = DateTime.UtcNow;
            if (nowUtc < serverCert.NotBefore.ToUniversalTime() ||
                nowUtc > serverCert.NotAfter.ToUniversalTime())
            {
                LogExtensions.LogWarning(
                    "TLS validation failed: certificate '{0}' is outside validity window ({1:u} to {2:u}).",
                    this,
                    ExpectedThumbprint,
                    serverCert.NotBefore.ToUniversalTime(),
                    serverCert.NotAfter.ToUniversalTime());
                return false;
            }

            return true;
        }
        finally
        {
            loadedCert?.Dispose();
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;

        Array.Clear(_expectedRawData, 0, _expectedRawData.Length);
        _disposed = true;
    }
}
