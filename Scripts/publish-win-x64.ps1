param(
    [string]$OutputDir,
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release"
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$publishRoot = Join-Path $repoRoot "publish"
$installerPublishDir = Join-Path $publishRoot "installer\win-x64"
$desktopProject = Join-Path $repoRoot "src\EmailAutomationStudio.Desktop\EmailAutomationStudio.Desktop.csproj"
$publishArguments = @("publish", $desktopProject, "-c", $Configuration, "-p:PublishProfile=InnoSetupWinX64")

if ($OutputDir) {
    $OutputDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDir)
    if ((Test-Path -LiteralPath $OutputDir) -and
        (!(Test-Path -LiteralPath $OutputDir -PathType Container) -or
        (Get-ChildItem -LiteralPath $OutputDir -Force | Select-Object -First 1))) {
        throw "The custom publish folder must be empty: $OutputDir"
    }
    $publishArguments += @("-o", $OutputDir)
} else {
    $OutputDir = $installerPublishDir
}

Write-Host "Publishing Email Automation Studio ($Configuration, win-x64, self-contained)..."
& dotnet @publishArguments
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed (exit code $LASTEXITCODE). The ZIP was not updated."
}

$zipName = if ($Configuration -eq "Debug") {
    "EmailAutomationStudio-win-x64-debug-portable.zip"
} else {
    "EmailAutomationStudio-win-x64-portable.zip"
}
$zipPath = Join-Path $publishRoot $zipName
New-Item -ItemType Directory -Path $publishRoot -Force | Out-Null
Compress-Archive -Path (Join-Path $OutputDir "*") -DestinationPath $zipPath -Force
Write-Host "Portable package created at: $zipPath"
