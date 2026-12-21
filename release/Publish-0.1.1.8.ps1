param([switch]$Publish)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.1.1.8'
$previous = '0.1.1.7'
$core = '0.8.0.1'
$packages = [ordered]@{
    'SentinelCore' = 'bd9381718cfb9922ca1b4dc3236230e815b0c3fced46198b37392af4edb30a0b'
    'SentinelCore.UI' = '98a9f6f8b871a7c4821a344f2893cb5b3f5c68bf4a7ddd276460971d623a9804'
}

$repo = 'MarshalTitan/SentinelLeves'
$zip = Join-Path $env:RUNNER_TEMP 'SentinelLeves.zip'
$record = Join-Path $env:RUNNER_TEMP 'Leves-sha256.txt'
function Assert-LevesHash([string]$File, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $File -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Expected) {
        throw "Unexpected digest for $File"
    }
}
if ($Publish) {
    $digest = (Get-Content -Raw -LiteralPath $record).Trim()
    Assert-LevesHash $zip $digest
    $notes = 'Sentinel Leves 0.1.1.8 uses the shared SentinelCore appearance controls in Hub. Includes the verified Leves 0.1.1.7 gameplay assembly with updated version metadata. No gameplay or automation changes.'
    gh release create "v$version" $zip --repo $repo --target $env:GITHUB_SHA --title "Sentinel Leves $version" --notes $notes
    $download = Join-Path $env:RUNNER_TEMP 'public-SentinelLeves.zip'
    Invoke-WebRequest "https://github.com/$repo/releases/download/v$version/SentinelLeves.zip" -OutFile $download -MaximumRetryCount 5 -RetryIntervalSec 3
    Assert-LevesHash $download $digest
    Write-Host "Published verified SentinelLeves.zip SHA-256 $digest"
    return
}

. (Join-Path $PSScriptRoot 'Update-LevesMetadata.ps1')
$stage = Join-Path $env:RUNNER_TEMP 'leves-package'
$baseline = Join-Path $env:RUNNER_TEMP 'leves-base.zip'
Invoke-WebRequest "https://github.com/$repo/releases/download/v$previous/SentinelLeves.zip" -OutFile $baseline -MaximumRetryCount 3
Assert-LevesHash $baseline '862fed4b152f6e0594b14db1a31ce5877ec681ddb56e0321b423de4fa11953a6'
[IO.Compression.ZipFile]::ExtractToDirectory($baseline,$stage)
$expected = @('SentinelLeves.dll','SentinelLeves.json','SentinelLeves.deps.json','SentinelCore.dll','SentinelCore.UI.dll','THIRD-PARTY-NOTICES.txt','assets/leves-crest.png')
$files = @(Get-ChildItem -LiteralPath $stage -Recurse -Force -File | ForEach-Object { [IO.Path]::GetRelativePath($stage,$_.FullName).Replace('\','/') })
if (Compare-Object $expected $files -CaseSensitive) { throw 'Unexpected Leves package files' }
Assert-LevesHash (Join-Path $stage 'assets/leves-crest.png') '200c66b02c7b5869cdf934abb58e99204c7171b016ca9f364858989cb86ee074'
$plugin = Join-Path $stage 'SentinelLeves.dll'
Set-LevesVersion $plugin
Assert-LevesHash $plugin 'f0aad109c66783de33642dce542f1bbd732abd308b0c983633fd0648223e8d6b'
$manifestFile = Join-Path $stage 'SentinelLeves.json'
$manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
if ($manifest.Author -cne 'MTitan' -or $manifest.InternalName -cne 'SentinelLeves' -or
    $manifest.AssemblyVersion -ne $previous -or $manifest.DalamudApiLevel -ne 15) { throw 'Unexpected manifest' }
$manifest.AssemblyVersion = $version
if ($manifest.TestingAssemblyVersion) { $manifest.TestingAssemblyVersion = $version }
$manifest | ConvertTo-Json -Depth 32 | Set-Content -LiteralPath $manifestFile -Encoding utf8NoBOM

$depsFile = Join-Path $stage 'SentinelLeves.deps.json'
$deps = [IO.File]::ReadAllText($depsFile).Replace("SentinelLeves/$previous","SentinelLeves/$version").Replace('0.6.0.1',$core) | ConvertFrom-Json -AsHashtable
$notesFile = Join-Path $stage 'THIRD-PARTY-NOTICES.txt'
[IO.File]::WriteAllText($notesFile,[IO.File]::ReadAllText($notesFile).Replace('0.6.0.1',$core))
foreach ($name in $packages.Keys) {
    $leaf = "MarshalTitan.$name.$core.nupkg"
    $package = Join-Path $env:RUNNER_TEMP $leaf
    Invoke-WebRequest "https://github.com/MarshalTitan/SentinelCore/releases/download/v$core/$leaf" -OutFile $package -MaximumRetryCount 3
    Assert-LevesHash $package $packages[$name]
    $lib = $deps.libraries["MarshalTitan.$name/$core"]
    if ($null -eq $lib) { throw 'Missing package metadata' }
    $lib.sha512 = 'sha512-' + [Convert]::ToBase64String([Security.Cryptography.SHA512]::HashData([IO.File]::ReadAllBytes($package)))
    $archive = [IO.Compression.ZipFile]::OpenRead($package)
    $target = Join-Path $stage "$name.dll"
    try {
        $entry = @($archive.Entries | Where-Object FullName -Like "lib/*/$name.dll")
        if ($entry.Count -ne 1) { throw "Unexpected package layout for $leaf" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($entry[0], $target, $true)
    } finally { $archive.Dispose() }
    $assembly = [Reflection.AssemblyName]::GetAssemblyName($target)
    if ($assembly.Name -cne $name -or $assembly.Version.ToString() -ne '0.4.1.0' -or
        [Diagnostics.FileVersionInfo]::GetVersionInfo($target).FileVersion -ne $core) { throw "Unexpected $name version" }
}
$deps | ConvertTo-Json -Depth 32 | Set-Content -LiteralPath $depsFile -Encoding utf8NoBOM
$dev = Join-Path $env:RUNNER_TEMP 'leves-api'
$apiZip = Join-Path $env:RUNNER_TEMP 'api.zip'
Invoke-WebRequest 'https://goatcorp.github.io/dalamud-distrib/latest.zip' -OutFile $apiZip
[IO.Compression.ZipFile]::ExtractToDirectory($apiZip, $dev)
dotnet run --project (Join-Path $PSScriptRoot 'Verify.csproj') -c Release -- $stage $dev
[IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip,[IO.Compression.CompressionLevel]::Optimal,$false)
$digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText($record,$digest)
Write-Host "SentinelLeves $version $digest"
