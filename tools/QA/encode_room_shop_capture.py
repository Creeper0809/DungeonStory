"""Caption the Unity room-shop camera frames using their accompanying simulation data."""

import argparse
import csv
from itertools import groupby
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont


CAPTIONS = {
    "TwoRooms": "벽을 사이에 둔 두 상점",
    "WallRemoved": "가운데 벽을 철거하자 두 상점이 하나로 합쳐진다",
    "Shopping": "손님이 왼쪽 진열대에서 물을 고른다",
    "AtRightTill": "왼쪽 상품을 들고 가까운 오른쪽 계산대에서 결제를 시작한다",
    "WallRebuilt": "결제 도중 벽을 다시 세우자 상점이 둘로 나뉜다",
    "OpenDoor": "문을 열면 손님이 왼쪽 계산대로 돌아간다",
    "AtLeftTill": "상품을 가져온 방의 계산대에서 결제를 재개한다",
    "Paid": "왼쪽 계산대에서 물 한 개를 3골드에 결제한다",
    "Exited": "손님이 물을 갖고 나간 뒤에도 왼쪽 상점에 매출이 남는다",
    "MergedSales": "벽을 다시 철거해도 매출 3골드는 한 번만 잡힌다",
}


def encode(source, output, font_path):
    with (source / "frames.tsv").open(encoding="utf-8-sig", newline="") as stream:
        rows = list(csv.DictReader(stream, delimiter="\t"))
    stages = [key for key, _ in groupby(row["stage"] for row in rows)]
    if stages != list(CAPTIONS):
        raise ValueError(f"Missing or out-of-order capture stages: {stages}")
    files = sorted(source.glob("*.png"))
    if [file.stem for file in files] != [f"{int(row['frame']):04d}" for row in rows]:
        raise ValueError("Camera frames and simulation rows do not match")
    if rows[-1]["exited"] != "1" or rows[-1]["leftSales"] != "1" or rows[-1]["leftRevenue"] != "3":
        raise ValueError("The final room ledger must contain the completed sale")

    heading = ImageFont.truetype(str(font_path), 26)
    body = ImageFont.truetype(str(font_path), 21)
    frames = []
    for file, row in zip(files, rows):
        merged = row["leftRoom"] == row["rightRoom"]
        caption = CAPTIONS[row["stage"]]
        if row["stage"] == "Shopping" and row["phase"] in ("ToCheckout", "Waiting"):
            caption = "손님이 물을 들고 가까운 오른쪽 계산대로 간다"
        if merged:
            ledger = f"합친 상점 매출  {row['leftRevenue']}골드"
        else:
            ledger = f"왼쪽 매출  {row['leftRevenue']}골드     오른쪽 매출  {row['rightRevenue']}골드"
        customer = "손님 입장 전" if row["exited"] == "0" else "손님 퇴장"
        if int(row["customerX"]) >= 0:
            customer = f"손님 지갑  {row['wallet']}골드     미결제  {row['basket']}개"

        with Image.open(file) as shot:
            width, height = shot.size
            canvas = Image.new("RGB", (width, height + 112), "#14212b")
            canvas.paste(shot, (0, 60))
        draw = ImageDraw.Draw(canvas)
        draw.text((22, 28), caption, anchor="lm", font=heading, fill="#f4f6f7")
        draw.text((width - 24, 28), "같은 색 = 같은 방", anchor="rm", font=body, fill="#c8e1e1")
        draw.text((22, height + 85), ledger, anchor="lm", font=body, fill="#e7eff2")
        draw.text((width - 24, height + 85), customer, anchor="rm", font=body, fill="#c8e1e1")
        frames.append(canvas.quantize(colors=256, dither=Image.Dither.NONE))
    output.parent.mkdir(parents=True, exist_ok=True)
    frames[0].save(output, save_all=True, append_images=frames[1:], duration=100, loop=0, optimize=False)
    with Image.open(output) as result:
        if result.n_frames < len(CAPTIONS):
            raise ValueError("Encoded animation is missing scenes")
        result.seek(result.n_frames - 1)
        result.load()
        print(f"{len(rows)} camera frames, {result.n_frames} GIF frames -> {output}")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("frames", type=Path, help="The Player's room-frames directory")
    parser.add_argument("output", type=Path, help="Destination GIF")
    parser.add_argument("--font", type=Path, default=Path("C:/Windows/Fonts/malgun.ttf"))
    args = parser.parse_args()
    encode(args.frames, args.output, args.font)
