#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif

#ifndef DeployBroker
  #define DeployBroker "true"
#endif

[Setup]
AppName=SMASKunovice
AppVersion={#AppVersion}
DefaultDirName={autopf}\SmasKunovice
DefaultGroupName=SMASKunovice
OutputDir=.\output
OutputBaseFilename=SMASKunovice_v{#AppVersion}
Compression=lzma
SolidCompression=yes
PrivilegesRequired=admin

[Files]
Source: "publish\app\*"; DestDir: "{app}\ClientApp"; Flags: ignoreversion recursesubdirs createallsubdirs; AfterInstall: ReplaceClientPlaceholders

#if DeployBroker == "true"
Source: "publish\broker\*"; DestDir: "{app}\MqttBroker"; Flags: ignoreversion recursesubdirs createallsubdirs; AfterInstall: ReplaceBrokerPlaceholders
#endif

[Icons]
Name: "{autodesktop}\SMAS Kunovice"; Filename: "{app}\ClientApp\SmasKunovice.Avalonia.exe"; WorkingDir: "{app}\ClientApp"

[Run]
#if DeployBroker == "true"
Filename: "sc.exe"; Parameters: "create LocalMqttBrokerService binPath= ""{app}\MqttBroker\SmasKunovice.BrokerService.exe"" start= auto"; Flags: runhidden; Check: not BrokerServiceWasInstalled
Filename: "sc.exe"; Parameters: "config LocalMqttBrokerService binPath= ""{app}\MqttBroker\SmasKunovice.BrokerService.exe"" start= auto"; Flags: runhidden; Check: BrokerServiceWasInstalled
Filename: "sc.exe"; Parameters: "description LocalMqttBrokerService ""Embedded local MQTT broker service for application telemetry."""; Flags: runhidden
Filename: "net.exe"; Parameters: "start LocalMqttBrokerService"; Flags: runhidden
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""Local MQTT Broker TLS (Port 8883)"" dir=in action=allow protocol=TCP localport=8883"; Flags: runhidden
Filename: "netsh.exe"; Parameters: "advfirewall firewall add rule name=""Local MQTT Broker (Port 1883)"" dir=in action=allow protocol=TCP localport=1883 remoteip=LocalSubnet"; Flags: runhidden
#endif

[UninstallRun]
#if DeployBroker == "true"
Filename: "net.exe"; Parameters: "stop LocalMqttBrokerService"; Flags: runhidden; RunOnceId: "StopBrokerService"
Filename: "sc.exe"; Parameters: "delete LocalMqttBrokerService"; Flags: runhidden; RunOnceId: "DeleteBrokerService"
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Local MQTT Broker (Port 1883)"""; Flags: runhidden; RunOnceId: "RemoveFirewallRule8881"
Filename: "netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Local MQTT Broker TLS (Port 8883)"""; Flags: runhidden; RunOnceId: "RemoveFirewallRule8883"
#endif

[UninstallDelete]
Type: filesandordirs; Name: "{app}"

[Code]
var
  CredentialsPage: TInputQueryWizardPage;
  ExistingBrokerService: Boolean;

function BrokerServiceExists: Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\LocalMqttBrokerService');
end;

function BrokerServiceWasInstalled: Boolean;
begin
  Result := ExistingBrokerService;
end;

function InitializeSetup(): Boolean;
begin
  ExistingBrokerService := BrokerServiceExists;
  Result := True;
end;

function PrepareToInstall(var NeedsRestart: Boolean): string;
var
  ResultCode: Integer;
begin
  Result := '';
#if DeployBroker == "true"
  if ExistingBrokerService then
    if not Exec(
      ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
      '-NoProfile -NonInteractive -Command "$ErrorActionPreference=''Stop''; $service=Get-Service -Name ''LocalMqttBrokerService''; if ($service.Status -ne ''Stopped'') { Stop-Service -Name ''LocalMqttBrokerService'' -Force; $service.WaitForStatus(''Stopped'', [TimeSpan]::FromSeconds(30)) }"',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
      Result := 'Could not stop LocalMqttBrokerService. Stop it manually and retry installation.';
#endif
end;

function EscapeJsonString(const Value: string): string;
begin
  Result := Value;
  Result := StringChangeEx(Result, '\', '\\', True);
  Result := StringChangeEx(Result, '"', '\"', True);
  Result := StringChangeEx(Result, #13#10, '\r\n', True);
  Result := StringChangeEx(Result, #13, '\r', True);
  Result := StringChangeEx(Result, #10, '\n', True);
  Result := StringChangeEx(Result, #9, '\t', True);
  Result := StringChangeEx(Result, #8, '\b', True);
  Result := StringChangeEx(Result, #12, '\f', True);
end;

procedure ReplaceCredentialsInFile(const TargetFile: string);
var
  Content: string;
begin
  if not FileExists(TargetFile) then
    Exit;

  if LoadStringFromFile(TargetFile, Content) then
  begin
    StringChangeEx(Content, '__MQTT_USER__', EscapeJsonString(Trim(CredentialsPage.Values[0])), True);
    StringChangeEx(Content, '__MQTT_PASS__', EscapeJsonString(CredentialsPage.Values[1]), True);
    SaveStringToFile(TargetFile, Content, False);
  end;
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

procedure ReplaceBrokerPlaceholders;
begin
  if CompareText(CurrentFileName, ExpandConstant('{app}\MqttBroker\appsettings.json')) = 0 then
    ReplaceCredentialsInFile(CurrentFileName);
end;

procedure ReplaceClientPlaceholders;
begin
  if CompareText(CurrentFileName, ExpandConstant('{app}\ClientApp\appsettings.User.json')) = 0 then
    ReplaceCredentialsInFile(CurrentFileName);
end;