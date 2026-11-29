param (
    [ValidatePattern('^[\w.-]+$')][string]$modName = 'DrakiaXYZ-QuestTracker',
    [ValidatePattern('^[\w.-]+$')][string]$modVersion = '1.7.0',
    [Parameter(Mandatory)][string]$bundlePath
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$bundle = (Resolve-Path -LiteralPath $bundlePath).Path
$dll = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "bin/Package/net10.0/$modName.dll")).Path
$license = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot 'LICENSE.txt')).Path

$target = (New-Item -ItemType Directory -Force -Path (Join-Path $PSScriptRoot 'Package')).FullName
$destination = Join-Path $target "$modName-$modVersion.zip"
$temporary = Join-Path $target ([IO.Path]::GetRandomFileName())
$prefix = "BepInEx/plugins/$modName"
try {
    $archive = [IO.Compression.ZipFile]::Open($temporary, 'Create')
    try {
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $dll, "$prefix/$modName.dll")
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $bundle, "$prefix/questtrackerui.bundle")
        [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $license, "$prefix/LICENSE.txt")
    } finally {
        $archive.Dispose()
    }
    Move-Item -LiteralPath $temporary -Destination $destination -Force
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
Write-Output $destination
