# The publisher's signature of an update installer: functions shared by build.ps1 (signs) and signing-key.ps1 (makes
# and keeps the key). Dot-source this file. What is signed and how it is checked: src\Foretop.Core\Updates\UpdateSignature.cs;
# why: docs\ARCHITECTURE.md, "Updates: what is trusted".
#
# The private key never enters the repository. It is kept in a file outside it, encrypted by Windows for the user who
# made it (DPAPI): the file is of no use to anyone else, nor on another PC. Keep a copy that is (signing-key.ps1 -Export).

Add-Type -AssemblyName System.Security

$script:SigningEntropy = [Text.Encoding]::UTF8.GetBytes('Foretop.ReleaseSigning.v1')
$script:SignatureSource = 'src\Foretop.Core\Updates\UpdateSignature.cs'
$script:PublisherKeyPattern = '(public const string PublisherKey = ")([^"]*)(";)'

# Where the key file is: the given path, else the environment variable FORETOP_SIGNING_KEY, else the user's profile.
function Get-SigningKeyPath([string]$KeyFile) {
    if ($KeyFile) { return $KeyFile }
    if ($env:FORETOP_SIGNING_KEY) { return $env:FORETOP_SIGNING_KEY }
    Join-Path $env:USERPROFILE '.foretop\release-signing-key.dpapi'
}

# A new ECDSA P-256 key as Windows' private key blob: an 8-byte header, then X, Y and the secret number, 32 bytes each.
function New-SigningKeyBlob {
    $create = New-Object Security.Cryptography.CngKeyCreationParameters
    $create.ExportPolicy = [Security.Cryptography.CngExportPolicies]::AllowPlaintextExport
    # [NullString]::Value, not $null: PowerShell would pass $null as an empty name, and a key with a name (even an
    # empty one) is stored in Windows' key store. Without a name it exists in memory only.
    $key = [Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::ECDsaP256, [NullString]::Value, $create)
    try { return , $key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob) }
    finally { $key.Dispose() }
}

function Assert-SigningKeyBlob([byte[]]$Blob) {
    # 'ECS2' and a key length of 32: a P-256 private key.
    if ($Blob.Length -ne 104 -or [BitConverter]::ToUInt32($Blob, 0) -ne 0x32534345 -or [BitConverter]::ToUInt32($Blob, 4) -ne 32) {
        throw 'This is not a Foretop signing key (an ECDSA P-256 private key is expected).'
    }
}

# Writes the key file. Never over an existing one: a lost key cannot be made again.
function Save-SigningKey([byte[]]$Blob, [string]$Path) {
    Assert-SigningKeyBlob $Blob
    if (Test-Path $Path) { throw "There is already a key file at $Path. It is not overwritten." }
    $folder = Split-Path -Parent $Path
    if ($folder) { New-Item -ItemType Directory -Force $folder | Out-Null }
    $protected = [Security.Cryptography.ProtectedData]::Protect($Blob, $script:SigningEntropy, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    [IO.File]::WriteAllText($Path, [Convert]::ToBase64String($protected) + "`n", [Text.Encoding]::ASCII)
}

function Read-SigningKey([string]$Path) {
    if (-not (Test-Path $Path)) { throw "No signing key at $Path." }
    try {
        $blob = [Security.Cryptography.ProtectedData]::Unprotect([Convert]::FromBase64String([IO.File]::ReadAllText($Path).Trim()),
            $script:SigningEntropy, [Security.Cryptography.DataProtectionScope]::CurrentUser)
    }
    catch {
        throw "The signing key at $Path cannot be read by this Windows user (it was made by another user or on another PC): $($_.Exception.Message)"
    }
    Assert-SigningKeyBlob $blob
    return , $blob
}

# The public half as Foretop carries it: X and Y, 64 bytes, in base64.
function Get-PublicKeyText([byte[]]$Blob) {
    Assert-SigningKeyBlob $Blob
    [Convert]::ToBase64String($Blob, 8, 64)
}

# The bytes that are signed; the same as UpdateSignature.Message.
function Get-UpdateMessage([string]$File) {
    $sha = (Get-FileHash $File -Algorithm SHA256).Hash.ToLowerInvariant()
    , [Text.Encoding]::UTF8.GetBytes("Foretop update v1`n$(Split-Path -Leaf $File)`n$sha`n")
}

# The signature of an installer file, in base64 (r and s, 32 bytes each).
function New-UpdateSignature([byte[]]$Blob, [string]$File) {
    Assert-SigningKeyBlob $Blob
    $key = [Security.Cryptography.CngKey]::Import($Blob, [Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob)
    try {
        $ecdsa = New-Object Security.Cryptography.ECDsaCng $key
        try { [Convert]::ToBase64String($ecdsa.SignData((Get-UpdateMessage $File), [Security.Cryptography.HashAlgorithmName]::SHA256)) }
        finally { $ecdsa.Dispose() }
    }
    finally { $key.Dispose() }
}

# True when the signature is that of the public key for this file.
function Test-UpdateSignature([string]$PublicKeyText, [string]$File, [string]$SignatureText) {
    $point = [Convert]::FromBase64String($PublicKeyText)
    if ($point.Length -ne 64) { return $false }
    # 'ECS1', key length 32, then X and Y: Windows' public key blob.
    $blob = [BitConverter]::GetBytes([uint32]0x31534345) + [BitConverter]::GetBytes([uint32]32) + $point
    $key = [Security.Cryptography.CngKey]::Import([byte[]]$blob, [Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    try {
        $ecdsa = New-Object Security.Cryptography.ECDsaCng $key
        try { $ecdsa.VerifyData((Get-UpdateMessage $File), [Convert]::FromBase64String($SignatureText.Trim()), [Security.Cryptography.HashAlgorithmName]::SHA256) }
        finally { $ecdsa.Dispose() }
    }
    finally { $key.Dispose() }
}

# The publisher key in the source: what the Foretop built from this tree checks updates against. Empty when none is set.
function Get-EmbeddedPublisherKey([string]$Repo) {
    $text = [IO.File]::ReadAllText((Join-Path $Repo $script:SignatureSource))
    $found = [regex]::Match($text, $script:PublisherKeyPattern)
    if (-not $found.Success) { throw "No PublisherKey constant found in $script:SignatureSource." }
    $found.Groups[2].Value
}

# Writes the publisher key into the source; the file keeps its encoding and line ends.
function Set-EmbeddedPublisherKey([string]$Repo, [string]$PublicKeyText) {
    $path = Join-Path $Repo $script:SignatureSource
    $bytes = [IO.File]::ReadAllBytes($path)
    $bom = $bytes.Length -ge 3 -and $bytes[0] -eq 0xEF -and $bytes[1] -eq 0xBB -and $bytes[2] -eq 0xBF
    $text = [IO.File]::ReadAllText($path)
    $found = [regex]::Match($text, $script:PublisherKeyPattern)
    if (-not $found.Success) { throw "No PublisherKey constant found in $script:SignatureSource." }
    $value = $found.Groups[2]
    $text = $text.Substring(0, $value.Index) + $PublicKeyText + $text.Substring($value.Index + $value.Length)
    [IO.File]::WriteAllText($path, $text, (New-Object Text.UTF8Encoding $bom))
}
