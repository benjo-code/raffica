<#
.SYNOPSIS
  Asks Word on which page every paragraph around a manual page break lands (milestone 4.5c, the layout rules of PageBreakLayoutTests).

.DESCRIPTION
  Builds small documents with made-up text (a page break at the end of a paragraph, alone in a paragraph, in front of section marks, continuous sections, the end of the document), opens each read-only in an
  own invisible Word instance and prints the page count and, per paragraph, the page and the height on the page of its start and of its end. Nothing is saved by Word and only this instance is quit.

.PARAMETER OutDir
  The folder the built documents are written to.

.PARAMETER Mode
  The compatibility mode the documents declare (15, or 12).

.EXAMPLE
  pwsh tools/word-break-pages.ps1 -OutDir C:\temp\breaks -Mode 15
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [int]$Mode = 15
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
$wordNs = 'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$OutDir = (New-Item -ItemType Directory -Force -Path $OutDir).FullName

$section = '<w:sectPr><w:pgSz w:w="11906" w:h="16838"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/></w:sectPr>'

function New-Docx([string]$path, [string]$body, [bool]$continuous) {
    $last = if ($continuous) { $section.Replace('<w:sectPr>', '<w:sectPr><w:type w:val="continuous"/>') } else { $section }
    $parts = [ordered]@{
        '[Content_Types].xml'          = '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/><Override PartName="/word/settings.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.settings+xml"/></Types>'
        '_rels/.rels'                  = '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>'
        'word/_rels/document.xml.rels' = '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/settings" Target="settings.xml"/></Relationships>'
        'word/settings.xml'            = "<w:settings xmlns:w=`"$wordNs`"><w:compat><w:compatSetting w:name=`"compatibilityMode`" w:uri=`"http://schemas.microsoft.com/office/word`" w:val=`"$Mode`"/></w:compat></w:settings>"
        'word/document.xml'            = "<w:document xmlns:w=`"$wordNs`"><w:body>$body$last</w:body></w:document>"
    }
    $stream = [System.IO.File]::Open($path, 'Create')
    try {
        $zip = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Create)
        foreach ($name in $parts.Keys) {
            $entry = $zip.CreateEntry($name).Open()
            $bytes = [System.Text.Encoding]::UTF8.GetBytes($parts[$name])
            $entry.Write($bytes, 0, $bytes.Length)
            $entry.Dispose()
        }
        $zip.Dispose()
    }
    finally { $stream.Dispose() }
}

function P([string]$text, [string]$properties = '') { "<w:p><w:pPr>$properties</w:pPr><w:r><w:t>$text</w:t></w:r></w:p>" }
$break = '<w:r><w:br w:type="page"/></w:r>'
function Trailing([string]$text, [string]$properties = '') { "<w:p><w:pPr>$properties</w:pPr><w:r><w:t>$text</w:t></w:r>$break</w:p>" }
function Alone([string]$properties = '') { "<w:p><w:pPr>$properties</w:pPr>$break</w:p>" }
$mark = "<w:p><w:pPr>$section</w:pPr></w:p>"
$before = '<w:spacing w:before="720"/>'
$table = '<w:tbl><w:tblPr><w:tblW w:w="0" w:type="auto"/></w:tblPr><w:tblGrid><w:gridCol w:w="4000"/></w:tblGrid><w:tr><w:tc><w:tcPr><w:tcW w:w="4000" w:type="dxa"/></w:tcPr><w:p><w:r><w:t>cell</w:t></w:r></w:p></w:tc></w:tr></w:tbl>'

# name = body, and whether the last section is of the continuous kind
$cases = [ordered]@{
    'trail-next'           = @(((P 'a') + (Trailing 'b') + (P 'c')), $false)
    'alone-next'           = @(((P 'a') + (Alone) + (P 'c')), $false)
    'trail-next-before'    = @(((P 'a') + (Trailing 'b') + (P 'c' $before)), $false)
    'trail-after'          = @(((P 'a') + (Trailing 'b' '<w:spacing w:after="720"/>') + (P 'c')), $false)
    'trail-last'           = @(((P 'a') + (Trailing 'b')), $false)
    'alone-last'           = @(((P 'a') + (Alone)), $false)
    'alone-only'           = @((Alone), $false)
    'alone-empty'          = @(((P 'a') + (Alone) + '<w:p/>'), $false)
    'two-alone'            = @(((P 'a') + (Alone) + (Alone) + (P 'c')), $false)
    'trail-twice'          = @(((P 'a') + "<w:p><w:r><w:t>b</w:t></w:r>$break$break</w:p>" + (P 'c')), $false)
    'trail-pbb'            = @(((P 'a') + (Trailing 'b') + (P 'c' '<w:pageBreakBefore/>')), $false)
    'alone-pbb'            = @(((P 'a') + (Alone) + (P 'c' '<w:pageBreakBefore/>')), $false)
    'trail-sectnext'       = @(((P 'a') + (Trailing 'b' $section) + (P 'c')), $false)
    'alone-sectnext'       = @(((P 'a') + (Alone $section) + (P 'c')), $false)
    'trail-then-sectmark'  = @(((P 'a') + (Trailing 'b') + $mark + (P 'c')), $false)
    'trail-sectcont'       = @(((P 'a') + (Trailing 'b' $section) + (P 'c')), $true)
    'alone-sectcont'       = @(((P 'a') + (Alone $section) + (P 'c')), $true)
    'ab-sectmark'          = @(((P 'a') + (P 'b') + (Alone) + $mark + (P 'c')), $false)
    'ab-sectmarkcont'      = @(((P 'a') + (P 'b') + (Alone) + $mark + (P 'c')), $true)
    'ab-empty-sectmark'    = @(((P 'a') + (Alone) + '<w:p/>' + $mark + (P 'c')), $false)
    'ab-sectmarktext'      = @(((P 'a') + (Alone) + (P 'm' $section) + (P 'c')), $false)
    'ab-sectmarkcont-c'    = @(((P 'a') + (Alone) + (P 'm' $section) + (P 'c')), $true)
    'first-sectmark'       = @(((Alone) + $mark + (P 'c')), $false)
    'after-sect-alone'     = @(((P 'a' $section) + (Alone) + (P 'c')), $false)
    'trail-trail-sectmark' = @(((P 'a') + (Alone) + (Alone) + $mark + (P 'c')), $false)
    'trail-table'          = @(((P 'a') + (Trailing 'b') + $table + (P 'c')), $false)
    'middle'               = @(((P 'a') + "<w:p><w:r><w:t>b</w:t></w:r>$break<w:r><w:t>d</w:t></w:r></w:p>" + (P 'c')), $false)
    'lead'                 = @(((P 'a') + "<w:p>$break<w:r><w:t>d</w:t></w:r></w:p>" + (P 'c')), $false)
}

$word = New-Object -ComObject Word.Application
try {
    $word.Visible = $false
    $word.DisplayAlerts = 0
    'Word {0} build {1}, mode {2}' -f $word.Version, $word.Build, $Mode
    foreach ($name in $cases.Keys) {
        $path = Join-Path $OutDir "$name-$Mode.docx"
        New-Docx $path $cases[$name][0] $cases[$name][1]
        $missing = [Type]::Missing
        $document = $word.Documents.Open($path, $false, $true, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $false, $false)
        try {
            $document.Repaginate()
            $paragraphs = foreach ($paragraph in $document.Paragraphs) {
                $start = $document.Range($paragraph.Range.Start, $paragraph.Range.Start)
                $end = $document.Range($paragraph.Range.End - 1, $paragraph.Range.End - 1)
                $text = $paragraph.Range.Text -replace "`r", '' -replace "`f", '\f' -replace [char]7, ''
                '[{0} p{1} y{2} -> p{3} y{4}]' -f $text, $start.Information(3), $start.Information(6), $end.Information(3), $end.Information(6)
            }
            '{0} pages={1} mode={2} {3}' -f $name, $document.ComputeStatistics(2), $document.CompatibilityMode, ($paragraphs -join ' ')
        }
        finally { $document.Close(0) }
    }
}
finally {
    # Quit(SaveChanges = wdDoNotSaveChanges): only this instance.
    $word.Quit(0)
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
}
