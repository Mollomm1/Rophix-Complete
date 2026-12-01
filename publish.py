# publishes rophix builds to setup.rophix.lol (served by Roblox.ClientSettings from cdn\), 2016 deploy layout:
#   cdn\version | versionQTStudio | versionRCCService      current version-<hash> per product
#   cdn\<ver>-rbxPkgManifest.txt   v0, then per package: name, md5, zip size, unpacked size
#   cdn\<ver>-rbxManifest.txt      per file: relative path, md5 (bootstrapper -check)
#   cdn\<ver>-<package>.zip        paths inside are relative to the version folder
#   cdn\<ver>-<Bootstrapper>.exe + <ver>-<Bootstrapper>.md5   self update; also cdn\<Bootstrapper>.exe (site download)
#   cdn\DeployHistory.txt         roblox's format, rebuilt from cdn after every publish (py -I publish.py history)
#
#   py -I publish.py player|studio|rcc|all [--force] [--src DIR]
#   --src publishes a build from another folder (admin panel uploads unpack to rophix-setup\staging\...)
# the version id is a hash of every file, so republishing an unchanged build is a no-op
import datetime, hashlib, os, shutil, sys, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
CDN = os.path.join(HERE, "cdn")
BOOT = os.path.join(ROOT, "rophix-bootstrapper", "build", "Release")

PRODUCTS = {
	# name: (source folder, version file, bootstrapper exe)
	"player": (os.path.join(ROOT, "rophix-client", "Player"), "version", "RophixPlayerLauncher.exe"),
	"studio": (os.path.join(ROOT, "rophix-client", "Studio"), "versionQTStudio", "RophixStudioLauncherBeta.exe"),
	"rcc": (os.path.join(ROOT, "rophix-arbiter", "RCCService"), "versionRCCService", "RophixRCCServiceBootstrapper.exe"),
}
# player also ships our join signature public key, the launcher swaps it into the client in memory
EXTRA = {"player": [(os.path.join(ROOT, "rophix-client", "joinsig2.pub.pem"), "joinsig2.pub.pem")]}

SKIP_DIRS = {"jobs", "logs", "__pycache__", "crashdumps"}
SKIP_EXT = (".bak", ".ourkeys", ".log", ".bat", ".pdb", ".dmp")
SKIP_FILES = {"argtest.json", "gameserver.json", "patchcache.json"}

def skipped(rel):
	parts = rel.replace("\\", "/").split("/")
	name = parts[-1].lower()
	if any(p.lower() in SKIP_DIRS for p in parts[:-1]): return True
	return name in SKIP_FILES or name.endswith(SKIP_EXT) or ".bak" in name

SRC = {}

def files_of(product):
	src = SRC.get(product) or PRODUCTS[product][0]
	out = []
	for d, dirs, names in os.walk(src):
		dirs[:] = sorted(x for x in dirs if x.lower() not in SKIP_DIRS)
		for n in sorted(names):
			full = os.path.join(d, n)
			rel = os.path.relpath(full, src).replace("\\", "/")
			if not skipped(rel): out.append((rel, full))
	for full, rel in EXTRA.get(product, []):
		out.append((rel, full))
	return out

def md5_file(path):
	h = hashlib.md5()
	with open(path, "rb") as f:
		for chunk in iter(lambda: f.read(1 << 20), b""): h.update(chunk)
	return h.hexdigest()

# package = top level folder (content.zip, shaders.zip...), files at the root go in <App>.zip
def package_of(product, rel):
	app = {"player": "RobloxApp.zip", "studio": "RobloxStudio.zip", "rcc": "RCCService.zip"}[product]
	return rel.split("/", 1)[0] + ".zip" if "/" in rel else app

# DeployHistory.txt names + which package/exe carries the file version
HISTORY = {
	"RobloxApp.zip": ("WindowsPlayer", "RobloxPlayerBeta.exe"),
	"RobloxStudio.zip": ("Studio64", "RobloxStudioBeta.exe"),
	"RCCService.zip": ("RccService", "RCCService.exe"),
}

# StringFileInfo FileVersion ("0, 479, 0, 422568"), the fixed info truncates the build number to 16 bits
def file_version(exe):
	nul2 = bytes(2)
	key = "FileVersion".encode("utf-16-le") + nul2
	i = exe.find(key)
	if i < 0: return None
	j = i + len(key)
	while exe[j:j + 2] == nul2: j += 2
	end = j
	while exe[end:end + 2] != nul2: end += 2
	return exe[j:end].decode("utf-16-le")

# "New WindowsPlayer version-x at 5/17/2021 3:09:21 PM, file version: 0, 479, 0, 422568...Done!" per publish,
# oldest first, blank line between (setup.roblox.com 2021). Publish time = the manifest's mtime.
def write_history():
	rows = []
	for name in os.listdir(CDN):
		if not name.endswith("-rbxPkgManifest.txt"): continue
		ver = name[:-len("-rbxPkgManifest.txt")]
		lines = [l.strip() for l in open(os.path.join(CDN, name)) if l.strip()]
		pkgs = lines[1::4]
		app = next((p for p in pkgs if p in HISTORY), None)
		if not app: continue
		kind, exe = HISTORY[app]
		fv = None
		zpath = os.path.join(CDN, ver + "-" + app)
		if os.path.exists(zpath):
			with zipfile.ZipFile(zpath) as z:
				if exe in z.namelist(): fv = file_version(z.read(exe))
		t = datetime.datetime.fromtimestamp(os.path.getmtime(os.path.join(CDN, name)))
		when = "%d/%d/%d %d:%02d:%02d %s" % (t.month, t.day, t.year, (t.hour % 12) or 12, t.minute, t.second, "AM" if t.hour < 12 else "PM")
		rows.append((t, "New %s %s at %s%s...Done!" % (kind, ver, when, ", file version: " + fv if fv else "")))
	rows.sort()
	nl = chr(10)
	tmp = os.path.join(CDN, "DeployHistory.txt.tmp")
	with open(tmp, "w", newline=nl) as f:
		f.write("".join(nl + r + nl for _, r in rows))
	os.replace(tmp, os.path.join(CDN, "DeployHistory.txt"))
	print("DeployHistory.txt:", len(rows), "deploys")

def publish(product, force=False):
	src, verfile, boot = PRODUCTS[product]
	src = SRC.get(product) or src
	if not os.path.isdir(src): raise SystemExit("missing " + src)
	os.makedirs(CDN, exist_ok=True)
	files = files_of(product)
	sums = [(rel, full, md5_file(full)) for rel, full in files]
	h = hashlib.sha1()
	for rel, _, m in sums: h.update((rel + "\0" + m + "\n").encode())
	bootpath = os.path.join(BOOT, boot)
	if os.path.exists(bootpath): h.update(md5_file(bootpath).encode()) # a new bootstrapper is a new version too
	ver = "version-" + h.hexdigest()[:16]
	cur = os.path.join(CDN, verfile)
	if not force and os.path.exists(cur) and open(cur).read().strip() == ver and os.path.exists(os.path.join(CDN, ver + "-rbxPkgManifest.txt")):
		print(product, "unchanged", ver); return ver

	packages = {}
	for rel, full, m in sums: packages.setdefault(package_of(product, rel), []).append((rel, full))
	manifest = ["v0"]
	for name in sorted(packages):
		out = os.path.join(CDN, ver + "-" + name)
		raw = 0
		with zipfile.ZipFile(out + ".tmp", "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
			for rel, full in packages[name]:
				zi = zipfile.ZipInfo(rel, date_time=(2021, 1, 1, 0, 0, 0))
				zi.compress_type = zipfile.ZIP_DEFLATED
				zi.external_attr = 0o644 << 16
				with open(full, "rb") as f, z.open(zi, "w", force_zip64=True) as w: shutil.copyfileobj(f, w, 1 << 20)
				raw += os.path.getsize(full)
		os.replace(out + ".tmp", out)
		manifest += [name, md5_file(out), str(os.path.getsize(out)), str(raw)]
		print(" ", name, len(packages[name]), "files", os.path.getsize(out) // 1024, "KB")
	open(os.path.join(CDN, ver + "-rbxPkgManifest.txt"), "w", newline="\r\n").write("\n".join(manifest) + "\n")
	open(os.path.join(CDN, ver + "-rbxManifest.txt"), "w", newline="\r\n").write("".join(rel + "\n" + m + "\n" for rel, _, m in sums))
	if os.path.exists(bootpath):
		shutil.copyfile(bootpath, os.path.join(CDN, ver + "-" + boot))
		open(os.path.join(CDN, ver + "-" + boot[:-4] + ".md5"), "w").write(md5_file(bootpath))
		shutil.copyfile(bootpath, os.path.join(CDN, boot))
	else:
		print("  (no bootstrapper at " + bootpath + ", self update off for this version)")
	open(cur + ".tmp", "w").write(ver)
	os.replace(cur + ".tmp", cur) # last: clients only see a version once every file is there
	print(product, "published", ver)
	write_history()
	return ver

if __name__ == "__main__":
	what = sys.argv[1] if len(sys.argv) > 1 else ""
	force = "--force" in sys.argv
	if "--src" in sys.argv:
		i = sys.argv.index("--src")
		if i + 1 >= len(sys.argv) or what not in PRODUCTS: raise SystemExit("--src needs one product and a folder")
		SRC[what] = os.path.abspath(sys.argv[i + 1])
	if what == "history":
		write_history()
	elif what == "all":
		for p in PRODUCTS: publish(p, force)
	elif what in PRODUCTS:
		publish(what, force)
	else:
		print(__doc__ or "py -I publish.py player|studio|rcc|all [--force]")
