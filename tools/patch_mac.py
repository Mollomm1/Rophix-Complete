# Builds the Rophix Mac client and Mac Studio from Roblox's 2021 mac deploys (the macOS sibling of tools\patch_ipa.py).
# Each product is an app zip plus the launcher .dmg that owns its url protocol, installs and updates it:
#
#   player:  version-x-RobloxPlayer.zip + version-x-Roblox.dmg
#            -> mac\version-<ours>-RobloxPlayer.zip, mac\version-<ours>-Roblox.zip, mac\Rophix.zip (the download),
#               mac\version, mac\client-version.json (what /v1 + /v2/client-version/MacPlayer answer)
#   studio:  version-x-RobloxStudioApp.zip + version-x-RobloxStudio.dmg
#            -> mac\version-<ours>-RobloxStudioApp.zip, mac\version-<ours>-RobloxStudio.zip, mac\RophixStudio.zip,
#               mac\versionStudio, mac\studio-version.json (MacStudio)
#
# Patched, all same length:
#   roblox.com / rbxcdn.com -> rophix.lol (main binaries, Lua, plists; never binary <roblox! models, some are signed,
#   see patch_ipa.py, and never the signed Qt frameworks / dylibs, which hold no hosts), the three join-sig PEM keys
#   in each app -> ours, roblox-player: / roblox-studio: -> rophix-player: / rophix-studio: (the site's protocols), and
#   their own names so they never touch a real Roblox install (NAMES below). The launchers' Developer ID signatures are
#   stripped (the apps ship unsigned): all x86_64, which needs no signature on Intel or under Rosetta; Gatekeeper
#   wants "Open Anyway" once per launcher.
#
#   py tools\patch_mac.py --out C:\ROPHIX\rophix-mac\out [--publish] ^
#       --player C:\ROPHIX\rophix-mac\orig\version-bd209e654cfd4bb4-RobloxPlayer.zip ^
#       --player-launcher C:\ROPHIX\rophix-mac\orig\version-bd209e654cfd4bb4-Roblox.dmg ^
#       --studio C:\ROPHIX\rophix-mac\orig\version-2bf2a123896247c4-RobloxStudioApp.zip ^
#       --studio-launcher C:\ROPHIX\rophix-mac\orig\version-2bf2a123896247c4-RobloxStudio.dmg
import argparse
import hashlib
import io
import json
import os
import plistlib
import re
import shutil
import struct
import subprocess
import sys
import tempfile
import zipfile

HOSTS = ["roblox.com", "rbxcdn.com"]
SEVENZIP = r"C:\Program Files\7-Zip\7z.exe"
SKIP_EXT = (".png", ".jpg", ".jpeg", ".otf", ".ttf", ".ogg", ".mp3", ".wav", ".ktx", ".metallib", ".dds", ".car", ".icns",
            ".bmp", ".tiff", ".dylib")
MACHO = (b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe", b"\xca\xfe\xba\xbe")
PEM_RE = re.compile(rb"-----BEGIN PUBLIC KEY-----\n.*?-----END PUBLIC KEY-----", re.DOTALL)
# whole C strings only (a NUL on both sides), same length. Executable names inside the bundles stay (MacOS/RobloxPlayer,
# MacOS/RobloxStudio): the launchers look them up by those names.
NAMES = [
    (b"Roblox.app", b"Rophix.app"),
    (b"RobloxPlayer.app", b"RophixPlayer.app"),
    (b"RobloxStudio.app", b"RophixStudio.app"),
    (b"Contents/MacOS/RobloxStudio.app", b"Contents/MacOS/RophixStudio.app"),
    (b"RobloxStudio.app/Contents/MacOS/RobloxStudio.app/Contents/MacOS/RobloxStudio",
     b"RophixStudio.app/Contents/MacOS/RophixStudio.app/Contents/MacOS/RobloxStudio"),
    (b"/RobloxStudio.app/Contents/MacOS/RobloxStudio", b"/RophixStudio.app/Contents/MacOS/RobloxStudio"),
    (b"com.Roblox.Roblox", b"com.Rophix.Rophix"),
    (b"com.roblox.RobloxPlayer", b"com.rophix.RophixPlayer"),
    (b"com.Roblox.StudioBootstrapper", b"com.Rophix.StudioBootstrapper"),
    (b"com.Roblox.RobloxStudio", b"com.Rophix.RophixStudio"),
    (b"com.roblox.RobloxStudio", b"com.rophix.RophixStudio"),
    (b"roblox-player", b"rophix-player"),
    (b"roblox-studio", b"rophix-studio"),
    # the launchers re-quarantine what they install; take quarantine off it instead
    (b'xattr -w com.apple.quarantine "" %@', b'xattr -dr com.apple.quarantine   %@'),
]
REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

PRODUCTS = {
    "player": dict(
        app="RobloxPlayer.app", new_app="RophixPlayer.app", exe="RobloxPlayer",
        app_id="com.rophix.RophixPlayer", app_name="Rophix",
        dirs=[("/Contents/MacOS/Roblox.app/", "/Contents/MacOS/Rophix.app/")],
        stub="Contents/MacOS/Roblox.app/Contents/Info.plist", stub_id="com.Rophix.Rophix",
        dmg_dir="Roblox", dmg_app="Roblox.app", launcher_app="Rophix.app", launcher_exe="Roblox",
        launcher_id="com.Rophix.Rophix", launcher_name="Rophix", scheme="rophix-player", scheme_name="Rophix Player URL",
        app_zip="RobloxPlayer.zip", launcher_zip="Roblox.zip", download="Rophix.zip",
        pointer="version", row="client-version.json"),
    "studio": dict(
        app="RobloxStudio.app", new_app="RophixStudio.app", exe="RobloxStudio",
        app_id="com.Rophix.RophixStudio", app_name="RophixStudio",
        dirs=[], stub=None, stub_id=None,
        dmg_dir="RobloxStudio", dmg_app="RobloxStudio.app", launcher_app="RophixStudio.app", launcher_exe="RobloxStudio",
        launcher_id="com.Rophix.StudioBootstrapper", launcher_name="Rophix Studio", scheme="rophix-studio",
        scheme_name="Rophix Studio URL",
        app_zip="RobloxStudioApp.zip", launcher_zip="RobloxStudio.zip", download="RophixStudio.zip",
        pointer="versionStudio", row="studio-version.json"),
}


def hosts(data, new):
    n = 0
    for old in HOSTS:
        for enc in ("ascii", "utf-16-le", "utf-16-be"):
            o, r = old.encode(enc), new.encode(enc)
            c = data.count(o)
            if c:
                data, n = data.replace(o, r), n + c
    return data, n


def names(data):
    n = 0
    for old, new in NAMES:
        assert len(old) == len(new), old
        data, c = re.subn(rb"(?<=\x00)" + re.escape(old) + rb"(?=\x00)", new, data)
        n += c
    return data, n


def keys(data, ours):
    n = 0

    def rep(m):
        nonlocal n
        if len(m.group()) != len(ours):
            return m.group()
        n += 1
        return ours
    return PEM_RE.sub(rep, data), n


def strip_signature(macho):
    # thin 64 bit Mach-O: drop LC_CODE_SIGNATURE (and its blob at the end of __LINKEDIT). A patched binary with a stale
    # signature is "damaged" to Gatekeeper; an unsigned x86_64 one just runs.
    d = bytearray(macho)
    if struct.unpack_from("<I", d, 0)[0] != 0xFEEDFACF:
        raise SystemExit("expected a thin 64 bit Mach-O")
    ncmds, sizeofcmds = struct.unpack_from("<II", d, 16)
    p, end = 32, 32 + sizeofcmds
    sig = None
    linkedit = None
    while p < end:
        cmd, size = struct.unpack_from("<II", d, p)
        if cmd == 0x1D:
            sig = (p, size, *struct.unpack_from("<II", d, p + 8))
        elif cmd == 0x19 and d[p + 8:p + 24].rstrip(b"\0") == b"__LINKEDIT":
            linkedit = p
        p += size
    if sig is None:
        return bytes(d)
    at, size, dataoff, datasize = sig
    d[at:end] = d[at + size:end] + b"\0" * size
    struct.pack_into("<II", d, 16, ncmds - 1, sizeofcmds - size)
    if linkedit is not None and dataoff + datasize == len(d):
        # segment_command_64: vmaddr @24, vmsize @32, fileoff @40, filesize @48
        fileoff = struct.unpack_from("<Q", d, linkedit + 40)[0]
        filesize = dataoff - fileoff
        struct.pack_into("<Q", d, linkedit + 32, (filesize + 0xFFF) & ~0xFFF)
        struct.pack_into("<Q", d, linkedit + 48, filesize)
        del d[dataoff:]
    return bytes(d)


def patch_file(name, data, new, ours, exe=False):
    """Returns (data, (hosts, names, keys)). Only the main executables get names + keys; other Mach-O (signed Qt
    frameworks, plugins) and binary roblox files are left as shipped."""
    if name.lower().endswith(SKIP_EXT) or data.startswith(b"<roblox!") or (not exe and data[:4] in MACHO):
        return data, (0, 0, 0)
    data, h = hosts(data, new)
    n = k = 0
    if exe:
        data, n = names(data)
        if ours:
            data, k = keys(data, ours)
    return data, (h, n, k)


def zip_add(z, name, data, mode):
    zi = zipfile.ZipInfo(name, (2021, 1, 11, 0, 0, 0))
    zi.create_system = 3
    is_dir = name.endswith("/")
    zi.external_attr = (mode << 16) | (0x10 if is_dir else 0)
    zi.compress_type = zipfile.ZIP_STORED if is_dir else zipfile.ZIP_DEFLATED
    z.writestr(zi, data)


def build_app(src, P, new, ours):
    out = io.BytesIO()
    totals = [0, 0, 0]
    version = None
    top = P["app"] + "/"
    with zipfile.ZipFile(src) as zin, zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as zout:
        for info in zin.infolist():
            name = info.filename
            if not name.startswith(top):
                continue
            rel = name[len(top):]
            new_name = P["new_app"] + "/" + rel
            for a, b in P["dirs"]:
                new_name = new_name.replace(a, b)
            mode = (info.external_attr >> 16) or (0o40755 if info.is_dir() else 0o100644)
            data = b"" if info.is_dir() else zin.read(info)
            if (mode & 0o170000) == 0o120000:
                pass  # symlink (Qt frameworks' Versions/Current ...): the data is the link target, copied as is
            elif rel == "Contents/Info.plist":
                p = plistlib.loads(data)
                version = p["CFBundleShortVersionString"]
                p["CFBundleIdentifier"] = P["app_id"]
                p["CFBundleName"] = P["app_name"]
                p["RbxBaseUrl"] = "https://www." + new + "/"
                if "RbxInstallHost" in p:
                    p["RbxInstallHost"] = "setup." + new
                data = plistlib.dumps(p, fmt=plistlib.FMT_XML)
            elif P["stub"] and rel == P["stub"]:
                p = plistlib.loads(data)
                p["CFBundleIdentifier"] = P["stub_id"]
                p["CFBundleName"] = P["app_name"]
                data = plistlib.dumps(p, fmt=plistlib.FMT_XML)
            elif not info.is_dir():
                data, c = patch_file(name, data, new, ours, exe=rel == "Contents/MacOS/" + P["exe"])
                totals = [a + b for a, b in zip(totals, c)]
            zip_add(zout, new_name, data, mode)
    return out.getvalue(), totals, version


def build_launcher(dmg, P, new):
    tmp = tempfile.mkdtemp(prefix="rophix-dmg-")
    try:
        subprocess.run([SEVENZIP, "x", "-y", "-o" + tmp, dmg], check=True, stdout=subprocess.DEVNULL)
        app = os.path.join(tmp, P["dmg_dir"], P["dmg_app"])
        if not os.path.isdir(app):
            raise SystemExit("no %s/%s in %s" % (P["dmg_dir"], P["dmg_app"], dmg))
        out = io.BytesIO()
        totals = [0, 0, 0]
        bver = ""
        with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED, compresslevel=9) as z:
            for root, dirs, files in os.walk(app):
                dirs.sort()
                rel = os.path.relpath(root, app).replace("\\", "/")
                if rel.startswith("Contents/_CodeSignature"):
                    continue
                base = P["launcher_app"] + "/" + ("" if rel == "." else rel + "/")
                zip_add(z, base, b"", 0o40755)
                for f in sorted(files):
                    if rel == "Contents" and f == "CodeResources":
                        continue
                    data = open(os.path.join(root, f), "rb").read()
                    mode = 0o100644
                    if rel == "Contents" and f == "Info.plist":
                        p = plistlib.loads(data)
                        if p.get("ApplicationFlavor", "VANILLA") != "VANILLA":
                            raise SystemExit("%s is the %s launcher, use the VANILLA deploy" % (dmg, p["ApplicationFlavor"]))
                        bver = p.get("CFBundleShortVersionString", "")
                        p["CFBundleIdentifier"] = P["launcher_id"]
                        p["CFBundleExecutable"] = P["launcher_exe"]
                        p["CFBundleName"] = P["launcher_name"]
                        p["BaseServer"] = "https://www." + new + "/"
                        p["SetupServer"] = "https://setup." + new + "/mac/"
                        p["S3FallbackBucket"] = "setup." + new
                        p["CFBundleURLTypes"] = [{"CFBundleTypeRole": "Viewer", "CFBundleURLName": P["scheme_name"], "CFBundleURLSchemes": [P["scheme"]]}]
                        data = plistlib.dumps(p, fmt=plistlib.FMT_XML)
                    elif rel == "Contents/MacOS" and f == P["launcher_exe"]:
                        data = strip_signature(data)
                        data, c = patch_file(f, data, new, None, exe=True)
                        totals = [a + b for a, b in zip(totals, c)]
                        mode = 0o100755
                    else:
                        data, c = patch_file(f, data, new, None)
                        totals = [a + b for a, b in zip(totals, c)]
                    zip_add(z, base + f, data, mode)
        return out.getvalue(), totals, bver
    finally:
        shutil.rmtree(tmp, ignore_errors=True)


def build(kind, app_zip, dmg, new, ours):
    P = PRODUCTS[kind]
    app, at, version = build_app(app_zip, P, new, ours)
    if at[2] != 3:
        sys.exit("%s: expected 3 join-sig keys in %s, swapped %d" % (kind, P["exe"], at[2]))
    launcher, lt, bver = build_launcher(dmg, P, new)
    if lt[1] < 5:
        sys.exit("%s launcher: only %d name strings patched" % (kind, lt[1]))
    h = "version-" + hashlib.sha1(app + launcher).hexdigest()[:16]
    print("%s %s: %d host strings, %d names, %d keys; launcher %s: %d host strings, %d names -> %s" % (
        kind, version, *at, bver, lt[0], lt[1], h))
    return {
        h + "-" + P["app_zip"]: app,
        h + "-" + P["launcher_zip"]: launcher,
        P["download"]: launcher,
        P["pointer"]: h.encode(),
        P["row"]: json.dumps({"version": version, "clientVersionUpload": h, "bootstrapperVersion": bver}).encode(),
    }


def main():
    a = argparse.ArgumentParser(description=__doc__)
    a.add_argument("--player")
    a.add_argument("--player-launcher")
    a.add_argument("--studio")
    a.add_argument("--studio-launcher")
    a.add_argument("--out", required=True, help="folder for mac\\ files")
    a.add_argument("--domain", default="rophix.lol")
    a.add_argument("--key", default=os.path.join(os.path.dirname(REPO), "rophix-client", "joinsig2.pub.pem"))
    a.add_argument("--publish", action="store_true", help="also copy into rophix-setup\\cdn\\mac")
    o = a.parse_args()
    new = o.domain.strip().lower()
    if any(len(new) != len(h) for h in HOSTS):
        sys.exit("%s must be %d characters" % (new, len(HOSTS[0])))
    ours = open(o.key, "rb").read().replace(b"\r", b"").strip()

    files = {}
    if o.player or o.player_launcher:
        if not (o.player and o.player_launcher):
            sys.exit("--player needs --player-launcher")
        files.update(build("player", o.player, o.player_launcher, new, ours))
    if o.studio or o.studio_launcher:
        if not (o.studio and o.studio_launcher):
            sys.exit("--studio needs --studio-launcher")
        files.update(build("studio", o.studio, o.studio_launcher, new, ours))
    if not files:
        sys.exit("nothing to build: give --player/--player-launcher and/or --studio/--studio-launcher")

    os.makedirs(o.out, exist_ok=True)
    for n, d in files.items():
        open(os.path.join(o.out, n), "wb").write(d)
    print("wrote %d files to %s" % (len(files), o.out))
    if o.publish:
        dst = os.path.join(os.path.dirname(REPO), "rophix-setup", "cdn", "mac")
        os.makedirs(dst, exist_ok=True)
        # versioned files first, the pointers (version*, *-version.json, the downloads) last
        for n in sorted(files, key=lambda n: not n.startswith("version-")):
            shutil.copyfile(os.path.join(o.out, n), os.path.join(dst, n + ".tmp"))
            os.replace(os.path.join(dst, n + ".tmp"), os.path.join(dst, n))
        print("published to " + dst)


if __name__ == "__main__":
    main()
