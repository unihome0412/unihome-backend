#requires -Version 7.0
<#
.SYNOPSIS
  Genera una clave sintética de 32 bytes para Data Protection sin imprimirla.

.DESCRIPTION
  Uso humano, NO CI. Genera 32 bytes con RandomNumberGenerator y los deja en
  Base64 únicamente en memoria. Por defecto SOLO imprime la longitud y un
  fingerprint SHA-256; no escribe el secreto en stdout, argumentos, logs,
  archivos ni Git.

  Con -CopyToClipboard, copia el valor al portapapeles de la estación del
  operador para pegarlo en Azure Portal. El script espera Enter y limpia el
  portapapeles. No configura Azure ni genera secretos productivos.

.EXAMPLE
  pwsh ./infra/runbooks/generar-data-protection-key.ps1

.EXAMPLE
  pwsh ./infra/runbooks/generar-data-protection-key.ps1 -CopyToClipboard
#>
[CmdletBinding()]
param(
    [switch]$CopyToClipboard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$bytes = [System.Security.Cryptography.RandomNumberGenerator]::GetBytes(32)
try {
    $key = [Convert]::ToBase64String($bytes)
    $decoded = [Convert]::FromBase64String($key)
    if ($decoded.Length -ne 32) {
        throw 'La clave generada no tiene 32 bytes.'
    }

    $hash = [System.Security.Cryptography.SHA256]::HashData($decoded)
    $fingerprint = [Convert]::ToHexString($hash).ToLowerInvariant().Substring(0, 16)
    $previewLength = $key.Length

    Write-Host "Data Protection: 32 bytes Base64 generados en memoria."
    Write-Host "Longitud Base64: $previewLength caracteres."
    Write-Host "Fingerprint SHA-256 (primeros 16 hex): $fingerprint"
    Write-Host "El secreto NO se imprime, NO se escribe en archivos y NO va a Git/CI."

    if ($CopyToClipboard) {
        Set-Clipboard -Value $key
        Write-Warning 'El valor está en el portapapeles. Pégalo en Azure Portal y pulsa Enter para limpiarlo.'
        [void](Read-Host 'Pega el secreto en Azure Portal y pulsa Enter para limpiar el portapapeles')
        Set-Clipboard -Value $null
        Write-Host 'Portapapeles limpiado.'
    }
    else {
        Write-Host 'Ejecuta con -CopyToClipboard solo en una estación controlada para pegarlo en Azure Portal.'
    }
}
finally {
    [Array]::Clear($bytes, 0, $bytes.Length)
    $key = $null
    $decoded = $null
}
