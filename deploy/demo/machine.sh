#!/usr/bin/env bash
# What the demo's machine does whenever it starts: Google runs this as root. It installs Docker once, and then a timer keeps the demo up to
# date (update.sh).
set -euo pipefail
export DEBIAN_FRONTEND=noninteractive

# Room for the moments in which 2 GB aren't enough.
if [[ ! -e /swapfile ]]; then
  fallocate -l 3G /swapfile
  chmod 600 /swapfile
  mkswap /swapfile
  echo '/swapfile none swap sw 0 0' >> /etc/fstab
  swapon /swapfile
fi

if ! command -v docker > /dev/null; then
  mkdir -p /etc/docker
  echo '{ "log-driver": "local" }' > /etc/docker/daemon.json # throws old lines away, or they would fill the disk
  apt-get update
  apt-get install --yes docker.io docker-compose-v2 git zstd
fi

mkdir -p /srv/payzo
[[ -d /srv/payzo/app ]] || git clone --depth 1 https://github.com/SuperMo0/Payzo /srv/payzo/app

cat > /etc/systemd/system/payzo-demo.service << 'END'
[Unit]
Description=Brings the demo of Payzo up to date
After=docker.service network-online.target
Wants=network-online.target

[Service]
Type=oneshot
ExecStart=/srv/payzo/app/deploy/demo/update.sh
END
cat > /etc/systemd/system/payzo-demo.timer << 'END'
[Unit]
Description=Looks for a new version of the demo every five minutes

[Timer]
OnActiveSec=0
OnUnitInactiveSec=5min

[Install]
WantedBy=timers.target
END
systemctl daemon-reload
systemctl enable --now payzo-demo.timer
