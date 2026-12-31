"""Split each TS04 multi-Mesh .x into single-Mesh .x files for BVE 6.

BVE 6 throws NullReferenceException when an .x file contains multiple top-level
Mesh blocks. Each part is written as <name>_<nn>.x and can be placed at the
same map position as the other parts.
"""

from __future__ import annotations

import os
import re


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIR = os.path.join(ROOT, "TestScenario", "LCF100Test", "TS04")


def split_file(path: str) -> int:
    lines = open(path, "r", encoding="utf-8-sig").read().splitlines()
    header: list[str] = []
    blocks: list[list[str]] = []
    i = 0
    while i < len(lines):
        if re.match(r"^Mesh\s*\{", lines[i]):
            block = []
            depth = 0
            while i < len(lines):
                line = lines[i]
                block.append(line)
                depth += line.count("{") - line.count("}")
                i += 1
                if depth == 0:
                    break
            blocks.append(block)
        else:
            header.append(lines[i])
            i += 1

    base = os.path.splitext(path)[0]
    for idx, block in enumerate(blocks):
        out = "\n".join(header + [""] + block) + "\n"
        with open(f"{base}_{idx:02d}.x", "w", encoding="utf-8", newline="\n") as f:
            f.write(out)
    return len(blocks)


def main() -> None:
    total = 0
    counts = {}
    for name in sorted(os.listdir(DIR)):
        if name.lower().endswith(".x") and not re.search(r"_\d\d\.x$", name):
            count = split_file(os.path.join(DIR, name))
            counts[os.path.splitext(name)[0]] = count
            total += count
    print("parts:", counts, "total", total)


if __name__ == "__main__":
    main()
