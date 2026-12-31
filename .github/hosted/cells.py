"""Prints the cells of the first sheet of a workbook: address, formula, value. Only for files this check made itself."""
import re, sys, zipfile
with zipfile.ZipFile(sys.argv[1]) as z:
    names = z.namelist()
    shared = []
    if 'xl/sharedStrings.xml' in names:
        text = z.read('xl/sharedStrings.xml').decode('utf-8')
        shared = [''.join(re.findall(r'<t[^>]*>(.*?)</t>', item, re.S)) for item in re.findall(r'<si>(.*?)</si>', text, re.S)]
    sheet = sorted(n for n in names if re.match(r'xl/worksheets/sheet\d+\.xml$', n))[0]
    xml = z.read(sheet).decode('utf-8')
out = []
limit = int(sys.argv[2]) if len(sys.argv) > 2 else 40
for attributes, body in re.findall(r'<c ([^>]*?)(?:/>|>(.*?)</c>)', xml, re.S):
    address = re.search(r'r="([A-Z]+\d+)"', attributes).group(1)
    formula = re.search(r'<f[^>]*>(.*?)</f>', body or '', re.S)
    value = re.search(r'<v>(.*?)</v>', body or '', re.S) or re.search(r'<t[^>]*>(.*?)</t>', body or '', re.S)
    shown = value.group(1) if value else ''
    if 't="s"' in attributes and shown:
        shown = shared[int(shown)]
    if body:
        out.append(address + (' =' + formula.group(1) if formula else '') + ' -> ' + shown)
print('; '.join(out[:limit]))
