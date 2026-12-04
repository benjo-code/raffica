<#
.SYNOPSIS
  Asks Microsoft Word what it does with tracked changes when they are accepted or rejected (Windows only, needs Word).

.DESCRIPTION
  The probe of milestone 4.6a (Docs/write-word-check.md, "Tracked changes"). Every case builds a document with made-up text through Word's COM automation
  (or writes a body by hand into a package Word made, for shapes Word's own editing does not produce), opens it in a visible Word of its own, and for each step
  (tracked as it stands, accept all, reject all, accept or reject the first or the last revision) saves a copy and records the body XML of the main part.
  Everything goes into <OutDir>/<case>.xml (the fixtures of tests/Raffica.Write.Tests/TestData/Word46a). Revision session ids, paragraph ids and the cached page
  break marks are removed from the body; the author is set to "Probe Author" for the run and the user's own name and options are restored afterwards.
  The script starts a Word instance of its own, closes the documents it made and quits that instance; it never ends a process.
  The exit code is the number of cases that failed, 2 on bad input.

.EXAMPLE
  pwsh tools/word-revision-probe.ps1 -OutDir C:\temp\probe46a
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string[]]$Only = @('*')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Xml.Linq

$OutDir = (New-Item -ItemType Directory -Force -Path $OutDir).FullName
$work = Join-Path $OutDir ('docx-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$wNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$missing = [Type]::Missing

# The ids of the ordinary (not separator) notes or comments a part holds, "none" when the part is absent.
function Get-PartIds([string]$path, [string]$part, [string]$element) {
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Read')
    try {
        $entry = $zip.GetEntry($part)
        if ($null -eq $entry) { return 'none' }
        $reader = [System.IO.StreamReader]::new($entry.Open(), [System.Text.Encoding]::UTF8)
        $doc = [System.Xml.Linq.XDocument]::Parse($reader.ReadToEnd())
        $reader.Dispose()
    }
    finally { $zip.Dispose() }
    $ids = @($doc.Root.Elements($wNs + $element) | Where-Object { $null -eq $_.Attribute($wNs + 'type') -or $_.Attribute($wNs + 'type').Value -eq 'normal' } | ForEach-Object { $_.Attribute($wNs + 'id').Value })
    if ($ids.Count -eq 0) { return 'empty' }
    return $ids -join ','
}

function Get-BodyXml([string]$path) {
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Read')
    try {
        $entry = $zip.GetEntry('word/document.xml')
        $reader = [System.IO.StreamReader]::new($entry.Open(), [System.Text.Encoding]::UTF8)
        $doc = [System.Xml.Linq.XDocument]::Parse($reader.ReadToEnd())
        $reader.Dispose()
    }
    finally { $zip.Dispose() }
    $body = $doc.Root.Element($wNs + 'body')
    foreach ($e in $body.DescendantsAndSelf()) {
        $drop = @($e.Attributes() | Where-Object {
                ($_.Name.LocalName -like 'rsid*') -or $_.Name.LocalName -eq 'paraId' -or $_.Name.LocalName -eq 'textId' })
        foreach ($a in $drop) { $a.Remove() }
    }
    foreach ($e in @($body.Descendants($wNs + 'lastRenderedPageBreak'))) { $e.Remove() }
    foreach ($e in @($body.Descendants($wNs + 'bookmarkStart') | Where-Object { $_.Attribute($wNs + 'name').Value -eq '_GoBack' })) {
        $id = $e.Attribute($wNs + 'id').Value
        foreach ($end in @($body.Descendants($wNs + 'bookmarkEnd') | Where-Object { $_.Attribute($wNs + 'id').Value -eq $id })) { $end.Remove() }
        $e.Remove()
    }
    return $body
}

# A package Word made, with the body replaced by a hand-written one (for shapes Word's editing does not give).
function New-CraftedDocx([scriptblock]$bodyBlock, [string]$extraRels) {
    $doc = $script:word.Documents.Add()
    $doc.Content.Text = 'x'
    # Heading 1 is used once so that its style (and its id in the document's language) is in the package; bodies name it through $script:HeadingId.
    $doc.Paragraphs.Item(1).Style = $doc.Styles.Item(-2)
    $path = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
    $doc.SaveAs2($path, 12)
    $doc.Close(0)
    $zip0 = [System.IO.Compression.ZipFile]::OpenRead($path)
    try {
        $r0 = [System.IO.StreamReader]::new($zip0.GetEntry('word/document.xml').Open(), [System.Text.Encoding]::UTF8)
        $script:HeadingId = [regex]::Match($r0.ReadToEnd(), '<w:pStyle w:val="([^"]+)"').Groups[1].Value
        $r0.Dispose()
    }
    finally { $zip0.Dispose() }
    $bodyInner = & $bodyBlock
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Update')
    try {
        $entry = $zip.GetEntry('word/document.xml')
        $reader = [System.IO.StreamReader]::new($entry.Open(), [System.Text.Encoding]::UTF8)
        $text = $reader.ReadToEnd()
        $reader.Dispose()
        $m = [regex]::Match($text, '<w:body>.*?(<w:sectPr)', 'Singleline')
        $text = $text.Substring(0, $m.Index) + '<w:body>' + $bodyInner + $text.Substring($m.Groups[1].Index)
        $entry.Delete()
        $new = $zip.CreateEntry('word/document.xml')
        $writer = [System.IO.StreamWriter]::new($new.Open(), [System.Text.UTF8Encoding]::new($false))
        $writer.Write($text)
        $writer.Dispose()
        if ($extraRels) {
            $re = $zip.GetEntry('word/_rels/document.xml.rels')
            $rr = [System.IO.StreamReader]::new($re.Open(), [System.Text.Encoding]::UTF8)
            $rels = $rr.ReadToEnd()
            $rr.Dispose()
            $rels = $rels.Replace('</Relationships>', $extraRels + '</Relationships>')
            $re.Delete()
            $nr = $zip.CreateEntry('word/_rels/document.xml.rels')
            $rw = [System.IO.StreamWriter]::new($nr.Open(), [System.Text.UTF8Encoding]::new($false))
            $rw.Write($rels)
            $rw.Dispose()
        }
    }
    finally { $zip.Dispose() }
    return $path
}

function Open-Docx([string]$path) {
    $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
    Copy-Item -LiteralPath $path -Destination $copy
    return $script:word.Documents.Open($copy, $false, $false, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $true, $false)
}

function Get-MarkRange($doc, [int]$paragraph) {
    $r = $doc.Paragraphs.Item($paragraph).Range
    $r.SetRange($r.End - 1, $r.End)
    return $r
}

function Find-Range($doc, [string]$text) {
    $r = $doc.Content
    if (-not $r.Find.Execute($text)) { throw "text '$text' not found" }
    return $r
}

function Set-Plain($doc, [string]$text) {
    $doc.TrackRevisions = $false
    $doc.Content.Text = $text
}

# ---------------------------------------------------------------- cases: each returns an open document or a crafted path

$cases = [ordered]@{}
# Each entry: @{ Build = {..returns doc..}; Crafted = $false; Steps = @(..) }
$stdSteps = @('tracked', 'accept-all', 'reject-all', 'accept-first', 'reject-first', 'accept-last', 'reject-last')

$cases['mark-delete-heading-then-normal'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Alpha one`rBeta two`rGamma three"
        $doc.Paragraphs.Item(1).Style = $doc.Styles.Item(-2)
        $doc.TrackRevisions = $true
        (Get-MarkRange $doc 1).Delete() | Out-Null
        $doc } }
$cases['mark-delete-normal-then-heading'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Alpha one`rBeta two`rGamma three"
        $doc.Paragraphs.Item(2).Style = $doc.Styles.Item(-2)
        $doc.TrackRevisions = $true
        (Get-MarkRange $doc 1).Delete() | Out-Null
        $doc } }
$cases['mark-delete-centered-then-right'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Alpha one`rBeta two`rGamma three"
        $doc.Paragraphs.Item(1).Alignment = 1
        $doc.Paragraphs.Item(2).Alignment = 2
        $doc.TrackRevisions = $true
        (Get-MarkRange $doc 1).Delete() | Out-Null
        $doc } }
$cases['mark-insert-in-heading'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Alpha one two`rBeta two"
        $doc.Paragraphs.Item(1).Style = $doc.Styles.Item(-2)
        $doc.TrackRevisions = $true
        $r = Find-Range $doc 'one '
        $r.Collapse(0)
        $r.InsertParagraphAfter()
        $doc } }
$cases['mark-insert-at-end-of-centered'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Alpha one`rBeta two"
        $doc.Paragraphs.Item(1).Alignment = 1
        $doc.TrackRevisions = $true
        $r = Get-MarkRange $doc 1
        $r.Collapse(1)
        $r.InsertParagraphAfter()
        $doc } }
$cases['row-insert'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Intro text"
        $r = $doc.Content; $r.Collapse(0)
        $t = $doc.Tables.Add($r, 2, 2)
        $t.Cell(1, 1).Range.Text = 'a1'; $t.Cell(1, 2).Range.Text = 'b1'; $t.Cell(2, 1).Range.Text = 'a2'; $t.Cell(2, 2).Range.Text = 'b2'
        $doc.TrackRevisions = $true
        $t.Rows.Add($t.Rows.Item(1)) | Out-Null
        $doc } }
$cases['row-delete'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Intro text"
        $r = $doc.Content; $r.Collapse(0)
        $t = $doc.Tables.Add($r, 3, 2)
        for ($i = 1; $i -le 3; $i++) { $t.Cell($i, 1).Range.Text = "a$i"; $t.Cell($i, 2).Range.Text = "b$i" }
        $doc.TrackRevisions = $true
        $t.Rows.Item(2).Delete()
        $doc } }
$cases['row-delete-all-last-in-body'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Intro text"
        $r = $doc.Content; $r.Collapse(0)
        $t = $doc.Tables.Add($r, 2, 2)
        for ($i = 1; $i -le 2; $i++) { $t.Cell($i, 1).Range.Text = "a$i"; $t.Cell($i, 2).Range.Text = "b$i" }
        $doc.TrackRevisions = $true
        $t.Delete()
        $doc } }
$cases['row-delete-all-crafted-no-paragraph-after'] = @{ Steps = @('tracked', 'accept-all', 'reject-all'); Crafted = $true; Body = {
        $d = 'w:id="{0}" w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        $row = { param($n, $i) "<w:tr><w:trPr><w:del $($d -f $n)/></w:trPr><w:tc><w:tcPr><w:tcW w:w=`"4000`" w:type=`"dxa`"/></w:tcPr><w:p><w:del $($d -f ($n + 1))><w:r><w:delText>cell$i</w:delText></w:r></w:del></w:p></w:tc></w:tr>" }
        '<w:p><w:r><w:t>Intro text</w:t></w:r></w:p><w:tbl><w:tblPr><w:tblW w:w="4000" w:type="dxa"/></w:tblPr><w:tblGrid><w:gridCol w:w="4000"/></w:tblGrid>' +
        (& $row 10 1) + (& $row 20 2) + '</w:tbl>' } }
$cases['move-pair-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        '<w:p><w:moveFromRangeStart w:id="1" w:name="move1" ' + $d + '/><w:moveFrom w:id="2" ' + $d + '><w:r><w:t>Moved words</w:t></w:r></w:moveFrom><w:moveFromRangeEnd w:id="1"/><w:r><w:t xml:space="preserve"> stay</w:t></w:r></w:p>' +
        '<w:p><w:r><w:t>Middle paragraph</w:t></w:r></w:p>' +
        '<w:p><w:moveToRangeStart w:id="3" w:name="move1" ' + $d + '/><w:moveTo w:id="4" ' + $d + '><w:r><w:t>Moved words</w:t></w:r></w:moveTo><w:moveToRangeEnd w:id="3"/><w:r><w:t xml:space="preserve"> arrive</w:t></w:r></w:p>' } }
$cases['move-whole-paragraph-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        '<w:p><w:pPr><w:rPr><w:moveFrom w:id="5" ' + $d + '/></w:rPr></w:pPr><w:moveFromRangeStart w:id="1" w:name="move2" ' + $d + '/><w:moveFrom w:id="2" ' + $d + '><w:r><w:t>Whole paragraph</w:t></w:r></w:moveFrom><w:moveFromRangeEnd w:id="1"/></w:p>' +
        '<w:p><w:r><w:t>Middle paragraph</w:t></w:r></w:p>' +
        '<w:p><w:pPr><w:rPr><w:moveTo w:id="6" ' + $d + '/></w:rPr></w:pPr><w:moveToRangeStart w:id="3" w:name="move2" ' + $d + '/><w:moveTo w:id="4" ' + $d + '><w:r><w:t>Whole paragraph</w:t></w:r></w:moveTo><w:moveToRangeEnd w:id="3"/></w:p>' } }
$cases['format-run-change'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Plain italic words here"
        (Find-Range $doc 'italic').Font.Italic = 1
        $doc.TrackRevisions = $true
        $r = Find-Range $doc 'italic'
        $r.Font.Bold = 1
        $r.Font.Size = 16
        $r2 = Find-Range $doc 'here'
        $r2.Font.Bold = 1
        $doc } }
$cases['format-paragraph-change'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Alpha one`rBeta two"
        $doc.Paragraphs.Item(1).Alignment = 1
        $doc.Paragraphs.Item(1).LeftIndent = 20
        $doc.TrackRevisions = $true
        $doc.Paragraphs.Item(1).Alignment = 2
        $doc.Paragraphs.Item(1).SpaceAfter = 30
        $doc.Paragraphs.Item(2).Style = $doc.Styles.Item(-2)
        $doc } }
$cases['delete-with-footnote'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc 'Before MID after'
        $r = Find-Range $doc 'MID'
        $e = $r.End
        $r.Collapse(0)
        $doc.Footnotes.Add($r, $missing, 'Note text') | Out-Null
        $start = (Find-Range $doc 'MID').Start
        $doc.TrackRevisions = $true
        $doc.Range($start, $e + 1).Delete() | Out-Null
        $doc } }
$cases['delete-with-bookmark'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc 'Before MID after'
        $r = Find-Range $doc 'MID'
        $doc.Bookmarks.Add('Mark1', $r) | Out-Null
        $doc.TrackRevisions = $true
        (Find-Range $doc 'MID').Delete() | Out-Null
        $doc } }
$cases['delete-with-comment'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc 'Before MID after'
        $r = Find-Range $doc 'MID'
        $doc.Comments.Add($r, 'Comment text') | Out-Null
        $doc.TrackRevisions = $true
        (Find-Range $doc 'MID').Delete() | Out-Null
        $doc } }
$cases['delete-with-field'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc 'Before MID after'
        $r = Find-Range $doc 'MID'
        $f = $doc.Fields.Add($r, 33)
        $start = $f.Code.Start - 1
        $end = $f.Result.End + 1
        $doc.TrackRevisions = $true
        $doc.Range($start, $end).Delete() | Out-Null
        $doc } }
$cases['hyperlink-insert-and-delete'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc 'Go LINKTEXT end'
        $r = Find-Range $doc 'LINKTEXT'
        $doc.Hyperlinks.Add($r, 'https://example.org/page', $missing, $missing, 'link text here') | Out-Null
        $doc.TrackRevisions = $true
        $f = $doc.Fields.Item(1)
        $p = $f.Result.Start + 4
        $doc.Range($p, $p).InsertAfter('XX')
        $f = $doc.Fields.Item(1)
        $q = $f.Result.Start + 9
        $doc.Range($q, $q + 2).Delete() | Out-Null
        $doc } }
$cases['table-cell-revisions'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc 'Intro text'
        $r = $doc.Content; $r.Collapse(0)
        $t = $doc.Tables.Add($r, 2, 2)
        $t.Cell(1, 1).Range.Text = 'alpha beta'; $t.Cell(1, 2).Range.Text = 'b1'; $t.Cell(2, 1).Range.Text = 'a2'; $t.Cell(2, 2).Range.Text = 'b2'
        $doc.TrackRevisions = $true
        $c = $t.Cell(1, 1).Range
        $c.SetRange($c.Start, $c.Start + 5)
        $c.Delete() | Out-Null
        $c2 = $t.Cell(1, 2).Range
        $c2.SetRange($c2.Start, $c2.Start)
        $c2.InsertAfter('new ')
        $t.Cell(2, 2).Shading.BackgroundPatternColor = 255
        $doc } }
$cases['mark-delete-crafted-different-styles-no-pprchange'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        '<w:p><w:pPr><w:pStyle w:val="' + $script:HeadingId + '"/><w:rPr><w:del w:id="1" ' + $d + '/></w:rPr></w:pPr><w:r><w:t>Alpha one</w:t></w:r></w:p>' +
        '<w:p><w:pPr><w:jc w:val="right"/></w:pPr><w:r><w:t>Beta two</w:t></w:r></w:p><w:p><w:r><w:t>Gamma three</w:t></w:r></w:p>' } }
$cases['mark-insert-crafted-different-styles'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        '<w:p><w:pPr><w:pStyle w:val="' + $script:HeadingId + '"/><w:rPr><w:ins w:id="1" ' + $d + '/></w:rPr></w:pPr><w:r><w:t>Alpha one</w:t></w:r></w:p>' +
        '<w:p><w:pPr><w:jc w:val="right"/></w:pPr><w:r><w:t>Beta two</w:t></w:r></w:p><w:p><w:r><w:t>Gamma three</w:t></w:r></w:p>' } }
$cases['mark-delete-before-table-crafted'] = @{ Steps = @('tracked', 'accept-all', 'reject-all'); Crafted = $true; Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        '<w:p><w:pPr><w:rPr><w:del w:id="1" ' + $d + '/></w:rPr></w:pPr><w:r><w:t>Alpha one</w:t></w:r></w:p>' +
        '<w:tbl><w:tblPr><w:tblW w:w="4000" w:type="dxa"/></w:tblPr><w:tblGrid><w:gridCol w:w="4000"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w="4000" w:type="dxa"/></w:tcPr><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>' +
        '<w:p><w:r><w:t>Gamma three</w:t></w:r></w:p>' } }
$cases['ins-wrapping-del-other-author-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        '<w:p><w:r><w:t xml:space="preserve">Keep </w:t></w:r><w:ins w:id="1" w:author="Probe Author" w:date="2026-01-01T00:00:00Z"><w:del w:id="2" w:author="Other Author" w:date="2026-01-02T00:00:00Z"><w:r><w:delText>inserted then deleted</w:delText></w:r></w:del></w:ins><w:r><w:t xml:space="preserve"> end</w:t></w:r></w:p>' } }
$cases['author-absent-crafted'] =@{ Steps = $stdSteps; Crafted = $true; Body = {
        '<w:p><w:r><w:t xml:space="preserve">Keep </w:t></w:r><w:ins w:id="1"><w:r><w:t>added</w:t></w:r></w:ins><w:del w:id="2"><w:r><w:delText xml:space="preserve"> removed</w:delText></w:r></w:del><w:r><w:t xml:space="preserve"> end</w:t></w:r></w:p>' } }

$mkd = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
$cases['hyperlink-element-ins-del-crafted'] = @{ Steps = $stdSteps; Crafted = $true
    Rels = '<Relationship Id="rIdProbe1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/hyperlink" Target="https://example.org/page" TargetMode="External"/>'
    Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        '<w:p><w:r><w:t xml:space="preserve">Go </w:t></w:r><w:hyperlink r:id="rIdProbe1" w:history="1"><w:r><w:t xml:space="preserve">link </w:t></w:r><w:ins w:id="1" ' + $d + '><w:r><w:t>XX</w:t></w:r></w:ins><w:del w:id="2" ' + $d + '><w:r><w:delText>text</w:delText></w:r></w:del><w:r><w:t xml:space="preserve"> here</w:t></w:r></w:hyperlink><w:r><w:t xml:space="preserve"> end</w:t></w:r></w:p>' +
        '<w:p><w:r><w:t xml:space="preserve">Whole </w:t></w:r><w:hyperlink r:id="rIdProbe1" w:history="1"><w:ins w:id="3" ' + $d + '><w:r><w:t>inserted link text</w:t></w:r></w:ins></w:hyperlink><w:r><w:t xml:space="preserve"> end</w:t></w:r></w:p>' +
        '<w:p><w:r><w:t xml:space="preserve">Wrapped </w:t></w:r><w:ins w:id="4" ' + $d + '><w:hyperlink r:id="rIdProbe1" w:history="1"><w:r><w:t>link in an insertion</w:t></w:r></w:hyperlink></w:ins><w:r><w:t xml:space="preserve"> end</w:t></w:r></w:p>' } }
$cases['row-property-change-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        $d = 'w:author="Probe Author" w:date="2026-01-01T00:00:00Z"'
        $cell = '<w:tc><w:tcPr><w:tcW w:w="4000" w:type="dxa"/></w:tcPr><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc>'
        '<w:p><w:r><w:t>Intro text</w:t></w:r></w:p><w:tbl><w:tblPr><w:tblW w:w="4000" w:type="dxa"/></w:tblPr><w:tblGrid><w:gridCol w:w="4000"/></w:tblGrid>' +
        '<w:tr><w:trPr><w:cantSplit/><w:trPrChange w:id="1" ' + $d + '><w:trPr/></w:trPrChange></w:trPr>' + $cell + '</w:tr>' +
        '<w:tr><w:trPr><w:trHeight w:val="600"/><w:trPrChange w:id="2" ' + $d + '><w:trPr><w:trHeight w:val="300"/></w:trPr></w:trPrChange></w:trPr>' + $cell + '</w:tr></w:tbl><w:p/>' } }
$cases['row-property-change'] = @{ Steps = $stdSteps; Build = {
        $doc = $script:word.Documents.Add()
        Set-Plain $doc "Intro text"
        $r = $doc.Content; $r.Collapse(0)
        $t = $doc.Tables.Add($r, 2, 2)
        for ($i = 1; $i -le 2; $i++) { $t.Cell($i, 1).Range.Text = "a$i"; $t.Cell($i, 2).Range.Text = "b$i" }
        $doc.TrackRevisions = $true
        $t.Rows.Item(1).AllowBreakAcrossPages = 0
        $t.Rows.Item(2).HeightRule = 1
        $t.Rows.Item(2).Height = 40
        $doc } }
$cases['last-mark-insert-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        '<w:p><w:r><w:t>Alpha one</w:t></w:r></w:p><w:p><w:pPr><w:rPr><w:ins w:id="1" ' + $mkd + '/></w:rPr></w:pPr><w:r><w:t>Beta two</w:t></w:r></w:p>' } }
$cases['last-mark-delete-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        '<w:p><w:r><w:t>Alpha one</w:t></w:r></w:p><w:p><w:pPr><w:rPr><w:del w:id="1" ' + $mkd + '/></w:rPr></w:pPr><w:r><w:t>Beta two</w:t></w:r></w:p>' } }
$cases['two-first-mark-insert-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        '<w:p><w:pPr><w:rPr><w:ins w:id="1" ' + $mkd + '/></w:rPr></w:pPr><w:r><w:t>Alpha one</w:t></w:r></w:p><w:p><w:r><w:t>Beta two</w:t></w:r></w:p>' } }
$cases['two-first-mark-delete-crafted'] = @{ Steps = $stdSteps; Crafted = $true; Body = {
        '<w:p><w:pPr><w:rPr><w:del w:id="1" ' + $mkd + '/></w:rPr></w:pPr><w:r><w:t>Alpha one</w:t></w:r></w:p><w:p><w:r><w:t>Beta two</w:t></w:r></w:p>' } }

# ---------------------------------------------------------------- run

$script:word = New-Object -ComObject Word.Application
$word = $script:word
$word.Visible = $true
$word.DisplayAlerts = 0
$oldName = $word.UserName
$oldInitials = $word.UserInitials
$oldLocal = $word.Options.UseLocalUserInfo
$failed = 0
try {
    $word.Options.UseLocalUserInfo = $true
    $word.UserName = 'Probe Author'
    $word.UserInitials = 'PA'
    $version = $word.Version + ' build ' + $word.Build
    foreach ($name in $cases.Keys) {
        if (-not (@($Only | Where-Object { $name -like $_ }))) { continue }
        $case = $cases[$name]
        $root = [System.Xml.Linq.XElement]::new('word-case', [System.Xml.Linq.XAttribute]::new('name', $name), [System.Xml.Linq.XAttribute]::new('word', $version))
        $root.Add([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w', $wNs.NamespaceName))
        $crafted = $null
        if ($case.Crafted) { $crafted = New-CraftedDocx $case.Body $case.Rels }
        try {
            foreach ($step in $case.Steps) {
                $step_el = [System.Xml.Linq.XElement]::new('step', [System.Xml.Linq.XAttribute]::new('name', $step))
                try {
                    $doc = if ($case.Crafted) { Open-Docx $crafted } else { & $case.Build }
                    $doc.TrackRevisions = $false
                    $count = $doc.Revisions.Count
                    $types = @(foreach ($rev in $doc.Revisions) { $rev.Type }) -join ','
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('revisionsBefore', $count))
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('revisionTypes', $types))
                    $err = $null
                    try {
                        switch ($step) {
                            'accept-all' { $doc.AcceptAllRevisions() }
                            'reject-all' { $doc.RejectAllRevisions() }
                            'accept-first' { if ($count -gt 0) { $doc.Revisions.Item(1).Accept() } }
                            'reject-first' { if ($count -gt 0) { $doc.Revisions.Item(1).Reject() } }
                            'accept-last' { if ($count -gt 0) { $doc.Revisions.Item($count).Accept() } }
                            'reject-last' { if ($count -gt 0) { $doc.Revisions.Item($count).Reject() } }
                        }
                    }
                    catch { $err = $_.Exception.Message.Trim() }
                    if ($err) { $step_el.Add([System.Xml.Linq.XAttribute]::new('error', $err)) }
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('revisionsAfter', $doc.Revisions.Count))
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('footnotes', $doc.Footnotes.Count))
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('comments', $doc.Comments.Count))
                    $out = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
                    $doc.SaveAs2($out, 12)
                    $doc.Close(0)
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('footnotePartIds', (Get-PartIds $out 'word/footnotes.xml' 'footnote')))
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('commentPartIds', (Get-PartIds $out 'word/comments.xml' 'comment')))
                    $step_el.Add((Get-BodyXml $out))
                }
                catch {
                    $step_el.Add([System.Xml.Linq.XAttribute]::new('failure', $_.Exception.Message.Trim()))
                    $failed++
                    try { $doc.Close(0) } catch { }
                }
                $root.Add($step_el)
            }
        }
        finally { }
        $settings = [System.Xml.XmlWriterSettings]::new()
        $settings.Indent = $true
        $settings.NewLineChars = "`n"
        $settings.Encoding = [System.Text.UTF8Encoding]::new($false)
        $writer = [System.Xml.XmlWriter]::Create((Join-Path $OutDir ($name + '.xml')), $settings)
        $root.Save($writer)
        $writer.Dispose()
        "{0}: {1} steps" -f $name, $case.Steps.Count
    }
}
finally {
    $word.UserName = $oldName
    $word.UserInitials = $oldInitials
    $word.Options.UseLocalUserInfo = $oldLocal
    $word.Quit(0)
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
exit $failed
