#!/usr/bin/env python3
"""Repository checks for YAFE that do not need Unity.

Run from anywhere:  python3 -I Scripts/check_repo.py
Exit code 0 when every check passes, 1 otherwise. CI runs the same script.

Checks:
  1. No tracked files in Unity-generated folders (Library/, Temp/, Logs/, ...).
  2. No tracked file larger than MAX_MB.
  3. Every asset under Assets/ has a tracked .meta, and every .meta has its asset.
  4. No GUID is used by two .meta files.
  5. Every .jslib/.jspre plugin and every WebGL template .js file is valid JavaScript (needs node; skipped without it).
  6. Every web app manifest in a WebGL template is valid JSON, has the fields an installable app needs, and its
     icons exist.
  7. Every compiled library and font is in THIRD_PARTY.md with its SHA-256, and every file of that list exists.
"""
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile

MAX_MB = 10
GENERATED_DIRS = ("Library/", "Temp/", "Obj/", "Logs/", "UserSettings/", "Build/", "Builds/", "MemoryCaptures/")

root = subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True, check=True,
                      cwd=os.path.dirname(os.path.abspath(__file__))).stdout.strip()
os.chdir(root)
files = subprocess.run(["git", "ls-files", "-z"], capture_output=True, check=True).stdout.decode().split("\0")
files = [f for f in files if f]
failures = []


def fail(check, items, limit=20):
    failures.append(check)
    print(f"FAIL {check}: {len(items)}")
    for item in items[:limit]:
        print(f"  {item}")
    if len(items) > limit:
        print(f"  ... and {len(items) - limit} more")


# 1. Generated folders
generated = [f for f in files if f.startswith(GENERATED_DIRS)]
if generated:
    fail("tracked files in Unity-generated folders", generated)
else:
    print("ok   no tracked files in Unity-generated folders")

# 2. Large files
large = []
for f in files:
    if os.path.isfile(f):
        size = os.path.getsize(f)
        if size > MAX_MB * 1024 * 1024:
            large.append(f"{f} ({size / 1048576:.1f} MB)")
if large:
    fail(f"tracked files larger than {MAX_MB} MB", large)
else:
    print(f"ok   no tracked file larger than {MAX_MB} MB")


# 3. .meta pairs. Unity skips hidden names and names that end with "~".
def unity_ignores(path):
    return any(part.startswith(".") or part.endswith("~") for part in path.split("/"))


assets = [f for f in files if f.startswith("Assets/") and not unity_ignores(f)]
metas = {f for f in assets if f.endswith(".meta")}
plain = [f for f in assets if not f.endswith(".meta")]
dirs = set()
for f in plain:
    parts = f.split("/")
    for k in range(2, len(parts)):
        dirs.add("/".join(parts[:k]))

missing_meta = sorted(p + ".meta" for p in list(plain) + list(dirs) if p + ".meta" not in metas)
existing = set(plain) | dirs
orphan_meta = sorted(m for m in metas if m[:-5] not in existing)
if missing_meta:
    fail("assets without a tracked .meta", missing_meta)
else:
    print(f"ok   every asset has a .meta ({len(plain)} files, {len(dirs)} folders)")
if orphan_meta:
    fail(".meta files without their asset", orphan_meta)
else:
    print("ok   no orphan .meta files")

# 4. Duplicate GUIDs
guid_re = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.M)
owners = {}
for m in sorted(metas):
    with open(m, encoding="utf-8", errors="replace") as handle:
        found = guid_re.search(handle.read())
    if found:
        owners.setdefault(found.group(1), []).append(m)
duplicates = [f"{g}: {', '.join(paths)}" for g, paths in owners.items() if len(paths) > 1]
if duplicates:
    fail("GUIDs used by more than one .meta", duplicates)
else:
    print(f"ok   {len(owners)} unique GUIDs")

# 5. JavaScript plugins
plugins = [f for f in files if f.lower().endswith((".jslib", ".jspre"))
           or (f.startswith("Assets/WebGLTemplates/") and f.lower().endswith(".js"))]
node = shutil.which("node")
if not node:
    print(f"skip node not found; {len(plugins)} JavaScript plugins not checked")
else:
    bad = []
    with tempfile.TemporaryDirectory() as tmp:
        for f in plugins:
            copy = os.path.join(tmp, os.path.basename(f) + ".js")
            shutil.copyfile(f, copy)
            result = subprocess.run([node, "--check", copy], capture_output=True, text=True)
            if result.returncode != 0:
                lines = result.stderr.strip().splitlines()
                reason = next((line for line in lines if "Error" in line), "syntax error")
                bad.append(f"{f}: {reason}")
    if bad:
        fail("JavaScript plugins with syntax errors", bad)
    else:
        print(f"ok   {len(plugins)} JavaScript files parse")

# 6. Web app manifests
manifests = [f for f in files if f.startswith("Assets/WebGLTemplates/") and f.endswith(".webmanifest")]
problems = []
for m in manifests:
    try:
        with open(m, encoding="utf-8") as handle:
            data = json.load(handle)
    except (OSError, ValueError) as e:
        problems.append(f"{m}: not valid JSON ({e})")
        continue
    for key in ("name", "short_name", "start_url", "display", "icons"):
        if not data.get(key):
            problems.append(f"{m}: missing {key}")
    sizes = set()
    for icon in data.get("icons", []):
        path = os.path.normpath(os.path.join(os.path.dirname(m), icon.get("src", "")))
        if path not in files:
            problems.append(f"{m}: icon {icon.get('src')} is not a tracked file")
        sizes.update(icon.get("sizes", "").split())
    for size in ("192x192", "512x512"):
        if size not in sizes:
            problems.append(f"{m}: no {size} icon")
if problems:
    fail("web app manifest problems", problems)
else:
    print(f"ok   {len(manifests)} web app manifests are complete")

# 7. Third-party binaries. The first bytes decide, not the name: a macOS bundle has a library without an extension.
BINARY_STARTS = (
    b"MZ",                                                          # Windows and .NET libraries
    b"\x7fELF",                                                     # Linux and Android libraries
    b"\xcf\xfa\xed\xfe", b"\xce\xfa\xed\xfe",                      # macOS and iOS libraries
    b"\xca\xfe\xba\xbe", b"\xca\xfe\xba\xbf",                      # the same for more than one processor, Java classes
    b"BC\xc0\xde",                                                 # LLVM bitcode
    b"!<arch>\n",                                                   # static libraries
    b"PK\x03\x04",                                                  # .aar, .jar and other zip files
    b"\x00asm",                                                     # WebAssembly
    b"\x00\x01\x00\x00", b"OTTO", b"ttcf", b"true", b"wOFF", b"wOF2",   # fonts
)
THIRD_PARTY = "THIRD_PARTY.md"
binaries = {}
for f in files:
    if not os.path.isfile(f):
        continue
    with open(f, "rb") as handle:
        data = handle.read(1024)
        if data.startswith(BINARY_STARTS) and b"\0" in data:
            handle.seek(0)
            binaries[f] = hashlib.sha256(handle.read()).hexdigest()
listed = {}
if THIRD_PARTY in files and os.path.isfile(THIRD_PARTY):
    with open(THIRD_PARTY, encoding="utf-8") as handle:
        # A row: | `path` | ... | `sha-256` |
        listed = dict(re.findall(r"^\| `([^`]+)` \|.*\| `([0-9a-f]{64})` \|\s*$", handle.read(), re.M))
problems = [f"{f}: not in {THIRD_PARTY} (SHA-256 {binaries[f]})" for f in sorted(binaries) if f not in listed]
problems += [f"{f}: the SHA-256 is {binaries[f]}, not the one in {THIRD_PARTY}" for f in sorted(binaries)
             if f in listed and listed[f] != binaries[f]]
problems += [f"{f}: in {THIRD_PARTY} but not a tracked binary" for f in sorted(listed) if f not in binaries]
if problems:
    fail("third-party binaries that do not match their list", problems)
else:
    print(f"ok   {len(binaries)} third-party binaries match {THIRD_PARTY}")

print("RESULT " + ("FAIL" if failures else "PASS"))
sys.exit(1 if failures else 0)
