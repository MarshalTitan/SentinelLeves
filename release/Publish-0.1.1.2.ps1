$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.1.1.2'
$tag = "v$version"
$sourceZip = (Resolve-Path release/SentinelLeves-0.1.1.2-input.zip).Path
$releaseZip = Join-Path $env:RUNNER_TEMP 'SentinelLeves.zip'
$stage = Join-Path $env:RUNNER_TEMP 'leves-package'
$repo = $env:GITHUB_REPOSITORY
function AssertHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Expected) {
        throw "SHA-256 mismatch for $Path"
    }
}

AssertHash $sourceZip 'bc0e93a3f6c2fa0110d0ac1e5288d4f20c06b780ae6a3333bffd60176c472f27'
[IO.Compression.ZipFile]::ExtractToDirectory($sourceZip, $stage)
New-Item -ItemType Directory -Path (Join-Path $stage 'assets') | Out-Null
Copy-Item -LiteralPath assets/leves-crest.png -Destination (Join-Path $stage 'assets/leves-crest.png')
AssertHash (Resolve-Path assets/leves-crest.png).Path 'a6600962b11a1ea92fb146a1172e0e7bfc78b30f69e92909db9447520d4a437a'
$manifest = Get-Content (Join-Path $stage 'SentinelLeves.json') -Raw | ConvertFrom-Json
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'SentinelLeves.dll'))
if ($assembly.Name -ne 'SentinelLeves' -or $assembly.Version.ToString() -ne $version -or
    $manifest.InternalName -ne 'SentinelLeves' -or $manifest.AssemblyVersion -ne $version -or
    $manifest.DalamudApiLevel -ne 15 -or $manifest.IconUrl -ne 'https://raw.githubusercontent.com/MarshalTitan/SentinelLeves/main/assets/leves-crest.png') {
    throw 'Leves assembly or manifest identity mismatch'
}

$packages = [ordered]@{
    'SentinelCore' = '8d865a89ed329c8ab49a74480b965d5cff3d7727196c919f6b42076cc98fb431'
    'SentinelCore.UI' = '35c98b494da559cf556ecbdcdad9da58e3dc1334c5fa96bfa8c9c19edda93f23'
}
foreach ($name in $packages.Keys) {
    $leaf = "MarshalTitan.$name.0.4.1.8.nupkg"
    $package = Join-Path $env:RUNNER_TEMP $leaf
    Invoke-WebRequest "https://github.com/MarshalTitan/SentinelCore/releases/download/v0.4.1.8/$leaf" -OutFile $package
    AssertHash $package $packages[$name]
    $library = [IO.Compression.ZipFile]::OpenRead($package)
    try {
        $dll = @($library.Entries | Where-Object FullName -Like "lib/*/$name.dll")
        if ($dll.Count -ne 1) { throw "Unexpected package layout for $leaf" }
        [IO.Compression.ZipFileExtensions]::ExtractToFile($dll[0], (Join-Path $stage "$name.dll"))
    } finally { $library.Dispose() }
}

[IO.Compression.ZipFile]::CreateFromDirectory($stage, $releaseZip, [IO.Compression.CompressionLevel]::Optimal, $false)
$expectedReleaseHash = (Get-FileHash -LiteralPath $releaseZip -Algorithm SHA256).Hash.ToLowerInvariant()
gh release create $tag $releaseZip --repo $repo --target $env:GITHUB_SHA --title "Sentinel Leves $version" --notes 'Recognize the Butcher Basilisk and other Necrologos ambushes after parchment interactions. Manual movement, attacks and target changes now yield control briefly and resume the same run from the current position. A missing enemy marker no longer stops a run after 25 seconds. Retain batch progress while waiting for safe recovery, allowances above the reserve, free journal slots or selected offers. Use Stop to cancel. Includes a Necrologos decision in Diagnostics. In-game verification is pending.'
$download = Join-Path $env:RUNNER_TEMP 'public-SentinelLeves.zip'
Invoke-WebRequest "https://github.com/$repo/releases/download/$tag/SentinelLeves.zip" -OutFile $download -MaximumRetryCount 5 -RetryIntervalSec 3
AssertHash $download $expectedReleaseHash
Write-Host "Published verified SentinelLeves.zip SHA-256 $expectedReleaseHash"
