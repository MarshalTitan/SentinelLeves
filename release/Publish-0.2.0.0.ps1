param([switch]$Publish)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$version = '0.2.0.0'
$previous = '0.1.1.8'
$core = '0.8.1.1'
$packages = [ordered]@{
    'SentinelCore' = '147a6d52b2d16c6623c6b22eb6ffd12d73ebca1bad8d72030574bd7849d90728'
    'SentinelCore.UI' = 'a84004dbc12ef71773274fa9d9ae271275358f25901bfd666e7cc81d868c6d03'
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
    $notes = 'Explore the worldwide levequest catalog, build queues and check coverage before running. Includes additional battle objectives, trade orders, gathering assistance and Hub controls. Some steps still need manual input. Test under supervision.'
    gh release create "v$version" $zip --repo $repo --target $env:GITHUB_SHA --title "Sentinel Leves $version" --notes $notes
    $download = Join-Path $env:RUNNER_TEMP 'public-SentinelLeves.zip'
    Invoke-WebRequest "https://github.com/$repo/releases/download/v$version/SentinelLeves.zip" -OutFile $download -MaximumRetryCount 5 -RetryIntervalSec 3
    Assert-LevesHash $download $digest
    Write-Host "Published verified SentinelLeves.zip SHA-256 $digest"
    return
}

$stage = Join-Path $env:RUNNER_TEMP 'leves-package'
$baseline = Join-Path $env:RUNNER_TEMP 'leves-base.zip'
Invoke-WebRequest "https://github.com/$repo/releases/download/v$previous/SentinelLeves.zip" -OutFile $baseline -MaximumRetryCount 3
Assert-LevesHash $baseline '05d883303d2ec6f6f06cb536c12ef145f3ced58f4355c2f843f4b922a9653023'
[IO.Compression.ZipFile]::ExtractToDirectory($baseline,$stage)
$expected = @('SentinelLeves.dll','SentinelLeves.json','SentinelLeves.deps.json','SentinelCore.dll','SentinelCore.UI.dll','THIRD-PARTY-NOTICES.txt','assets/leves-crest.png')
$files = @(Get-ChildItem -LiteralPath $stage -Recurse -Force -File | ForEach-Object { [IO.Path]::GetRelativePath($stage,$_.FullName).Replace('\','/') })
if (Compare-Object $expected $files -CaseSensitive) { throw 'Unexpected Leves package files' }
Assert-LevesHash (Join-Path $stage 'assets/leves-crest.png') '200c66b02c7b5869cdf934abb58e99204c7171b016ca9f364858989cb86ee074'
$plugin = Join-Path $stage 'SentinelLeves.dll'
Assert-LevesHash $plugin 'f0aad109c66783de33642dce542f1bbd732abd308b0c983633fd0648223e8d6b'
$inputs = Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'inputs.json') | ConvertFrom-Json -AsHashtable
foreach ($name in 'SentinelLeves.dll','SentinelLeves.World.dll') {
    $file = Join-Path $stage $name
    $bytes = [Convert]::FromBase64String([IO.File]::ReadAllText((Join-Path $PSScriptRoot "$name.b64")))
    [IO.File]::WriteAllBytes($file,$bytes)
    Assert-LevesHash $file $inputs[$name]
}
$manifestFile = Join-Path $stage 'SentinelLeves.json'
$manifest = Get-Content -LiteralPath $manifestFile -Raw | ConvertFrom-Json
if ($manifest.Author -cne 'MTitan' -or $manifest.InternalName -cne 'SentinelLeves' -or
    $manifest.AssemblyVersion -ne $previous -or $manifest.DalamudApiLevel -ne 15) { throw 'Unexpected manifest' }
$manifest.AssemblyVersion = $version
$manifest.Punchline = 'Browse worldwide levequests and run supported objectives.'
$manifest.Description = 'Plan and track levequests, check route coverage and queue supported deliveries, gathering and battle objectives. Review partial routes before spending allowances.'
if ($manifest.TestingAssemblyVersion) { $manifest.TestingAssemblyVersion = $version }
$manifest | ConvertTo-Json -Depth 32 | Set-Content -LiteralPath $manifestFile -Encoding utf8NoBOM

$depsFile = Join-Path $stage 'SentinelLeves.deps.json'
$deps = [IO.File]::ReadAllText($depsFile).Replace("SentinelLeves/$previous","SentinelLeves/$version").Replace('0.8.0.1',$core) | ConvertFrom-Json -AsHashtable
$notesFile = Join-Path $stage 'THIRD-PARTY-NOTICES.txt'
[IO.File]::WriteAllText($notesFile,[IO.File]::ReadAllText($notesFile).Replace('0.8.0.1',$core))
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
$tfm = $deps.runtimeTarget.name
$runtime = $deps.targets[$tfm]["SentinelLeves/$version"].runtime
if ($null -eq $runtime['SentinelLeves.dll']) { throw 'Missing Leves runtime' }
$runtime['SentinelLeves.World.dll'] = @{}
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

