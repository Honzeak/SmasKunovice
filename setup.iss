#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#ifndef DeployBroker
  #define DeployBroker "true"
#endif

#ifndef InstallerSuffix
  #define InstallerSuffix "local"
#endif

[Setup]
AppName=SMASKunovice
AppVersion={#AppVersion}
DefaultDirName={autopf}\SmasKunovice
DefaultGroupName=SMASKunovice
OutputDir=.\output
OutputBaseFilename=SMASKunovice_v{#AppVersion}_{#InstallerSuffix}
Compression=lzma
SolidCompression=yes
PrivilegesRequired=admin

[Files]
Source: "publish\app\*"; DestDir: "{app}\ClientApp"; Flags: ignoreversion recursesubdirs createallsubdirs

#if DeployBroker == "true"
Source: "publish\broker\*"; DestDir: "{app}\MqttBroker"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif

[Icons]
Name: "{autodesktop}\SMAS Kunovice"; Filename: "{app}\ClientApp\SmasKunovice.Avalonia.exe"; WorkingDir: "{app}\ClientApp"

[Run]
#if DeployBroker == "true"
Filename: "sc.exe"; Parameters: "create LocalMqttBrokerService binPath= ""{app}\MqttBroker\SmasKunovice.BrokerService.exe"" start= auto"; Flags: runhidden; Check: not BrokerServiceExists
Filename: "sc.exe"; Parameters: "config LocalMqttBrokerService binPath= ""{app}\MqttBroker\SmasKunovice.BrokerService.exe"" start= auto"; Flags: runhidden; Check: BrokerServiceExists
Filename: "sc.exe"; Parameters: "description LocalMqttBrokerService ""Embedded local MQTT broker service for application telemetry."""; Flags: runhidden
#endif

Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command ""$f='{app}\ClientApp\appsettings.User.json'; $s=[System.IO.File]::ReadAllText($f,[System.Text.Encoding]::UTF8).Replace('__MQTT_USER__','{code:GetMqttUser}').Replace('__MQTT_PASS__','{code:GetMqttPass}'); [System.IO.File]::WriteAllText($f,$s,[System.Text.UTF8Encoding]::new($false))"""; \
  Flags: runhidden

#if DeployBroker == "true"
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -NonInteractive -ExecutionPolicy Bypass -Command ""$f='{app}\MqttBroker\appsettings.json'; $s=[System.IO.File]::ReadAllText($f,[System.Text.Encoding]::UTF8).Replace('__MQTT_USER__','{code:GetMqttUser}').Replace('__MQTT_PASS__','{code:GetMqttPass}'); [System.IO.File]::WriteAllText($f,$s,[System.Text.UTF8Encoding]::new($false))"""; \
  Flags: runhidden

Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""Local MQTT Broker TLS (Port 8883)"" dir=in action=allow protocol=TCP localport=8883"; Flags: runhidden
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""Local MQTT Broker (Port 1883)"" dir=in action=allow protocol=TCP localport=1883 remoteip=LocalSubnet"; Flags: runhidden
Filename: "net.exe"; Parameters: "start LocalMqttBrokerService"; Flags: runhidden
#endif

[UninstallRun]
#if DeployBroker == "true"
Filename: "net.exe"; Parameters: "stop LocalMqttBrokerService"; Flags: runhidden; RunOnceId: "StopBrokerService"
Filename: "sc.exe"; Parameters: "delete LocalMqttBrokerService"; Flags: runhidden; RunOnceId: "DeleteBrokerService"
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Local MQTT Broker (Port 1883)"""; Flags: runhidden; RunOnceId: "RemoveFirewallRule1883"
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Local MQTT Broker TLS (Port 8883)"""; Flags: runhidden; RunOnceId: "RemoveFirewallRule8883"
#endif

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
var
  CredentialsPage: TInputQueryWizardPage;

function BrokerServiceExists: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\LocalMqttBrokerService');
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  ResultCode: Integer;
begin
  Result := '';
#if DeployBroker == "true"
  if BrokerServiceExists then
    if not Exec(
      ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -Command "$ErrorActionPreference=''Stop''; $service=Get-Service -Name ''LocalMqttBrokerService''; if ($service.Status -ne ''Stopped'') { Stop-Service -Name ''LocalMqttBrokerService'' -Force; $service.WaitForStatus(''Stopped'', [TimeSpan]::FromSeconds(30)) }"',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
      Result := 'Could not stop LocalMqttBrokerService. Stop it manually and retry installation.';
#endif
end;

function EscapePsSingleQuoted(const Value: string): string;
begin
  Result := Value;
  StringChangeEx(Result, '''', '''''', True);
end;

function GetMqttUser(Param: string): string;
begin
  Result := EscapePsSingleQuoted(Trim(CredentialsPage.Values[0]));
end;

function GetMqttPass(Param: string): string;
begin
  Result := EscapePsSingleQuoted(CredentialsPage.Values[1]);
end;

procedure InitializeWizard();
begin
  CredentialsPage := CreateInputQueryPage(wpSelectDir,
    'MQTT Broker Authentication', 'Configure security credentials',
    'Enter the username and password for the MQTT broker.');

  CredentialsPage.Add('Username:', False);
  CredentialsPage.Add('Password:', True);
  CredentialsPage.Values[0] := '';
  CredentialsPage.Values[1] := '';
end;
