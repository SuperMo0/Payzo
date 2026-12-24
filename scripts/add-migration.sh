#!/usr/bin/env bash
# Adds a database migration to one module: scripts/add-migration.sh Accounts AddCustomers
# The tables of Data Protection and of the events belong to no module: scripts/add-migration.sh Security <Name>, and
# scripts/add-migration.sh Events <Name>
# The test bank has two databases: scripts/add-migration.sh Gateway <Name>, and scripts/add-migration.sh Core <Name>
set -euo pipefail
cd "$(dirname "$0")/.."

module=${1:?name the module, for example Accounts}
name=${2:?name the migration, for example AddCustomers}

program=src/Payzo.Server
project=$program
folder=Modules/$module/Migrations
case $module in
  Security | Events) folder=$module/Migrations ;;
  Gateway) program=src/TestBank project=src/BankGateway folder=Database/Migrations ;;
  Core) program=src/TestBank project=$program folder=Core/Migrations ;;
esac

dotnet tool restore >/dev/null
# Nothing connects to a database here, but the programs won't start without these settings.
ASPNETCORE_ENVIRONMENT=Development ConnectionStrings__Payzo=Host=unused ConnectionStrings__Redis=unused \
  Gateway__Database=Host=unused TestBank__CoreDatabase=Host=unused TestBank__CoreDatabaseForGateway=Host=unused \
  dotnet ef migrations add "$name" --startup-project "$program" --project "$project" \
  --context "${module}DbContext" --output-dir "$folder"
