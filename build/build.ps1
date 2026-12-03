# Builds a release: runs the tests, publishes the self-contained exe, then makes the MSI and a portable zip in dist\.
# Previous dist\ contents are moved to build\archive\<time>\ first (never deleted).
#
#   powershell -ExecutionPolicy Bypass -File build\build.ps1            # full build
#   powershell -ExecutionPolicy Bypass -File build\build.ps1 -SkipTests
#   powershell -ExecutionPolicy Bypass -File build\build.ps1 -AllowDirty
#   powershell -ExecutionPolicy Bypass -File build\build.ps1 -Unsigned
#
# A release is built from committed sources with the tests run, and its installer is signed with the publisher's key
# (build\signing-key.ps1; the key file is outside the repository, another place than the default with -SigningKey).
# With uncommitted changes the script stops unless -AllowDirty is given, and without the key unless -Unsigned is; a
# build made with -AllowDirty, -SkipTests or -Unsigned gets NOT-FOR-RELEASE.txt in dist\ saying why. Installed copies
# of Foretop install an update only when the release also carries the signature file (Foretop-<version>-x64.msi.sig).
# Packages are restored in locked mode (packages.release.lock.json, see Directory.Build.props) and the build starts
# from clean output folders, with the .NET SDK that global.json names.
param([switch]$SkipTests, [switch]$AllowDirty, [switch]$Unsigned, [string]$SigningKey)

$ErrorActionPreference = 'Stop'
$repo = Resolve-Path "$PSScriptRoot\.."
Set-Location $repo
$env:Path = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')

[xml]$props = Get-Content "$repo\Directory.Build.props"
# The one <Version> element, whichever property group it is in.
$version = @($props.Project.PropertyGroup | ForEach-Object { $_.Version } | Where-Object { $_ })[0]
if (-not $version) { throw 'No <Version> in Directory.Build.props.' }
$dist = "$repo\dist"
$out = "$repo\build\out"
Write-Host "Foretop $version"

function Step($name, [scriptblock]$body) {
    Write-Host "== $name"
    & $body
    if ($LASTEXITCODE -ne 0) { throw "$name failed (exit $LASTEXITCODE)" }
}

# What makes this build unfit for a release; empty for a release build.
$notRelease = @()
$commit = (git -C $repo rev-parse --short HEAD 2>$null)
if ($LASTEXITCODE -ne 0) { throw 'This is not a git checkout: the build cannot tell which sources it is made from.' }
$changed = @(git -C $repo status --porcelain)
if ($changed.Count -gt 0) {
    if (-not $AllowDirty) {
        $changed | Select-Object -First 20 | ForEach-Object { Write-Host "   $_" }
        throw "There are $($changed.Count) uncommitted changes. Commit them first, or pass -AllowDirty for a trial build."
    }
    $notRelease += "built from commit $commit with $($changed.Count) uncommitted changes"
}
if ($SkipTests) { $notRelease += 'the tests were not run' }

# The publisher's key, before anything is built: the installer is signed with it, and the Foretop built here must carry
# its public half, or copies installed from this build would refuse the next update.
. "$PSScriptRoot\Signing.ps1"
$privateKey = $null # not $signingKey: PowerShell does not tell that from the parameter $SigningKey
$publisherKey = Get-EmbeddedPublisherKey $repo
if ($Unsigned) {
    $notRelease += 'the installer is not signed (installed copies of Foretop do not install it as an update)'
}
else {
    $keyPath = Get-SigningKeyPath $SigningKey
    if (-not $publisherKey) {
        throw 'The source carries no publisher key (UpdateSignature.PublisherKey is empty). Make the key once with build\signing-key.ps1 -New and commit the change, or pass -Unsigned for a trial build.'
    }
    if (-not (Test-Path $keyPath)) {
        throw "No signing key at $keyPath. Bring it back with build\signing-key.ps1 -Import <file>, name its place with -SigningKey, or pass -Unsigned for a trial build."
    }
    $privateKey = Read-SigningKey $keyPath
    if ((Get-PublicKeyText $privateKey) -ne $publisherKey) {
        throw "The signing key at $keyPath is not the one whose public half is in the source (UpdateSignature.PublisherKey). Signing with it would make an update that no installed Foretop accepts."
    }
}
Write-Host "   commit $commit, .NET SDK $(dotnet --version)"

# Keep earlier builds: move them aside instead of deleting.
$stamp = Get-Date -Format 'yyyy-MM-dd_HHmmss'
foreach ($old in @($dist, $out)) {
    if ((Test-Path $old) -and (Get-ChildItem $old -Force | Select-Object -First 1)) {
        $target = "$repo\build\archive\$stamp\$(Split-Path $old -Leaf)"
        New-Item -ItemType Directory -Force (Split-Path $target) | Out-Null
        Move-Item $old $target
        Write-Host "   previous $(Split-Path $old -Leaf) moved to build\archive\$stamp"
    }
}
New-Item -ItemType Directory -Force $dist, "$out\publish" | Out-Null

# Nothing left from an earlier build (for one, a build with development switches shares these folders).
Step 'Clean' { dotnet clean "$repo\Foretop.slnx" -c Release --nologo -v q }
Step 'Restore (locked package versions)' {
    dotnet restore "$repo\Foretop.slnx" -p:Configuration=Release --locked-mode --nologo -v q
}

if (-not $SkipTests) {
    Step 'Tests' { dotnet test "$repo\tests\Foretop.Tests" -c Release --no-restore --nologo -v q }
    Step 'App tests' { dotnet test "$repo\tests\Foretop.App.Tests" -c Release --no-restore --nologo -v q }
}

Step 'Publish (self-contained, single file)' {
    dotnet publish "$repo\src\Foretop.App" -c Release -o "$out\publish" --no-restore -p:DevSwitches=false --nologo -v q
}
$built = (Get-Item "$out\publish\Foretop.exe").VersionInfo.ProductVersion
if ($built -ne $version -and -not $built.StartsWith("$version+")) {
    throw "Foretop.exe says version '$built', Directory.Build.props says '$version'."
}
# Only the exe ships; pdbs are embedded or not needed.
Get-ChildItem "$out\publish" -File | Where-Object { $_.Name -ne 'Foretop.exe' } | ForEach-Object {
    New-Item -ItemType Directory -Force "$out\symbols" | Out-Null
    Move-Item $_.FullName "$out\symbols\" -Force
}

# Licence files ship next to the exe (MSI and zip).
foreach ($f in 'LICENSE', 'NOTICE', 'THIRD-PARTY-NOTICES.txt') { Copy-Item "$repo\$f" "$out\publish\" }

Step 'MSI' {
    dotnet build "$repo\installer\Foretop.Installer.wixproj" -c Release --nologo -v q `
        -p:PublishDir="$out\publish\" -p:OutputPath="$out\msi\"
}
Copy-Item "$out\msi\Foretop-$version-x64.msi" $dist

if ($privateKey) {
    Write-Host '== Signature'
    $msi = "$dist\Foretop-$version-x64.msi"
    $signature = New-UpdateSignature $privateKey $msi
    [IO.File]::WriteAllText("$msi.sig", "$signature`n", [Text.Encoding]::ASCII)
    if (-not (Test-UpdateSignature $publisherKey $msi $signature)) {
        throw 'The signature just made does not hold against the publisher key in the source.'
    }
    Write-Host "   Foretop-$version-x64.msi.sig: upload it to the release together with the installer"
}

Write-Host '== Portable zip'
$portable = "$out\portable\Foretop"
New-Item -ItemType Directory -Force $portable | Out-Null
Copy-Item "$out\publish\Foretop.exe", "$out\publish\LICENSE", "$out\publish\NOTICE", "$out\publish\THIRD-PARTY-NOTICES.txt" $portable
@"
Foretop $version - World of Warships battle monitor

Run Foretop.exe. No installation and no .NET install needed.
Settings, cache, history and logs are stored in %LOCALAPPDATA%\Foretop.
User guide: docs/USER_GUIDE.md in the source repository.

Licence: Apache License 2.0 (LICENSE, NOTICE); third-party software: THIRD-PARTY-NOTICES.txt.
Foretop is not affiliated with or endorsed by Wargaming.
"@ | Set-Content -Encoding utf8 "$portable\README.txt"
Compress-Archive -Path $portable -DestinationPath "$dist\Foretop-$version-portable-x64.zip" -CompressionLevel Optimal

if ($notRelease.Count -gt 0) {
    "Foretop $version - trial build, not for release: $($notRelease -join '; ')." | Set-Content -Encoding utf8 "$dist\NOT-FOR-RELEASE.txt"
}

# SHA256SUMS.txt in the form `sha256sum -c` and `shasum -a 256 -c` read: lower-case hash, two spaces, file name.
Write-Host '== Result'
$files = Get-ChildItem $dist -File | Where-Object { $_.Name -ne 'SHA256SUMS.txt' } | Sort-Object Name
$sums = foreach ($f in $files) {
    $hash = (Get-FileHash $f.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    Write-Host ([string]::Format([cultureinfo]::InvariantCulture, '   {0}  {1,8:N1} MB', $f.Name, $f.Length / 1MB))
    "$hash  $($f.Name)"
}
[IO.File]::WriteAllText("$dist\SHA256SUMS.txt", ($sums -join "`n") + "`n", (New-Object Text.UTF8Encoding $false))
$sums | ForEach-Object { Write-Host "   $_" }
if ($notRelease.Count -gt 0) { Write-Warning "Trial build, not for release: $($notRelease -join '; ')." }
