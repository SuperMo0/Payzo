#!/usr/bin/env bash
# Makes the secrets of a demo, once: keys, certificates and passwords that exist only on this machine.
#
#   make-settings.sh /srv/payzo/settings
#
# Whoever deletes the folder has to delete the database too: nothing in it can be read without these keys.
set -euo pipefail
umask 077
mkdir -p "$1"
cd "$1"
[[ -e complete ]] && exit

# A certificate that is signed by itself, with its private key beside it.
certificate() { # name, subject, kind of key, what it is for
  local key=(-newkey rsa:3072)
  [[ $3 == elliptic ]] && key=(-newkey ec -pkeyopt ec_paramgen_curve:prime256v1)
  openssl req -x509 "${key[@]}" -noenc -keyout "$1.key" -out "$1.crt" -days 36500 -subj "/CN=$2" \
    -addext basicConstraints=critical,CA:FALSE "${@:4}" 2>/dev/null
}
# A file with several lines as one value for Docker Compose.
one_line() { awk '{ printf "%s\\n", $0 }' "$@"; }

certificate data-protection "payzo demo" rsa
certificate bank-connection "payzo demo" rsa -addext keyUsage=critical,digitalSignature -addext extendedKeyUsage=clientAuth
certificate bank-messages "payzo demo messages" elliptic
certificate bank-archive "payzo demo bank archive" rsa
certificate push "payzo demo push" elliptic
certificate test-bank-signing "test bank demo signing" elliptic
certificate test-bank-encryption "test bank demo encryption" rsa
certificate tls "test bank demo" elliptic -addext keyUsage=critical,digitalSignature -addext extendedKeyUsage=serverAuth \
  -addext subjectAltName=DNS:test-bank

# Whoever has this one can read every message between Payzo and the banks, so no server may have it (ADR 0010). In a demo nobody needs it.
rm bank-archive.key

{
  echo "Keys__DataProtection__0=\"$(one_line data-protection.crt data-protection.key)\""
  echo "Keys__Hashing=$(openssl rand -base64 32)"
  echo "Keys__Push__0=\"$(one_line push.crt push.key)\""
} > worker.env
{
  cat worker.env
  echo "Keys__BankConnection=\"$(one_line bank-connection.crt bank-connection.key)\""
  echo "Keys__BankMessages__0=\"$(one_line bank-messages.crt bank-messages.key)\""
  echo "Keys__BankArchive=\"$(one_line bank-archive.crt)\""
  echo "Banks__Gateways__0__Certificate=\"$(one_line tls.crt)\""
} > server.env
{
  echo "Gateway__Keys__Signing__0=\"$(one_line test-bank-signing.crt test-bank-signing.key)\""
  echo "Gateway__Keys__Encryption__0=\"$(one_line test-bank-encryption.crt test-bank-encryption.key)\""
  echo "Gateway__Partners__0__Certificates__0=\"$(one_line bank-connection.crt)\""
} > test-bank.env

mkdir -p test-bank-door
mv tls.crt tls.key test-bank-door/
cp bank-connection.crt test-bank-door/payzo.crt

: > passwords.env
for user in postgres:POSTGRES payzo_owner:OWNER payzo_app:APP payzo_worker:WORKER test_bank_gateway:GATEWAY test_bank_core:CORE; do
  password=$(openssl rand -hex 24)
  echo "PAYZO_${user#*:}_PASSWORD=$password" >> passwords.env
  [[ $user == postgres:* ]] || echo "alter role ${user%:*} password '$password';" >> passwords.sql
done
chmod 644 passwords.sql # PostgreSQL reads it as a user of its own. The folder around it is closed.

rm ./*.key ./*.crt
touch complete
