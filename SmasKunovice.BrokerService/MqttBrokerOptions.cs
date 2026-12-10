namespace SmasKunovice.BrokerService;

public sealed class MqttBrokerOptions
{
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;

    public int PlaintextPort { get; set; } = 1883;
    public int TlsPort { get; set; } = 8883;

    public bool UseTls { get; set; }
    public bool AllowPlaintextWithTls { get; set; }

    public string? CertificateSubject { get; set; }
    public string? CertificateThumbprint { get; set; }
    public string CertificateStoreName { get; set; } = "My";
    public string CertificateStoreLocation { get; set; } = "LocalMachine";
}
