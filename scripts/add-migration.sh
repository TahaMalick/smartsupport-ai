#!/usr/bin/env bash
# Usage: scripts/add-migration.sh <MigrationName>
# Requires: dotnet tool install --global dotnet-ef
set -euo pipefail
NAME="${1:?Usage: scripts/add-migration.sh <MigrationName>}"
cd "$(dirname "$0")/.."

dotnet ef migrations add "$NAME" \
  --project src/SmartSupport.Infrastructure \
  --startup-project src/SmartSupport.API \
  --output-dir Persistence/Migrations

# Idempotent SQL script for DBA review / Azure SQL deployment.
dotnet ef migrations script --idempotent \
  --project src/SmartSupport.Infrastructure \
  --startup-project src/SmartSupport.API \
  --output artifacts/migrations.sql

echo "Migration '$NAME' created. Review artifacts/migrations.sql before deploying."
