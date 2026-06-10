"""
patch_dll.py
Patches IsOccludedToCamera in RealAntennas.dll to return false (disables
the broken camera-occlusion check that makes ground station icons flicker).

Usage:
    python patch_dll.py [--dry-run]

Output:
    GameData/GonsyPatch/RealAntennas_patched.dll  (never touches the original)
"""

import sys
import shutil
import struct
from pathlib import Path

SCRIPT_DIR   = Path(__file__).parent
GAMEDATA_DIR = SCRIPT_DIR.parent
SRC_DLL      = GAMEDATA_DIR / "RealAntennas" / "Plugins" / "RealAntennas.dll"
DST_DLL      = SCRIPT_DIR / "RealAntennas_patched.dll"

DRY_RUN = "--dry-run" in sys.argv

# ---------------------------------------------------------------------------
# IL byte patterns
# ---------------------------------------------------------------------------
# Buggy tail of IsOccludedToCamera (14 bytes + ret):
#   ldc.r8 90.0   = 23  00 00 00 00 00 80 56 40  (9 bytes)
#   cgt.un        = FE 0A                          (2 bytes)
#   ldc.i4.0      = 16                             (1 byte)
#   ceq           = FE 01                          (2 bytes)
#   ret           = 2A                             (1 byte)
ORIGINAL_TAIL = bytes([
    0x23, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x56, 0x40,  # ldc.r8 90.0
    0xFE, 0x03,                                              # cgt.un
    0x16,                                                    # ldc.i4.0
    0xFE, 0x01,                                              # ceq
    0x2A,                                                    # ret
])

# Patched tail — same length, returns false:
#   pop           = 26   (discard the double Angle() left on stack)
#   ldc.i4.0      = 16   (push false)
#   nop × 12      = 00×12
#   ret           = 2A
PATCHED_TAIL = bytes([
    0x26,                                                    # pop
    0x16,                                                    # ldc.i4.0
    0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00,        # nop × 8
    0x00, 0x00, 0x00, 0x00,                                  # nop × 4
    0x2A,                                                    # ret
])

assert len(ORIGINAL_TAIL) == len(PATCHED_TAIL), "Length mismatch — patch is broken"

# ---------------------------------------------------------------------------
# Also locate the method name in metadata for sanity verification
# ---------------------------------------------------------------------------
METHOD_NAME = b"IsOccludedToCamera"


def find_all(data: bytes, pattern: bytes) -> list[int]:
    positions = []
    start = 0
    while True:
        idx = data.find(pattern, start)
        if idx == -1:
            break
        positions.append(idx)
        start = idx + 1
    return positions


def main():
    if not SRC_DLL.exists():
        print(f"ERROR: Source DLL not found:\n  {SRC_DLL}")
        sys.exit(1)

    data = SRC_DLL.read_bytes()
    print(f"Read {len(data):,} bytes from:\n  {SRC_DLL}\n")

    # --- Verify method name exists in the binary ---
    name_positions = find_all(data, METHOD_NAME)
    if not name_positions:
        print("WARNING: 'IsOccludedToCamera' string not found in binary.")
        print("         The DLL may be obfuscated or the method was renamed.")
    else:
        print(f"Found 'IsOccludedToCamera' metadata at offset(s): "
              f"{[hex(p) for p in name_positions]}")

    # --- Find the IL pattern ---
    pattern_positions = find_all(data, ORIGINAL_TAIL)

    if not pattern_positions:
        print("\nERROR: Target IL pattern not found in the DLL.")
        print("       The compiler may have emitted different bytecode.")
        print("\nDumping 30 bytes around each 'ldc.r8 90.0' occurrence:")
        ldc_positions = find_all(data, bytes([0x23, 0x00, 0x00, 0x00, 0x00, 0x00, 0x80, 0x56, 0x40]))
        for p in ldc_positions:
            snippet = data[max(0, p-4):p+25]
            print(f"  offset {hex(p)}: {snippet.hex(' ').upper()}")
        sys.exit(1)

    if len(pattern_positions) > 1:
        print(f"\nWARNING: Pattern found {len(pattern_positions)} times at: "
              f"{[hex(p) for p in pattern_positions]}")
        print("         Only the first occurrence will be patched.")

    target_offset = pattern_positions[0]
    print(f"\nTarget pattern found at offset: {hex(target_offset)}")

    # Show context (±16 bytes)
    ctx_start = max(0, target_offset - 16)
    ctx_end   = min(len(data), target_offset + len(ORIGINAL_TAIL) + 16)
    ctx_bytes = data[ctx_start:ctx_end]
    print(f"\nContext [{hex(ctx_start)} – {hex(ctx_end)}]:")
    print("  BEFORE:", ctx_bytes[:target_offset - ctx_start].hex(' ').upper())
    print("  MATCH: ", ctx_bytes[target_offset - ctx_start:
                                  target_offset - ctx_start + len(ORIGINAL_TAIL)].hex(' ').upper())
    print("  AFTER: ", ctx_bytes[target_offset - ctx_start + len(ORIGINAL_TAIL):].hex(' ').upper())

    if DRY_RUN:
        print("\n[DRY RUN] No files written.")
        return

    # --- Apply patch ---
    patched = bytearray(data)
    patched[target_offset:target_offset + len(ORIGINAL_TAIL)] = PATCHED_TAIL

    DST_DLL.write_bytes(bytes(patched))
    print(f"\nPatched DLL written to:\n  {DST_DLL}")
    print("\nTo apply: copy RealAntennas_patched.dll over")
    print("  GameData/RealAntennas/Plugins/RealAntennas.dll")
    print("Keep the original DLL as a backup before replacing.")


if __name__ == "__main__":
    main()
