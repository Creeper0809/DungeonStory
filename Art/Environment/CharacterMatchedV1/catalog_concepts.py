"""Map concept slots to existing facility definitions; never modifies game assets."""
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent
GROUPS = {
    '01-living-medical-v2': [
        ['bed'], ['double-bed'], ['medical-bed'],
        ['commons-table', 'demo-commons-table'], ['quest:dining-table'], ['toilet'],
        ['washbasin'], ['drinking-tank'], ['medicine-cabinet']],
    '02-shops-cultivation': [
        ['shop-shelf'], ['shop-checkout'], ['buffet-counter'],
        ['restaurant-kitchen'], ['unattended-buffet'], ['mushroom-bed'],
        ['soil-planter'], ['irrigated-planter'], ['food-disposal']],
    '03-production-v2': [
        ['smelting-kiln'], ['staffed-smelting-kiln'], ['tailoring-workbench'],
        ['blacksmith-workbench'], ['quest:furnishing-bench'], ['prison-workshop'],
        ['research-bench'], ['demo-site-extractor'], ['room-cooler']],
    '04-water': [
        ['demo-terrain-pump'], ['drainage-pump'], ['drainage-outlet'],
        ['water-boiling-stove'], ['water-purifier'], ['shore-water-collector'], [], [], []],
    '05-defense': [
        ['watch-turret'], ['burst-turret'], ['room-guard'],
        ['entry-trap'], ['burst-entry-trap'], ['room-discharge-trap'],
        ['shock-plate'], ['trap:thermal-spray'], ['trap:stone-frame']],
    '06-power-storage': [
        ['wood-generator'], ['area-lamp'], ['wired-worklight'],
        ['water-sprinkler'], ['demo-start-storage'], ['wooden-fire-cabinet'],
        ['dungeon-core'], [], []],
}

inventory = json.loads((ROOT / 'facility-inventory.json').read_text(encoding='utf-8-sig'))
bindings = {}
for sheet, slots in GROUPS.items():
    assert (ROOT / 'concepts' / (sheet + '.png')).is_file(), sheet
    for slot, ids in enumerate(slots):
        for key in ids:
            assert key not in bindings, key
            bindings[key] = dict(sheet='concepts/' + sheet + '.png', row=slot // 3 + 1, column=slot % 3 + 1)
assert {row['id'] for row in inventory} == set(bindings), 'unmapped or unknown facility'
for row in inventory:
    row.update(bindings[row['id']])
    row['status'] = 'concept-only; pixel-grid/palette/state layers not production-validated'
    if row['id'] == 'shore-water-collector':
        row['note'] = 'Legacy definition only; not re-enabled in gameplay.'
(ROOT / 'facility-inventory.json').write_text(json.dumps(inventory, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')
lines = ['# 시설 원화 대응표', '', '행·열은 시트의 위쪽 왼쪽부터 1로 센다. 연결은 원화 검토용이며 게임 에셋에 반영된 참조가 아니다.', '', '| 시설 | 원화 | 행·열 |', '|---|---|---|']
for row in inventory:
    lines.append(f"| {row['name']} (`{row['id']}`) | [{Path(row['sheet']).stem}]({row['sheet']}) | {row['row']}·{row['column']} |")
(ROOT / 'facility-index.md').write_text('\n'.join(lines) + '\n', encoding='utf-8')
print(f'Mapped {len(inventory)} facility definitions to {len(GROUPS)} concept sheets; no game assets modified.')
