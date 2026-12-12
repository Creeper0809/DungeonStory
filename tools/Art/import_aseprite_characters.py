"""Copy authored character pixels and flatten their catalogs for Unity JsonUtility.

No rendering, palette conversion, cropping, or atlas generation occurs here.
Existing destination files with different bytes are refused, never overwritten.
"""
from __future__ import annotations

import argparse
import json
import struct
from pathlib import Path


BODY_IDS = ("female_legacy128", "male_legacy128")
STAGES = {"under_back", "behind_body", "front", "before_head", "after_head"}


def read_json(path: Path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def png_info(path: Path):
    header = path.read_bytes()[:33]
    if len(header) != 33 or header[:8] != b"\x89PNG\r\n\x1a\n" or header[12:16] != b"IHDR":
        raise ValueError(f"Invalid PNG: {path}")
    width, height, depth, color_type = struct.unpack(">IIBB", header[16:26])
    return width, height, depth, color_type


def build_manifest(source: Path):
    copies: dict[str, Path] = {}
    manifest = {"schemaVersion": 1, "pixelsPerUnit": 128, "variants": [],
                "pieces": [], "items": [], "palettes": {}}

    def asset(root: Path, bundle: str, relative: str, canvas=None):
        source_path = (root / relative).resolve()
        if not source_path.is_relative_to(root.resolve()) or not source_path.is_file():
            raise ValueError(f"Missing or external catalog reference: {root} / {relative}")
        if canvas and list(png_info(source_path)[:2]) != list(canvas):
            raise ValueError(f"Canvas mismatch: {source_path}, expected {canvas}")
        destination = f"{bundle}/{source_path.relative_to(root.resolve()).as_posix()}"
        previous = copies.setdefault(destination, source_path)
        if previous != source_path:
            raise ValueError(f"Conflicting destination: {destination}")
        return destination

    for bundle, relative_root in (("beastfolk", "."), ("human", "Humans")):
        root = (source / relative_root).resolve()
        bodies = read_json(root / "Catalog/bodies.json")
        pieces = read_json(root / "Catalog/pieces.json")
        items = read_json(root / "Catalog/items.json")
        settings_path = root / "Import/texture-settings.json"
        settings = read_json(settings_path)["textures"] if settings_path.exists() else []
        channels = {entry["path"]: entry["sample_channel"] for entry in settings
                    if entry.get("sample_channel")}
        needed_pieces = set()

        def mask(relative, canvas):
            if not relative:
                return "", "r"
            path = asset(root, bundle, relative, canvas)
            color_type = png_info(root / relative)[3]
            channel = channels.get(relative, "a" if color_type in (4, 6) else "r")
            if channel not in ("r", "a"):
                raise ValueError(f"Unsupported mask channel {channel}: {relative}")
            if channel == "a" and color_type not in (4, 6):
                raise ValueError(f"Mask has no alpha channel: {relative}")
            return path, channel

        for body_id in BODY_IDS:
            body = bodies[body_id]
            if body["canvas"] != [128, 128]:
                raise ValueError(f"Initial body must have authored 128x128 canvas: {body_id}")
            body_parts = []
            for role in ("back", "body", "head"):
                piece_id = body["pieces"][role]
                needed_pieces.add(piece_id)
                body_parts.append({"role": role, "pieceId": f"{bundle}/{piece_id}"})
            manifest["variants"].append({
                "id": f"{bundle}/{body_id}", "speciesId": bundle,
                "sex": "female" if body_id.startswith("female_") else "male",
                "bodyId": body_id, "canvasWidth": body["canvas"][0],
                "canvasHeight": body["canvas"][1],
                "pivotX": body["pivot_bottom_left_normalized"][0],
                "pivotY": body["pivot_bottom_left_normalized"][1],
                "anchorX": body["anchor_top_left_px"][0],
                "anchorY": body["anchor_top_left_px"][1], "bodyPieces": body_parts,
                "defaultItemIds": [f"{bundle}/{item}" for item in body.get("quick_start_items", [])],
            })

        for item_id, item in items.items():
            variants = []
            for body_id in BODY_IDS:
                variant = item.get("variants", {}).get(body_id)
                if not variant or variant.get("compatibility") != "ready":
                    continue
                canvas = bodies[body_id]["canvas"]
                layers = []
                for layer in variant["pieces"]:
                    piece_id = layer["piece"]
                    needed_pieces.add(piece_id)
                    stage = layer.get("phase", "front")
                    if stage not in STAGES:
                        raise ValueError(f"Unknown stage {stage}: {item_id}")
                    mask_path, channel = mask(layer.get("occlusion"), canvas)
                    layers.append({"pieceId": f"{bundle}/{piece_id}", "stage": stage,
                                   "occlusionPath": mask_path, "occlusionChannel": channel})
                entry = {"variantId": f"{bundle}/{body_id}",
                         "groundExtensionPixels": variant.get("ground_extension_px", 0),
                         "layers": layers}
                for role in ("head", "back", "body"):
                    path, channel = mask(variant.get(role + "_occlusion"), canvas)
                    entry[role + "MaskPath"] = path
                    entry[role + "MaskChannel"] = channel
                variants.append(entry)
            if variants:
                manifest["items"].append({"id": f"{bundle}/{item_id}", "bundleId": bundle,
                    "sourceId": item_id, "name": item.get("name", item_id),
                    "order": item["order"], "slot": item["slot"],
                    "requiredHands": item.get("required_hands", 1), "variants": variants})

        for piece_id in sorted(needed_pieces):
            piece = pieces[piece_id]
            manifest["pieces"].append({"id": f"{bundle}/{piece_id}", "bundleId": bundle,
                "sourceId": piece_id,
                "rgbaPath": asset(root, bundle, piece["rgba"], [128, 128]),
                "dataPath": asset(root, bundle, piece["data"], [128, 128])})

        # Both catalogs share byte-identical color tables. Keep one runtime copy.
        for palette in ("base32.png", "dyes48x1.png"):
            if (root / "Palettes" / palette).read_bytes() != (source / "Palettes" / palette).read_bytes():
                raise ValueError(f"Bundle palette differs: {bundle}/{palette}")

    palette = read_json(source / "Palettes/base32.json")
    dyes = read_json(source / "Palettes/dyes16x3.json")
    base_path = asset(source, "shared", "Palettes/base32.png", [32, 1])
    dye_path = asset(source, "shared", "Palettes/dyes48x1.png", [48, 1])
    manifest["palettes"] = {"basePath": base_path, "dyePath": dye_path,
        "originalNames": [color["name"] for color in sorted(palette["colors"], key=lambda c: c["index"])],
        "rampNames": [dye["name_ko"] for dye in sorted(dyes["dyes"], key=lambda d: d["lut_row"])]}
    ready_items = {item["id"]: {v["variantId"] for v in item["variants"]}
                   for item in manifest["items"]}
    for variant in manifest["variants"]:
        if any(variant["id"] not in ready_items.get(item_id, set())
               for item_id in variant["defaultItemIds"]):
            raise ValueError(f"Default outfit is not ready: {variant['id']}")
    return manifest, copies


def import_characters(source: Path, output: Path):
    source, output = source.resolve(), output.resolve()
    if output == source or output.is_relative_to(source) or source.is_relative_to(output):
        raise ValueError("Source and output must be separate directory trees")
    manifest, copies = build_manifest(source)
    manifest_bytes = (json.dumps(manifest, ensure_ascii=False, indent=2) + "\n").encode("utf-8")
    targets = [(output / relative, path.read_bytes()) for relative, path in copies.items()]
    targets.append((output / "manifest.json", manifest_bytes))
    # Validate the complete selection before writing anything.
    for target, content in targets:
        if not target.resolve().is_relative_to(output):
            raise ValueError(f"Destination escapes output: {target}")
        if target.exists() and target.read_bytes() != content:
            raise ValueError(f"Refusing to replace different existing content: {target}")
    for target, content in targets:
        target.parent.mkdir(parents=True, exist_ok=True)
        if not target.exists():
            target.write_bytes(content)
        if target.read_bytes() != content:
            raise IOError(f"Copy verification failed: {target}")
    return {"manifest": str(output / "manifest.json"), "variants": len(manifest["variants"]),
            "items": len(manifest["items"]), "pieces": len(manifest["pieces"]),
            "copiedFiles": len(copies), "copiedBytes": sum(len(content) for _, content in targets)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    print(json.dumps(import_characters(args.source, args.output), ensure_ascii=False))


if __name__ == "__main__":
    main()
