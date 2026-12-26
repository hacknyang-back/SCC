#!/usr/bin/env python3
"""Make the Snap pictures of SCC from docs/brand/snap-card.webp, the picture in Snap's card on the HackNyang home page.

usage: python tools/brand_crop.py        needs Pillow (only to remake the pictures, not to build or run SCC)
  src/HackNyang.SCC/Assets/snap.png        the whole card: the picture in a coral ring, transparent outside
  src/HackNyang.SCC/Assets/snap-face.png   the same picture closer to the face, for 48 px and down (tray, small places)
  src/HackNyang.SCC/Assets/scc.ico         16 to 48 px the face, 60 px and up the card
  docs/images/snap-128.png, snap-512.png   the card
The ring has the measures of the home page (css/site.css, .ring). Where the picture comes from: docs/brand/PROVENANCE.md.
"""
import io
import struct
from pathlib import Path

from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parent.parent
RING, INK = "#ff6347", "#3b2519"        # --c of .c-snap and --ink of the home page
FACE = (46, 0, 262, 216)                # the whole head with ears and headphones, centred, inside a circle; inside the 300 px source
BIG = 1408                              # work size: every picture below is a downscale of it
SMALL = 48                              # up to this size the face, above it the card


def disc(margin):
    m = Image.new("L", (BIG, BIG), 0)
    ImageDraw.Draw(m).ellipse((margin, margin, BIG - 1 - margin, BIG - 1 - margin), fill=255)
    return m


def card(picture, ink=2.5 / 124, ring=.045):
    """The picture in a ring; ink and ring are widths as a share of the whole."""
    ink, edge = BIG * ink, BIG * (ink + ring)
    side = round(BIG - 2 * edge)
    c = Image.new("RGBA", (BIG, BIG), RING)
    c.paste(picture.resize((side, side), Image.LANCZOS), (round(edge), round(edge)), disc(edge).crop((round(edge), round(edge), round(edge) + side, round(edge) + side)))
    out = Image.new("RGBA", (BIG, BIG), INK)
    out.paste(c, (0, 0), disc(ink))
    out.putalpha(disc(0))
    return out


def ico(path, frames):
    """An .ico with one PNG per size, in the order given."""
    head = struct.pack("<HHH", 0, 1, len(frames))
    at = len(head) + 16 * len(frames)
    table, data = b"", b""
    for size, image in frames:
        b = io.BytesIO()
        image.save(b, "PNG", optimize=True)
        blob = b.getvalue()
        table += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(blob), at + len(data))
        data += blob
    path.write_bytes(head + table + data)


def main() -> None:
    picture = Image.open(ROOT / "docs/brand/snap-card.webp").convert("RGB")
    assert picture.size == (300, 300) and min(FACE) >= 0 and max(FACE) <= 300, "the face box must stay inside the source"
    whole, face = card(picture), card(picture.crop(FACE), ink=0, ring=.06)

    def at(size, source=None):
        return (source or (face if size <= SMALL else whole)).resize((size, size), Image.LANCZOS)

    assets, images = ROOT / "src/HackNyang.SCC/Assets", ROOT / "docs/images"
    for path, image in ((assets / "snap.png", at(512)), (assets / "snap-face.png", at(192, face)),
                        (images / "snap-128.png", at(128)), (images / "snap-512.png", at(512))):
        image.save(path, optimize=True)
        print(path.relative_to(ROOT).as_posix(), image.size[0])
    ico(assets / "scc.ico", [(n, at(n)) for n in (16, 20, 24, 32, 40, 48, 60, 64, 128, 256)])
    print("src/HackNyang.SCC/Assets/scc.ico")


if __name__ == "__main__":
    main()
