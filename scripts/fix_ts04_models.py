"""Make the TS04 text .x models loadable by BVE 6.

BVE 6 expects a Header block and a TextureFilename in each Material. The
original Trackside04_BVE files are valid DirectX text meshes but omit both,
which causes a NullReferenceException in BVE's model loader.
"""

from __future__ import annotations

import os
import re
import shutil

from PIL import Image


ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIR = os.path.join(ROOT, "TestScenario", "LCF100Test", "TS04")


def fix_file(path: str) -> None:
    text = open(path, "r", encoding="utf-8-sig").read()
    # BVE's DirectX text loader expects anonymous Mesh blocks.
    text = re.sub(r"(?m)^Mesh\s+\S+\s*\{", "Mesh {", text)
    if "Header {" not in text:
        lines = text.splitlines()
        # Insert after the xof header.
        lines[1:1] = ["", "Header {", " 1;", " 0;", " 1;", "}", ""]
        text = "\n".join(lines) + "\n"

    if "TextureFilename" not in text:
        out = []
        inside = False
        depth = 0
        for line in text.splitlines():
            if not inside and re.match(r"^\s*Material\s*\{", line):
                inside = True
                depth = line.count("{") - line.count("}")
                out.append(line)
                continue
            if inside:
                if line.strip() == "}" and depth == 1:
                    out.append('  TextureFilename {')
                    out.append('   "ts04_white.png";')
                    out.append("  }")
                    out.append(line)
                    inside = False
                    depth = 0
                    continue
                depth += line.count("{") - line.count("}")
            out.append(line)
        text = "\n".join(out) + "\n"
    if "MeshTextureCoords" not in text:
        lines = text.splitlines()
        out = []
        i = 0
        while i < len(lines):
            line = lines[i]
            mesh_match = re.match(r"^Mesh\s+(\S+)\s*\{", line)
            if not mesh_match:
                out.append(line)
                i += 1
                continue
            # Collect one top-level Mesh block (including nested blocks).
            block = [line]
            depth = line.count("{") - line.count("}")
            i += 1
            while i < len(lines) and depth > 0:
                block.append(lines[i])
                depth += lines[i].count("{") - lines[i].count("}")
                i += 1
            # Vertex count is the first non-empty line after Mesh {.
            count = None
            for candidate in block[1:]:
                m = re.match(r"^\s*(\d+)\s*;", candidate)
                if m:
                    count = int(m.group(1))
                    break
            if count is not None and block[-1].strip() == "}":
                uv = ["MeshTextureCoords {", f"{count};"]
                for k in range(count):
                    suffix = ";;" if k == count - 1 else ";,"
                    uv.append(f"0.0000000;0.0000000{suffix}")
                uv.append("}")
                block = block[:-1] + uv + [block[-1]]
            out.extend(block)
        text = "\n".join(out) + "\n"
    with open(path, "w", encoding="utf-8", newline="\n") as f:
        f.write(text)


def main() -> None:
    # A tiny white texture for the untextured TS04 materials.
    Image.new("RGB", (8, 8), (255, 255, 255)).save(os.path.join(DIR, "ts04_white.png"))
    for name in sorted(os.listdir(DIR)):
        if name.lower().endswith(".x"):
            fix_file(os.path.join(DIR, name))
            print("fixed", name)


if __name__ == "__main__":
    main()
