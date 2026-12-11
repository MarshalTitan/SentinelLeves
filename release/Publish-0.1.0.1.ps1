$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.1.0.1'
$tag = "v$version"
$sourceZip = (Resolve-Path release/SentinelLeves.zip).Path
$releaseZip = Join-Path $env:RUNNER_TEMP 'SentinelLeves.zip'
$stage = Join-Path $env:RUNNER_TEMP 'leves-package'
$repo = $env:GITHUB_REPOSITORY
function AssertHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Expected) {
        throw "SHA-256 mismatch for $Path"
    }
}

AssertHash $sourceZip '2e9af120d9536e7110480a6e43b65c4c5eb04b3649b82e28a458cb5338a17c66'
[IO.Compression.ZipFile]::ExtractToDirectory($sourceZip, $stage)
AssertHash (Join-Path $stage 'assets/leves-crest.png') 'a6600962b11a1ea92fb146a1172e0e7bfc78b30f69e92909db9447520d4a437a'
AssertHash (Resolve-Path assets/leves-crest.png).Path 'a6600962b11a1ea92fb146a1172e0e7bfc78b30f69e92909db9447520d4a437a'
$manifest = Get-Content (Join-Path $stage 'SentinelLeves.json') -Raw | ConvertFrom-Json
$assembly = [Reflection.AssemblyName]::GetAssemblyName((Join-Path $stage 'SentinelLeves.dll'))
if ($assembly.Name -ne 'SentinelLeves' -or $assembly.Version.ToString() -ne $version -or
    $manifest.InternalName -ne 'SentinelLeves' -or $manifest.AssemblyVersion -ne $version -or
    $manifest.DalamudApiLevel -ne 15 -or $manifest.IconUrl -ne 'https://raw.githubusercontent.com/MarshalTitan/SentinelLeves/main/assets/leves-crest.png') {
    throw 'Leves assembly or manifest identity mismatch'
}

$packages = [ordered]@{
    'SentinelCore' = '5bcf091acf0620ab636ecda492d800e545efb99b077b44f5f660c32d6d433a3b'
    'SentinelCore.UI' = '60a583c13300c158221203a52de9ba2d9c2201016b4bb1ad164062ffe13e4812'
}
foreach ($name in $packages.Keys) {
    $leaf = "MarshalTitan.$name.0.4.1.6.nupkg"
    $package = Join-Path $env:RUNNER_TEMP $leaf
    Invoke-WebRequest "https://github.com/MarshalTitan/SentinelCore/releases/download/v0.4.1.6/$leaf" -OutFile $package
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
gh release create $tag $releaseZip --repo $repo --target $env:GITHUB_SHA --title "Sentinel Leves $version" --notes 'Adds a bundled levequest crest, compact header and sidebar, minimize/restore, and saved background opacity. Uses the same battleleve workflow as 0.1.0.0.'
$download = Join-Path $env:RUNNER_TEMP 'public-SentinelLeves.zip'
Invoke-WebRequest "https://github.com/$repo/releases/download/$tag/SentinelLeves.zip" -OutFile $download -MaximumRetryCount 5 -RetryIntervalSec 3
AssertHash $download $expectedReleaseHash
Write-Host "Published verified SentinelLeves.zip SHA-256 $expectedReleaseHash"
