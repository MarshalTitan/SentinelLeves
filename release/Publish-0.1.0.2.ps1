$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.1.0.2'
$tag = "v$version"
$sourceZip = (Resolve-Path release/SentinelLeves-0.1.0.2-input.zip).Path
$releaseZip = Join-Path $env:RUNNER_TEMP 'SentinelLeves.zip'
$stage = Join-Path $env:RUNNER_TEMP 'leves-package'
$repo = $env:GITHUB_REPOSITORY
function AssertHash([string]$Path, [string]$Expected) {
    if ((Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() -cne $Expected) {
        throw "SHA-256 mismatch for $Path"
    }
}

AssertHash $sourceZip '92a260f715b931a055d6cc41832e176e8e43ef31326c4fedff2dab6e66bc75bb'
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
    'SentinelCore' = '61d596a2a3e97a352cbcdc0986b65db474822f97d383bbbd2f30c9edb2c34201'
    'SentinelCore.UI' = 'd02b31ade87f0e512e6614dd9ddd18cdec936fa5a224155345534fef57a34cf2'
}
foreach ($name in $packages.Keys) {
    $leaf = "MarshalTitan.$name.0.4.1.7.nupkg"
    $package = Join-Path $env:RUNNER_TEMP $leaf
    Invoke-WebRequest "https://github.com/MarshalTitan/SentinelCore/releases/download/v0.4.1.7/$leaf" -OutFile $package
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
gh release create $tag $releaseZip --repo $repo --target $env:GITHUB_SHA --title "Sentinel Leves $version" --notes 'The main window now fades controls and dropdowns at half the background rate, down to 20% background and 60% control opacity.'
$download = Join-Path $env:RUNNER_TEMP 'public-SentinelLeves.zip'
Invoke-WebRequest "https://github.com/$repo/releases/download/$tag/SentinelLeves.zip" -OutFile $download -MaximumRetryCount 5 -RetryIntervalSec 3
AssertHash $download $expectedReleaseHash
Write-Host "Published verified SentinelLeves.zip SHA-256 $expectedReleaseHash"
