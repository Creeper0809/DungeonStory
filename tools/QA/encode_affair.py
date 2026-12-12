"""Caption the Unity affair captures with the corresponding resident and relationship observations."""

import argparse
import csv
from collections import defaultdict
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


NAMES = {"resident": "A", "resident-b": "B", "resident-c": "C"}
TITLES = {
    1: ("첫날 밤 · A와 C의 합방", "첫날 아침 · 합방 후의 관계"),
    2: ("둘째 밤 · A와 C가 다시 합방", "둘째 날 아침 · 불륜 관계 시작"),
    3: ("놀이 중 · B가 곁에 있음", "A가 C의 추파를 거절"),
    4: ("놀이 중 · 배우자 B가 곁에 있음", "B가 A와 C의 추파를 목격"),
    5: ("놀이 중 · B가 벽 건너에 있음", "벽 건너 B는 A와 C의 추파를 보지 못함"),
    6: ("놀이 중 · A의 배우자 B가 곁에 있음", "C가 A의 추파를 거절하고, 배우자 B가 목격"),
}
BG, FG, MUTED, TEAL = "#14212a", "#f1f5f4", "#b5c6cc", "#a2e0d3"


def short_ids(text):
    for key in sorted(NAMES, key=len, reverse=True):
        text = text.replace(key, NAMES[key])
    return text


def changed(before, after):
    return after if before == after else f"{before} → {after}"


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        groups = defaultdict(dict)
        for row in csv.DictReader(stream, delimiter="\t"):
            group = groups[int(row["frame"])]
            if row["actor"] in group:
                raise ValueError("Duplicate resident observation.")
            group[row["actor"]] = row
    files = sorted(source.glob("*.png"))
    expected = list(range(1, 2 * len(TITLES) + 1))
    if [int(p.stem) for p in files] != expected or set(groups) != set(expected):
        raise ValueError("Expected a before and after camera capture for every scenario.")

    title_font, body, small, tiny = (ImageFont.truetype(str(font_path), n) for n in (28, 21, 17, 15))
    frames, times = [], []
    for i, image_file in enumerate(files):
        group = groups[i + 1]
        before = groups[(i // 2) * 2 + 1]
        case = i // 2 + 1
        after = i % 2 == 1
        stage = (("sleep", "wake") if case <= 2 else ("play", "result"))[after]
        if set(group) != set(NAMES) or any(int(r["scenario"]) != case or r["moment"] != stage for r in group.values()):
            raise ValueError(f"Frame {i + 1} has incomplete observations or an unexpected scene.")
        a = group["resident"]
        baseline = before["resident"]
        with Image.open(image_file) as shot:
            w, h = shot.size
            header = 64
            canvas = Image.new("RGB", (w, header + h + 351), BG)
            canvas.paste(shot, (0, header))
        draw = ImageDraw.Draw(canvas)
        draw.text((24, 32), TITLES[case][after], font=title_font, anchor="lm", fill=FG)
        draw.text((w - 24, 32), "결과" if after else "수면 중" if case <= 2 else "놀이 중",
                  font=small, anchor="rm", fill=MUTED)
        # Group people at the same projected point so two residents sharing a bed remain identifiable.
        markers = []
        for resident in sorted(group.values(), key=lambda r: int(r["x"])):
            x = int(resident["x"])
            if markers and x - markers[-1][0] < 48:
                markers[-1][1].append(resident)
            else:
                markers.append((x, [resident]))
        for x, people in markers:
            label = " · ".join(NAMES[r["actor"]] for r in people)
            y = header + h // 2 - 70
            draw.line([(x, y + 14), (x, y + 34)], fill=TEAL, width=2)
            rect = draw.textbbox((x, y), label, font=body, anchor="mm")
            draw.rounded_rectangle((rect[0] - 8, rect[1] - 3, rect[2] + 8, rect[3] + 3),
                                   radius=4, fill=BG, outline=TEAL)
            draw.text((x, y), label, font=body, anchor="mm", fill=FG)
        draw.text((int(a["bedX"]), header + h - 27), "2인 침대", font=small, anchor="mm",
                  fill=FG, stroke_width=2, stroke_fill=BG)

        y = header + h
        occupants = " · ".join(NAMES[id_] for id_, r in group.items() if int(r["seat"]) >= 0) or "없음"
        bed = f"주민 {len(group)}명 · 침대 {a['bedCount']}개    점유 {a['occupied']}/{a['seats']}석 ({occupants})"
        nights = changed(baseline["nights"], a["nights"])
        affair = "불륜 관계" if a["affair"] == "1" else "불륜 관계 없음"
        pair = f"A·C 합방 {nights}회    {affair}"
        draw.text((24, y + 29), bed, font=body, fill=FG, anchor="lm")
        draw.text((w - 24, y + 29), pair, font=body, fill=TEAL, anchor="rm")
        draw.text((24, y + 75), "친밀도", anchor="lm", font=body, fill=FG)
        for x, name, key in ((112, "A·B", "affAB"), (341, "A·C", "affAC"), (570, "B·C", "affBC")):
            delta = int(a[key]) - int(baseline[key])
            values = changed(baseline[key], a[key])
            text = f"{name}   {values} ({delta:+d})" if delta else f"{name}   {values}"
            color = "#ffb18d" if delta < 0 else TEAL if delta > 0 else MUTED
            draw.text((x, y + 75), text, anchor="lm", font=body, fill=color)
        draw.text((w - 24, y + 75), f"다음 합방의 불륜 확률  {float(a['chance']):.0%}",
                  anchor="rm", font=small, fill=MUTED)
        columns = (24, 238, 428, 593, 708)
        draw.line((24, y + 103, w - 24, y + 103), fill="#415564")
        for x, label in zip(columns, ("주민 · 특성", "기분", "수면 기분 감점", "공식 배우자", "최근 관계 기록")):
            draw.text((x, y + 127), label, font=small, fill=MUTED, anchor="lm")
        for j, (actor, name) in enumerate(NAMES.items()):
            row = group[actor]
            prev = before[actor]
            line_y = y + 173 + j * 60
            traits = row["traits"] or "없음"
            draw.text((columns[0], line_y - 6), f"{name}   ·   방 {row['room']}", font=body, fill=TEAL, anchor="lm")
            draw.text((columns[0], line_y + 16), traits, font=tiny, fill=MUTED, anchor="lm")
            for key, x in (("mood", columns[1]), ("discomfort", columns[2])):
                delta = changed(f"{float(prev[key]):.3f}", f"{float(row[key]):.3f}")
                draw.text((x, line_y), delta, font=small, fill=FG, anchor="lm")
            spouse = NAMES.get(row["spouse"], "없음") if row["stage"] == "Married" else "없음"
            draw.text((columns[3], line_y), spouse, font=body, fill=FG, anchor="lm")
            detail = short_ids(row["lastIncident"]) or "없음"
            # Preserve the complete event text in the TSV. Wrap a long description into two lines in the GIF.
            limit = w - columns[4] - 24
            split = len(detail)
            while split > 0 and draw.textlength(detail[:split], font=tiny) > limit:
                split -= 1
            if split < len(detail):
                second = detail[split:].lstrip()
                while len(second) > 1 and draw.textlength(second, font=tiny) > limit:
                    second = second[:-2] + "…"
                draw.text((columns[4], line_y - 10), detail[:split], font=tiny, fill=FG, anchor="lm")
                draw.text((columns[4], line_y + 11), second, font=tiny, fill=FG, anchor="lm")
            else:
                draw.text((columns[4], line_y), detail, font=tiny, fill=FG, anchor="lm")
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
        times.append(4200 if after else 2700)
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=times, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames != len(files):
            raise ValueError("The GIF is missing a captured scene.")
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
