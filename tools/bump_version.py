#!/usr/bin/env python3
"""
Keeps the version number in step across the files that carry it.

  python tools/bump_version.py --check           Report whether the files agree (used by CI). Exit 1 if not.
  python tools/bump_version.py 3.1.1-beta        Set the version in the source and the manifest.

The version lives in three places:
  HFQueueManager.cs   public const string AppVersion = "3.1.0-beta";
  app.manifest        <assemblyIdentity version="3.1.0.0" ...>   (numbers only, a fourth part of 0)
  CHANGELOG.md        the first "## v..." heading

Setting a version changes the source and the manifest only. Add the CHANGELOG entry by hand: it is the part that needs words.
Run from the repository root.
"""
import re
import sys

SOURCE = "HFQueueManager.cs"
MANIFEST = "app.manifest"
CHANGELOG = "CHANGELOG.md"

SRC_RE = re.compile(r'(AppVersion\s*=\s*")([^"]+)(")')
MAN_RE = re.compile(r'(<assemblyIdentity\s+version=")([0-9.]+)(")')
LOG_RE = re.compile(r'(?m)^##\s+v([0-9][^\s,(]*)')


def read(path):
    with open(path, encoding="utf-8", newline="") as fh:
        return fh.read()


def write(path, text):
    with open(path, "w", encoding="utf-8", newline="") as fh:
        fh.write(text)


def numeric_part(version):
    m = re.match(r"^(\d+)\.(\d+)\.(\d+)", version)
    if not m:
        raise ValueError("version must start with major.minor.patch, for example 3.1.1 or 3.1.1-beta")
    return m.group(1) + "." + m.group(2) + "." + m.group(3)


def versions():
    src = SRC_RE.search(read(SOURCE))
    man = MAN_RE.search(read(MANIFEST))
    log = LOG_RE.search(read(CHANGELOG))
    return (src.group(2) if src else None, man.group(2) if man else None, log.group(1) if log else None)


def check():
    src, man, log = versions()
    print("source    : %s" % src)
    print("manifest  : %s" % man)
    print("changelog : %s" % log)
    problems = []
    if not src or not man or not log:
        problems.append("a version could not be found in one of the files")
    else:
        if man != numeric_part(src) + ".0":
            problems.append("manifest version %s does not match source version %s (expected %s.0)" % (man, src, numeric_part(src)))
        if log != src:
            problems.append("the first CHANGELOG heading (v%s) does not match the source version (%s)" % (log, src))
    for p in problems:
        print("MISMATCH: " + p)
    if not problems:
        print("ok: versions agree")
    return 1 if problems else 0


def bump(new):
    numeric = numeric_part(new)
    src = read(SOURCE)
    if not SRC_RE.search(src):
        print("AppVersion not found in " + SOURCE)
        return 2
    write(SOURCE, SRC_RE.sub(lambda m: m.group(1) + new + m.group(3), src, count=1))
    man = read(MANIFEST)
    if not MAN_RE.search(man):
        print("assemblyIdentity version not found in " + MANIFEST)
        return 2
    write(MANIFEST, MAN_RE.sub(lambda m: m.group(1) + numeric + ".0" + m.group(3), man, count=1))
    print("Set source to %s and manifest to %s.0." % (new, numeric))
    print("Now add a '## v%s (date)' entry at the top of %s, then run: python tools/bump_version.py --check" % (new, CHANGELOG))
    return 0


def main(argv):
    if len(argv) != 2:
        print(__doc__)
        return 2
    if argv[1] == "--check":
        return check()
    try:
        numeric_part(argv[1])
    except ValueError as ex:
        print(ex)
        return 2
    return bump(argv[1])


if __name__ == "__main__":
    sys.exit(main(sys.argv))
