$ErrorActionPreference = 'Stop'
$destination = Join-Path $PSScriptRoot 'MicrosoftEdgeWebview2Setup.exe'
$temp = Join-Path $PSScriptRoot ("webview2-" + [guid]::NewGuid().ToString() + ".exe")
try {
    Invoke-WebRequest -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $temp -UseBasicParsing
    $signature = Get-AuthenticodeSignature -LiteralPath $temp
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
        throw 'No se pudo verificar la firma de Microsoft. Se canceló la preparación.'
    }
    Move-Item -LiteralPath $temp -Destination $destination -Force
} finally {
    if (Test-Path -LiteralPath $temp) { Remove-Item -LiteralPath $temp }
}
