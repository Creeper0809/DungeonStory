"""Draw a native 64 px/cell stone stair, without resampling or antialiasing.

Canvas: 64x96. Eight 8px runs rise 64px to the right. In bottom-left
coordinates the logical walking line runs (0, 8) -> (64, 72).
Each tread has a 24px visible floor depth behind that line and an 8px
stone front below it. Use 64 PPU, full rect, point filtering, no mipmaps.
Suggested Unity pivot: (0, 8/96); place at the lower floor baseline.
The tread silhouette quantizes the diagonal to 8px runs, like real stairs.
"""
from pathlib import Path
import json
from PIL import Image, ImageDraw

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / "Assets/Art/Environment/SlopedStairs/slope-right.png"
# Exact stone ramp used by Tools/Art/draw_underground.py / FacilitySet.
P = {"deep": "#3f3b3c", "shadow": "#514e59", "rock": "#796c6d",
     "edge": "#a6a3a4", "light": "#cdd1d2"}


def draw_stair():
    image = Image.new("RGBA", (64, 96), (0, 0, 0, 0))
    d = ImageDraw.Draw(image)
    # Upper-left light: broad matte top planes, darker vertical stone faces.
    for step in range(8):
        x = step * 8
        front = 87 - step * 8
        back = front - 24
        d.rectangle((x, back, x + 7, front + 8), fill=P["deep"])
        d.rectangle((x + 1, back + 1, x + 7, front - 1), fill=P["rock"])
        d.line((x + 1, back + 1, x + 6, back + 1), fill=P["edge"])
        # Riser/contact on the right edge of each tread, not a bright stripe.
        d.line((x + 7, back + 2, x + 7, front - 2), fill=P["shadow"])
        d.rectangle((x + 1, front + 2, x + 7, front + 6), fill=P["shadow"])
        d.line((x + 1, front, x + 7, front), fill=P["edge"])
        d.line((x + 1, front + 1, x + 6, front + 1), fill=P["rock"])
        # A few broad chips and staggered stone joints, avoiding a noisy fill.
        seam = back + (9 if step % 2 else 15)
        d.line((x + 1, seam, x + 3, seam + 1, x + 6, seam), fill=P["shadow"])
        if step in (1, 4, 6):
            d.line((x + 2, seam - 2, x + 4, seam - 2), fill=P["edge"])
        if step in (0, 3, 7):
            d.line((x + 4, front + 3, x + 5, front + 5), fill=P["deep"])
    return image


def main():
    image = draw_stair()
    allowed = {tuple(bytes.fromhex(value[1:])) for value in P.values()}
    pixels = list(image.get_flattened_data())
    colors = {pixel[:3] for pixel in pixels if pixel[3]}
    assert colors <= allowed
    assert all(pixel[3] in (0, 255) for pixel in pixels)
    assert image.size == (64, 96)
    OUT.parent.mkdir(parents=True, exist_ok=True)
    image.save(OUT)
    print(json.dumps({"path": str(OUT), "width": 64, "height": 96,
                      "pixelsPerCell": 64, "steps": 8, "colors": len(colors),
                      "partialAlpha": 0, "pivot": [0, 8 / 96],
                      "walkingLinePixels": [[0, 8], [64, 72]]}))


if __name__ == "__main__":
    main()
