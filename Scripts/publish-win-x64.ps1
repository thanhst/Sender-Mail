param(
    [switch]$SelfContained = $true,
    [string]$OutputDir = "publish/win-x64"
)

$ErrorActionPreference = "Stop"

Write-Host "Publishing Email Automation Studio (Release, win-x64, SelfContained=$SelfContained)..."
dotnet publish "src/EmailAutomationStudio.Desktop/EmailAutomationStudio.Desktop.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained:$SelfContained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -o $OutputDir

$zipPath = "publish/EmailAutomationStudio-win-x64-portable.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Compress-Archive -Path "$OutputDir/*" -DestinationPath $zipPath
Write-Host "Portable package created at: $zipPath"
