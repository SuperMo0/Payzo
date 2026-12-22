#!/usr/bin/env bash
# The API describes itself in openapi/payzo.json, and the app's client is generated from that file.
#
#   scripts/api-client.sh          update both after changing the API
#   scripts/api-client.sh --check  fail if either is out of date
set -euo pipefail
cd "$(dirname "$0")/.."

description=openapi/payzo.json
client=web/apps/payzo/src/shared/api/generated

generate() {
  # MSBuild skips the description when this record is newer than the server, even if the description
  # has changed since. Without the old file, a skipped step can't pass unnoticed.
  rm -f src/Payzo.Server/obj/Payzo.Server.OpenApiFiles.cache "$description"
  # The server's real settings aren't needed to describe the API, but it won't start without any. Its log
  # stays off, because it says that there is no database, and MSBuild takes that for a failed build.
  ASPNETCORE_ENVIRONMENT=Development ConnectionStrings__Payzo=unused ConnectionStrings__Redis=unused \
    Logging__Console__LogLevel__Default=None \
    dotnet build src/Payzo.Server -t:Build -t:GenerateOpenApiDocuments \
    -p:OpenApiDocumentsDirectory="$PWD/openapi" --verbosity quiet --nologo
  pnpm --dir web --filter @payzo/app --silent api-client
}

if [[ "${1:-}" != --check ]]; then
  generate
  exit
fi

# Generates over the real files, compares, and puts them back as they were.
before=$(mktemp -d)
cp "$description" "$before/payzo.json"
cp -r "$client" "$before/client"
restore() {
  cp "$before/payzo.json" "$description"
  rm -rf "$client"
  cp -r "$before/client" "$client"
  rm -rf "$before"
}
trap restore EXIT

generate
if ! diff -u "$before/payzo.json" "$description" || ! diff -ru "$before/client" "$client"; then
  echo "The app's client doesn't match the API. Run scripts/api-client.sh and commit the result." >&2
  exit 1
fi
echo "The app's client matches the API."
