#!/usr/bin/env python3
"""
Static sanity checks for HFQueueManager.cs. No compiler needed, so it runs on any OS and in CI.

It catches the mistakes that are easy to make when editing a large single-file C# program by hand:

  1. Unbalanced (), {} or [] (string literals, character literals and comments are ignored).
  2. C# 6+ syntax. The project is built with the csc.exe that ships with Windows, which only understands C# 5.
  3. Methods declared twice with the same name and parameter types in the same class.
  4. Cells["Name"] lookups that name a column the grid does not have (the 3.0.13 startup crash).

This is NOT a compiler. A clean result means "no obvious mistakes", not "it builds". Run build.bat on Windows for that.

Usage:  python tools/static_check.py [path/to/HFQueueManager.cs]
Exit code: 0 = clean, 1 = problems found, 2 = file not readable.
"""
import re
import sys


def strip_code(src):
    """Return src with comments, strings and char literals replaced by spaces (newlines kept, so positions line up)."""
    out = []
    i = 0
    n = len(src)
    while i < n:
        c = src[i]
        two = src[i:i + 2]
        if two == "//":
            j = src.find("\n", i)
            j = n if j < 0 else j
            out.append(" " * (j - i))
            i = j
        elif two == "/*":
            j = src.find("*/", i + 2)
            j = n if j < 0 else j + 2
            out.append("".join(ch if ch == "\n" else " " for ch in src[i:j]))
            i = j
        elif c == "@" and src[i + 1:i + 2] == '"' or (c == "$" and src[i + 1:i + 3] == '@"') or (two == '@$' and src[i + 2:i + 3] == '"'):
            # verbatim string: "" is an escaped quote
            start = i
            i = src.index('"', i) + 1
            while i < n:
                if src[i] == '"':
                    if src[i + 1:i + 2] == '"':
                        i += 2
                        continue
                    i += 1
                    break
                i += 1
            seg = src[start:i]
            out.append("".join(ch if ch == "\n" else " " for ch in seg))
        elif c == "$" and src[i + 1:i + 2] == '"':
            # keep the "$" visible: interpolated strings are C# 6
            out.append("$")
            i += 1
        elif c == '"':
            j = i + 1
            while j < n and src[j] != '"':
                if src[j] == "\\":
                    j += 1
                j += 1
            out.append('"' + " " * max(0, j - i - 1) + '"')
            i = j + 1
        elif c == "'":
            j = i + 1
            while j < n and src[j] != "'":
                if src[j] == "\\":
                    j += 1
                j += 1
            out.append("'" + " " * max(0, j - i - 1) + "'")
            i = j + 1
        else:
            out.append(c)
            i += 1
    return "".join(out)


def line_of(text, pos):
    return text.count("\n", 0, pos) + 1


def check_balance(code):
    problems = []
    pairs = {")": "(", "}": "{", "]": "["}
    stack = []
    for idx, ch in enumerate(code):
        if ch in "({[":
            stack.append((ch, idx))
        elif ch in ")}]":
            if not stack or stack[-1][0] != pairs[ch]:
                problems.append("line %d: unexpected '%s'" % (line_of(code, idx), ch))
                return problems
            stack.pop()
    for ch, idx in stack[-5:]:
        problems.append("line %d: '%s' is never closed" % (line_of(code, idx), ch))
    return problems


CSHARP6_PATTERNS = [
    (r"\?\.", "null-conditional '?.' (C# 6)"),
    (r"\?\[", "null-conditional '?[' (C# 6)"),
    (r"\$\"", "interpolated string (C# 6)"),
    (r"\bnameof\s*\(", "nameof (C# 6)"),
    (r"\bout\s+var\b", "'out var' (C# 7)"),
    (r"\busing\s+static\b", "'using static' (C# 6)"),
    (r"\bcatch\s*(\([^)]*\))?\s*when\b", "exception filter (C# 6)"),
    (r"\{\s*get;\s*(set;\s*)?\}\s*=", "auto-property initializer (C# 6)"),
    (r"\b(?:is|case)\s+[A-Za-z_][\w.<>]*\s+[a-z_]\w*\s*(?:\)|&&|\|\||:)", "pattern matching (C# 7)"),
]


def check_csharp5(code):
    problems = []
    for pat, label in CSHARP6_PATTERNS:
        for m in re.finditer(pat, code):
            problems.append("line %d: %s" % (line_of(code, m.start()), label))
    return problems


NOT_A_TYPE = set("return new else throw in is as await case yield goto using lock if for foreach while switch catch fixed default typeof sizeof".split())
NOT_A_METHOD = set("if for foreach while switch catch using lock fixed delegate return typeof sizeof default checked unchecked new".split())


def check_duplicates(code):
    # Track which class each position belongs to.
    class_decl = [(m.start(), m.group(1)) for m in re.finditer(r"\b(?:class|struct|interface|enum)\s+([A-Za-z_]\w*)", code)]
    scopes = []          # (name, depth_inside)
    owner_at = {}        # position of '{' -> class name for class bodies
    pending = None
    di = 0
    depth = 0
    owner = []           # stack aligned with depth
    owner_for_pos = []
    decl_iter = iter(class_decl)
    nxt = next(decl_iter, None)
    cur_owner = ""
    stack = []
    positions = []
    for idx, ch in enumerate(code):
        while nxt is not None and nxt[0] <= idx:
            pending = nxt[1]
            nxt = next(decl_iter, None)
        if ch == "{":
            stack.append(pending if pending else None)
            if pending:
                pending = None
        elif ch == "}":
            if stack:
                stack.pop()
        elif ch == ";" and pending:
            pending = None
        positions.append(None)
    # Second pass: find method declarations and their owner by replaying the stack.
    method_re = re.compile(r"(?<![\w.])([A-Za-z_]\w*)\s*\(([^()]*)\)\s*(?:where\s[^{;]*)?\{")
    starts = {m.start(): m for m in method_re.finditer(code)}
    seen = {}
    problems = []
    stack = []
    pending = None
    nxt_i = 0
    for idx, ch in enumerate(code):
        while nxt_i < len(class_decl) and class_decl[nxt_i][0] <= idx:
            pending = class_decl[nxt_i][1]
            nxt_i += 1
        if idx in starts:
            m = starts[idx]
            name = m.group(1)
            before = code[max(0, idx - 80):idx]
            prev_word = re.search(r"([A-Za-z_][\w]*)\s*$", before)
            looks_typed = bool(re.search(r"[\w>\]?]\s+$", before)) and not (prev_word and prev_word.group(1) in NOT_A_TYPE)
            stmt_start = before.rstrip()
            is_assign = stmt_start.endswith("=") or stmt_start.endswith(".") or stmt_start.endswith("(") or stmt_start.endswith(",")
            if name not in NOT_A_METHOD and looks_typed and not is_assign:
                owners = [s for s in stack if s]
                cls = owners[-1] if owners else ""
                params = []
                for p in m.group(2).split(","):
                    toks = [t for t in p.split() if t not in ("ref", "out", "params", "this")]
                    params.append(" ".join(toks[:-1]) if len(toks) > 1 else " ".join(toks))
                key = (cls, name, "|".join(params))
                if key in seen:
                    problems.append("line %d: '%s' is declared again in %s (first at line %d)" % (line_of(code, idx), name, cls or "?", seen[key]))
                else:
                    seen[key] = line_of(code, idx)
        if ch == "{":
            stack.append(pending if pending else None)
            if pending:
                pending = None
        elif ch == "}":
            if stack:
                stack.pop()
        elif ch == ";" and pending:
            pending = None
    return problems


def check_grid_columns(src):
    """A method that touches exactly one grid with named columns must only use Cells["X"] names that grid defines.
    This catches the 3.0.13 crash: gridRepos has an "Org" column, but code asked for "OrgFolder" (a gridFolders column)."""
    problems = []
    cols = {}
    for m in re.finditer(r'\b(grid[A-Za-z]*)\.Columns\.Add\("([A-Za-z0-9_]+)"', src):
        cols.setdefault(m.group(1), set()).add(m.group(2))
    if not cols:
        return problems
    code = strip_code_keep_strings(src)
    for m in re.finditer(r'(?m)^[ \t]*(?:(?:public|private|protected|internal|static|override|virtual)\s+)*[A-Za-z_][\w<>\[\],\.]*\s+([A-Za-z_]\w*)\s*\([^;{}]*\)\s*\n?[ \t]*\{', code):
        start = m.end() - 1
        depth = 0
        i = start
        while i < len(code):
            if code[i] == "{":
                depth += 1
            elif code[i] == "}":
                depth -= 1
                if depth == 0:
                    break
            i += 1
        body = code[start:i + 1]
        used = [g for g in cols if re.search(r'\b' + g + r'\b', body)]
        if len(used) != 1:
            continue
        for c in re.finditer(r'Cells\["([A-Za-z0-9_]+)"\]', body):
            if c.group(1) not in cols[used[0]]:
                msg = "%s uses Cells[\"%s\"] but %s has no such column (has: %s)" % (
                    m.group(1), c.group(1), used[0], ", ".join(sorted(cols[used[0]])))
                if msg not in problems:
                    problems.append(msg)
    return problems


def strip_code_keep_strings(src):
    """Like strip_code, but keeps string literals so Cells["X"] names stay visible; comments are blanked."""
    out = []
    i = 0
    n = len(src)
    while i < n:
        two = src[i:i + 2]
        c = src[i]
        if two == "//":
            j = src.find("\n", i)
            j = n if j < 0 else j
            out.append(" " * (j - i))
            i = j
        elif two == "/*":
            j = src.find("*/", i + 2)
            j = n if j < 0 else j + 2
            out.append("".join(ch if ch == "\n" else " " for ch in src[i:j]))
            i = j
        elif c == '"':
            j = i + 1
            while j < n and src[j] != '"':
                j += 2 if src[j] == "\\" else 1
            out.append(src[i:j + 1])
            i = j + 1
        elif c == "'":
            j = i + 1
            while j < n and src[j] != "'":
                j += 2 if src[j] == "\\" else 1
            out.append(" " * (j + 1 - i))
            i = j + 1
        else:
            out.append(c)
            i += 1
    return "".join(out)


def main():
    path = sys.argv[1] if len(sys.argv) > 1 else "HFQueueManager.cs"
    try:
        with open(path, encoding="utf-8") as fh:
            src = fh.read()
    except OSError as ex:
        print("cannot read %s: %s" % (path, ex))
        return 2
    code = strip_code(src)
    results = [
        ("brackets balanced", check_balance(code)),
        ("C# 5 syntax only", check_csharp5(code)),
        ("no duplicate methods", check_duplicates(code)),
        ("grid cell names exist", check_grid_columns(src)),
    ]
    bad = 0
    print("%s: %d lines" % (path, src.count("\n") + 1))
    for label, problems in results:
        if problems:
            bad += len(problems)
            print("FAIL  " + label)
            for p in problems[:25]:
                print("      " + p)
        else:
            print("ok    " + label)
    counts = {c: code.count(c) for c in "(){}[]"}
    print("counts: () %d/%d  {} %d/%d  [] %d/%d" % (counts["("], counts[")"], counts["{"], counts["}"], counts["["], counts["]"]))
    print("This is a static check only. It does not compile the program; run build.bat on Windows for that.")
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
