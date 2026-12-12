"""Build one gallery HTML plus actual artwork files for an artist handoff."""
from __future__ import annotations

import argparse
from collections import Counter
import json
from pathlib import Path
import re
import shutil
import zipfile

from PIL import Image

ROOT = Path(__file__).resolve().parents[2]
GUID = re.compile(r"guid: ([a-f0-9]{32})")
LABELS = {"characters": "캐릭터", "gear": "착용 장비",
          "facilities": "시설", "environment": "환경·지형", "items": "아이템·작물"}


def read(path):
    return json.loads(path.read_text(encoding="utf-8-sig"))


def references(text):
    return re.findall(r"^\s*- rgba: \{[^\n]*guid: ([a-f0-9]{32})[^\n]*\}([\s\S]*?)(?=\n\s*- rgba:|\Z)", text, re.M)


def game_label(source):
    text = source.read_text(encoding='utf-8-sig')
    match = re.search(r'^  displayName: (.+)$', text, re.M)
    if not match:
        raise ValueError('Missing game display name: ' + str(source))
    value = match[1].strip()
    label = json.loads(value) if value.startswith('"') else value[1:-1].replace("''", "'") if value.startswith("'") else value
    if not label.strip():
        raise ValueError('Empty game display name: ' + str(source))
    return label


def facility_definitions(rows):
    definitions = {}
    direct = {row['sub']: row for row in rows if row['cat'] == 'facilities' and row.get('sourceKind') == 'single'}
    records = [facility for facility in read(ROOT / "Art/Environment/FacilitySet/manifest.json")["facilities"]
               if facility['artKey'] not in direct]
    records += [dict(sourceAsset=row['definition'], artKey=key) for key, row in direct.items()]
    catalog = (ROOT / 'Assets/Resources/FacilityArtCatalog.asset').read_text(encoding='utf-8-sig')
    for facility in records:
        source = ROOT / facility["sourceAsset"]
        text = source.read_text(encoding="utf-8-sig")
        if re.search(r"^  showInBuildMenu: 0$", text, re.M):
            continue
        label = game_label(source)
        facility_id = re.search(r'^  id: (.+)$', text, re.M)[1].strip()
        if facility['artKey'] in direct:
            row = direct[facility['artKey']]
            definition_guid = GUID.search(Path(str(source) + '.meta').read_text())[1]
            image_guid = GUID.search((ROOT / (row['orig'] + '.meta')).read_text())[1]
            entry = re.search(r'^  - definition: \{[^\n]*guid: ' + definition_guid + r'[^\n]*\}\n([\s\S]*?)(?=^  - definition:|\Z)', catalog, re.M)
            if not entry or not re.search(r'^    body: \{[^\n]*guid: ' + image_guid + r'[^\n]*\}', entry[1], re.M):
                raise ValueError('Gallery artwork is not the live facility body: ' + row['definition'])
            if re.search(r'^    (?:contents|activity|foreground|occupiedForeground): \{fileID: (?!0\})', entry[1], re.M):
                raise ValueError('Single-image facility has additional live layers: ' + row['definition'])
        cells = re.search(r"^  cells:\n([\s\S]*?)(?=^  \w)", text, re.M)[1]
        offsets = [(int(x), int(y)) for x, y in re.findall(r"\{x: (-?\d+), y: (-?\d+)\}", cells)]
        size = [max(x for x, _ in offsets) - min(x for x, _ in offsets) + 1,
                max(y for _, y in offsets) - min(y for _, y in offsets) + 1]
        definition = definitions.setdefault(facility["artKey"], dict(names=[], ids=[], assets=[], sizes=[]))
        if size not in definition['sizes']:
            definition['sizes'].append(size)
        if label not in definition["names"]:
            definition["names"].append(label)
        definition["ids"].append(facility_id)
        definition["assets"].append(facility["sourceAsset"])
    return definitions


def group_facilities(rows, definitions):
    groups, result = {}, []
    for row in rows:
        if row["cat"] != "facilities":
            result.append(row)
            continue
        key = row['sub']
        if key not in groups:
            groups[key] = []
            result.append(groups[key])
        groups[key].append(row)
    states = {"active": "작동", "idle": "기본", "empty": "비움"}
    layers = {"body": "본체", "contents": "내용물", "activity": "작업 효과",
              "foreground": "앞쪽 가림", "occupiedForeground": "사용 중 가림"}
    for index, group in enumerate(result):
        if not isinstance(group, list):
            continue
        by_name = {r["name"]: r for r in group}
        representative = next((by_name[n] for n in ("active", "idle", "empty", "body") if n in by_name), group[0])
        variants = [dict(row, kind="state" if row["name"] in states else "layer",
                         label=(states if row["name"] in states else layers).get(row["name"], row["name"])) for row in group]
        state_count = sum(v["kind"] == "state" for v in variants)
        definition = definitions[representative["sub"]]
        result[index] = dict(representative, name=" / ".join(definition["names"]),
            artKey=representative["sub"], facilityIds=definition["ids"], definitionAssets=definition["assets"],
            gridSizes=definition['sizes'], gridAligned=representative.get('gridAligned', False),
            sourceKind=representative.get('sourceKind', 'layered'),
            sub=' / '.join(f'{w}×{h}칸' for w, h in definition['sizes']) +
                (f" · 상태 {state_count} · 레이어 {len(variants) - state_count}" if state_count else f" · 레이어 {len(variants)}"),
            variants=variants, representative=representative["rel"])
    return result


def page(template, title, rows, images, selected="all"):
    """Reuse the existing gallery controls, modal and pixelated image display."""
    template = re.sub(r"<title>.*?</title>", "<title>" + title + "</title>", template)
    template = re.sub(r"<h1>.*?</h1>", "<h1>" + title + "</h1>", template)
    counts = Counter(r["cat"] for r in rows)
    tabs = [('all', '전체', len(rows))] + [(c, LABELS.get(c, c), n) for c, n in counts.items()]
    buttons = ''.join(f'<button class="tab" data-cat="{c}">{label} <span class="cnt">{n}</span></button>' for c, label, n in tabs)
    template = re.sub(r'  <div class="tabs">[\s\S]*?</div>\s*</header>', '<div class="tabs">' + buttons + '</div>\n</header>', template, count=1)
    template = re.sub(r"const ITEMS = .*?;\nlet activeCat", lambda _: "const ITEMS = " + json.dumps(rows, ensure_ascii=False).replace('<', '\\u003c') + ";\nconst IMAGE_DATA = " + json.dumps(images) + ";\nlet activeCat", template, count=1)
    template = template.replace('src="${it.rel}"', 'src="${IMAGE_DATA[it.rel]}"')
    declaration = "let activeCat = 'all', query = '', zoomed = false;"
    if template.count(declaration) != 1:
        raise ValueError('Gallery state declaration changed; cannot initialize filters')
    template = template.replace(declaration,
        "let activeCat = location.hash.slice(1) || '" + selected + "';\n"
        "let query = '', zoomed = false;\n"
        "if (activeCat === 'hygiene') activeCat = 'facilities';\n"
        "if (activeCat !== 'all' && !ITEMS.some(it => it.cat === activeCat)) activeCat = 'all';")
    template = template.replace("if (btn.dataset.cat === 'all')", "if (btn.dataset.cat === activeCat)")
    template = template.replace("activeCat = btn.dataset.cat;", "activeCat = btn.dataset.cat;\n    history.replaceState(null, '', '#' + activeCat);")
    template = template.replace("(Unity Assets 원본 무변경 복사본)", "")
    template = template.replace('</style>', '''
  .variant-groups { display:flex; flex-wrap:wrap; gap:10px 20px; max-width:80vw; }
  .variant-group { display:flex; flex-wrap:wrap; align-items:center; gap:6px; }
  .variant-group strong { font-size:12px; color:var(--muted); margin-right:4px; }
  .variant { display:flex; align-items:center; gap:6px; }
  .variant img { width:38px; height:38px; object-fit:contain; image-rendering:pixelated; }
  .variant[aria-pressed="true"] { border-color:var(--accent); background:#253552; }
  .variant-groups[hidden] { display:none; }
</style>''')
    template = template.replace('<div id="m-wrap"', '<div id="m-variants" class="variant-groups" hidden></div>\n    <div id="m-wrap"')
    details = (Path(__file__).with_name('art_gallery_details.js')).read_text(encoding='utf-8')
    template, count = re.subn(r"function openModal\(it\) \{[\s\S]*?\n\}\n(?=\ndocument.getElementById\('m-zoom'\))", lambda _: details, template, count=1)
    if count != 1:
        raise ValueError("Gallery modal template changed; cannot install detail controls")
    return template


def build(destination):
    import facility_aseprite

    destination = destination.resolve()
    source_directory = Path(__file__).parent
    original = read(source_directory / "art_gallery_sources.json")
    definitions = facility_definitions(original)
    original = [row for row in original if row['cat'] != 'facilities' or row['sub'] in definitions]
    layout = (source_directory / "art_gallery_template.html").read_text(encoding="utf-8")
    source_root = ROOT / "Assets/Art/Characters/CurrentSpecies"
    entries = read(source_root / "manifest.json")["entries"]
    character_policy = read(source_directory / 'art_gallery_character_policy.json')
    underwear_ids = set(character_policy['underwearEquipmentIds'])
    natural_forms = set(character_policy['naturalBodyForms'])
    catalog = (ROOT / "Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset").read_text(encoding="utf-8-sig")
    guid_paths = {}
    for directory in (ROOT / "Assets/Art/Characters", ROOT / "Assets/Settings/World"):
        for meta in directory.rglob("*.meta"):
            match = re.search(r"^guid: ([a-f0-9]{32})$", meta.read_text(encoding="utf-8-sig"), re.M)
            if match:
                guid_paths[match[1]] = Path(str(meta)[:-5])

    # Delivery-only sex policy identifies upper underwear from its real equipment
    # appearance references; it does not guess from file names, colours or pixels.
    upper_underwear_sources = set()
    for appearance_path in character_policy['upperUnderwearAppearances']:
        text = (ROOT / appearance_path).read_text(encoding='utf-8-sig')
        if not re.search(r'^  m_EditorClassIdentifier: .*EquipmentAppearanceSO$', text, re.M):
            raise ValueError('Not an equipment appearance definition: ' + appearance_path)
        equipment_guid = re.search(r'^  equipment: \{[^\n]*guid: ([a-f0-9]{32})', text, re.M)[1]
        equipment_text = guid_paths[equipment_guid].read_text(encoding='utf-8-sig')
        equipment_id = re.search(r'^  id: (.+)$', equipment_text, re.M)[1].strip()
        if equipment_id not in underwear_ids:
            raise ValueError('Upper underwear appearance references unrelated equipment: ' + appearance_path)
        sprites = re.findall(r'^    sprite: \{[^\n]*guid: ([a-f0-9]{32})', text, re.M)
        if not sprites:
            raise ValueError('Upper underwear appearance has no sprites: ' + appearance_path)
        for guid in sprites:
            source = guid_paths[guid]
            if source.suffix != '.png':
                raise ValueError('Delivery underwear expects a full PNG source: ' + str(source))
            upper_underwear_sources.add(source)

    current, gear_by_source, images = [], {}, {}
    character_documents = []
    published = read(ROOT / 'Assets/Art/Environment/FacilityGrid/manifest.json')
    sprites = {s['name']: s for s in published['sprites']}
    published_facilities = {f['id']: f for f in published['facilities']}
    atlas = Image.open(ROOT / 'Assets/Art/Environment/FacilityGrid' / published['atlas']).convert('RGBA')
    grid_layers = {}

    def grid_image(key, name):
        if key not in grid_layers:
            definition = definitions[key]
            facility = published_facilities[definition['ids'][0]]
            layers = {}
            for layer in facility['layers']:
                rect = sprites[layer['sprite']]
                x, y, w, h = (rect[k] for k in ('x', 'y', 'width', 'height'))
                layers[layer['field']] = atlas.crop((x, atlas.height - y - h, x + w, atlas.height - y))
            grid_layers[key] = (facility, layers)
        facility, layers = grid_layers[key]
        if name in layers:
            return layers[name]
        included = {'empty': ('body', 'foreground'), 'idle': ('body', 'contents', 'foreground'),
                    'active': ('body', 'contents', 'activity', 'foreground')}[name]
        image = Image.new('RGBA', (facility['width'] * published['pixelsPerCell'], facility['height'] * published['pixelsPerCell']))
        for part in included:
            if part in layers:
                image.alpha_composite(layers[part])
        return image

    def image_row(source, relative, **fields):
        if relative not in images:
            category = fields["cat"]
            if category == 'facilities':
                path = Path('원화/시설') / fields['sub'] / source.name
            else:
                folder = {"gear": "장비", "environment": "환경", "items": "아이템"}[category]
                path = Path('원화') / folder / source.relative_to(ROOT / 'Assets/Art')
            target = destination / path
            target.parent.mkdir(parents=True, exist_ok=True)
            if fields.get('gridAligned'):
                grid_image(fields['sub'], fields['name']).save(target)
            else:
                shutil.copy2(source, target)
            images[relative] = path.as_posix()
        with Image.open(destination / images[relative]) as image:
            width, height = image.size
        return dict(file=source.name, rel=relative, orig=source.relative_to(ROOT).as_posix(),
                    w=width, h=height, kb=round((destination / images[relative]).stat().st_size / 1024, 1), **fields)

    for entry in entries:
        style = ROOT / entry["stylePath"]
        style_guid = GUID.search(style.with_suffix(style.suffix + ".meta").read_text())[1]
        if style_guid not in catalog:
            raise ValueError("Current style is not published: " + str(style))
        text = style.read_text(encoding="utf-8-sig")
        if f'  form: {entry["form"]}\n' not in text:
            raise ValueError("Style form does not match manifest: " + str(style))
        body, outfits = text.split("  body:\n", 1)[1].split("  outfits:", 1)
        layers = []
        for guid, block in references(body):
            source = guid_paths[guid]
            stage = int(re.search(r"^\s+stage: (\d+)$", block, re.M)[1])
            layers.append((stage, source))
        if not layers:
            raise ValueError("Style body is empty: " + str(style))
        underwear, omitted_underwear = [], []
        for section in outfits.split("\n  - equipment: ")[1:]:
            equipment = guid_paths[GUID.search(section.split('\n', 1)[0])[1]]
            identity = re.search(r'^  id: (.+)$', equipment.read_text(encoding='utf-8-sig'), re.M)
            if identity and identity[1].strip() in underwear_ids:
                for guid, block in references(section):
                    stage = int(re.search(r'^\s+stage: (\d+)$', block, re.M)[1])
                    source = guid_paths[guid]
                    if entry['sex'] in character_policy['excludeUpperUnderwearForSex'] and source in upper_underwear_sources:
                        omitted_underwear.append(source)
                    else:
                        underwear.append((stage, source))
        natural_body = entry['form'] in natural_forms
        if not natural_body and not underwear:
            raise ValueError('No published underwear fitting for delivery form: ' + entry['form'])
        if natural_body and underwear:
            raise ValueError('Natural-body delivery policy conflicts with published underwear: ' + entry['form'])
        # Delivery previews use the actual fitted underwear. Runtime textures and
        # equipment definitions stay untouched; all source layers remain editable
        # inside the delivered Aseprite rather than exposed as body-only PNGs.
        visible_layers = [(stage, source, 'body') for stage, source in layers]
        visible_layers += [(stage, source, 'underwear') for stage, source in underwear]
        visible_layers.sort(key=lambda row: row[0])
        image = Image.new("RGBA", (128, 128))
        for _, source, _ in visible_layers:
            with Image.open(source) as layer:
                if layer.size != image.size:
                    raise ValueError("Unexpected body canvas: " + str(source))
                image.alpha_composite(layer.convert("RGBA"))
        relative = 'body:' + entry['form']
        body_path = Path('원화/캐릭터') / entry['id'] / 'body.png'
        target = destination / body_path
        target.parent.mkdir(parents=True, exist_ok=True)
        image.save(target)
        images[relative] = body_path.as_posix()
        sex = "여성" if entry["sex"] == "female" else "남성"
        age = "유년" if "young" in entry["id"] else "성체"
        label = f'{entry["speciesLabel"]} {sex} · {age}'
        current.append(dict(cat="characters", catLabel=LABELS["characters"], sub=entry["form"],
            name=label, file="body.png", rel=relative, orig=entry["stylePath"], w=128, h=128,
            kb=round(target.stat().st_size / 1024, 1), role="natural-form" if natural_body else "underwear-preview",
            sources=[p.relative_to(ROOT).as_posix() for _, p in layers],
            underwearSources=[p.relative_to(ROOT).as_posix() for _, p in underwear],
            omittedUnderwearSources=[p.relative_to(ROOT).as_posix() for p in omitted_underwear]))
        character_documents.append((entry, visible_layers))

        # Include only actual fitted equipment layers referenced by this style SO.
        for section in outfits.split("\n  - equipment: ")[1:]:
            equipment = guid_paths[GUID.search(section.split('\n', 1)[0])[1]]
            equipment_text = equipment.read_text(encoding="utf-8-sig")
            display = re.search(r"^  displayName: (.*)$", equipment_text, re.M)
            equipment_label = display[1].strip().strip('"') if display else equipment.stem
            for guid, _ in references(section):
                source = guid_paths[guid]
                source_name = source.relative_to(ROOT).as_posix()
                if source_name in gear_by_source:
                    shared = gear_by_source[source_name]
                    if label not in shared["forms"]:
                        shared["forms"].append(label)
                    shared["sub"] = "공용 · " + str(len(shared["forms"])) + "체형"
                    shared["styles"].append(entry["stylePath"])
                    continue
                relative = source_name
                row = image_row(source, relative, cat="gear", catLabel=LABELS["gear"],
                    sub=label, name=equipment_label, role="equipment", style=entry["stylePath"],
                    styles=[entry["stylePath"]], forms=[label],
                    equipment=equipment.relative_to(ROOT).as_posix())
                gear_by_source[source_name] = row
                current.append(row)

    # Keep actual editable PNGs; HTML is the only gallery page/metadata output.
    for row in original:
        current.append(image_row(ROOT / row["orig"], row["orig"],
            cat=row["cat"], catLabel=row["catLabel"], sub=row["sub"],
            name=game_label(ROOT / row['definition']) if row['cat'] == 'items' and row.get('definition') else row['name'],
            gridAligned=row.get('gridAligned', False), sourceKind=row.get('sourceKind', 'layered')))

    current = group_facilities(current, definitions)
    # Publish exactly the layers used by the current preview, with underwear
    # visible by default. Original source documents are kept in the project.
    character_natives = {}
    for entry, visible_layers in character_documents:
        path = Path('원화/편집원본/캐릭터') / (entry['id'] + '.aseprite')
        target = destination / path
        target.parent.mkdir(parents=True, exist_ok=True)
        pairs = [f'{index:02d}_{kind}_{source.stem}=' + source.as_posix()
                 for index, (_, source, kind) in enumerate(visible_layers, 1)]
        facility_aseprite.run_aseprite_lua(facility_aseprite.find_aseprite(), facility_aseprite.BUILD_LUA,
            dict(out=target.as_posix(), layers='|'.join(pairs), w='128', h='128'))
        character_natives[entry['form']] = path.as_posix()
    for row in (r for r in current if r['cat'] == 'characters'):
        row['editablePath'] = character_natives[row['sub']]

    # Refresh stale facility editable documents in the delivery only, from the
    # current separated PNG layers. Never overwrite the project's source files.
    native_count = 0
    for row in (r for r in current if r['cat'] == 'facilities'):
        key = row['artKey']
        native = ROOT / 'Art/Environment/FacilitySet/aseprite' / (key + '.aseprite')
        path = Path('원화/편집원본/시설') / (key + '.aseprite')
        target = destination / path
        target.parent.mkdir(parents=True, exist_ok=True)
        layers = [(v['name'], destination / images[v['rel']] if row['gridAligned'] else ROOT / v['orig'])
                  for v in row['variants'] if v['kind'] == 'layer']
        parts = [part for _, part in layers]
        single = row['sourceKind'] == 'single'
        if not single and not native.is_file():
            raise FileNotFoundError(native)
        if single or row['gridAligned'] or native.stat().st_mtime < max(p.stat().st_mtime for p in parts):
            if single or not target.is_file() or target.stat().st_mtime < max(p.stat().st_mtime for p in parts):
                pairs = [name + '=' + part.as_posix() for name, part in sorted(layers, key=lambda pair: facility_aseprite.LAYER_ORDER.index(pair[0]))]
                facility_aseprite.run_aseprite_lua(facility_aseprite.find_aseprite(), facility_aseprite.BUILD_LUA,
                    dict(out=target.as_posix(), layers='|'.join(pairs), w=str(row['w']), h=str(row['h'])))
        else:
            shutil.copy2(native, target)
        row['editablePath'] = path.as_posix()
        native_count += 1

    for palette in (ROOT / 'Assets/Art/Characters/Aseprite/shared/Palettes').glob('*.png'):
        target = destination / '원화/팔레트' / palette.name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copy2(palette, target)
    for row in current:
        for variant in row.get("variants", [row]):
            if variant["rel"] not in images or not (destination / images[variant['rel']]).is_file():
                raise ValueError("Missing artwork file: " + variant["rel"])
    destination.mkdir(parents=True, exist_ok=True)
    output = destination / "index.html"
    temporary = destination / ".index.tmp"
    temporary.write_text(page(layout, "실사용 원화", current, images), encoding="utf-8")
    temporary.replace(output)
    summary = dict(current=len(current), bodies=len(entries), equipment=sum(r["cat"] == "gear" for r in current),
                   facilities=sum(r["cat"] == "facilities" for r in current),
                   facilityImages=sum(len(r.get("variants", [])) for r in current),
                   images=len(images), facilityEditables=native_count, characterEditables=len(character_natives),
                   output=str(output), outputBytes=output.stat().st_size)
    print(json.dumps(summary, ensure_ascii=False))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, default=ROOT / "Artifacts/ArtGallery")
    parser.add_argument("--zip", type=Path, help="Optional artist delivery ZIP; overwrites this one archive")
    args = parser.parse_args()
    build(args.output)
    if args.zip:
        folder = args.output.resolve()
        archive = args.zip.resolve()
        if archive.is_relative_to(folder):
            raise ValueError("Delivery ZIP must be outside the gallery folder")
        archive.parent.mkdir(parents=True, exist_ok=True)
        with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED) as package:
            for path in sorted(folder.rglob('*')):
                if path.is_file():
                    package.write(path, path.relative_to(folder.parent).as_posix())
        print("Artist delivery: " + str(archive))
