param(
    [ValidatePattern('^\d+\.\d+\.\d+\.\d+$')]
    [string]$Version = '1.0.0.0'
)
$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'Jellyfin.Plugin.DiscordInventory\Jellyfin.Plugin.DiscordInventory.csproj'
dotnet build $project --configuration Release --nologo "-p:Version=$Version"
if ($LASTEXITCODE -ne 0) { throw 'Plugin build failed.' }
$artifacts = Join-Path $PSScriptRoot 'artifacts'
New-Item -ItemType Directory -Force -Path $artifacts | Out-Null
$assembly = Join-Path $PSScriptRoot 'Jellyfin.Plugin.DiscordInventory\bin\Release\net10.0\Jellyfin.Plugin.DiscordInventory.dll'
$zip = Join-Path $artifacts "discord-inventory_$Version.zip"
Compress-Archive -LiteralPath $assembly -DestinationPath $zip -Force
Write-Output $zip
Write-Output ('MD5: ' + (Get-FileHash -LiteralPath $zip -Algorithm MD5).Hash.ToLowerInvariant())
