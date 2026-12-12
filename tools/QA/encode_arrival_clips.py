"""Encode paced-arrival Player captures with counters from the matching simulation frame."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageChops, ImageDraw, ImageFont


def encode(folder, output, title_font, text_font):
    with (folder / "frames.tsv").open(encoding="utf-8-sig", newline="") as f:
        rows = list(csv.DictReader(f, delimiter="\t"))
    files = sorted(folder.glob("*.png"))
    if len(rows) < 2 or [int(p.stem) for p in files] != [int(row["frame"]) for row in rows]:
        raise ValueError(f"Incomplete camera capture in {folder}")

    frames, durations = [], []
    first_picture = None
    saw_motion = False
    last_time = None
    for path, row in zip(files, rows):
        with Image.open(path) as png:
            picture = png.convert("RGB")
        if all(low == high for low, high in picture.getextrema()):
            raise ValueError(f"Camera rendered a single colour in {path}")
        if first_picture is None:
            first_picture = picture
        elif not saw_motion:
            saw_motion = ImageChops.difference(first_picture, picture).getbbox() is not None

        time = float(row["gameSeconds"])
        if last_time is not None and time < last_time:
            raise ValueError(f"Game clock moved backward at {path}")
        jump = last_time is not None and time - last_time > 1
        clock = f"게임 시간 {time:.1f}초   ·   약 4배속"
        if jump:
            clock = f"{last_time:.1f}초 → {time:.1f}초   ·   장면 전환"
        last_time = time

        if folder.name == "customers":
            title = "고객 순차 입장과 퇴장"
            detail = f"누적 입장 {row['admitted']}명     현재 고객 {row['customers']}명     퇴장 {row['exited']}명"
        else:
            title = "침공자 순차 진입"
            detail = f"누적 진입 {row['raidEntered']}명     현재 침공자 {row['invaders']}명     남은 고객 {row['customers']}명"

        # In the fixed workshop shot the shelf, checkout and approaching customers share the bottom floor.
        detail_height = 96 if folder.name == "customers" else 0
        footer = picture.height + detail_height
        canvas = Image.new("RGB", (picture.width, footer + 76), "#14232d")
        canvas.paste(picture)
        if detail_height:
            market = picture.crop((123, 391, 563, 439))
            canvas.paste(market.resize((picture.width, detail_height), Image.Resampling.NEAREST), (0, picture.height))
        draw = ImageDraw.Draw(canvas)
        if detail_height:
            draw.rectangle((0, picture.height, 94, picture.height + 27), fill="#14232d")
            draw.text((5, picture.height + 1), "시장층 확대", font=text_font, fill="#f7fafb")
        draw.text((18, footer + 6), title, font=title_font, fill="#f7fafb")
        draw.text((picture.width - 18, footer + 9), clock, font=text_font, anchor="ra", fill="#b5cbd3")
        draw.text((18, footer + 42), detail, font=text_font, fill="#e4f4f2")
        frames.append(canvas)
        durations.append(650 if jump else 100)

    if not saw_motion:
        raise ValueError(f"No visible change between camera frames in {folder}")
    durations[-1] = 1000
    target = output / f"{folder.name}.gif"
    frames[0].save(target, save_all=True, append_images=frames[1:], duration=durations, loop=0)
    with Image.open(target) as gif:
        if gif.n_frames < 2:
            raise ValueError(f"Static GIF at {target}")
        gif.seek(gif.n_frames - 1)
        gif.load()
    print(f"{folder.name}: {len(frames)} frames, {target.stat().st_size:,} bytes -> {target}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    title_font = ImageFont.truetype(str(args.font), 23)
    text_font = ImageFont.truetype(str(args.font), 19)
    for name in ("customers", "raid"):
        encode(args.frames / name, args.output, title_font, text_font)


if __name__ == "__main__":
    main()
