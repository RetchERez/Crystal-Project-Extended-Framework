"""Write synthetic native-test inputs using the production stock authoring."""
import json
import sys
from pathlib import Path
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'prototype_v010/tools'))
from campaign_data import lore, gear_id
from campaign_shops import shop
from campaign_memory_shops import apply_regional_shop_gates
from entity_authoring import entity


def write_fixture(destination):
    rows = []
    catalogs = [(realm, shop()) for realm in lore()['realms']]
    catalogs += [('Thornwake', shop(range(11), supplies=False)),
                 ('Thornwake', shop(range(11, 19), supplies=False)),
                 ('Thornwake', shop((), supplies=True))]
    for index, (realm, catalog) in enumerate(catalogs):
        row = entity(index + 1, (1, 1, 1), f'test_{realm}_{index}', 'Merchant', [catalog])
        with patch('campaign_memory.region_for_entity', return_value=realm):
            apply_regional_shop_gates([row], object())
        rows.append(row)
    fixture = {
        'ID': 'c9ae41e4-b58e-4979-a186-5e6bf667e4ac', 'Entities': rows,
        # Basic revival deliberately costs more than either advanced item.
        # A cost-only comparer would put it first and fail this regression.
        'Items': [dict(ID=i, Cost=cost, Name=f'Item{i}') for i, cost in
                  ((1800, 10), (1801, 15), (1802, 100), (1803, 20), (1804, 30), (1810, 11))],
        'Equipment': [dict(ID=gear_id(kind, tier), Level=(1, 4, 7, 11)[tier],
                           Name=f'Gear{tier}_{kind}', Cost=1000 + tier * 19 + kind, EquipmentType=kind)
                      for tier in range(4) for kind in range(19)],
    }
    Path(destination).write_text(json.dumps(fixture), encoding='utf-8')


if __name__ == '__main__':
    write_fixture(sys.argv[1])
