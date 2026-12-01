<#
.SYNOPSIS
  Opens DOCX files in Microsoft Word and compares the links, the text and the page count Word reads with what Write expects (Windows only, needs Word).

.DESCRIPTION
  For the milestone 4.5c Word check (Docs/write-word-check.md): next to every file lies <name>.expected.json (WordCheckLinkFilesTests writes it) with the pages of Write's layout, the text of every paragraph of the body
  and of the footnotes and endnotes, the texts of the headers and footers and every link with its story, address, sub-address and text. Each file is copied to a temporary file and opened read-only through Word's COM
  automation with repair switched off. Differences are printed.

  Compared: the page count; every paragraph of the body and the notes in order, empty ones too, with line, page and column breaks written as {line}, {page} and {column}; every distinct text of the headers and footers;
  every link, without order (a link of a header or footer is counted once however many sections Word shows it in).
  Not compared: formatting, styles and numbering labels; section breaks; note marks, pictures and other objects; spaces and tabs at the ends of a paragraph; the numbers in headers and footers (every number reads as #),
  empty header and footer paragraphs and which section shows which header or footer.
  The copy is closed without saving. The exit code is 1 when a file differs or Word could not read it, 2 on bad input, else 0. It prints text of the files, so run it on the files made for the check, not on private documents.

.EXAMPLE
  pwsh tools/word-links.ps1 C:\temp\check\*.docx
#>
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Files)

if (-not $Files) { Write-Error 'Give one or more .docx files.'; exit 2 }
$paths = foreach ($file in $Files) {
    $found = @(Resolve-Path -Path $file -ErrorAction SilentlyContinue)
    if (-not $found) { Write-Error "Not a file: $file"; exit 2 }
    foreach ($one in $found) {
        if (-not (Test-Path -LiteralPath ([IO.Path]::ChangeExtension($one.Path, '.expected.json')))) { Write-Error "No .expected.json next to $($one.Path)"; exit 2 }
        $one.Path
    }
}

# Text as a reader sees it, the breaks written out (Word's line break is character 11, its page break 12 and its column break 14): no paragraph, cell or note marks and no object characters, trimmed of spaces and tabs.
function Format-Text([string]$text) {
    if ($null -eq $text) { return '' }
    $shown = $text.Replace([string][char]11, '{line}').Replace([string][char]12, '{page}').Replace([string][char]14, '{column}')
    return ($shown -replace '[\x00-\x08\x0A-\x1F\uFFFC]', '').Trim([char[]]@(' ', "`t"))
}

# Every paragraph of a story, empty ones too. In the body ($body is the document) the mark behind the last cell of a table row is no paragraph of the file and is left out, and the character 12 that stands for a section
# break at the end of a section is no page break of the text.
function Read-Paragraphs($range, $body) {
    $sections = if ($null -ne $body) { $body.Sections.Count } else { 0 }
    foreach ($paragraph in $range.Paragraphs) {
        $start = [int]$paragraph.Range.Start
        if ($null -ne $body -and $body.Range($start, $start).Information(31)) { continue }
        $text = [string]$paragraph.Range.Text
        if ($null -ne $body -and $text.EndsWith([string][char]12)) {
            $section = $paragraph.Range.Sections.First
            if ($section.Index -lt $sections -and $paragraph.Range.End -eq $section.Range.End) { $text = $text.Substring(0, $text.Length - 1) }
        }
        # An inline picture stands in the text as one character of Word's own ("/"): taken out once for each.
        foreach ($shape in $paragraph.Range.InlineShapes) {
            $mark = [string]$shape.Range.Text
            $at = if ($mark.Length -gt 0) { $text.IndexOf($mark, [StringComparison]::Ordinal) } else { -1 }
            if ($at -ge 0) { $text = $text.Remove($at, $mark.Length) }
        }
        Format-Text $text
    }
}

# The distinct texts of the headers and footers of every section, every number as #.
function Read-HeaderTexts($document) {
    $texts = foreach ($section in $document.Sections) {
        foreach ($set in @($section.Headers, $section.Footers)) {
            foreach ($kind in 1, 2, 3) {
                $part = $set.Item($kind)
                if (-not $part.Exists) { continue }
                foreach ($paragraph in $part.Range.Paragraphs) {
                    $text = (Format-Text ([string]$paragraph.Range.Text)) -replace '[0-9]+', '#'
                    if ($text.Length -gt 0) { $text }
                }
            }
        }
    }
    $texts | Sort-Object -CaseSensitive -Unique
}

function Format-Link([string]$story, [string]$address, [string]$anchor, [string]$text) {
    return '{0} | address "{1}" | anchor "{2}" | text "{3}"' -f $story, $address, $anchor, $text
}

# wdStoryType: 1 main text, 2 footnotes, 3 endnotes, 6 to 11 headers and footers.
function Read-Links($document) {
    $names = @{ 1 = 'body'; 2 = 'footnote'; 3 = 'endnote'; 6 = 'headerfooter'; 7 = 'headerfooter'; 8 = 'headerfooter'; 9 = 'headerfooter'; 10 = 'headerfooter'; 11 = 'headerfooter' }
    $headers = @{}
    foreach ($first in $document.StoryRanges) {
        $story = $first
        while ($null -ne $story) {
            $name = $names[[int]$story.StoryType]
            if ($name) {
                foreach ($link in $story.Hyperlinks) {
                    $line = Format-Link $name ([string]$link.Address) ([string]$link.SubAddress) (Format-Text $link.Range.Text)
                    if ($name -eq 'headerfooter') { $headers[$line] = $true } else { $line }
                }
            }
            $story = $story.NextStoryRange
        }
    }
    $headers.Keys
}

function Compare-Lists([string]$file, [string]$what, [string[]]$expected, [string[]]$actual) {
    $count = [Math]::Max($expected.Count, $actual.Count)
    $shown = 0
    $different = 0
    for ($i = 0; $i -lt $count; $i++) {
        $a = if ($i -lt $expected.Count) { $expected[$i] } else { '(none)' }
        $b = if ($i -lt $actual.Count) { $actual[$i] } else { '(none)' }
        if ($a -ceq $b) { continue }
        $different++
        if ($shown -lt 12) {
            $shown++
            '{0}: DIFFERENT {1} {2}: Write [{3}], Word [{4}]' -f $file, $what, ($i + 1), ($a -replace "`t", '\t'), ($b -replace "`t", '\t') | Write-Host
        }
    }
    return $different
}

$word = New-Object -ComObject Word.Application
$word.Visible = $true
$word.DisplayAlerts = 0
$work = Join-Path ([IO.Path]::GetTempPath()) ('word-links-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$failed = 0
try {
    foreach ($full in $paths) {
        $name = Split-Path $full -Leaf
        $expected = Get-Content -LiteralPath ([IO.Path]::ChangeExtension($full, '.expected.json')) -Raw -Encoding utf8 | ConvertFrom-Json
        $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
        Copy-Item -LiteralPath $full -Destination $copy
        $document = $null
        try {
            $missing = [Type]::Missing
            # Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert,
            #      WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible, OpenAndRepair)
            $document = $word.Documents.Open($copy, $false, $true, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $true, $false)
            $document.ActiveWindow.View.ShowFieldCodes = $false
            $document.Repaginate()
            $pages = [int]$document.ComputeStatistics(2)
            $different = 0
            if ($pages -ne [int]$expected.pages) {
                $different++
                '{0}: DIFFERENT pages: Write {1}, Word {2}' -f $name, $expected.pages, $pages
            }
            $body = @(Read-Paragraphs $document.Content $document)
            $different += Compare-Lists $name 'body paragraph' @($expected.body) $body
            $notes = @()
            if ($document.Footnotes.Count -gt 0) { $notes += @(Read-Paragraphs $document.StoryRanges.Item(2) $null) }
            if ($document.Endnotes.Count -gt 0) { $notes += @(Read-Paragraphs $document.StoryRanges.Item(3) $null) }
            $different += Compare-Lists $name 'note paragraph' @($expected.notes) $notes
            $headers = @(Read-HeaderTexts $document)
            $different += Compare-Lists $name 'header or footer text' @($expected.headers | Sort-Object -CaseSensitive) $headers
            $wanted = @($expected.links | ForEach-Object { Format-Link $_.story $_.address $_.anchor $_.text })
            $wanted = @(@($wanted | Where-Object { $_ -notlike 'headerfooter *' }) + @($wanted | Where-Object { $_ -like 'headerfooter *' } | Select-Object -Unique) | Sort-Object -CaseSensitive)
            $read = @(Read-Links $document | Sort-Object -CaseSensitive)
            $different += Compare-Lists $name 'link' $wanted $read
            '{0}: {1} pages, {2} body paragraphs, {3} note paragraphs, {4} header texts, {5} links, {6} DIFFERENT' -f $name, $pages, $body.Count, $notes.Count, $headers.Count, $read.Count, $different
            if ($different -gt 0) { $failed++ }
        }
        catch {
            $failed++
            '{0}: Word could not read it - {1}' -f $name, $_.Exception.Message.Trim()
        }
        finally {
            if ($null -ne $document) { $document.Close($false) }
        }
    }
}
finally {
    $word.Quit()
    [void][Runtime.InteropServices.Marshal]::ReleaseComObject($word)
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
'files: {0}, with differences: {1}' -f @($paths).Count, $failed
if ($failed -gt 0) { exit 1 }
exit 0
