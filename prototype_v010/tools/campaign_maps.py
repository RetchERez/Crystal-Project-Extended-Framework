"""Remove map acquisition gameplay; the native campaign atlas owns map access.

By RetchERezzed. Chart definitions remain as stable map metadata for old saves.
No chart is granted, sold or placed as treasure in the connected campaign.
"""
from __future__ import annotations


def apply_automatic_maps(mod):
    charts = {row['ID'] for row in mod.get('Items', []) if row.get('MapForBiomeID') is not None}

    def chart_loot(row):
        return isinstance(row, dict) and row.get('LootType') == 1 and row.get('LootValue') in charts

    def obsolete_action(row):
        if not isinstance(row, dict):
            return False
        data = row.get('Data') or {}
        if row.get('ActionType') == 8 and chart_loot(data):
            return True
        condition = (data.get('Condition') or {}).get('Data') or {}
        return row.get('ActionType') == 3 and str(condition.get('VariableKey', '')).startswith('THS_CHART_')

    def visit(value):
        if isinstance(value, list):
            value[:] = [row for row in value if not obsolete_action(row)]
            for row in value:
                visit(row)
        elif isinstance(value, dict):
            if isinstance(value.get('Stock'), list):
                value['Stock'][:] = [row for row in value['Stock'] if not chart_loot(row)]
            for key, child in value.items():
                if key == 'Message' and isinstance(child, str):
                    value[key] = child.replace('Take this castle chart and follow', 'Follow').replace(
                        'Take this castle chart and...', 'Follow the stairs...')
                else:
                    visit(child)

    # Keep list identity: earlier authoring passes retain the entity list.
    mod['Entities'][:] = [row for row in mod['Entities'] if not chart_loot(row.get('TreasureData'))]
    visit(mod)
    for row in mod.get('Items', []):
        if row['ID'] in charts:
            row.update(Cost=0, IsSellable=False)
