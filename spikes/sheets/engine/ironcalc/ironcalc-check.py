"""IronCalc as a third opinion on the formula workbook (spike 1, throwaway).

    python -I ironcalc-check.py <formulas.xlsx> <excel copy of formulas.xlsx> <manifest.json> <out.csv> [--values-cache <file>]

Loads the generator's workbook in IronCalc, evaluates it once and compares every formula cell outside the volatile
cone, and every cell of Excel's spill ranges, with Excel's saved value (the rule of the C# checks, ExcelEquality:
numbers equal at 15 significant digits, text ordinal, logicals, error kinds). A cell IronCalc does not compute
(an unknown function, #N/IMPL!, a formula it cannot parse) is "not computed" and is listed apart from a value that
differs. The other way round, a cell where IronCalc has a value and Excel's copy has none and the workbook has no
input is a difference too. Writes <out.csv> (cell,excel,ours,explained: the shape of diff-csharp.csv) with the
differences, <out>.not-computed.csv with the others, and prints the counts. Exit 0 when no cell differs, 1 when
some do, 2 for bad input. Standard library and ironcalc only.

--values-cache: IronCalc's evaluation takes minutes; the values it gave are kept in that file (pickle, written by this
script) and read from it when it exists, so the comparison can be repeated. Delete the file to evaluate again.
"""
import collections
import json
import os
import pickle
import re
import sys
import time
import zipfile
import xml.etree.ElementTree as ET

NS = "{http://schemas.openxmlformats.org/spreadsheetml/2006/main}"
RNS = "{http://schemas.openxmlformats.org/officeDocument/2006/relationships}"
PKG = "{http://schemas.openxmlformats.org/package/2006/relationships}"

# value kinds: 'E' empty, 'N' number, 'T' text, 'B' bool, 'X' error
EMPTY = ("E", None)

# the error literals of Excel's file format; anything else Excel writes reads as #VALUE! (as in ErrorText.Parse)
EXCEL_ERRORS = {"#NULL!", "#DIV/0!", "#VALUE!", "#REF!", "#NAME?", "#NUM!", "#N/A", "#SPILL!", "#CALC!"}
# what IronCalc says when it did not compute the formula
NOT_COMPUTED_ERRORS = {"#N/IMPL!", "#ERROR!", "#NAME?"}


def col_number(letters):
    n = 0
    for ch in letters:
        n = n * 26 + (ord(ch) - 64)
    return n - 1


def col_letters(col):
    s = ""
    col += 1
    while col > 0:
        col, rem = divmod(col - 1, 26)
        s = chr(65 + rem) + s
    return s


CELL_RE = re.compile(r"^\$?([A-Z]+)\$?([0-9]+)$")


def parse_ref(ref):
    m = CELL_RE.match(ref)
    return int(m.group(2)) - 1, col_number(m.group(1))


def address(sheet, row, col):
    return f"{sheet}!{col_letters(col)}{row + 1}"


def read_shared_strings(zf):
    if "xl/sharedStrings.xml" not in zf.namelist():
        return []
    out = []
    with zf.open("xl/sharedStrings.xml") as f:
        for _, el in ET.iterparse(f, events=("end",)):
            if el.tag == NS + "si":
                parts = []
                for child in el:
                    if child.tag == NS + "t":
                        parts.append(child.text or "")
                    elif child.tag == NS + "r":
                        for t in child.findall(NS + "t"):
                            parts.append(t.text or "")
                out.append("".join(parts))
                el.clear()
    return out


def sheet_paths(zf):
    wb = ET.fromstring(zf.read("xl/workbook.xml"))
    rels = ET.fromstring(zf.read("xl/_rels/workbook.xml.rels"))
    target = {r.get("Id"): r.get("Target") for r in rels.iter(PKG + "Relationship")}
    result = []
    for s in wb.iter(NS + "sheet"):
        t = target[s.get(RNS + "id")]
        path = t.lstrip("/") if t.startswith("/") else "xl/" + t
        result.append((s.get("name"), path))
    return result


def read_workbook(path):
    """{sheet name: {(row, col): (kind, value)}} plus {sheet name: {(row, col): formula text or ('shared', si)}}."""
    values, formulas, masters = {}, {}, {}
    with zipfile.ZipFile(path) as zf:
        strings = read_shared_strings(zf)
        for name, part in sheet_paths(zf):
            vals, fs, ms = {}, {}, {}
            with zf.open(part) as f:
                for _, c in ET.iterparse(f, events=("end",)):
                    if c.tag != NS + "c":
                        continue
                    row, col = parse_ref(c.get("r"))
                    t = c.get("t")
                    v = c.find(NS + "v")
                    fe = c.find(NS + "f")
                    if fe is not None:
                        if fe.get("t") == "shared":
                            si = fe.get("si")
                            if fe.text:
                                ms[si] = fe.text
                            fs[(row, col)] = ("shared", si)
                        else:
                            fs[(row, col)] = fe.text or ""
                    val = EMPTY
                    if t == "inlineStr":
                        is_ = c.find(NS + "is")
                        if is_ is not None:
                            val = ("T", "".join(x.text or "" for x in is_.iter(NS + "t")))
                    elif v is not None:
                        text = v.text or ""
                        if t == "s":
                            val = ("T", strings[int(text)])
                        elif t == "str":
                            val = ("T", text)
                        elif t == "b":
                            val = ("B", text == "1" or text.lower() == "true")
                        elif t == "e":
                            val = ("X", text if text in EXCEL_ERRORS else "#VALUE!")
                        elif text != "":
                            val = ("N", float(text))
                    if val is not EMPTY or fe is not None:
                        vals[(row, col)] = val
                    c.clear()
            values[name], formulas[name], masters[name] = vals, fs, ms
    return values, formulas, masters


def same_number(a, b):
    if a == b:
        return True
    if a != a or b != b or a in (float("inf"), float("-inf")) or b in (float("inf"), float("-inf")):
        return False
    return f"{a:.14E}" == f"{b:.14E}"  # 15 significant digits


def same(excel, ours):
    if excel[0] != ours[0]:
        return False
    k = excel[0]
    if k == "E":
        return True
    if k == "N":
        return same_number(excel[1], ours[1])
    if k == "B":
        return bool(excel[1]) == bool(ours[1])
    return excel[1] == ours[1]  # text ordinal, error kind by its literal


def show(v):
    k, x = v
    if k == "T":
        return '"' + x + '"'
    if k == "E":
        return "Empty (empty)"
    if k == "N":
        return "Number " + repr(x)
    if k == "B":
        return "Bool " + ("TRUE" if x else "FALSE")
    return "Error " + x


def csv_field(s):
    return '"' + s.replace('"', '""') + '"' if any(ch in s for ch in ',"\n\r') else s


def ironcalc_value(model, ic, sheet, row, col):
    v = model.get_cell_value(sheet, row + 1, col + 1)
    if v is None:
        return EMPTY
    if isinstance(v, bool):
        return ("B", v)
    if isinstance(v, (int, float)):
        return ("N", float(v))
    if v.startswith("#") and model.get_cell_type(sheet, row + 1, col + 1) == ic.CellType.ErrorValue:
        return ("X", v)
    return ("T", v)


FUNC_RE = re.compile(r"([A-Za-z_][A-Za-z0-9_.]*)\(")


def function_names(formula):
    out = set()
    for m in FUNC_RE.finditer(re.sub(r'"[^"]*"', '""', formula)):
        n = m.group(1)
        for prefix in ("_xlfn._xlws.", "_xlfn.", "_xlws."):
            if n.startswith(prefix):
                n = n[len(prefix):]
        out.add(n.upper())
    return out


def main(argv):
    cache = None
    if "--values-cache" in argv:
        i = argv.index("--values-cache")
        cache = argv[i + 1]
        argv = argv[:i] + argv[i + 2:]
    if len(argv) != 5:
        print(__doc__)
        return 2
    generator, excel_path, manifest_path, out = argv[1:]
    for p in (generator, excel_path, manifest_path):
        if not os.path.isfile(p):
            print("no such file: " + p)
            return 2
    manifest = json.load(open(manifest_path, encoding="utf-8"))
    cone = set(manifest["volatileCone"])

    t0 = time.time()
    gen_vals, gen_formulas, gen_masters = read_workbook(generator)
    print(f"read the generator's workbook: {time.time() - t0:.1f} s")
    t0 = time.time()
    ex_vals, _, _ = read_workbook(excel_path)
    print(f"read Excel's copy: {time.time() - t0:.1f} s")
    sheets = list(gen_vals)

    # the formula cells and the spill ranges (size from the manifest, anchor from the formula)
    spills = []  # (sheet, row, col, rows, cols)
    for key, size in manifest["spills"].items():
        r, c = parse_ref(key)
        rows, cols = size.split("x")
        spills.append(("Calc", r, c, int(rows), int(cols)))
    spill_cells = {}
    for sh, r0, c0, rows, cols in spills:
        for r in range(r0, r0 + rows):
            for c in range(c0, c0 + cols):
                spill_cells[(sh, r, c)] = (sh, r0, c0)

    needed = []  # (sheet, row, col, is_formula)
    for sh in sheets:
        for (r, c) in gen_formulas[sh]:
            needed.append((sh, r, c))
    for key in spill_cells:
        if key[1:] not in gen_formulas[key[0]]:
            needed.append(key)

    # IronCalc's values
    import ironcalc as ic
    if cache and os.path.isfile(cache):
        with open(cache, "rb") as f:
            data = pickle.load(f)
        ours, extra, timing, version = data["ours"], data["extra"], data["timing"], data["version"]
        print(f"IronCalc's values read from {cache}")
        print(f"IronCalc: load {timing['load']:.1f} s, evaluate {timing['evaluate']:.1f} s (one run, informal; from the run that wrote the cache)")
    else:
        t0 = time.time()
        model = ic.load_from_xlsx(generator)
        load = time.time() - t0
        props = [p["name"] for p in model.get_worksheets_properties()]
        if props != sheets:
            print(f"sheet order differs: {props} against {sheets}")
            return 2
        t0 = time.time()
        model.evaluate()
        evaluate = time.time() - t0
        print(f"IronCalc: load {load:.1f} s, evaluate {evaluate:.1f} s (one run, informal)")
        idx = {n: i for i, n in enumerate(props)}
        t0 = time.time()
        ours = {}
        for sh, r, c in needed:
            ours[(sh, r, c)] = ironcalc_value(model, ic, idx[sh], r, c)
        # cells where IronCalc has a value that is neither an input of the workbook nor one of Excel's values
        known = set()
        for sh in sheets:
            known.update((sh, r, c) for (r, c) in gen_vals[sh])
            known.update((sh, r, c) for (r, c) in ex_vals.get(sh, {}))
        extra = []
        for (si, r, c) in model.get_all_cells():
            sh = props[si]
            r0, c0 = r - 1, c - 1
            if (sh, r0, c0) in known:
                continue
            v = ironcalc_value(model, ic, si, r0, c0)
            if v != EMPTY:
                extra.append(((sh, r0, c0), v))
        print(f"values read out: {time.time() - t0:.1f} s")
        timing = {"load": load, "evaluate": evaluate}
        version = getattr(ic, "__version__", "?")
        if cache:
            with open(cache, "wb") as f:
                pickle.dump({"ours": ours, "extra": extra, "timing": timing, "version": version}, f)

    # which function names does IronCalc not know: an unknown name gives #NAME? for =NAME(1), a known one anything else
    probe = ic.create("probe")
    unknown = {}

    def known_function(name):
        if name not in unknown:
            probe.set_user_input(0, 1, 1, f"={name}(1)")
            probe.evaluate()
            unknown[name] = probe.get_cell_value(0, 1, 1) == "#NAME?"
        return not unknown[name]

    def formula_text(sh, r, c):
        f = gen_formulas[sh].get((r, c))
        if isinstance(f, tuple):
            return gen_masters[sh].get(f[1], "")
        return f or ""

    diffs, not_computed = [], []
    compared = skipped = in_spill = 0
    nc_by_function = collections.Counter()
    nc_by_kind = collections.Counter()
    differ_by_column = collections.Counter()
    for sh, r, c in needed:
        addr = address(sh, r, c)
        if addr in cone:
            skipped += 1
            continue
        x = ex_vals[sh].get((r, c), EMPTY)
        o = ours[(sh, r, c)]
        is_formula = (r, c) in gen_formulas[sh]
        anchor = spill_cells.get((sh, r, c))
        if not is_formula:
            in_spill += 1
        # a cell IronCalc did not compute: its own error, or a spill of an anchor it did not compute
        reason = None
        if o[0] == "X" and o[1] in NOT_COMPUTED_ERRORS and not (x[0] == "X" and x[1] == o[1]):
            reason = o[1]
        elif not is_formula and anchor is not None:
            ao = ours.get(anchor)
            if ao is not None and ao[0] == "X" and ao[1] in NOT_COMPUTED_ERRORS and not (x[0] == "X" and x[1] == ao[1]):
                reason = "spill of an anchor with " + ao[1]
        if reason is not None:
            fsrc = (sh, anchor[1], anchor[2]) if (anchor and not is_formula) else (sh, r, c)
            names = function_names(formula_text(fsrc[0], fsrc[1], fsrc[2]))
            missing = sorted(n for n in names if not known_function(n))
            nc_by_kind[reason] += 1
            for n in (missing or ["(no unknown function)"]):
                nc_by_function[n] += 1
            not_computed.append((addr, x, o, reason + "; unknown: " + (" ".join(missing) if missing else "-")))
            continue
        compared += 1
        if not same(x, o):
            diffs.append((addr, x, o, ""))
            differ_by_column[f"{sh}!{col_letters(c)}" + (" (spill)" if not is_formula else "")] += 1
    # a value where Excel's copy and the workbook have none
    for (sh, r, c), o in extra:
        addr = address(sh, r, c)
        if addr in cone:
            continue
        compared += 1
        diffs.append((addr, EMPTY, o, ""))
        differ_by_column[f"{sh}!{col_letters(c)} (not in Excel's copy)"] += 1

    os.makedirs(os.path.dirname(os.path.abspath(out)), exist_ok=True)
    with open(out, "w", encoding="utf-8", newline="\n") as w:
        w.write("cell,excel,ours,explained\n")
        for a, x, o, why in diffs:
            w.write(f"{a},{csv_field(show(x))},{csv_field(show(o))},{csv_field(why)}\n")
    nc_path = os.path.splitext(out)[0] + ".not-computed.csv"
    with open(nc_path, "w", encoding="utf-8", newline="\n") as w:
        w.write("cell,excel,ours,reason\n")
        for a, x, o, why in not_computed:
            w.write(f"{a},{csv_field(show(x))},{csv_field(show(o))},{csv_field(why)}\n")

    formulas_total = sum(len(v) for v in gen_formulas.values())
    print(f"IronCalc {version}; {formulas_total:,} formula cells, {in_spill:,} further cells in Excel's spill ranges")
    print(f"compared {compared:,} cells ({skipped} in the volatile cone skipped), {len(not_computed):,} not computed, {len(diffs):,} differ")
    print(f"diff file {out}; not-computed file {nc_path}")
    if nc_by_kind:
        print("not computed by IronCalc's answer: " + ", ".join(f"{k} {v:,}" for k, v in nc_by_kind.most_common()))
        print("not computed by function: " + ", ".join(f"{k} {v:,}" for k, v in nc_by_function.most_common()))
    if differ_by_column:
        print("differences by column: " + ", ".join(f"{k} {v:,}" for k, v in differ_by_column.most_common(40)))
    for a, x, o, _ in diffs[:15]:
        print(f"  {a}: Excel {show(x)}, IronCalc {show(o)}")
    return 1 if diffs else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv))
