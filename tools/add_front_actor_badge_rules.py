#!/usr/bin/env python3
"""Adds the rules of the actor badges of the tickets to every theme of the front.

The block is the same in every theme: the colours come from the variables of the theme, the same
way the avatar of the header does (TOWER-M2 design 7.1).
"""
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parents[1]
THEMES = ROOT / "src" / "TowerPhp" / "Presentation" / "Front" / "Themes"

ANCHOR = ".badge-full {"

BLOCK = """
/* The badges of the actors of a ticket (TOWER-M2 design 6.4): the five roles, in their order. */
.actor-badges {
  display: flex;
  flex-wrap: wrap;
  align-items: center;
  gap: .375rem;
  margin: -.25rem 0 1rem;
}
.actor-badge {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 1.5rem;
  height: 1.5rem;
  border-radius: 999px;
  background: var(--avatar-bg);
  color: var(--avatar-ink);
  font-size: .75rem;
  font-weight: 700;
  line-height: 1;
  overflow: hidden;
}
.actor-badge-letter { display: inline-block; }
.actor-badge-image {
  display: block;
  width: 100%;
  height: 100%;
  object-fit: cover;
  border-radius: 999px;
}
.actor-badge-empty {
  background: var(--line);
  color: var(--ink-soft);
  border: 1px solid var(--line);
}
.actor-badges-small { margin: 0; gap: .25rem; }
.actor-badges-small .actor-badge { width: 1.125rem; height: 1.125rem; font-size: .625rem; }
"""


def main() -> int:
    for path in sorted(THEMES.glob("*.css")):
        text = path.read_text(encoding="utf-8")
        if ".actor-badges {" in text:
            print(f"skip {path.name}")
            continue
        lines = text.splitlines(keepends=True)
        index = None
        for position, line in enumerate(lines):
            if line.startswith(ANCHOR):
                index = position
                break
        if index is None:
            print(f"anchor not found in {path.name}")
            return 1
        lines.insert(index + 1, BLOCK)
        path.write_text("".join(lines), encoding="utf-8")
        print(f"updated {path.name}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
