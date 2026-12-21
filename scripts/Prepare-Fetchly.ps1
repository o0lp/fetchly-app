[CmdletBinding(DefaultParameterSetName = 'Package')]
param(
    [Parameter(Mandatory, ParameterSetName = 'Package')]
    [string] $PackagePath,
    [Parameter(Mandatory, ParameterSetName = 'Source')]
    [string] $SourceRepository,
    [Parameter(ParameterSetName = 'Source')]
    [ValidatePattern('^[0-9a-fA-F]{40,64}$')]
    [string] $Revision = '54fa9deb7ac6bcee745b8e180fbddc76907cb9f1',
    [Parameter(ParameterSetName = 'Source')]
    [string] $Project = 'src\Fetchly\Fetchly.csproj'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$feed = Join-Path $root '.dependencies\packages'
$null = New-Item -ItemType Directory -Force -Path $feed

if ($PSCmdlet.ParameterSetName -eq 'Source') {
    if ([IO.Path]::IsPathRooted($Project) -or ($Project -split '[\\/]') -contains '..') {
        throw 'Project must be a repository-relative path without parent traversal.'
    }
    $clone = Join-Path $root ('.dependencies\fetchly-source-' + [guid]::NewGuid().ToString('N'))
    & git clone --quiet --no-hardlinks --no-checkout -- $SourceRepository $clone
    if ($LASTEXITCODE -ne 0) { throw 'Cloning Fetchly source failed.' }
    & git -C $clone checkout --quiet --detach $Revision
    if ($LASTEXITCODE -ne 0) { throw 'Checking out the pinned Fetchly revision failed.' }
    & dotnet pack (Join-Path $clone $Project) --configuration Release --output $feed -p:TargetFrameworks=net8.0 --nologo
    if ($LASTEXITCODE -ne 0) { throw 'Packing Fetchly failed.' }
    $PackagePath = Join-Path $feed 'Fetchly.0.1.0.nupkg'
}

$resolvedPackage = (Resolve-Path -LiteralPath $PackagePath).Path
Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [IO.Compression.ZipFile]::OpenRead($resolvedPackage)
try {
    $manifestEntry = @($archive.Entries | Where-Object { $_.FullName -notmatch '/' -and $_.FullName.EndsWith('.nuspec') })
    if ($manifestEntry.Count -ne 1) { throw 'Expected one package manifest.' }
    $reader = [IO.StreamReader]::new($manifestEntry[0].Open())
    try { [xml] $manifest = $reader.ReadToEnd() }
    finally { $reader.Dispose() }
    if ($manifest.package.metadata.id -ne 'Fetchly' -or $manifest.package.metadata.version -ne '0.1.0') {
        throw 'Expected the Fetchly 0.1.0 package.'
    }
}
finally { $archive.Dispose() }

$destination = Join-Path $feed 'Fetchly.0.1.0.nupkg'
if ([IO.Path]::GetFullPath($resolvedPackage) -ne [IO.Path]::GetFullPath($destination)) {
    Copy-Item -LiteralPath $resolvedPackage -Destination $destination -Force
}
Get-FileHash -LiteralPath $destination -Algorithm SHA256
Write-Host 'Fetchly 0.1.0 is ready in the ignored repository-local feed. No packages were published.'
