$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.1.1.4'
$tag = "v$version"
$sourceZip = (Resolve-Path release/SentinelLeves-0.1.1.4-input.zip).Path
$releaseZip = Join-Path $env:RUNNER_TEMP 'SentinelLeves.zip'
$stage = Join-Path $env:RUNNER_TEMP 'leves-package'
$repo = $env:GITHUB_REPOSITORY
function AssertHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Expected) {
        throw "SHA-256 mismatch for $Path"
    }
}

AssertHash $sourceZip '809685b821a12f33e56c71196a92b0e5501d3e4731b0ccb5e5edeae480ee35b9'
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
    'SentinelCore' = 'a4735c10b2418c97740266ebc77e62e2e40ba01d068721278523a5e5c4b04548'
    'SentinelCore.UI' = '9fb097db5cfb4798997a01796ca6fa11e1374a644c31bfb79a9fbb53ef8b48d5'
}
foreach ($name in $packages.Keys) {
    $leaf = "MarshalTitan.$name.0.5.1.1.nupkg"
    $package = Join-Path $env:RUNNER_TEMP $leaf
    Invoke-WebRequest "https://github.com/MarshalTitan/SentinelCore/releases/download/v0.5.1.1/$leaf" -OutFile $package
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
gh release create $tag $releaseZip --repo $repo --target $env:GITHUB_SHA --title "Sentinel Leves $version" --notes 'Modern 3 / Obsidian brings an emerald and graphite window, adjustable text size, and a new status display. Choose the theme under Settings. Modern 2 remains available. Retains the existing battleleve, self-defense, and movement behavior.'
$download = Join-Path $env:RUNNER_TEMP 'public-SentinelLeves.zip'
Invoke-WebRequest "https://github.com/$repo/releases/download/$tag/SentinelLeves.zip" -OutFile $download -MaximumRetryCount 5 -RetryIntervalSec 3
AssertHash $download $expectedReleaseHash
Write-Host "Published verified SentinelLeves.zip SHA-256 $expectedReleaseHash"
