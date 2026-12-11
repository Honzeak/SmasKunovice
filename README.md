# SmasKunovice

SmasKunovice is a .NET desktop application for displaying and processing aviation-related data, implementing requirements based on the newly proposed Surface Movement Awareness System (SMAS) standard. The application is being developed as part of a research programme conducting a safety analysis for SMAS. It is intended to assist air traffic controllers at Kunovice Airport.

## Installation

1. Download the latest release (installer file).
   * Installer with the `_local` suffix installs both a local broker service and client app configured to connect to the local broker.
   * Installer with the `_remote` suffix installs only the client app and connects to a pre-defined remote MQTT broker.
1. Run the installer.
   * You will be prompted for credentials. Make sure you enter the correct credentials when installing in **remote broker mode**.
1. Run the app via the `SMAS Kunovice` shortcut on your desktop.

## Configuration

The application behaviour can be configured by editing the following files:

- `appsettings.json`
- `appsettings.User.json`

Use `appsettings.User.json` for credentials.  
Use `appsettings.json` to change the behaviour of the application. The properties are described below:

### ClientAdapterOptions

Controls how the application connects to the MQTT broker and processes incoming drone telemetry data streams.

* `Host` - The network address (IP address or domain name) of the MQTT broker.
* `Port` - The port number of the MQTT broker (1-65535).
* `Username` - MQTT broker username.
* `Password` - MQTT broker password.
* `HeartbeatTopic` - The MQTT subscription topic used to listen for drone heartbeat signals (default: `dronetag/heartbeat`).
* `OdidTopic` - The MQTT subscription topic used to receive aircraft information (default: `dronetag/odid`).
* `LogReceivedMessages` - Set to `true` to enable verbose recording of all inbound ODID messages for diagnostics. Keep `false` during normal production use to save disk space.
* `IsBatchedData` - Set to `true` if ODID messages contain batched arrays of aircraft data.
* `IsCompressedData` - Set to `true` if ODID payloads are gzip-compressed.
* `ClientSourceLogFilePath`
  * Leave blank to process ODID messages from the live MQTT endpoint configured by `Host` and `Port`.
  * Set to an existing file path to stream and process ODID messages from that file (compatible with logs produced by the client when `LogReceivedMessages` is set to `true`).

### ApplicationSettings

* `LoggingLevel` - Sets the minimum severity threshold for logging. Values include `Information`, `Warning`, `Error`, or `Debug`.
* `MaxConnections` - Sets the application connection limit (default: `10`).

## Local MQTT broker

The local broker service reads its configuration from the `MqttBroker` section in `SmasKunovice.BrokerService/appsettings.json`.

* `Username` - MQTT broker username.
* `Password` - MQTT broker password.
* `PlaintextPort` - Local MQTT port used when plaintext connections are enabled (default: `1883`).
* `TlsPort` - MQTT TLS port (default: `8883`).
* `UseTls` - Enables TLS for the broker. When enabled, the broker requires a matching server certificate with a private key.
* `AllowPlaintextWithTls` - Allows plaintext connections on `PlaintextPort` while TLS is enabled.
* `CertificateSubject` - Optional certificate subject name used to find the server certificate.
* `CertificateThumbprint` - Optional certificate thumbprint used to find the server certificate.
* `CertificateStoreName` - Certificate store name (default: `My`).
* `CertificateStoreLocation` - Certificate store location (default: `LocalMachine`).
