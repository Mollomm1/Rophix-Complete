# Fetches a Roblox Windows client or Studio build by version hash, from Roblox's CDN or (once it's gone from there) the
# Wayback Machine, checks every package against the build's own rbxPkgManifest (md5 + size), and unpacks it into the
# folder layout the client runs from (what rophix-setup\publish.py takes as its source folder).
#
#   py tools\fetch_client.py version-5529de7258194b8f --out C:\ROPHIX\rophix-client-2023\Player
#   py tools\fetch_client.py version-224a5178315f4365 --out C:\ROPHIX\rophix-client-2023\Studio
#   py tools\fetch_client.py version-5529de7258194b8f --out ... --borrow version-224a5178315f4365
#       a package no source has is taken from another build that ships it (here: the Studio of the same player build,
#       for extracontent-translations.zip); it's checked against that build's manifest instead
#   --only content-configs.zip,ssl.zip    just these packages      --no-extract    download + verify only
#   --domain rophix.lol                   AppSettings.xml BaseUrl (2023 builds don't ship one)
#
# Downloads land in <out>.packages (next to <out>, so publish.py never packs them) and are kept, so a rerun only fetches what's missing or broken. The Wayback Machine
# answers "Temporarily Offline" when it's out of capacity: that's retried with a pause, not treated as missing.
import argparse
import gzip
import hashlib
import os
import shutil
import sys
import time
import urllib.error
import urllib.request
import zipfile
import zlib

CDN = "https://setup.rbxcdn.com/"
WAYBACK = "https://web.archive.org/web/2id_/https://setup.rbxcdn.com/"   # id_: the archived bytes, not the replay page
UA = {"User-Agent": "rophix-fetch-client/1.0", "Accept-Encoding": "gzip, deflate"}

import ssl  # noqa: E402
# certificates are verified as usual; only python 3.13+'s extra RFC 5280 strictness is off, which rejects archive.org's
# chain ("Basic Constraints of CA cert not marked critical") that browsers and curl accept
_TLS = ssl.create_default_context()
_TLS.verify_flags &= ~getattr(ssl, "VERIFY_X509_STRICT", 0)

# package -> folder inside the version folder (2023 Windows layout, player and studio)
LAYOUT = {
    "RobloxApp.zip": "", "RobloxStudio.zip": "", "Libraries.zip": "", "LibrariesQt5.zip": "", "redist.zip": "",
    "WebView2.zip": "", "WebView2RuntimeInstaller.zip": "WebView2RuntimeInstaller/",
    "shaders.zip": "shaders/", "ssl.zip": "ssl/",
    "content-avatar.zip": "content/avatar/", "content-configs.zip": "content/configs/", "content-fonts.zip": "content/fonts/",
    "content-sky.zip": "content/sky/", "content-sounds.zip": "content/sounds/", "content-textures2.zip": "content/textures/",
    "content-models.zip": "content/models/", "content-qt_translations.zip": "content/qt_translations/",
    "content-studio_svg_textures.zip": "content/studio_svg_textures/", "content-api-docs.zip": "content/api_docs/",
    "content-platform-fonts.zip": "PlatformContent/pc/fonts/", "content-terrain.zip": "PlatformContent/pc/terrain/",
    "content-textures3.zip": "PlatformContent/pc/textures/",
    "content-platform-dictionaries.zip": "PlatformContent/pc/shared_compression_dictionaries/",
    "extracontent-luapackages.zip": "ExtraContent/LuaPackages/", "extracontent-translations.zip": "ExtraContent/translations/",
    "extracontent-models.zip": "ExtraContent/models/", "extracontent-textures.zip": "ExtraContent/textures/",
    "extracontent-places.zip": "ExtraContent/places/", "extracontent-scripts.zip": "ExtraContent/scripts/",
    "ApplicationConfig.zip": "ApplicationConfig/", "BuiltInPlugins.zip": "BuiltInPlugins/",
    "BuiltInStandalonePlugins.zip": "BuiltInStandalonePlugins/", "Plugins.zip": "Plugins/", "Qml.zip": "Qml/",
    "StudioFonts.zip": "StudioFonts/",
}


def say(*a):
    print(*a, flush=True)


class Missing(Exception):
    pass


def fetch(url, dest=None, tries=8):
    # 404/403 = not there. 5xx / 429 / wayback's "Temporarily Offline" page = busy: wait and try again
    for i in range(tries):
        try:
            req = urllib.request.Request(url, headers=UA)
            with urllib.request.urlopen(req, timeout=120, context=_TLS) as r:
                enc = (r.headers.get("Content-Encoding") or "").lower()
                ctype = (r.headers.get("Content-Type") or "").lower()
                if dest is None:
                    data = r.read()
                else:
                    with open(dest + ".part", "wb") as f:
                        shutil.copyfileobj(r, f, 1 << 20)
                    data = None
            if data is None:
                if enc in ("gzip", "deflate"):
                    raw = open(dest + ".part", "rb").read()
                    open(dest + ".part", "wb").write(gzip.decompress(raw) if enc == "gzip" else zlib.decompress(raw))
                if "text/html" in ctype and os.path.getsize(dest + ".part") < 64 * 1024 and b"Temporarily Offline" in open(dest + ".part", "rb").read():
                    raise urllib.error.HTTPError(url, 503, "wayback busy", None, None)
                os.replace(dest + ".part", dest)
                return dest
            if enc == "gzip":
                data = gzip.decompress(data)
            elif enc == "deflate":
                data = zlib.decompress(data)
            if "text/html" in ctype and b"Temporarily Offline" in data:
                raise urllib.error.HTTPError(url, 503, "wayback busy", None, None)
            return data
        except urllib.error.HTTPError as e:
            if e.code in (403, 404, 410):
                raise Missing(url)
            wait = min(120, 10 * (i + 1))
            say("    busy (%s), retrying in %ds" % (e.code, wait))
            time.sleep(wait)
        except (urllib.error.URLError, TimeoutError, ConnectionError, OSError) as e:
            wait = min(120, 10 * (i + 1))
            say("    %s, retrying in %ds" % (e, wait))
            time.sleep(wait)
    raise RuntimeError("gave up on " + url)


def manifest(version):
    for base in (CDN, WAYBACK):
        try:
            text = fetch(base + version + "-rbxPkgManifest.txt").decode("utf-8", "replace")
        except Missing:
            continue
        lines = [l.strip() for l in text.splitlines() if l.strip()]
        if not lines or lines[0] != "v0":
            continue
        pk = {}
        for i in range(1, len(lines) - 3, 4):
            pk[lines[i]] = (lines[i + 1].lower(), int(lines[i + 2]), int(lines[i + 3]))
        return pk, "roblox cdn" if base == CDN else "wayback"
    raise SystemExit(version + ": no rbxPkgManifest on the roblox cdn or the wayback machine")


def md5_of(path):
    h = hashlib.md5()
    with open(path, "rb") as f:
        for b in iter(lambda: f.read(1 << 20), b""):
            h.update(b)
    return h.hexdigest()


def get_package(version, name, want, pkgdir):
    md5, size, _ = want
    dest = os.path.join(pkgdir, version + "-" + name)
    if os.path.exists(dest) and os.path.getsize(dest) == size and md5_of(dest) == md5:
        return dest, "already here"
    for base, label in ((CDN, "roblox cdn"), (WAYBACK, "wayback")):
        try:
            fetch(base + version + "-" + name, dest)
        except Missing:
            continue
        got = md5_of(dest)
        if got == md5 and os.path.getsize(dest) == size:
            return dest, label
        say("    %s from %s doesn't match the manifest (md5 %s, want %s): trying the next source" % (name, label, got, md5))
        os.remove(dest)
    return None, None


def extract(zpath, name, out):
    sub = LAYOUT.get(name)
    if sub is None:
        raise SystemExit("don't know where %s goes: add it to LAYOUT in tools\\fetch_client.py" % name)
    target = os.path.join(out, sub)
    with zipfile.ZipFile(zpath) as z:
        for info in z.infolist():
            rel = info.filename.replace("\\", "/").lstrip("/")
            if not rel or rel.endswith("/"):
                continue
            p = os.path.normpath(os.path.join(target, rel))
            if not p.startswith(os.path.normpath(out) + os.sep):
                raise SystemExit("%s: entry escapes the folder: %s" % (name, info.filename))
            os.makedirs(os.path.dirname(p), exist_ok=True)
            with z.open(info) as src, open(p, "wb") as dst:
                shutil.copyfileobj(src, dst, 1 << 20)


def main():
    ap = argparse.ArgumentParser(description="fetch + verify + unpack a roblox client/studio build by version hash")
    ap.add_argument("version")
    ap.add_argument("--out", required=True)
    ap.add_argument("--borrow", action="append", default=[], help="another build to take packages from that no source has")
    ap.add_argument("--only", help="comma list of packages")
    ap.add_argument("--no-extract", action="store_true")
    ap.add_argument("--domain", default="rophix.lol")
    a = ap.parse_args()

    v = a.version.strip()
    out = os.path.abspath(a.out)
    pkgdir = out + ".packages"  # next to it, not in it: publish.py packs everything inside the source folder
    os.makedirs(pkgdir, exist_ok=True)
    pk, src = manifest(v)
    say("%s: %d packages (manifest from %s)" % (v, len(pk), src))
    names = [n for n in pk if not a.only or n in a.only.split(",")]
    borrowed = {b: None for b in a.borrow}
    got, missing = {}, []
    for n in names:
        if n.lower().endswith(".exe"):
            say("  %-34s skipped (roblox's launcher: rophix has its own)" % n)
            continue
        path, how = get_package(v, n, pk[n], pkgdir)
        if not path:
            for b in borrowed:
                if borrowed[b] is None:
                    borrowed[b] = manifest(b)[0]
                if n in borrowed[b]:
                    path, how = get_package(b, n, borrowed[b][n], pkgdir)
                    if path:
                        how = "borrowed from " + b + " (" + how + ")"
                        break
        if path:
            got[n] = path
            say("  %-34s ok, %s" % (n, how))
        else:
            missing.append(n)
            say("  %-34s MISSING everywhere" % n)
    if missing:
        say("\nmissing: %s. Find them elsewhere or --borrow a build that ships them, then run this again (what's here is kept)." % ", ".join(missing))
        sys.exit(1)
    if a.no_extract:
        say("\nverified, not unpacked (--no-extract)")
        return
    say("\nunpacking into " + out)
    for n, path in got.items():
        extract(path, n, out)
    settings = os.path.join(out, "AppSettings.xml")
    if not os.path.exists(settings):
        with open(settings, "w", encoding="utf-8", newline="\n") as f:
            f.write('<?xml version="1.0" encoding="UTF-8"?>\n<Settings>\n\t<ContentFolder>content</ContentFolder>\n'
                    '\t<BaseUrl>http://www.%s</BaseUrl>\n</Settings>\n' % a.domain)
    with open(pkgdir + os.sep + "fetched-version.txt", "w") as f:
        f.write(v + "\n")
    say("done: %s (%d packages). The package zips stay in %s for reruns; delete it when you're happy." % (out, len(got), pkgdir))


if __name__ == "__main__":
    main()
