"""No file the mod writes may start with a UTF-8 byte order mark.

`Encoding.UTF8` in .NET writes EF BB BF at the start of a new file. The runner reads the mod's files as plain utf-8, so
in Season 1 (2026-12) it dropped the first JSON line of every day_NNN.jsonl and could read no day_NNN_summary.json and
no stats file at all. Files are written with `AgentLog.Utf8NoBom` (or the default encoding, which has no BOM); this
checks the C# source, so a new writer with `Encoding.UTF8` fails here without a game or a compiler.
"""

from __future__ import annotations

import re
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
MOD_DIR = ROOT / "mod" / "StardewMCP"

# a file write whose arguments name Encoding.UTF8: File.WriteAllText / AppendAllText / WriteAllLines / AppendAllLines,
# File.WriteAllTextAsync and friends, and a StreamWriter made with it
WRITER = re.compile(
    r"\b(?:File\.(?:WriteAll|AppendAll)(?:Text|Lines)(?:Async)?|new\s+StreamWriter)\s*\((?P<args>[^;]*?)\)\s*;",
    re.S)


def bom_writers(text: str) -> list[str]:
    return [m.group(0) for m in WRITER.finditer(text) if re.search(r"\bEncoding\.UTF8\b", m.group("args"))]


def test_finds_a_writer_with_encoding_utf8():
    assert bom_writers('File.WriteAllText(path, text, Encoding.UTF8);')
    assert bom_writers('File.AppendAllText(DayFile(e.Day), JsonSerializer.Serialize(e, Json) + "\\n", Encoding.UTF8);')
    assert bom_writers('using var w = new StreamWriter(path, true, System.Text.Encoding.UTF8);')


def test_leaves_readers_and_no_bom_writers_alone():
    assert not bom_writers('File.WriteAllText(path, text, AgentLog.Utf8NoBom);')
    assert not bom_writers('File.WriteAllText(path, text);')
    assert not bom_writers('var s = File.ReadAllText(path, Encoding.UTF8);')
    assert not bom_writers('using var r = new StreamReader(stream, Encoding.UTF8);')


def test_the_mod_writes_no_file_with_a_bom():
    found = []
    for f in sorted(MOD_DIR.rglob("*.cs")):
        if "bin" in f.parts or "obj" in f.parts:
            continue
        for call in bom_writers(f.read_text(encoding="utf-8-sig")):
            found.append(f"{f.relative_to(ROOT)}: {' '.join(call.split())}")
    assert not found, "write with AgentLog.Utf8NoBom instead of Encoding.UTF8:\n" + "\n".join(found)
