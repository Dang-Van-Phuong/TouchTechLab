param(
    [string]$Version = "1.1.0",
    [string]$InnoCompiler = "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe"
)

$ErrorActionPreference = "Stop"
$RepoRoot = Resolve-Path "$PSScriptRoot\.."

Write-Host "=== TouchTech Lab Windows x64 Build & Unified Installer Packaging (v$Version) ===" -ForegroundColor Cyan

dotnet publish "$RepoRoot\src\TouchTechLab.Teacher.Wpf\TouchTechLab.Teacher.Wpf.csproj" `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false `
    -o "$RepoRoot\dist\win-x64\Teacher"

dotnet publish "$RepoRoot\src\TouchTechLab.Student.Service\TouchTechLab.Student.Service.csproj" `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false `
    -o "$RepoRoot\dist\win-x64\StudentService"

dotnet publish "$RepoRoot\src\TouchTechLab.Student.Tray\TouchTechLab.Student.Tray.csproj" `
    -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false `
    -o "$RepoRoot\dist\win-x64\StudentTray"

if (Test-Path $InnoCompiler) {
    & $InnoCompiler "/DAppVersion=$Version" "$PSScriptRoot\TouchTechLab-Unified.iss"
    if ($LASTEXITCODE -ne 0) { throw "ISCC.exe failed with exit code $LASTEXITCODE" }
    Write-Host "Unified installer TouchTechLab-Setup.exe built successfully in $RepoRoot\dist\installers" -ForegroundColor Green
} else {
    Write-Warning "Inno Setup 6 (ISCC.exe) not found at $InnoCompiler. Self-contained binaries are ready in dist\win-x64\."
}
