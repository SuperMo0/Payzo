#!/usr/bin/env bash
# Makes the apps' font files from the originals: only the letters, digits and weights Payzo uses, so
# a cheap phone has little to download. Needs Python. Run it after changing the lists below, and
# commit the result.
set -euo pipefail
cd "$(dirname "$0")/.."

fonts=$PWD/web/packages/ui/src/fonts
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
cd "$work"

python3 -m venv python
python/bin/pip install --quiet --disable-pip-version-check fonttools==4.69.1 brotli==1.2.1
readex=https://raw.githubusercontent.com/google/fonts/main/ofl/readexpro
curl -sSfL --output readex.ttf "$readex/ReadexPro%5BHEXP,wght%5D.ttf"
sha256sum --check --quiet <<<"268bba7e1e8f3b14d798b3fb0e40ebaa3fc39308c9ac0020e2faf6df181cc30e  readex.ttf"
curl -sSfL --output "$fonts/OFL-readex-pro.txt" "$readex/OFL.txt"

# Space, Western digits and marks that both scripts use, so a screen needs one file for most text.
both=U+0020-0022,U+0025-003B,U+003D,U+003F,U+00A0,U+00AB,U+00B7,U+00BB,U+2013,U+2014,U+2022,U+2026,U+2212
# Arabic with its marks and digits, and the letters that Persian and Kurdish names add.
arabic=$both,U+060C,U+061B,U+061F,U+0621-063A,U+0640-0652,U+0660-066C,U+0670,U+067E,U+0686,U+0695
arabic+=,U+0698,U+06A4,U+06A9,U+06AF,U+06B5,U+06BE,U+06C6,U+06CC,U+06CE,U+06D5,U+200C,U+200D
latin=$both,U+0023,U+0024,U+003C,U+003E,U+0040-007E,U+00A9,U+00D7,U+2018,U+2019,U+201C,U+201D

# The letters of "English", which stands on the first Arabic screen. Nobody has to fetch the Latin files for
# that one word. The other way round it can't be done: letters that join have to come from one file.
arabic+=,U+0045,U+0067-0069,U+006C,U+006E,U+0073

for weight in 500 700; do
  python/bin/fonttools varLib.instancer --quiet readex.ttf "wght=$weight" HEXP=0 --output readex-$weight.ttf
  for script in arabic latin; do
    python/bin/pyftsubset readex-$weight.ttf --unicodes="${!script}" --flavor=woff2 --name-IDs=0,13,14 \
      --layout-features=kern,liga,calt,ccmp,rlig,init,medi,fina,mark,mkmk \
      --output-file="$fonts/$script-$weight.woff2"
  done
done
ls -l "$fonts"
