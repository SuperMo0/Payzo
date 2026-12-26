#!/usr/bin/env bash
# Runs on the demo's machine every five minutes. If GitHub offers another version, or the machine has another name, it starts the demo anew.
#
# .github/workflows/demo.yml puts the offer there: images that it has built from `main`, started and visited.
set -euo pipefail

offer=https://github.com/SuperMo0/Payzo/releases/download/demo

metadata() { curl -fsS -H 'Metadata-Flavor: Google' "http://metadata.google.internal/computeMetadata/v1/instance/$1"; }

main() {
  cd /srv/payzo
  local host commit sum
  host=$(metadata attributes/payzo-host || true)
  if [[ -z $host ]]; then
    # Without a name of our own: sslip.io answers for each address in the world with that address.
    host=payzo.$(metadata network-interfaces/0/access-configs/0/external-ip | tr . -).sslip.io
  fi

  read -r commit sum < <(curl -fsSL $offer/version.txt)
  [[ $commit =~ ^[0-9a-f]{40}$ && $sum =~ ^[0-9a-f]{64}$ ]]
  [[ $(cat running 2> /dev/null) == "$commit $sum $host" ]] && return

  curl -fsSL "$offer/images-$commit.tar.zst" -o images.tar.zst
  echo "$sum  images.tar.zst" | sha256sum --check --quiet
  zstd --decompress --stdout images.tar.zst | docker load --quiet
  rm images.tar.zst
  git -C app fetch --quiet --depth 1 origin "$commit"
  git -C app checkout --quiet --force --detach "$commit"

  PAYZO_IMAGES=ready app/deploy/demo/start.sh "$host"
  echo "$commit $sum $host" > running
  docker image prune --force > /dev/null
}

# As a function, because the checkout above changes this file while it runs.
main
exit
