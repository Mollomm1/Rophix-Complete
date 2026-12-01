# One-zip "game files" downloads for the Download page: merges a published Windows version's packages
# (rophix-setup\cdn\version-x-*.zip, each already holding its files under their install paths) into
#   version-x-RophixGame.zip         (player: the version in cdn\version)
#   version-x-RophixStudioGame.zip   (studio: the version in cdn\versionQTStudio)
# The launchers stay the way to play: the client is patched in memory and the anticheat wants its launcher, so this is
# the plain 2021 client for people who want the files. Admin "delete version" removes these with the rest (version-x-*).
#
#   py tools\pack_game.py            both current versions (skips one that's already packed)
#   py tools\pack_game.py --force
import argparse
import os
import shutil
import zipfile

CDN = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))), "rophix-setup", "cdn")
PRODUCTS = [("version", "RophixGame.zip"), ("versionQTStudio", "RophixStudioGame.zip")]


def pack(ver, out_name, force):
    out = os.path.join(CDN, ver + "-" + out_name)
    if os.path.exists(out) and not force:
        print(ver, out_name, "already packed")
        return
    manifest = os.path.join(CDN, ver + "-rbxPkgManifest.txt")
    lines = [l.strip() for l in open(manifest) if l.strip()]
    pkgs = lines[1::4]
    seen = set()
    files = 0
    with zipfile.ZipFile(out + ".tmp", "w", zipfile.ZIP_DEFLATED, compresslevel=6, allowZip64=True) as z:
        for p in pkgs:
            with zipfile.ZipFile(os.path.join(CDN, ver + "-" + p)) as src:
                for info in src.infolist():
                    if info.is_dir() or info.filename in seen:
                        continue
                    seen.add(info.filename)
                    zi = zipfile.ZipInfo(info.filename, info.date_time)
                    zi.compress_type = zipfile.ZIP_DEFLATED
                    zi.external_attr = info.external_attr
                    with src.open(info) as r, z.open(zi, "w", force_zip64=True) as w:
                        shutil.copyfileobj(r, w, 1 << 20)
                    files += 1
    os.replace(out + ".tmp", out)
    print(ver, out_name, files, "files", os.path.getsize(out) // (1 << 20), "MB")


def main():
    a = argparse.ArgumentParser(description=__doc__)
    a.add_argument("--force", action="store_true")
    o = a.parse_args()
    for pointer, name in PRODUCTS:
        p = os.path.join(CDN, pointer)
        if os.path.exists(p):
            pack(open(p).read().strip(), name, o.force)


if __name__ == "__main__":
    main()
