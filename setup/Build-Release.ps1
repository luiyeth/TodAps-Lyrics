<#
Prueba, publica, firma (si hay certificado) y empaqueta TodAps Lyrics.

  .\setup\Build-Release.ps1
  .\setup\Build-Release.ps1 -Thumbprint HUELLA_DEL_CERTIFICADO

El certificado debe estar en el almacén personal de Windows (Cert:\CurrentUser\My).
No guardes certificados ni contraseñas en este repositorio.
#>
param(
    [string]$Thumbprint = $env:TODAPS_CERT_THUMBPRINT,
    [string]$DotNet = 'dotnet',
    [string]$InnoSetup = "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent

function Invoke-Step([string]$Name, [scriptblock]$Action) {
    Write-Host "== $Name"
    & $Action
    if ($LASTEXITCODE) { throw "$Name terminó con el código $LASTEXITCODE" }
}
function Add-Signature([string]$Path) {
    if (-not $Thumbprint) { return }
    $certificate = Get-Item "Cert:\CurrentUser\My\$Thumbprint"
    $result = Set-AuthenticodeSignature -FilePath $Path -Certificate $certificate -HashAlgorithm SHA256 -TimestampServer 'http://timestamp.digicert.com'
    if ($result.Status -ne 'Valid') { throw "Firma no válida en ${Path}: $($result.StatusMessage)" }
}

Push-Location $root
try {
    if (-not $SkipTests) { Invoke-Step 'Pruebas' { & $DotNet test tests\Tests.csproj -c Release --nologo } }
    Invoke-Step 'Publicar' { & $DotNet publish TodapsMusic.csproj -c Release -r win-x64 -o dist --nologo }
    Add-Signature "$root\dist\TodapsLyrics.exe"
    if (-not (Test-Path "$root\setup\MicrosoftEdgeWebview2Setup.exe")) { & "$root\setup\Prepare-WebView2.ps1" }
    Invoke-Step 'Instalador' { & $InnoSetup /Qp setup\Todaps.iss }
    $version = (Get-Item "$root\dist\TodapsLyrics.exe").VersionInfo.ProductVersion
    $name = "TodAps-Lyrics-$version-Windows-x64.exe"
    Add-Signature "$root\instalador\$name"
    $hash = (Get-FileHash "$root\instalador\$name" -Algorithm SHA256).Hash.ToLower()
    [IO.File]::WriteAllText("$root\instalador\TodAps-Lyrics-$version-SHA256.txt", "$hash  $name`n")
    if (-not $Thumbprint) { Write-Warning 'Sin certificado: Windows mostrará «Editor desconocido».' }
    Write-Host "Listo: instalador\$name"
} finally { Pop-Location }
