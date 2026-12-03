# The key Foretop's releases are signed with (see Signing.ps1 and docs\ARCHITECTURE.md, "Updates: what is trusted").
#
#   powershell -ExecutionPolicy Bypass -File build\signing-key.ps1 -New             # once: make the key, put its public half into the source
#   powershell -ExecutionPolicy Bypass -File build\signing-key.ps1 -Show            # the public key, and whether the source carries it
#   powershell -ExecutionPolicy Bypass -File build\signing-key.ps1 -Export <file>   # a copy for safekeeping: NOT encrypted
#   powershell -ExecutionPolicy Bypass -File build\signing-key.ps1 -Import <file>   # such a copy back, on a new PC or Windows user
#
# The key file is outside the repository (default: .foretop\release-signing-key.dpapi in the user's profile; another
# place with -KeyFile or the environment variable FORETOP_SIGNING_KEY) and encrypted for this Windows user only.
# Without the key no update can be signed, and installed copies refuse an update that is not signed with it: keep an
# exported copy somewhere safe and off this PC (a password manager, a USB stick in a drawer), and never in the repository.
param(
    [switch]$New,
    [switch]$Show,
    [string]$Export,
    [string]$Import,
    [string]$KeyFile
)

$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..").Path
. "$PSScriptRoot\Signing.ps1"
$path = Get-SigningKeyPath $KeyFile

function Assert-OutsideRepository([string]$File) {
    $full = [IO.Path]::GetFullPath($File)
    if ($full.StartsWith($repo + '\', [StringComparison]::OrdinalIgnoreCase)) {
        throw "$full is inside the repository. The private key must stay out of it."
    }
}

$chosen = @(@([bool]$New, [bool]$Show, [bool]$Export, [bool]$Import) | Where-Object { $_ })
if ($chosen.Count -ne 1) { throw 'Give exactly one of -New, -Show, -Export <file>, -Import <file>.' }
Assert-OutsideRepository $path

if ($New) {
    $embedded = Get-EmbeddedPublisherKey $repo
    if ($embedded) {
        throw "The source already carries a publisher key ($script:SignatureSource). Installed copies trust that key: a new one would cut them off from updates. If the private key is lost, see docs\ARCHITECTURE.md before changing it."
    }
    if (Test-Path $path) { throw "There is already a key file at $path. Use -Show to see its public key." }
    $blob = New-SigningKeyBlob
    Save-SigningKey $blob $path
    $public = Get-PublicKeyText $blob
    Set-EmbeddedPublisherKey $repo $public
    Write-Host "Signing key made: $path (encrypted for this Windows user)."
    Write-Host "Public key, now in $($script:SignatureSource): $public"
    Write-Host 'Next: commit that file, and keep a copy of the key off this PC (signing-key.ps1 -Export <file>).'
}
elseif ($Show) {
    $public = Get-PublicKeyText (Read-SigningKey $path)
    $embedded = Get-EmbeddedPublisherKey $repo
    Write-Host "Key file:   $path"
    Write-Host "Public key: $public"
    if (-not $embedded) { Write-Host 'The source carries no publisher key yet.' }
    elseif ($embedded -eq $public) { Write-Host 'The source carries this key.' }
    else { Write-Warning "The source carries another key: $embedded" }
}
elseif ($Export) {
    Assert-OutsideRepository $Export
    if (Test-Path $Export) { throw "$Export exists already. It is not overwritten." }
    $blob = Read-SigningKey $path
    [IO.File]::WriteAllText($Export, [Convert]::ToBase64String($blob) + "`n", [Text.Encoding]::ASCII)
    Write-Warning "$Export holds the private key WITHOUT encryption. Move it to a safe place off this PC and delete it here."
}
else {
    $blob = [Convert]::FromBase64String([IO.File]::ReadAllText($Import).Trim())
    Save-SigningKey $blob $path
    $public = Get-PublicKeyText $blob
    Write-Host "Signing key stored: $path (encrypted for this Windows user)."
    if ((Get-EmbeddedPublisherKey $repo) -ne $public) { Write-Warning "This is not the key the source carries (public key $public)." }
}
