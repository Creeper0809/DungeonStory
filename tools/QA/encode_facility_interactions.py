"""Encode the offscreen Player's actual RGB frames and the state captured alongside them."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


TITLES = {"bed": "침대에서 잠들기", "water": "세면대 수도 사용", "shop": "진열대에서 계산대까지"}
PHASES = {
    "Going to facility": "시설로 이동",
    "Using facility": "사용 중",
    "ToShelf": "진열대로 이동",
    "Browsing": "상품 살펴보기",
    "Picking": "상품 집기",
    "ToCheckout": "계산대로 이동",
    "Waiting": "계산 대기",
    "Paying": "결제",
    "Leaving": "퇴장",
    "Exited": "퇴장 완료",
}


def encode(source, output, clip, font_path):
    folder = source / clip
    with (folder / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    files = sorted(folder.glob("*.png"))
    if len(files) < 2 or [f.stem for f in files] != [f"{int(row['frame']):04d}" for row in rows]:
        raise ValueError(f"Incomplete frames for {clip}")

    final = rows[-1]
    if clip == "shop":
        phases = {row["action"] for row in rows}
        if not {"Browsing", "Picking", "Paying", "Exited"} <= phases or int(final["paidSales"]) != 1:
            raise ValueError(f"Sale phases missing or transaction incomplete: {phases}")
    elif int(final["completedUses"]) != 1 or not any(row["action"] == "Using facility" for row in rows):
        raise ValueError(f"No completed facility use in {clip}")

    heading = ImageFont.truetype(str(font_path), 22)
    body = ImageFont.truetype(str(font_path), 19)
    frames = []
    for file, row in zip(files, rows):
        with Image.open(file) as shot:
            picture = shot.convert("RGB")
        canvas = Image.new("RGB", (picture.width, picture.height + 55), "#12202b")
        canvas.paste(picture)
        draw = ImageDraw.Draw(canvas)
        phase = PHASES.get(row["action"], "대기")
        if clip == "shop":
            state = f"{phase}   ·   매출 {row['revenue']}"
        elif int(row["completedUses"]):
            state = "기상" if clip == "bed" else "수도 닫힘   ·   사용 완료"
        elif clip == "water":
            valve = "열림" if row["tapOpen"] == "True" else "닫힘"
            state = f"수도 {valve}   ·   남은 물 {row['stock']}"
        elif row["action"] == "Using facility":
            state = f"수면 중   ·   {float(row['useProgress']):.0%}"
        else:
            state = phase
        draw.text((18, picture.height + 11), TITLES[clip], font=heading, fill="#f0f6f5")
        draw.text((picture.width - 18, picture.height + 15), state, font=body, anchor="ra", fill="#b7d5d1")
        frames.append(canvas)
    # The long sleep is shown in time lapse. The last actual state holds briefly before the loop restarts.
    durations = [75 if clip == "bed" else 100] * len(frames)
    durations[-1] = 1000
    path = output / f"{clip}.gif"
    frames[0].save(path, save_all=True, append_images=frames[1:], duration=durations, loop=0, optimize=False)
    with Image.open(path) as check:
        if check.n_frames < 2:
            raise ValueError(f"Encoded GIF has no motion: {path}")
        check.seek(check.n_frames - 1)
        check.load()
    print(f"{clip}: {len(files)} camera frames -> {path}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    for clip in TITLES:
        encode(args.frames, args.output, clip, args.font)


if __name__ == "__main__":
    main()
