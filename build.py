"""Build, check and install dist/BoonOverlay.exe, even while the overlay is running. Requires the .NET SDK."""
import glob, os, shutil, subprocess, sys, time
os.chdir(os.path.dirname(os.path.abspath(__file__)))
subprocess.run(["dotnet", "build", "app", "-c", "Release", "-v", "q", "-nologo"], check=True)
os.makedirs("dist", exist_ok=True)
built = os.path.abspath("app/bin/Release/net48/BoonOverlay.exe")
target = os.path.abspath("dist/BoonOverlay.exe")
report = os.path.abspath("dist/check.txt")
# Check first, so a failing build never replaces the working exe.
code = subprocess.run([built, "--check", report] + sys.argv[1:]).returncode
print(open(report, encoding="utf-8-sig").read())
if code:
    sys.exit(code)
# Windows cannot overwrite a running exe but can move it within the drive.
# Keep old copies out of dist, where one could be started by mistake.
attic = os.path.abspath("app/bin/old")
os.makedirs(attic, exist_ok=True)
for old in glob.glob(os.path.join(attic, "*.exe")):
    try:
        os.remove(old)
    except OSError:
        pass  # still running
for old in glob.glob("dist/BoonOverlay.old-*.exe"):
    os.replace(old, os.path.join(attic, os.path.basename(old)))
kept = os.path.join(attic, "BoonOverlay.old-%d.exe" % time.time())
if os.path.exists(target):
    os.rename(target, kept)
try:
    shutil.copy(built, target)
except OSError:
    if os.path.exists(kept):
        os.replace(kept, target)
    raise
for old in glob.glob(os.path.join(attic, "*.exe")):
    try:
        os.remove(old)
    except OSError:
        print("An old version of the overlay is still running. Quit it and start the new one.")
print(target)
