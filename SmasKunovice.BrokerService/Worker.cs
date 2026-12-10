using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using MQTTnet.Protocol;
using MQTTnet.Server;

namespace SmasKunovice.BrokerService;

public class MqttBrokerService : BackgroundService
{
    private readonly MqttServer _mqttServer;
    private readonly ILogger<MqttBrokerService> _logger;
    private readonly MqttBrokerOptions _brokerOptions;
    private readonly X509Certificate2? _serverCertificate;

    public MqttBrokerService(ILogger<MqttBrokerService> logger, IConfiguration configuration)
    {
        _logger = logger;
        _brokerOptions = configuration.GetSection("MqttBroker").Get<MqttBrokerOptions>() ?? new MqttBrokerOptions();
        _serverCertificate = BrokerCertificateProvider.FindServerCertificate(_brokerOptions, _logger);

        if (_brokerOptions.UseTls is true && _serverCertificate is null)
        {
            throw new InvalidOperationException(
                $"TLS is required for the MQTT broker, but no valid server certificate with a private key was found in " +
                $"{_brokerOptions.CertificateStoreLocation}/{_brokerOptions.CertificateStoreName} " +
                $"(subject: '{_brokerOptions.CertificateSubject}', thumbprint: '{_brokerOptions.CertificateThumbprint}').");
        }

        var mqttFactory = new MqttServerFactory();
        var serverOptionsBuilder = mqttFactory.CreateServerOptionsBuilder()
            .WithConnectionBacklog(100);

        if (_brokerOptions.UseTls is true)
        {
            serverOptionsBuilder
                .WithEncryptedEndpoint()
                .WithEncryptedEndpointPort(_brokerOptions.TlsPort)
                .WithEncryptionCertificate(_serverCertificate!)
                .WithEncryptionSslProtocol(SslProtocols.None)
                .WithTlsEndpointReuseAddress();

            if (_brokerOptions.AllowPlaintextWithTls)
            {
                serverOptionsBuilder
                    .WithDefaultEndpoint()
                    .WithDefaultEndpointPort(_brokerOptions.PlaintextPort);
            }
            else
            {
                serverOptionsBuilder.WithoutDefaultEndpoint();
            }
        }
        else
        {
            serverOptionsBuilder
                .WithDefaultEndpoint()
                .WithDefaultEndpointPort(_brokerOptions.PlaintextPort);
        }

        var mqttServerOptions = serverOptionsBuilder.Build();
        _mqttServer = mqttFactory.CreateMqttServer(mqttServerOptions);

        // 2. Register Event Handlers
        _mqttServer.ValidatingConnectionAsync += OnValidatingConnectionAsync;
        _mqttServer.ClientConnectedAsync += OnClientConnectedAsync;
        _mqttServer.ClientDisconnectedAsync += OnClientDisconnectedAsync;
        _mqttServer.InterceptingPublishAsync += OnInterceptingPublishAsync;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_brokerOptions.UseTls is true && _serverCertificate is not null)
        {
            _logger.LogInformation(
                "Starting embedded MQTT Broker with TLS on port {TlsPort} using certificate '{Subject}' (Thumbprint: {Thumbprint})...",
                _brokerOptions.TlsPort,
                _serverCertificate.Subject,
                _serverCertificate.Thumbprint);

            if (_brokerOptions.AllowPlaintextWithTls)
            {
                _logger.LogWarning(
                    "Plaintext MQTT endpoint is also enabled on port {PlaintextPort}.",
                    _brokerOptions.PlaintextPort);
            }
        }
        else
        {
            _logger.LogInformation(
                "Starting embedded MQTT Broker on port {PlaintextPort} (TLS disabled)...",
                _brokerOptions.PlaintextPort);
        }

        await _mqttServer.StartAsync();

        try
        {
            // Keep the background task alive until host shutdown is signaled
            await Task.Delay(Timeout.Infinite, stoppingToken);
        }
        catch (TaskCanceledException)
        {
            // Expected exception during graceful shutdown
        }
        finally
        {
            _logger.LogInformation("Stopping MQTT Broker...");
            await _mqttServer.StopAsync();
            _logger.LogInformation("MQTT Broker stopped successfully.");
        }
    }

    // Client Authentication Validation
    private Task OnValidatingConnectionAsync(ValidatingConnectionEventArgs e)
    {
        var isValidUser = e.UserName == _brokerOptions.Username && e.Password == _brokerOptions.Password;
        if (!isValidUser)
        {
            e.ReasonCode = MqttConnectReasonCode.BadUserNameOrPassword;
            _logger.LogWarning("Unauthorized connection attempt from Client ID: {ClientId}, IP: {Endpoint}",
                e.ClientId, e.RemoteEndPoint);
        }
        else
        {
            e.ReasonCode = MqttConnectReasonCode.Success;
            _logger.LogInformation("Client authenticated: {ClientId}", e.ClientId);
        }

        return Task.CompletedTask;
    }

    private Task OnClientConnectedAsync(ClientConnectedEventArgs e)
    {
        _logger.LogInformation("Client Connected: {ClientId}", e.ClientId);
        return Task.CompletedTask;
    }

    private Task OnClientDisconnectedAsync(ClientDisconnectedEventArgs e)
    {
        _logger.LogInformation("Client Disconnected: {ClientId} (Type: {DisconnectType})",
            e.ClientId, e.DisconnectType);
        return Task.CompletedTask;
    }

    // Message Interception / Logging / In-Memory Inspection
    private Task OnInterceptingPublishAsync(InterceptingPublishEventArgs e)
    {
        string payload = Encoding.UTF8.GetString(e.ApplicationMessage.Payload);
        _logger.LogDebug("Topic: {Topic} | Payload: {Payload}", e.ApplicationMessage.Topic, payload[..10]);

        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        _mqttServer.Dispose();
        _serverCertificate?.Dispose();
        base.Dispose();
    }
}