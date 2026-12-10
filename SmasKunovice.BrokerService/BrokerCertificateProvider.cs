using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace SmasKunovice.BrokerService;

public static class BrokerCertificateProvider
{
    private const string CommonNameOid = "2.5.4.3";
    private const string ServerAuthenticationOid = "1.3.6.1.5.5.7.3.1";

    public static X509Certificate2? FindServerCertificate(MqttBrokerOptions options, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (options.UseTls is not true)
            return null;

        if (!Enum.TryParse<StoreName>(options.CertificateStoreName, ignoreCase: true, out var storeName))
        {
            throw new InvalidOperationException($"Invalid certificate store name: '{options.CertificateStoreName}'.");
        }

        if (!Enum.TryParse<StoreLocation>(options.CertificateStoreLocation, ignoreCase: true, out var storeLocation))
        {
            throw new InvalidOperationException($"Invalid certificate store location: '{options.CertificateStoreLocation}'.");
        }

        using var store = new X509Store(storeName, storeLocation);
        try
        {
            store.Open(OpenFlags.ReadOnly);
        }
        catch (Exception ex) when (ex is CryptographicException or UnauthorizedAccessException)
        {
            logger?.LogWarning(
                ex,
                "Unable to open certificate store {StoreLocation}/{StoreName}.",
                storeLocation,
                storeName);
            return null;
        }

        var localHostNames = string.IsNullOrWhiteSpace(options.CertificateThumbprint) &&
                             string.IsNullOrWhiteSpace(options.CertificateSubject)
            ? GetLocalHostIdentifiers()
            : Array.Empty<string>();

        var selected = SelectCertificate(store.Certificates, options, localHostNames, DateTime.UtcNow);
        if (selected is null)
        {
            logger?.LogWarning(
                "No valid server certificate with a private key was found in {StoreLocation}/{StoreName} (subject: '{Subject}', thumbprint: '{Thumbprint}').",
                storeLocation,
                storeName,
                options.CertificateSubject,
                options.CertificateThumbprint);
        }

        return selected;
    }

    public static X509Certificate2? SelectCertificate(
        X509Certificate2Collection certificates,
        MqttBrokerOptions options,
        IReadOnlyCollection<string>? localHostIdentifiers = null,
        DateTime? utcNow = null)
    {
        ArgumentNullException.ThrowIfNull(certificates);
        ArgumentNullException.ThrowIfNull(options);

        var now = utcNow ?? DateTime.UtcNow;
        var hasThumbprint = !string.IsNullOrWhiteSpace(options.CertificateThumbprint);
        var hasSubject = !string.IsNullOrWhiteSpace(options.CertificateSubject);
        var normalizedThumbprint = hasThumbprint
            ? NormalizeThumbprint(options.CertificateThumbprint!)
            : null;
        var targetSubject = hasSubject
            ? options.CertificateSubject!.Trim()
            : null;

        X509Certificate2? bestMatch = null;

        foreach (var cert in certificates)
        {
            var isCandidate = IsValidServerCertificate(cert, now);
            if (isCandidate)
            {
                if (hasThumbprint)
                {
                    isCandidate = MatchesThumbprint(cert, normalizedThumbprint!);
                }
                else if (hasSubject)
                {
                    isCandidate = MatchesTargetHost(cert, targetSubject!);
                }
                else if (localHostIdentifiers is { Count: > 0 })
                {
                    isCandidate = localHostIdentifiers.Any(id => MatchesTargetHost(cert, id));
                }
                else
                {
                    isCandidate = false;
                }
            }

            if (isCandidate && (bestMatch is null || IsBetterCandidate(cert, bestMatch)))
            {
                bestMatch?.Dispose();
                bestMatch = cert;
            }
            else
            {
                cert.Dispose();
            }
        }

        return bestMatch;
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

    private static bool IsBetterCandidate(X509Certificate2 candidate, X509Certificate2 currentBest)
    {
        var notAfterComparison = candidate.NotAfter.ToUniversalTime().CompareTo(currentBest.NotAfter.ToUniversalTime());
        if (notAfterComparison != 0)
            return notAfterComparison > 0;

        return candidate.NotBefore.ToUniversalTime() > currentBest.NotBefore.ToUniversalTime();
    }

    private static bool IsValidServerCertificate(X509Certificate2 certificate, DateTime utcNow)
    {
        if (!certificate.HasPrivateKey)
            return false;

        if (utcNow < certificate.NotBefore.ToUniversalTime() || utcNow > certificate.NotAfter.ToUniversalTime())
            return false;

        var ekuExtension = certificate.Extensions.OfType<X509EnhancedKeyUsageExtension>().FirstOrDefault();
        if (ekuExtension is not null)
        {
            var hasServerAuthEku = ekuExtension.EnhancedKeyUsages
                .Cast<Oid>()
                .Any(oid => oid.Value == ServerAuthenticationOid);
            if (!hasServerAuthEku)
                return false;
        }

        var keyUsageExtension = certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault();
        if (keyUsageExtension is not null)
        {
            const X509KeyUsageFlags requiredUsage = X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment;
            if ((keyUsageExtension.KeyUsages & requiredUsage) == 0)
                return false;
        }

        return true;
    }

    private static bool MatchesThumbprint(X509Certificate2 certificate, string normalizedThumbprint)
    {
        return string.Equals(certificate.Thumbprint, normalizedThumbprint, StringComparison.OrdinalIgnoreCase) ||
               string.Equals(certificate.GetCertHashString(HashAlgorithmName.SHA256), normalizedThumbprint, StringComparison.OrdinalIgnoreCase);
    }

    private static bool MatchesTargetHost(X509Certificate2 certificate, string targetHost)
    {
        var commonName = GetCommonName(certificate);
        if (!string.IsNullOrWhiteSpace(commonName) &&
            string.Equals(commonName, targetHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(certificate.Subject, targetHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return certificate.MatchesHostname(targetHost);
    }

    private static string NormalizeThumbprint(string thumbprint)
    {
        return thumbprint
            .Replace(" ", string.Empty, StringComparison.Ordinal)
            .Replace(":", string.Empty, StringComparison.Ordinal)
            .Trim();
    }

    private static IReadOnlyCollection<string> GetLocalHostIdentifiers()
    {
        var identifiers = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var hostName = Dns.GetHostName();
            if (!string.IsNullOrWhiteSpace(hostName))
            {
                identifiers.Add(hostName);
            }

            var hostEntry = Dns.GetHostEntry(hostName);
            if (!string.IsNullOrWhiteSpace(hostEntry.HostName))
            {
                identifiers.Add(hostEntry.HostName);
            }
        }
        catch (SocketException)
        {
            // Ignore DNS resolution failures during startup.
        }

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up)
                    continue;

                foreach (var unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    if (!IPAddress.IsLoopback(unicast.Address))
                    {
                        identifiers.Add(unicast.Address.ToString());
                    }
                }
            }
        }
        catch (NetworkInformationException)
        {
            // Ignore network interface enumeration failures during startup.
        }

        return identifiers;
    }
}
