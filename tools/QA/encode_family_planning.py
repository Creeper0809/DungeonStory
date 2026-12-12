"""Caption the Unity family planning captures and compare both walks at matching simulation times."""

import argparse
import csv
from collections import defaultdict
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


NAMES = {"resident": "주민 A", "resident-b": "주민 B"}
SEX_LABELS = {"Female": "여성", "Male": "남성", "Unknown": "성별 미상"}
BG = "#15212a"
INK = "#eff4f3"
MUTED = "#b5c5cb"
ACCENTS = ("#a7e4d9", "#ffd497")


def encode(source, output, font_path):
    by_frame = defaultdict(list)
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream, delimiter="\t"):
            by_frame[int(row["frame"])].append(row)
    files = sorted(source.glob("*.png"))
    if [int(path.stem) for path in files] != list(by_frame):
        raise ValueError("Camera captures and simulation records disagree.")
    scenarios = defaultdict(list)
    for number, rows in by_frame.items():
        if [row["actor"] for row in rows] != list(NAMES):
            raise ValueError(f"Missing resident observations in frame {number}.")
        if any(row.get("sex") not in SEX_LABELS for row in rows):
            raise ValueError(f"Missing or invalid character sex in frame {number}.")
        if "contracepted" in rows[0]:
            if any(row["contracepted"] not in ("0", "1") for row in rows):
                raise ValueError(f"Invalid individual contraception status in frame {number}.")
        elif rows[0]["planning"] not in ("0", "1") or rows[0]["planning"] != rows[1]["planning"]:
            raise ValueError(f"Conflicting couple plan in archived frame {number}.")
        scenarios[int(rows[0]["scenario"])].append(rows)
    if set(scenarios) != {1, 2, 3, 4, 5}:
        raise ValueError("Expected three sleep conditions and two walks.")

    title, body, small = (ImageFont.truetype(str(font_path), size) for size in (29, 21, 18))
    frames, delays = [], []
    with Image.open(files[0]) as shot:
        width, shot_height = shot.size
    height = 2 * shot_height + 135

    def camera(row):
        with Image.open(source / f"{int(row['frame']):03d}.png") as src:
            if src.size != (width, shot_height):
                raise ValueError("Camera resolution changed during the capture.")
            return src.convert("RGB")

    def start(heading, info):
        canvas = Image.new("RGB", (width, height), BG)
        draw = ImageDraw.Draw(canvas)
        draw.text((24, 32), heading, font=title, fill=INK, anchor="lm")
        draw.text((width - 24, 32), info, font=small, fill=MUTED, anchor="rm")
        return canvas, draw

    def finish(canvas, delay):
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
        delays.append(delay)

    for case in (1, 2, 3):
        sleep = scenarios[case]
        if [rows[0]["moment"] for rows in sleep] != ["sleep", "wake"]:
            raise ValueError(f"Missing sleep/wake observations for condition {case}.")
        eligibility = "신체 조건 충족" if sleep[0][0]["eligible"] == "1" else "신체 조건 미충족"
        status_at_bedtime = f"잠들 때 {eligibility}"
        for rows in sleep:
            row = rows[0]
            asleep = row["moment"] == "sleep"
            if "contracepted" in row:
                canvas, draw = start("피임 상태와 공동 수면", status_at_bedtime)
            else:
                plan = "임신 시도" if row["planning"] == "1" else "보류"
                canvas, draw = start("가족 계획과 2인 침대", f"두 사람의 계획 · {plan}     {status_at_bedtime}")
            canvas.paste(camera(row), (0, 73))
            # The two occupants share the same facility. Slot ownership comes from its actual ledger.
            details_y = 73 + shot_height
            draw.text((24, details_y + 42), "함께 자는 중" if asleep else "수면 완료", font=title,
                      fill=INK, anchor="lm")
            draw.text((width - 24, details_y + 42), f"경과 {float(row['seconds']):.1f}초", font=small,
                      fill=MUTED, anchor="rm")
            for col, person in enumerate(rows):
                x = 24 + col * width // 2
                age = f" · {int(float(person['years']))}세" if person["years"] else ""
                draw.text((x, details_y + 102), f"{NAMES[person['actor']]} · {SEX_LABELS[person['sex']]}{age}",
                          font=body, fill=ACCENTS[col], anchor="lm")
                seat = int(person["seat"])
                sleeping = person["inBed"] == "1"
                location = f"2인 침대 {seat + 1}번 자리에서 수면 중" if sleeping else "수면 종료"
                draw.text((x, details_y + 147), location, font=body, fill=INK, anchor="lm")
                status = "임신 시작" if person["pregnant"] == "1" else "임신 없음"
                if "contracepted" in person:
                    protection = "피임 수술 완료" if person["contracepted"] == "1" else "피임 수술 없음"
                    status = f"{protection}    ·    {status}"
                draw.text((x, details_y + 192), status, font=body, fill=INK, anchor="lm")
            finish(canvas, 2100 if asleep else 2800)

    walks = []
    for case in (4, 5):
        rows = [next(row for row in pair if row["actor"] == row["subject"]) for pair in scenarios[case]]
        if (rows[0]["moment"] != "start" or rows[-1]["moment"] != "arrived"
                or any(row["pregnant"] != "1" for row in rows)):
            raise ValueError(f"Missing route endpoint for walk {case}.")
        walks.append({round(float(row["seconds"]), 4): row for row in rows})
    arrivals = [max(walk) for walk in walks]
    if (arrivals[1] <= arrivals[0] or
            float(walks[0][4]["cellX"]) <= float(walks[1][4]["cellX"])):
        raise ValueError("The four-second positions and arrival times must show the walking difference.")
    start_x = float(walks[0][0]["cellX"])
    for t in sorted(set(walks[0]) | set(walks[1])):
        samples = [walk.get(t) if t < arrival else walk[arrival] for walk, arrival in zip(walks, arrivals)]
        if None in samples:
            continue   # An exact arrival can fall between two observed seconds of the other walk.
        canvas, draw = start("임신 초기와 후기의 이동", f"같은 경로   ·   {t:.1f}초 경과")
        for i, row in enumerate(samples):
            top = 68 + i * (shot_height + 26)
            canvas.paste(camera(row), (0, top))
            distance = abs(float(row["cellX"]) - start_x)
            stage = row["stage"]
            label = stage if stage.startswith("임신") else f"임신 {stage}"
            arrived = row["moment"] == "arrived"
            status = f"{arrivals[i]:.1f}초에 도착" if arrived else f"{distance:.2f}칸 이동"
            color = ACCENTS[i]
            progress = float(row["progress"])
            who = f"{NAMES[row['actor']]} · {SEX_LABELS[row['sex']]}"
            draw.text((24, top + 18), f"{who}    ·    {label} {progress:.0%}    ·    {status}", fill=color, font=body, anchor="lm",
                      stroke_width=2, stroke_fill=BG)
            x = int(row["actorPx"])
            y = top + shot_height // 2 - 38
            draw.polygon([(x - 6, y - 9), (x + 6, y - 9), (x, y)], fill=color)
            goal = int(row["bedPx"])
            draw.text((goal, top + shot_height - 24), "목적지", fill=INK, font=small, anchor="mm",
                      stroke_width=2, stroke_fill=BG)
        finish(canvas, 2900 if t == max(arrivals) else 1800 if t in (0, 4) else 350)

    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=delays, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames != len(frames):
            raise ValueError("Expected every distinct capture in the finished GIF.")
        result.seek(result.n_frames - 1)
        result.load()
        print(f"{result.n_frames} frames, {result.width} x {result.height} -> {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.frames, args.output, args.font)
