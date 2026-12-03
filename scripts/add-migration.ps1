# Usage: ./scripts/add-migration.ps1 -Name InitialCreate
# Requires: dotnet tool install --global dotnet-ef
param([Parameter(Mandatory = $true)][string]$Name)
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

dotnet ef migrations add $Name `
  --project src/SmartSupport.Infrastructure `
  --startup-project src/SmartSupport.API `
  --output-dir Persistence/Migrations

dotnet ef migrations script --idempotent `
  --project src/SmartSupport.Infrastructure `
  --startup-project src/SmartSupport.API `
  --output artifacts/migrations.sql

Write-Host "Migration '$Name' created. Review artifacts/migrations.sql before deploying."
