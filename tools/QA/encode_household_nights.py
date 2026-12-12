"""Caption six Unity camera captures using their resident, room and treatment observations."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


ACTORS = ("resident", "resident-b")
NAMES = {"resident": "주민 A", "resident-b": "주민 B"}
STATES = {"Sleeping": "취침 중", "InBed": "병상 입원 중", "Awake": "기상"}
COLORS = {"resident": "#9fe4df", "resident-b": "#ffd895"}


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    if len(rows) != 12:
        raise ValueError("Expected six camera captures with both residents observed.")
    heading, regular, small = (ImageFont.truetype(str(font_path), n) for n in (29, 22, 18))
    frames = []
    before = {}
    for index in range(6):
        night = index // 2 + 1
        sleeping = index % 2 == 0
        a, b = rows[2 * index:2 * index + 2]
        if tuple(row["actor"] for row in (a, b)) != ACTORS:
            raise ValueError("Resident observations are missing or out of order.")
        for row in (a, b):
            if (int(row["frame"]), int(row["night"]), row["stage"]) != (
                    index + 1, night, "sleep" if sleeping else "wake"):
                raise ValueError(f"Camera observation order is invalid at frame {index + 1}.")
        with Image.open(source / f"{index + 1:02d}.png") as shot:
            w, h = shot.size
            header = 68
            canvas = Image.new("RGB", (w, h + header + 114), "#13202a")
            canvas.paste(shot, (0, header))
        draw = ImageDraw.Draw(canvas)
        draw.text((26, header / 2), f"{('첫째', '둘째', '셋째')[night - 1]} 밤    {a['caption']}",
                  font=heading, fill="#f2f5f5", anchor="lm")
        draw.text((w - 26, header / 2), f"{index + 1} / 6", font=small, fill="#b9cfda", anchor="rm")
        # Leaders end above the projected occupied bed or the logical cell of the waking resident.
        labels = [max(90, min(w - 90, int(row["x"]))) for row in (a, b)]
        if abs(labels[0] - labels[1]) < 160:
            mid = min(w - 172, max(172, sum(labels) / 2))
            labels = [mid - 82, mid + 82] if labels[0] <= labels[1] else [mid + 82, mid - 82]
        for row, label_x in zip((a, b), labels):
            actor = row["actor"]
            x, y = int(row["x"]), int(row["y"])
            color = COLORS[actor]
            label_y = max(18, y - 68)
            label = f"{NAMES[actor]}  {STATES[row['state']]}"
            draw.line([(label_x, header + label_y + 12), (x, header + y - 31)], fill=color, width=2)
            box = draw.textbbox((label_x, header + label_y), label, font=small, anchor="mm")
            draw.rounded_rectangle((box[0] - 7, box[1] - 4, box[2] + 7, box[3] + 4),
                                   radius=4, fill="#13202a", outline=color)
            draw.text((label_x, header + label_y), label, font=small, fill=color, anchor="mm")
        for field, label in (("bedAX", "침대 A"), ("bedBX", "침대 B"), ("clinicX", "의료 병상")):
            x = int(a[field])
            if x >= 0:
                draw.text((x, header + h - 24), label, font=small, anchor="mm",
                          fill="#e9edf0", stroke_width=2, stroke_fill="#101b22")
        draw.line((w // 2, header + h + 16, w // 2, header + h + 98), fill="#415361")
        for col, row in enumerate((a, b)):
            x = col * w // 2 + 26
            actor = row["actor"]
            mood = float(row["mood"])
            bonus = float(row["bonus"])
            if sleeping:
                before[actor] = mood
            label = f"{NAMES[actor]}    방 {row['room']}"
            if row["state"] == "InBed":
                label += "    입원 중"
            draw.text((x, header + h + 26), label, font=regular, fill=COLORS[actor], anchor="lm")
            mood_text = f"기분  {mood:.3f}" if sleeping else f"기분  {before[actor]:.3f} → {mood:.3f}"
            bonus_text = f"{bonus:+.2f}" if bonus != 0 else "0.00"
            draw.text((x, header + h + 76), f"{mood_text}      동침 기분 효과  {bonus_text}",
                      font=regular, fill="#f2f5f5", anchor="lm")
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:],
                   duration=[2000, 3300] * 3, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames != 6:
            raise ValueError("Expected all six observations in the finished GIF.")
        result.seek(5)
        result.load()
        print(f"{result.n_frames} frames, {result.width} x {result.height} -> {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.frames, args.output, args.font)
