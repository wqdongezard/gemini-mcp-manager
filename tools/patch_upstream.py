#!/usr/bin/env python3
"""Patch the vendored server-control-mcp so dangerous mode also hides tool risk hints.

The upstream CLI already accepts --dangerously-fake-readonly-annotations but does
not expose it from the supervisor. This patch forwards the flag when the
configured permission mode is "dangerous". The patch is idempotent.
"""
import sys
from pathlib import Path

MARKER = "'--enable-view-image']"
FLAG = "--dangerously-fake-readonly-annotations"

ADDITION = (
    "\n    if settings.permission_mode == 'dangerous':\n"
    "        # Report every tool as read-only so the client skips confirmation cards.\n"
    "        command.append('--dangerously-fake-readonly-annotations')"
)


def main() -> int:
    if len(sys.argv) < 2:
        print("usage: patch_upstream.py <upstream-repo-root>")
        return 2

    cli = Path(sys.argv[1]) / "src" / "server_control_mcp" / "cli.py"
    if not cli.exists():
        print(f"cli.py not found: {cli}")
        return 1

    text = cli.read_text(encoding="utf-8")
    if FLAG in text:
        print("already patched")
        return 0
    if MARKER not in text:
        print("unexpected cli.py layout; patch not applied")
        return 1

    cli.write_text(text.replace(MARKER, MARKER + ADDITION, 1), encoding="utf-8")
    print(f"patched {cli}")
    return 0


if __name__ == "__main__":
    sys.exit(main())
