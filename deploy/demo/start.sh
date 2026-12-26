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

files=(--file compose.yaml --file deploy/demo/compose.yaml)
[[ $PAYZO_CERTIFICATES == local_certs ]] && files+=(--file deploy/demo/local-certificates.yaml)
# The machine on the internet gets images that GitHub has built and tested (update.sh).
build=--build
[[ ${PAYZO_IMAGES:-} == ready ]] && build=--no-build
docker compose --env-file "$PAYZO_SETTINGS/passwords.env" "${files[@]}" up "$build" --wait --wait-timeout 600 --remove-orphans
echo "The demo is on https://$PAYZO_HOST"
