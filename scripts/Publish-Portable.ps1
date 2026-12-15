param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot '..\dist'),
    [string]$Version
)

$ErrorActionPreference = 'Stop'
if ($Version -and $Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$') {
    throw "Version '$Version' must look like 1.2.3 or 1.2.3-rc.1."
}
$versionArguments = @(if ($Version) { "-p:Version=$Version" })
$projectDirectory = Split-Path -Parent $PSScriptRoot
$projectFile = Join-Path $projectDirectory 'BBPet.csproj'
$destination = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$packageName = 'BBPet-win-x64'
$zipName = "$packageName.zip"
$staging = Join-Path $destination ('.bbpet-build-' + [Guid]::NewGuid().ToString('N'))
$publishPath = Join-Path $staging $packageName
New-Item -ItemType Directory -Path $staging | Out-Null

# The CLI resolves global.json from the working directory.
Push-Location -LiteralPath $projectDirectory
try {
    dotnet restore $projectFile --locked-mode
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore failed ($LASTEXITCODE)." }

    dotnet publish $projectFile --configuration Release --no-restore -p:PublishProfile=Portable --output $publishPath @versionArguments
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)." }

    $zip = Join-Path $staging $zipName
    [IO.Compression.ZipFile]::CreateFromDirectory(
        $publishPath, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $checksum = "$zip.sha256"
    [IO.File]::WriteAllText($checksum, "$hash  $zipName`n")

    [IO.File]::Move($zip, (Join-Path $destination $zipName), $true)
    [IO.File]::Move($checksum, (Join-Path $destination "$zipName.sha256"), $true)
}
finally {
    Pop-Location
    $resolved = (Resolve-Path -LiteralPath $staging).Path
    if ($resolved -eq $staging -and (Split-Path -Parent $resolved) -eq $destination) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
