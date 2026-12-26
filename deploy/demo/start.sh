#!/usr/bin/env bash
# Starts the demo on this machine, or brings it up to date.
#
#   start.sh payzo.example [bank.payzo.example]
#
# Both names have to lead to this machine. The second one is the test bank's, which is a website of its own. To try it out with names that
# the internet doesn't know, put them into /etc/hosts and set PAYZO_CERTIFICATES=local_certs.
set -euo pipefail
cd "$(dirname "$0")/../.."

export PAYZO_HOST=$1 PAYZO_BANK_HOST=${2:-bank.$1}
export PAYZO_SETTINGS=${PAYZO_SETTINGS:-/srv/payzo/settings}
export PAYZO_CERTIFICATES=${PAYZO_CERTIFICATES:-}
deploy/demo/make-settings.sh "$PAYZO_SETTINGS"

PAYZO_FILES=$(cat deploy/demo/Caddyfile deploy/demo/server.json deploy/test-bank/Caddyfile | sha256sum | cut --characters=1-16)
export PAYZO_FILES

compose=(docker compose --env-file "$PAYZO_SETTINGS/passwords.env" --file compose.yaml --file deploy/demo/compose.yaml)
[[ $PAYZO_CERTIFICATES == local_certs ]] && compose+=(--file deploy/demo/local-certificates.yaml)
build=--build
if [[ ${PAYZO_IMAGES:-} == ready ]]; then
  # The machine on the internet gets images that GitHub has built and tested (update.sh). Those of others, such as the door's, come with
  # their newest repairs. If they can't be had now, the ones that are here go on.
  build=--no-build
  "${compose[@]}" pull --ignore-buildable --quiet || true
fi
"${compose[@]}" up "$build" --wait --wait-timeout 600 --remove-orphans
echo "The demo is on https://$PAYZO_HOST"
