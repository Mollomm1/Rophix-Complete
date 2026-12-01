#!/bin/sh
# Pulls the Rophix 2021 web engine (from microdroid, hosted here with its owner's permission) into Apache's htdocs/play.
# Only the engine files and its audio worklet come from there; the page (site/: index.html, play.js, leave.html) is ours.
# The engine's User-Agent is renamed (patch_engine.py), its script stripped of comments, the big files kept brotli'd.
# Run from Git Bash:  sh deploy/play/sync.sh
#   LOCAL=/c/ROPHIX/microdroid-src/microdroid sh deploy/play/sync.sh    our own (optimised) build instead of microdroid's
set -eu
SRC="${SRC:-https://microdroid.nodium.lol}"
HERE="$(cd "$(dirname "$0")" && pwd)"
ROOT="$(cd "$HERE/../.." && pwd)"
WEB="${WEB:-/c/Apache24/htdocs}"
SIZES="${SIZES:-/c/Apache24/conf/extra/rophix-play-sizes.conf}"
G=g/rophix2021
NEW="$WEB/play-new"
rm -rf "$NEW"; mkdir -p "$NEW/$G"; cd "$NEW"
if [ -n "${LOCAL:-}" ]; then
  # our own build of the engine (the private microdroid source tree, see memory/microdroid-private): LOCAL=/c/ROPHIX/microdroid-src/microdroid
  GAME="${GAME:-rophix2021}"
  for pair in "web/audio-worklet.js:audio-worklet.js" "build/wasm/$GAME/roblox.js:$G/roblox.js" "build/wasm/$GAME/roblox.wasm:$G/roblox.wasm" \
              "build/gen/$GAME/guest_image.bin:$G/guest_image.bin" "games/$GAME/inputs/main.obb:$G/main.obb"; do
    echo "copy ${pair%%:*}"; cp "$LOCAL/${pair%%:*}" "${pair#*:}"
  done
else
  for f in audio-worklet.js $G/roblox.js $G/roblox.wasm $G/guest_image.bin $G/main.obb; do
    echo "get $f"; curl -sS --fail --compressed -o "$f" "$SRC/$f"
  done
fi
py "$HERE/patch_engine.py" $G/roblox.wasm
"$ROOT/admin-panel/node_modules/.bin/esbuild" $G/roblox.js --minify-whitespace --legal-comments=none --log-level=warning --outfile=$G/roblox.min.js
mv $G/roblox.min.js $G/roblox.js
cp "$HERE"/site/* .
echo "compressing (a minute or two)"; brotli -f -q 9 --lgwin=24 -k $G/roblox.wasm $G/guest_image.bin $G/roblox.js
{ echo "# written by rophix-project/deploy/play/sync.sh: real sizes of the brotli-served files (the progress bar reads them)"
  for f in roblox.wasm guest_image.bin roblox.js; do
    printf '<Files "%s.br">\n    Header set X-Uncompressed-Length "%s"\n</Files>\n' "$f" "$(stat -c %s $G/$f)"
  done; } > "$SIZES.new"
cd "$WEB"; rm -rf play-old; [ -d play ] && mv play play-old; mv play-new play; mv "$SIZES.new" "$SIZES"
/c/Apache24/bin/httpd.exe -t && /c/Apache24/bin/httpd.exe -k restart -n Apache2.4
echo "done: $WEB/play (previous copy in play-old)"
