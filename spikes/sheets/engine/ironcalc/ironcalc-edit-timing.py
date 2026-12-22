"""How long does IronCalc's evaluate() take after an edit? (spike 1, informal, throwaway)

    python -I ironcalc-edit-timing.py <formulas.xlsx> <manifest.json>

Loads the generator's workbook, evaluates (1), evaluates again with nothing changed (2), sets the manifest's editFew
cell and evaluates (3), reads Calc!O2 (a COUNTIFS that reads it). One run each, on one machine: it shows whether
evaluate() does less work when little changed, not a benchmark.
"""
import json
import sys
import time

import ironcalc as ic

path, manifest_path = sys.argv[1], sys.argv[2]
edit = json.load(open(manifest_path, encoding="utf-8"))["editFew"]
m = ic.load_from_xlsx(path)
names = [p["name"] for p in m.get_worksheets_properties()]
sheet = names.index(edit["sheet"])
col = 0
for ch in "".join(c for c in edit["cell"] if c.isalpha()):
    col = col * 26 + ord(ch) - 64
row = int("".join(c for c in edit["cell"] if c.isdigit()))
print("cell", edit["sheet"], edit["cell"], "->", (sheet, row, col), flush=True)
for label in ("evaluate 1 (after load)", "evaluate 2 (nothing changed)"):
    t = time.time()
    m.evaluate()
    print(f"{label}: {time.time() - t:.1f} s", flush=True)
before = m.get_cell_value_by_ref("Calc!O2")
m.update_cell_with_number(sheet, row, col, 250.0)
t = time.time()
m.evaluate()
print(f"evaluate 3 (one input cell with {edit['dependents']} dependents changed): {time.time() - t:.1f} s", flush=True)
print("Calc!O2 before", before, "after", m.get_cell_value_by_ref("Calc!O2"), flush=True)
