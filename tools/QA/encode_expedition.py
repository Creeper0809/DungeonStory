"""Caption real Unity screenshots of two expeditions to the same fortress."""

import argparse
import csv
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


CAPTIONS = {
    "scout-map": "직접 지휘할 잠입대로 한별과 다온을 고른다.",
    "scout-outbound": "두 사람이 성채로 출발했다. 본거지의 연구는 계속된다.",
    "scout-siege": "성문은 닫혀 있다. 두 대원을 상부 통로로 투입한다.",
    "sneak-step": "잠입대가 상부 통로를 따라 조작대로 간다.",
    "patrol-wait": "순찰대가 길을 보고 있어 두 대원이 통로에서 기다린다.",
    "sneak-restored": "저장을 불러왔다. 잠입대는 기다리던 칸에 있고 순찰대의 위치와 방향도 이어진다.",
    "patrol-turn": "대원들이 기다리는 사이 순찰대의 시야가 이동한다.",
    "patrol-passed": "순찰대의 시야가 비었다. 대원들이 다시 움직인다.",
    "lever": "한별과 다온이 성문 조작대에 도착했다.",
    "quiet-gate": "경보가 울리지 않은 채 성문이 열렸다. 두 대원 모두 다치지 않았다.",
    "retreat-step": "잠입대가 왔던 길을 되짚어 상부 입구로 철수한다.",
    "scout-return": "두 사람이 상부 입구까지 빠져나온 뒤 본거지로 돌아간다.",
    "saved-gate": "귀환 뒤 저장을 다시 불러왔다. 성문은 열려 있고 성채는 아직 적의 손에 있다.",
    "main-map": "이번에는 미르·솔·여울을 본대로 편성하고 자동 지휘를 선택한다.",
    "main-outbound": "새 원정대 세 명이 앞서 성문을 열어 둔 성채로 출발했다.",
    "main-siege": "세 대원과 성문 진입로를 선택하고, 지도 위 점령 거점을 눌러 돌파를 명령한다.",
    "assault-step": "본대가 성문을 지나는 길을 따라 점령 거점으로 전진한다.",
    "gate-outside": "본대가 성문 바로 바깥 칸에 도착했다.",
    "gate-inside": "미르·솔·여울이 모두 성문 바깥 칸에서 안쪽 칸으로 건넜다.",
    "objective": "세 대원이 성 안의 점령 거점에 도착했다.",
    "capture-progress": "세 대원이 거점을 확보하고 있다.",
    "captured": "거점 확보를 마쳤다. 본대가 성채를 점령하고 귀환한다.",
    "victory-home": "귀환 후 다시 불러와도 열린 성문과 점령 결과가 남아 있다.",
}
MOVEMENT = {"sneak-step", "patrol-turn", "retreat-step", "assault-step"}
OPTIONAL = {"main-siege", "capture-progress"}
REQUIRED = [key for key in CAPTIONS if key not in MOVEMENT | OPTIONAL]
BATTLE_CAPTIONS = {
    "battle-map": "미르·솔·여울을 직접 지휘 원정대로 편성한다.",
    "battle-outbound": "수비대를 우회하지 않고 두 진입로로 나눠 돌파할 원정대가 출발한다.",
    "battle-upper-ready": "솔에게 위쪽 샛길로 돌파 명령을 내려 순찰대와 교전시킨다.",
    "battle-lower-ready": "미르와 여울은 아래 도로로 투입해 하층 수비대와 싸우게 한다.",
    "battle-step": "명령받은 진입로를 따라 수비대와 거점으로 이동한다.",
    "battle-hit": "실제 교전 진행. 수비대 전투력이 줄고 아군에게 신체 부위 피해가 발생한다.",
    "battle-guard-defeated": "전투력이 0이 된 수비대가 제압되어 화면에서 사라진다.",
    "battle-restored": "교전 중 저장을 다시 불러왔다. 수비대 전투력과 아군 부위 피해가 이어진다.",
    "battle-capture-progress": "두 수비대를 제압한 뒤 거점을 확보한다.",
    "battle-captured": "두 수비대 제압과 거점 점령을 완료했다. 부상자와 함께 귀환한다.",
    "battle-home": "귀환 후 다시 불러와도 점령 결과와 실제 부상이 남아 있다.",
}


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    battle = rows[0]["moment"] == "battle-map"
    direct_main = not battle and next(row for row in rows if row["moment"] == "main-outbound")["mode"] == "Direct"
    required = ["battle-map", "battle-outbound", "battle-upper-ready", "battle-lower-ready", "battle-captured", "battle-home"] if battle else REQUIRED.copy()
    if direct_main:
        required.insert(required.index("main-outbound") + 1, "main-siege")
    excluded = {"battle-step", "battle-hit", "battle-guard-defeated", "battle-restored", "battle-capture-progress"} if battle else MOVEMENT | {"capture-progress"}
    if [row["moment"] for row in rows if row["moment"] not in excluded] != required:
        raise ValueError("Missing or out-of-order expedition milestones")
    title, info = (ImageFont.truetype(str(font_path), n) for n in (24, 18))
    frames, durations = [], []
    for index, row in enumerate(rows, 1):
        if int(row["frame"]) != index:
            raise ValueError(f"Unexpected capture number {row['frame']}")
        moment = row["moment"]
        # Keep the game camera and its command sidebar together throughout both expeditions.
        file = source / f"{index:02}.png"
        frame = Image.new("RGB", (1280, 838), "#111f29")
        with Image.open(file) as image:
            scale = min(1280 / image.width, 720 / image.height)
            size = (max(1, round(image.width * scale)), max(1, round(image.height * scale)))
            capture = image.convert("RGB").resize(size, Image.Resampling.LANCZOS)
            frame.paste(capture, ((1280 - size[0]) // 2, (720 - size[1]) // 2))
        draw = ImageDraw.Draw(frame)
        caption = BATTLE_CAPTIONS[moment] if battle else CAPTIONS[moment]
        if moment == "main-map" and direct_main:
            caption = "미르·솔·여울을 본대로 편성하고 직접 지휘로 출정시킨다."
        elif moment == "capture-progress":
            caption = f"세 대원이 거점을 확보하고 있다. 점령 {float(row['objective']):.0%}"
        draw.text((22, 727), caption, fill="#f0f3ea", font=title)
        gate = "열림" if row["gate"] == "True" else "닫힘"
        alarm = "발령" if row["alarm"] == "True" else "없음"
        if battle:
            state = f"하층 수비대 {float(row['lowerGuard']):.0%}    상층 순찰대 {float(row['upperGuard']):.0%}    아군 부상 {row['wounded']}명    점령 {float(row['objective']):.0%}"
            draw.text((23, 805), row["assignments"], fill="#b6c8c8", font=info)
        elif row["phase"] == "Siege":
            direction = "오른쪽" if int(row["facing"]) > 0 else "왼쪽"
            state = f"성문 {gate}    경보 {alarm}    순찰대 {row['patrol']} · {direction}    점령 {float(row['objective']):.0%}"
            draw.text((23, 805), row["assignments"], fill="#b6c8c8", font=info)
        else:
            status = "점령" if row["captured"] == "True" else "미점령"
            state = f"성문 {gate}    성채 {status}    원정대 {row['party']}명    거점 주민 {row['home']}명"
        draw.text((23, 772), state, fill="#a4d5bc", font=info)
        frames.append(frame)
        durations.append(400 if moment in MOVEMENT or moment == "battle-step" else
                         550 if moment == "battle-hit" else
                         800 if moment in {"capture-progress", "battle-capture-progress"} else 1650)
    output.parent.mkdir(parents=True, exist_ok=True)
    durations[-1] = 2400
    frames[0].save(output, save_all=True, append_images=frames[1:], loop=0,
                   duration=durations, disposal=2, optimize=True)
    with Image.open(output) as result:
        if result.n_frames != len(rows):
            raise ValueError("Encoded GIF lost a captured scene")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("source", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.source, args.output, args.font)
