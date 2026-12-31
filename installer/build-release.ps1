$ErrorActionPreference = "Stop"

$Root = Resolve-Path "$PSScriptRoot\.."
Set-Location $Root

$Dist = Join-Path $Root "dist"
$PublishDir = Join-Path $Dist "publish-x64"
$LocalNuGet = "$env:USERPROFILE\.nuget\packages"

Write-Host "=== NEXUS CLEAN v1.0.0 Release Builder ===" -ForegroundColor Cyan

if (Test-Path $PublishDir) { Remove-Item -Recurse -Force $PublishDir }
New-Item -ItemType Directory -Force -Path $PublishDir | Out-Null

Write-Host "1. Publishing self-contained win-x64 (NexusClean.App)..." -ForegroundColor Yellow
dotnet publish src\NexusClean.App\NexusClean.App.csproj -c Release -r win-x64 --self-contained true --source $LocalNuGet -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "App publish failed." }

Write-Host "2. Publishing self-contained win-x64 (NexusClean.Elevator)..." -ForegroundColor Yellow
dotnet publish src\NexusClean.Elevator\NexusClean.Elevator.csproj -c Release -r win-x64 --self-contained true --source $LocalNuGet -o $PublishDir
if ($LASTEXITCODE -ne 0) { throw "Elevator publish failed." }

# Remove PDBs from release payload to keep package clean
Get-ChildItem $PublishDir -Filter "*.pdb" | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "3. Building Inno Setup Installer (NEXUS-CLEAN-Setup-x64.exe)..." -ForegroundColor Yellow
$isccCandidates = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 7\ISCC.exe",
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "ISCC.exe not found." }
Write-Host "   Using ISCC: $iscc" -ForegroundColor Gray
& $iscc (Join-Path $Root "installer\NexusClean.iss")
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }

Write-Host "4. Building Portable Archive (NEXUS-CLEAN-Portable-x64.zip)..." -ForegroundColor Yellow
$Stage = Join-Path $Dist "portable-stage"
if (Test-Path $Stage) { Remove-Item -Recurse -Force $Stage }
New-Item -ItemType Directory -Force -Path $Stage | Out-Null
Copy-Item -Recurse -Force "$PublishDir\*" $Stage
Copy-Item "$Root\README.md", "$Root\LICENSE", "$Root\docs\RELEASE-NOTES.md" $Stage
$ZipPath = Join-Path $Dist "NEXUS-CLEAN-Portable-x64.zip"
if (Test-Path $ZipPath) { Remove-Item -Force $ZipPath }
Compress-Archive -Path "$Stage\*" -DestinationPath $ZipPath -CompressionLevel Optimal -Force
Remove-Item -Recurse -Force $Stage

Write-Host "5. Calculating SHA256SUMS.txt..." -ForegroundColor Yellow
$Deliverables = @(
    (Join-Path $Dist "NEXUS-CLEAN-Setup-x64.exe"),
    $ZipPath
)
$SumLines = foreach ($file in $Deliverables) {
    $hash = (Get-FileHash -Path $file -Algorithm SHA256).Hash.ToLowerInvariant()
    "$hash  $(Split-Path $file -Leaf)"
}
$SumPath = Join-Path $Dist "SHA256SUMS.txt"
$SumLines | Out-File -FilePath $SumPath -Encoding ascii

Write-Host "`n=== Release Artifacts Ready ===" -ForegroundColor Green
Get-ChildItem ($Deliverables + @($SumPath)) | Format-Table Name, Length -AutoSize
Get-Content $SumPath
