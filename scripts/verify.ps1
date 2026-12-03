# Builds and tests everything, writing full logs to artifacts/verify/ for review.
# Usage (from the repository root):  powershell -ExecutionPolicy Bypass -File scripts/verify.ps1
$ErrorActionPreference = "Continue"
Set-Location (Join-Path $PSScriptRoot "..")
$out = "artifacts/verify"
New-Item -ItemType Directory -Force -Path $out | Out-Null

dotnet --info *> "$out/dotnet-info.log"

Write-Host "Backend: restore + build..."
dotnet build SmartSupport.sln -c Debug *> "$out/build.log"
$buildCode = $LASTEXITCODE
Write-Host "  build exit code: $buildCode"

if ($buildCode -eq 0) {
    Write-Host "Backend: tests..."
    dotnet test SmartSupport.sln --no-build --logger "console;verbosity=normal" *> "$out/test.log"
    Write-Host "  test exit code: $LASTEXITCODE"
}

Write-Host "Frontend: npm install + build..."
Push-Location frontend
npm install *> "../$out/npm-install.log"
Write-Host "  npm install exit code: $LASTEXITCODE"
npm run build *> "../$out/frontend-build.log"
Write-Host "  frontend build exit code: $LASTEXITCODE"
Pop-Location

Write-Host "Done. Logs are in $out"
