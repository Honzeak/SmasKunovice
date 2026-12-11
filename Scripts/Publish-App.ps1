<#
.SYNOPSIS
    Publishes the .NET broker and client apps, compiles the Inno Setup installer 
    with a dynamic endpoint.
.EXAMPLE
    .\Publish-App.ps1 1.2.3
    .\Publish-App.ps1 1.2.3 -Remote
#>
[CmdletBinding()]
param(
    [Parameter(Position=0, Mandatory=$true)]
    [string]$Version,
    [switch]$Remote
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

if ($Version -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$') {
    throw "Invalid version '$Version'. Use semantic version format, for example 1.2.3."
}

$repositoryRoot = (Resolve-Path "$PSScriptRoot\..").Path
Push-Location $repositoryRoot

try {
    if ($Remote) {
        Write-Host "[INFO] -Remote flag detected. Using remote endpoint." -ForegroundColor Cyan
        $InstallerSuffix = "remote"
        $TargetEndpoint = $env:SMAS_REMOTE_ENDPOINT
        $TargetPort = 8883
        if (-not $TargetEndpoint) {
            throw "Environment variable 'SMAS_REMOTE_ENDPOINT' is not set. Please set it to the remote broker host."
        }
        $TargetEndpoint = $TargetEndpoint.Trim().TrimEnd('/')
        $remoteUri = $null
        if ([Uri]::TryCreate($TargetEndpoint, [UriKind]::Absolute, [ref]$remoteUri) -and
            -not [string]::IsNullOrEmpty($remoteUri.Host)) {
            $TargetEndpoint = $remoteUri.Host
            if ($remoteUri.IsDefaultPort) {
                $TargetPort = 8883
            } else {
                $TargetPort = $remoteUri.Port
            }
        }
        $DeployBroker = "false"
    } else {
        Write-Host "[INFO] Using localhost as app endpoint." -ForegroundColor Green
        $InstallerSuffix = "local"
        $TargetEndpoint = "localhost"
        $TargetPort = 1883
        $DeployBroker = "true"
    }

    Write-Host "[INFO] Publishing .NET applications (Release configuration)..." -ForegroundColor Yellow

    $publishRoot = Join-Path $repositoryRoot "publish"
    if (Test-Path $publishRoot) {
        Remove-Item -LiteralPath $publishRoot -Recurse -Force
    }

    if ($DeployBroker -eq "true") {
        dotnet publish ".\SmasKunovice.BrokerService\" -c Release -r win-x64 --self-contained -o ".\publish\broker" "-p:Version=$Version"
        if ($LASTEXITCODE -ne 0) { throw "Broker service publish failed." }
    }

    dotnet publish ".\SmasKunovice.Avalonia\" -c Release -r win-x64 --self-contained -o ".\publish\app" "-p:Version=$Version"
    if ($LASTEXITCODE -ne 0) { throw "Client app publish failed." }

    $configPath = Join-Path $publishRoot "app\appsettings.json"
    if (Test-Path $configPath) {
        Write-Host "[INFO] Updating endpoint in $configPath..." -ForegroundColor Yellow

        $configJson = Get-Content -Raw -Path $configPath | ConvertFrom-Json

        if (-not $configJson.ClientAdapterOptions) {
            throw "ClientAdapterOptions section not found in appsettings.json."
        }

        $configJson.ClientAdapterOptions | Add-Member -Force -MemberType NoteProperty -Name "Host" -Value $TargetEndpoint
        $configJson.ClientAdapterOptions | Add-Member -Force -MemberType NoteProperty -Name "Port" -Value $TargetPort

        $json = $configJson | ConvertTo-Json -Depth 10
        $utf8WithoutBom = New-Object System.Text.UTF8Encoding($false)
        [System.IO.File]::WriteAllText($configPath, $json, $utf8WithoutBom)
    } else {
        throw "appsettings.json was not found in the published client directory."
    }

    Write-Host "[INFO] Compiling Inno Setup installer..." -ForegroundColor Yellow
    $isccPath = "${env:ProgramFiles(x86)}\Inno Setup 7\ISCC.exe"
    if (-not (Test-Path $isccPath)) {
        $isccPath = "${env:ProgramFiles}\Inno Setup 7\ISCC.exe"
    }
    if (-not (Test-Path $isccPath)) {
        throw "Inno Setup Compiler (ISCC.exe) not found. Please verify Inno Setup 7 is installed."
    }

    & $isccPath "setup.iss" "/DAppVersion=$Version" "/DDeployBroker=$DeployBroker" "/DInstallerSuffix=$InstallerSuffix"
    if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed." }

    Write-Host "[SUCCESS] Installer compiled successfully!" -ForegroundColor Green
}
finally {
    Pop-Location
}