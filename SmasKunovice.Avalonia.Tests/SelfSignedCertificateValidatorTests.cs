using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Options;
using MQTTnet;
using SmasKunovice.Avalonia.Models.Config;
using SmasKunovice.Avalonia.Models.Dronetag;
using SmasKunovice.Avalonia.Tests.TestUtils;

namespace SmasKunovice.Avalonia.Tests;

public class SelfSignedCertificateValidatorTests : TestBase
{
    [Test]
    [TestCase("83.229.86.76", "kamatera-vps.cer")]
    [TestCase("localhost", "lan-jan.cer")]
    public void FindForHost_WhenHostMatchesBundledCertCn_ReturnsValidator(string host, string expectedFileName)
    {
        using var validator = SelfSignedCertificateValidator.FindForHost(host);

        Assert.That(validator, Is.Not.Null);
        using var bundledCert = X509CertificateLoader.LoadCertificateFromFile(
            Path.Combine(SelfSignedCertificateValidator.DefaultCertDirectory, expectedFileName));
        Assert.That(SelfSignedCertificateValidator.GetCommonName(bundledCert), Is.EqualTo(host));
        Assert.That(
            validator!.ExpectedThumbprint,
            Is.EqualTo(bundledCert.GetCertHashString(HashAlgorithmName.SHA256)));
    }

    [Test]
    public void FindForHost_WhenHostDoesNotMatchAnyCertCn_ReturnsNull()
    {
        using var validator = SelfSignedCertificateValidator.FindForHost("example.com");

        Assert.That(validator, Is.Null);
    }

    [Test]
    public void FindForHost_WhenHostIsWhitespaceOrDirMissing_ReturnsNull()
    {
        Assert.That(SelfSignedCertificateValidator.FindForHost("   "), Is.Null);
        Assert.That(
            SelfSignedCertificateValidator.FindForHost("83.229.86.76", Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString())),
            Is.Null);
    }

    [Test]
    public void FindForHost_IgnoresInvalidCerFilesAndMatchesValidOnes()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"cert-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            File.WriteAllText(Path.Combine(tempDir, "00-corrupt.cer"), "not a valid certificate");

            using var rsa = RSA.Create(2048);
            var req = new CertificateRequest("CN=broker.local", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            using var createdCert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            File.WriteAllBytes(Path.Combine(tempDir, "01-broker.cer"), createdCert.Export(X509ContentType.Cert));

            using var found = SelfSignedCertificateValidator.FindForHost("BROKER.LOCAL", tempDir);

            Assert.That(found, Is.Not.Null);
            Assert.That(found!.ExpectedThumbprint, Is.EqualTo(createdCert.GetCertHashString(HashAlgorithmName.SHA256)));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Test]
    public void Validate_WithMatchingSelfSignedCert_ReturnsTrueAndDoesNotDisposeChainElements()
    {
        var cerPath = Path.Combine(SelfSignedCertificateValidator.DefaultCertDirectory, "kamatera-vps.cer");
        using var validator = SelfSignedCertificateValidator.FromCerFile(cerPath);
        using var serverCert = X509CertificateLoader.LoadCertificateFromFile(cerPath);

        var channelOptions = new MqttClientTcpOptions
        {
            RemoteEndpoint = new DnsEndPoint("83.229.86.76", 8883)
        };
        using var chain = new X509Chain();
        chain.Build(serverCert);
        var args = new MqttClientCertificateValidationEventArgs(
            serverCert,
            chain,
            SslPolicyErrors.RemoteCertificateChainErrors,
            channelOptions);

        var isValid = validator.Validate(args);

        Assert.That(isValid, Is.True);
        Assert.That(chain.ChainElements.Count, Is.GreaterThan(0));
        Assert.DoesNotThrow(() => _ = chain.ChainElements[0].Certificate.Thumbprint);
    }

    [Test]
    public void Validate_WithDifferentCertHavingSameCn_ReturnsFalse()
    {
        using var validator = SelfSignedCertificateValidator.FindForHost("83.229.86.76");
        Assert.That(validator, Is.Not.Null);

        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=83.229.86.76", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var rogueCert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

        var channelOptions = new MqttClientTcpOptions
        {
            RemoteEndpoint = new DnsEndPoint("83.229.86.76", 8883)
        };
        using var chain = new X509Chain();
        var args = new MqttClientCertificateValidationEventArgs(
            rogueCert,
            chain,
            SslPolicyErrors.RemoteCertificateChainErrors,
            channelOptions);

        var isValid = validator!.Validate(args);

        Assert.That(isValid, Is.False);
    }

    [Test]
    public void Validate_WithNameMismatchError_ReturnsFalse()
    {
        var cerPath = Path.Combine(SelfSignedCertificateValidator.DefaultCertDirectory, "kamatera-vps.cer");
        using var validator = SelfSignedCertificateValidator.FromCerFile(cerPath);
        using var serverCert = X509CertificateLoader.LoadCertificateFromFile(cerPath);

        var channelOptions = new MqttClientTcpOptions
        {
            RemoteEndpoint = new DnsEndPoint("83.229.86.76", 8883)
        };
        using var chain = new X509Chain();
        var args = new MqttClientCertificateValidationEventArgs(
            serverCert,
            chain,
            SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch,
            channelOptions);

        var isValid = validator.Validate(args);

        Assert.That(isValid, Is.False);
    }

    [Test]
    public void Validate_WithExpiredPinnedCert_ReturnsFalse()
    {
        using var rsa = RSA.Create(2048);
        var req = new CertificateRequest("CN=expired.local", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var expiredCert = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-10), DateTimeOffset.UtcNow.AddDays(-1));
        using var validator = new SelfSignedCertificateValidator(expiredCert);

        var channelOptions = new MqttClientTcpOptions
        {
            RemoteEndpoint = new DnsEndPoint("expired.local", 8883)
        };
        using var chain = new X509Chain();
        var args = new MqttClientCertificateValidationEventArgs(
            expiredCert,
            chain,
            SslPolicyErrors.RemoteCertificateChainErrors,
            channelOptions);

        var isValid = validator.Validate(args);

        Assert.That(isValid, Is.False);
    }

    [Test]
    public void Validate_WhenDisposed_ThrowsObjectDisposedException()
    {
        var cerPath = Path.Combine(SelfSignedCertificateValidator.DefaultCertDirectory, "kamatera-vps.cer");
        var validator = SelfSignedCertificateValidator.FromCerFile(cerPath);
        validator.Dispose();

        using var serverCert = X509CertificateLoader.LoadCertificateFromFile(cerPath);
        using var chain = new X509Chain();
        var args = new MqttClientCertificateValidationEventArgs(
            serverCert,
            chain,
            SslPolicyErrors.RemoteCertificateChainErrors,
            new MqttClientTcpOptions());

        Assert.Throws<ObjectDisposedException>(() => validator.Validate(args));
    }

    [TestCase("83.229.86.76")]
    [TestCase("other.example.com")]
    public void ScoutDataMqttClientAdapter_ConstructsAndDisposesOnPort8883(string host)
    {
        var options = Options.Create(new ClientAdapterOptions
        {
            Host = host,
            Port = 8883,
            HeartbeatTopic = "dronetag/heartbeat",
            OdidTopic = "dronetag/odid"
        });

        using var adapter = new ScoutDataMqttClientAdapter(new DummyTransformator(), options);

        Assert.That(adapter.Host, Is.EqualTo(host));
        Assert.That(adapter.Port, Is.EqualTo(8883));
    }
}
