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
$staging = $null

try {
    $staging = Join-Path $root ('.dependencies\prepare-fetchly-' + [guid]::NewGuid().ToString('N'))
    $null = New-Item -ItemType Directory -Path $staging
    if ($PSCmdlet.ParameterSetName -eq 'Source') {
        if ([IO.Path]::IsPathRooted($Project) -or ($Project -split '[\\/]') -contains '..') {
            throw 'Project must be a repository-relative path without parent traversal.'
        }
        $clone = Join-Path $staging 'source'
        $packages = Join-Path $staging 'packages'
        & git clone --quiet --no-hardlinks --no-checkout -- $SourceRepository $clone
        if ($LASTEXITCODE -ne 0) { throw 'Cloning Fetchly source failed.' }
        & git -C $clone checkout --quiet --detach $Revision
        if ($LASTEXITCODE -ne 0) { throw 'Checking out the pinned Fetchly revision failed.' }
        & dotnet pack (Join-Path $clone $Project) --configuration Release --output $packages -p:TargetFrameworks=net8.0 --nologo
        if ($LASTEXITCODE -ne 0) { throw 'Packing Fetchly failed.' }
        $PackagePath = Join-Path $packages 'Fetchly.0.1.0.nupkg'
    }
    else {
        $inputPackage = (Resolve-Path -LiteralPath $PackagePath).Path
        $PackagePath = Join-Path $staging 'candidate.nupkg'
        Copy-Item -LiteralPath $inputPackage -Destination $PackagePath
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

    $packageFolder = Join-Path $root '.dependencies\nuget'
    if ($env:NUGET_PACKAGES) {
        if (-not [IO.Path]::IsPathFullyQualified($env:NUGET_PACKAGES)) {
            throw 'NUGET_PACKAGES must be an absolute path to the package folder used for preparation and restore.'
        }
        $packageFolder = $env:NUGET_PACKAGES
    }
    $cacheDirectory = Join-Path $packageFolder 'fetchly\0.1.0'
    $cachedPackage = Join-Path $cacheDirectory 'fetchly.0.1.0.nupkg'
    $preparedHash = (Get-FileHash -LiteralPath $resolvedPackage -Algorithm SHA256).Hash
    if (Test-Path -LiteralPath $cacheDirectory) {
        $recovery = 'Set NUGET_PACKAGES to a fresh absolute package-folder path, rerun preparation, then run dotnet restore --force using that same NUGET_PACKAGES value. No existing feed package or cache has been replaced.'
        if (-not (Test-Path -LiteralPath $cachedPackage -PathType Leaf)) {
            throw "Cached Fetchly 0.1.0 is incomplete at '$cacheDirectory'; its content identity cannot be verified. $recovery"
        }
        if ((Get-FileHash -LiteralPath $cachedPackage -Algorithm SHA256).Hash -ne $preparedHash) {
            throw "Prepared Fetchly 0.1.0 differs from the cached package at '$cachedPackage'. NuGet may reuse that different cached build. $recovery"
        }
    }

    $destination = Join-Path $feed 'Fetchly.0.1.0.nupkg'
    [IO.File]::Move($resolvedPackage, $destination, $true)
    Get-FileHash -LiteralPath $destination -Algorithm SHA256
    Write-Host 'Fetchly 0.1.0 is ready in the ignored repository-local feed. No packages were published.'
}
finally {
    if ($staging) {
        Remove-Item -LiteralPath $staging -Recurse -Force
    }
}
