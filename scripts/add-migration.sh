#!/usr/bin/env bash
# Adds a database migration to one module: scripts/add-migration.sh Accounts AddCustomers
set -euo pipefail
cd "$(dirname "$0")/.."

module=${1:?name the module, for example Accounts}
name=${2:?name the migration, for example AddCustomers}

dotnet tool restore >/dev/null
# Nothing connects to a database here, but the server won't start without these settings.
ASPNETCORE_ENVIRONMENT=Development ConnectionStrings__Payzo=Host=unused ConnectionStrings__Redis=unused \
  dotnet ef migrations add "$name" --project src/Payzo.Server \
  --context "${module}DbContext" --output-dir "Modules/$module/Migrations"
