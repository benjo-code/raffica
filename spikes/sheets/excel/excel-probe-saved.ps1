# What Excel does with a file it saved itself after another program changed it: does it trust a stale cached value, and does it
# accept a calcChain that lists a cell without a formula (with the controls a writer could use). Writes into -Dir only.
#   pwsh spikes/sheets/excel/excel-probe-saved.ps1
param(
    [string]$Common = (Join-Path $PSScriptRoot 'excel-common.ps1'),
    [string]$Dir = (Join-Path $PSScriptRoot '..\..\..\artifacts\spikes\sheets\probe-saved')
)
$ErrorActionPreference = 'Stop'
. $Common
Add-Type -AssemblyName System.IO.Compression.FileSystem
New-Item -ItemType Directory -Force $Dir | Out-Null
$base = Join-Path $Dir 'excel-saved.xlsx'
Remove-Item $base -ErrorAction SilentlyContinue

# 1. A workbook Excel saves itself.
$x = Start-ExcelInstance
try {
    $wb = $x.App.Workbooks.Add()
    $s = $wb.Worksheets.Item(1)
    1..3 | ForEach-Object { $s.Cells.Item($_, 1).Formula = "$_" }
    $s.Range('B1').Formula = '=SUM(A1:A3)'
    $s.Range('C1').Formula = '=A1*2'
    $s.Range('D1').Formula = '=A2*3'
    $wb.SaveAs($base, 51)
    "Excel $($x.App.Version) build $($x.App.Build), caption '$($x.App.Caption)'"
}
finally { $s = $null; $wb = $null; Stop-ExcelInstance $x }

function Edit-Part($path, $name, [scriptblock]$change) {
    $zip = [IO.Compression.ZipFile]::Open($path, 'Update')
    try {
        $e = $zip.GetEntry($name)
        $r = [IO.StreamReader]::new($e.Open()); $text = $r.ReadToEnd(); $r.Close()
        $new = & $change $text
        if ($new -ceq $text) { throw "no change in $name" }
        $e.Delete()
        $w = [IO.StreamWriter]::new($zip.CreateEntry($name).Open(), [Text.UTF8Encoding]::new($false)); $w.Write($new); $w.Close()
    }
    finally { $zip.Dispose() }
}
function Read-Part($path, $name) {
    $zip = [IO.Compression.ZipFile]::OpenRead($path)
    try { $e = $zip.GetEntry($name); if (-not $e) { return $null }; $r = [IO.StreamReader]::new($e.Open()); $r.ReadToEnd(); $r.Close() }
    finally { $zip.Dispose() }
}

$wbXml = Read-Part $base 'xl/workbook.xml'
"fileVersion: $([regex]::Match($wbXml, '<fileVersion[^>]*>').Value)"
"calcPr: $([regex]::Match($wbXml, '<calcPr[^>]*>').Value)"
"calcChain: $([regex]::Match((Read-Part $base 'xl/calcChain.xml'), '<c .*</calcChain>').Value)"

# 2. Stale cache: the input A1 changes from 1 to 10, B1 keeps a wrong cached value 999.
$stale = Join-Path $Dir 'excel-saved-stale.xlsx'
Copy-Item $base $stale -Force
Edit-Part $stale 'xl/worksheets/sheet1.xml' { param($t) ($t -replace '(<c r="A1"[^>]*><v>)1(</v>)', '${1}10${2}') -replace '(<f>SUM\(A1:A3\)</f><v>)6(</v>)', '${1}999${2}' }

# 3. A formula removed (C1 becomes a plain number) while calcChain still lists C1.
$chain = Join-Path $Dir 'excel-saved-chain.xlsx'
Copy-Item $base $chain -Force
Edit-Part $chain 'xl/worksheets/sheet1.xml' { param($t) $t -replace '<f>A1\*2</f>', '' }

# Controls: the fixes a save could use.
$full = Join-Path $Dir 'stale-fullcalc.xlsx'
Copy-Item $stale $full -Force
Edit-Part $full 'xl/workbook.xml' { param($t) $t -replace '<calcPr ', '<calcPr fullCalcOnLoad="1" ' }
$nov = Join-Path $Dir 'stale-novalue.xlsx'
Copy-Item $stale $nov -Force
Edit-Part $nov 'xl/worksheets/sheet1.xml' { param($t) $t -replace '<v>999</v>', '' }
$nochain = Join-Path $Dir 'chain-dropped.xlsx'
Copy-Item $chain $nochain -Force
$zip = [IO.Compression.ZipFile]::Open($nochain, 'Update'); $zip.GetEntry('xl/calcChain.xml').Delete(); $zip.Dispose()
Edit-Part $nochain 'xl/_rels/workbook.xml.rels' { param($t) $t -replace '<Relationship [^>]*calcChain[^>]*/>', '' }
Edit-Part $nochain '[Content_Types].xml' { param($t) $t -replace '<Override [^>]*calcChain[^>]*/>', '' }

$y = Start-ExcelInstance
try {
    foreach ($f in $stale, $full, $nov, $chain, $nochain) {
        try {
            $wb = $y.App.Workbooks.Open($f, 0, $true)
            $s = $wb.Worksheets.Item(1)
            "$(Split-Path $f -Leaf): opened without repair; A1=$($s.Range('A1').Value2) B1=$($s.Range('B1').Value2) C1=$($s.Range('C1').Value2) D1=$($s.Range('D1').Value2)"
            $s = $null
            $wb.Close($false)
            $wb = $null
        }
        catch { "$(Split-Path $f -Leaf): NOT OPENED without repair: $($_.Exception.Message)" }
    }
}
finally { $s = $null; $wb = $null; Stop-ExcelInstance $y }
