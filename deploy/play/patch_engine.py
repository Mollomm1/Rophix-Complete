# rophix touches to the downloaded engine (run by sync.sh): the User-Agent's device name, same length so nothing moves.
# Usage: py patch_engine.py <roblox.wasm>
import sys
p = sys.argv[1]
b = open(p, "rb").read()
old, new = b"\x00microdroid-web\x00", b"\x00rophix-web-app\x00"
n = b.count(old)
if n != 1:
    sys.exit("expected the User-Agent string once, found %d: update patch_engine.py" % n)
open(p, "wb").write(b.replace(old, new))
print("patched", p)
