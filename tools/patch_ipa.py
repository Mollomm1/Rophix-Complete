# Patch a decrypted 2021 Roblox iOS .ipa into a Rophix one (the iOS sibling of rophix-staging\tools\patch_client.py):
#   roblox.com / rbxcdn.com -> our domain, same length, in every file of the bundle (Mach-O, Lua, rbxm, plists,
#   .strings in utf-8 / utf-16le / utf-16be). Info.plist also gets our bundle id and name.
#   The old signature (_CodeSignature, embedded.mobileprovision, SC_Info) is dropped: the result is UNSIGNED and has to
#   be signed (SideStore / AltStore / zsign with an ad hoc profile) before an iPhone runs it.
#
# The join-signature key is NOT swapped: the 2.461 iOS binary doesn't hold it as a plain PEM like the Android lib does.
# Joins work anyway because /v1/join-game returns the join script inline (GameServers:InlineJoinScript), unsigned.
#
#   py tools\patch_ipa.py "ROBLOX 2.461.416397.ipa" C:\ROPHIX\rophix-ios\rophix-2.461.416397.ipa
#   py tools\patch_ipa.py in.ipa out.ipa --check          only count, write nothing
import argparse
import os
import plistlib
import re
import sys
import zipfile

HOSTS = ["roblox.com", "rbxcdn.com"]
DROP = re.compile(r"^(Payload/[^/]+\.app/(_CodeSignature/|embedded\.mobileprovision$|SC_Info/)|iTunesMetadata\.plist$|iTunesArtwork|META-INF/)")
# images, fonts, audio, compiled shaders: never hold a host, skip the scan
SKIP_EXT = (".png", ".jpg", ".jpeg", ".otf", ".ttf", ".ogg", ".mp3", ".wav", ".ktx", ".metallib", ".dds", ".car")


def swap(data, new):
    n = 0
    for old in HOSTS:
        for enc in ("ascii", "utf-16-le", "utf-16-be"):
            o, r = old.encode(enc), new.encode(enc)
            c = data.count(o)
            if c:
                data = data.replace(o, r)
                n += c
    return data, n


def info_plist(raw, new, bundle_id, name):
    p = plistlib.loads(raw)
    fmt = plistlib.FMT_BINARY if raw.startswith(b"bplist") else plistlib.FMT_XML
    p["CFBundleIdentifier"] = bundle_id
    p["CFBundleDisplayName"] = name
    p["CFBundleName"] = name
    p["RbxBaseUrl"] = new
    # facebook login / appsflyer / hockey schemes point at roblox's accounts, keep only the roblox:// launch schemes
    for t in p.get("CFBundleURLTypes", []):
        t["CFBundleURLSchemes"] = [s for s in t.get("CFBundleURLSchemes", []) if s in ("roblox", "robloxmobile")]
        if t.get("CFBundleURLName", "").startswith("com.roblox."):
            t["CFBundleURLName"] = bundle_id
    p["CFBundleURLTypes"] = [t for t in p.get("CFBundleURLTypes", []) if t["CFBundleURLSchemes"]]
    for k in ("AppsFlyerDevKey", "HockeySDKAppId", "GoogleAnalyticsAccount", "iTunesAppId"):
        p.pop(k, None)
    return plistlib.dumps(p, fmt=fmt)


def main():
    a = argparse.ArgumentParser(description=__doc__)
    a.add_argument("ipa")
    a.add_argument("out", nargs="?")
    a.add_argument("--domain", default="rophix.lol")
    a.add_argument("--bundle-id", default="lol.rophix.app")
    a.add_argument("--name", default="Rophix")
    a.add_argument("--check", action="store_true")
    o = a.parse_args()
    new = o.domain.strip().lower()
    if any(len(new) != len(h) for h in HOSTS):
        sys.exit("%s must be %d characters: it replaces %s in place" % (new, len(HOSTS[0]), " / ".join(HOSTS)))
    if not o.check and not o.out:
        sys.exit("give an output path (or --check)")

    src = zipfile.ZipFile(o.ipa)
    apps = {n.split("/")[1] for n in src.namelist() if n.startswith("Payload/") and n.count("/") >= 2}
    if len(apps) != 1:
        sys.exit("expected one Payload/*.app, found %s" % sorted(apps))
    app = "Payload/%s/" % apps.pop()
    exe = plistlib.loads(src.read(app + "Info.plist"))["CFBundleExecutable"]
    # a FairPlay-encrypted binary would install and then die on launch: refuse it
    if encrypted(src.read(app + exe)):
        sys.exit("%s is FairPlay-encrypted (cryptid 1): it needs a decrypted dump" % exe)

    total, files, dropped = 0, 0, 0
    out = None if o.check else zipfile.ZipFile(o.out + ".tmp", "w", zipfile.ZIP_DEFLATED, compresslevel=6)
    for info in src.infolist():
        if DROP.match(info.filename):
            dropped += 1
            continue
        data = src.read(info) if not info.is_dir() else b""
        # binary roblox files (<roblox!) are lz4-compressed and some carry a SIGN chunk: DataModelPatch.rbxm is
        # verified at startup and a changed byte aborts the app ("No verified patch could be loaded"). leave them all.
        if not info.is_dir() and not info.filename.lower().endswith(SKIP_EXT) and not data.startswith(b"<roblox!"):
            if info.filename == app + "Info.plist":
                data = info_plist(data, new, o.bundle_id, o.name)
            data, n = swap(data, new)
            if n:
                total += n
                files += 1
        if out:
            zi = zipfile.ZipInfo(info.filename, info.date_time)
            # unix modes: dumps made on windows lose the executable bit, and installd won't launch a 0600 binary
            zi.create_system = 3
            mode = 0o40755 if info.is_dir() else 0o100755 if info.filename == app + exe else 0o100644
            zi.external_attr = (mode << 16) | (0x10 if info.is_dir() else 0)
            zi.compress_type = zipfile.ZIP_STORED if info.is_dir() else zipfile.ZIP_DEFLATED
            out.writestr(zi, data)
    print("%s -> %s: %d host strings in %d files, %d signature files dropped, bundle id %s" % (
        os.path.basename(o.ipa), new, total, files, dropped, o.bundle_id))
    if out:
        out.close()
        os.replace(o.out + ".tmp", o.out)
        print("wrote %s (unsigned)" % o.out)


def encrypted(macho):
    # fat or thin Mach-O: any LC_ENCRYPTION_INFO(_64) with cryptid != 0
    import struct
    def thin(off):
        magic = struct.unpack_from("<I", macho, off)[0]
        if magic not in (0xFEEDFACE, 0xFEEDFACF):
            return False
        ncmds = struct.unpack_from("<I", macho, off + 16)[0]
        p = off + (32 if magic == 0xFEEDFACF else 28)
        for _ in range(ncmds):
            cmd, size = struct.unpack_from("<II", macho, p)
            if cmd in (0x21, 0x2C) and struct.unpack_from("<I", macho, p + 16)[0] != 0:
                return True
            p += size
        return False
    if struct.unpack_from(">I", macho, 0)[0] == 0xCAFEBABE:
        n = struct.unpack_from(">I", macho, 4)[0]
        return any(thin(struct.unpack_from(">I", macho, 8 + i * 20 + 8)[0]) for i in range(n))
    return thin(0)


if __name__ == "__main__":
    main()
