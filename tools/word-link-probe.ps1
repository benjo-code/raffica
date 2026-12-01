<#
.SYNOPSIS
  Asks Microsoft Word what it does for page and line breaks, hyperlinks, typing at the edges of a link and replacing text (Windows only, needs Word).

.DESCRIPTION
  The probe of milestone 4.5c (Docs/write-word-check.md, "Links, replace and breaks"). For every case it makes a new document with made-up text through Word's COM
  automation, runs one operation, saves the document into a temporary folder below -OutDir and prints, per step: the page count, the page of every paragraph, the caret
  (paragraph, offset, the text before it in that paragraph, paragraph style), what Word reports about the links, the body XML of the saved main part, the hyperlink
  relationships and the styles the body names. The same goes into <OutDir>/<case>.xml (the test fixtures of tests/Raffica.Write.Tests/TestData/Word45c). From the body the
  revision session ids, the paragraph ids, the proofing marks, the cached page break marks and the properties of the last section are removed; nothing else of a package is read, so no
  document property reaches the output.

  Positions are Word's character positions. A hyperlink is a field in Word's model: its range starts before the field begin character and its result (the shown
  text) lies between the separator and the end character, so "range" and "result" of a link are both printed and a caret can stand at either of the two starts and ends.
  Typing is Selection.TypeText and carets are set with Selection.SetRange, MoveRight, MoveLeft, HomeKey and EndKey; no keyboard input is sent.
  The script starts a Word instance of its own, closes the documents it made and quits that instance; it never ends a process.

  The exit code is the number of cases that failed (an error Word reports for an operation that is itself the answer is recorded in the step and is not a failure), 2 on bad input.

.EXAMPLE
  pwsh tools/word-link-probe.ps1 -OutDir C:\temp\probe

.EXAMPLE
  pwsh tools/word-link-probe.ps1 -OutDir C:\temp\probe -ReadFiles C:\temp\check\trailing-page-break-split.docx
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    # Existing files (made for the check, with made-up text) that Word opens read-only and reports on, a file in an older compatibility mode also after a copy of it
    # was switched to mode 15 and opened again; with this the built cases are skipped.
    [string[]]$ReadFiles,
    # A wildcard that limits the built cases to the matching names.
    [string]$Only = '*'
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.Xml.Linq
foreach ($file in $ReadFiles) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) { [Console]::Error.WriteLine("Not a file: $file"); exit 2 }
}

$OutDir = (New-Item -ItemType Directory -Force -Path $OutDir).FullName
$work = Join-Path $OutDir ('docx-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null

$wNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$rNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/officeDocument/2006/relationships'
$w14Ns = [System.Xml.Linq.XNamespace]'http://schemas.microsoft.com/office/word/2010/wordml'

# ---------------------------------------------------------------- reading a saved package

function Read-Part([System.IO.Compression.ZipArchive]$zip, [string]$name) {
    $entry = $zip.GetEntry($name)
    if ($null -eq $entry) { return $null }
    $reader = [System.IO.StreamReader]::new($entry.Open(), [System.Text.Encoding]::UTF8)
    try { return [System.Xml.Linq.XDocument]::Parse($reader.ReadToEnd()) } finally { $reader.Dispose() }
}

function Read-Package([string]$path) {
    $stream = [System.IO.File]::Open($path, 'Open', 'Read', 'ReadWrite')
    try {
        $zip = [System.IO.Compression.ZipArchive]::new($stream, [System.IO.Compression.ZipArchiveMode]::Read)
        $main = Read-Part $zip 'word/document.xml'
        $rels = Read-Part $zip 'word/_rels/document.xml.rels'
        $styles = Read-Part $zip 'word/styles.xml'
        $body = [System.Xml.Linq.XElement]::new($main.Root.Element($wNs + 'body'))
        foreach ($element in @($body.Descendants())) {
            # The properties of the last section are the body's own child and say nothing here; a section break inside a paragraph stays.
            if ($element.Name -in @(($wNs + 'proofErr'), ($wNs + 'lastRenderedPageBreak')) -or ($element.Name -eq ($wNs + 'sectPr') -and $element.Parent -eq $body)) { $element.Remove(); continue }
            foreach ($attribute in @($element.Attributes())) {
                if (($attribute.Name.Namespace -eq $wNs -and $attribute.Name.LocalName -like 'rsid*') -or $attribute.Name -in @(($w14Ns + 'paraId'), ($w14Ns + 'textId'))) { $attribute.Remove() }
            }
        }

        $links = @()
        if ($null -ne $rels) {
            $links = @($rels.Root.Elements() | Where-Object { $_.Attribute('Type').Value.EndsWith('/hyperlink') } | ForEach-Object {
                    [System.Xml.Linq.XElement]::new('Relationship', @(
                            [System.Xml.Linq.XAttribute]::new('Id', $_.Attribute('Id').Value),
                            [System.Xml.Linq.XAttribute]::new('Type', 'hyperlink'),
                            [System.Xml.Linq.XAttribute]::new('Target', $_.Attribute('Target').Value),
                            [System.Xml.Linq.XAttribute]::new('TargetMode', [string]$_.Attribute('TargetMode').Value)))
                })
        }

        $used = @($body.Descendants() | Where-Object { $_.Name -in @(($wNs + 'pStyle'), ($wNs + 'rStyle')) } | ForEach-Object { $_.Attribute($wNs + 'val').Value } | Sort-Object -Unique)
        $named = @()
        foreach ($id in $used) {
            $style = $styles.Root.Elements($wNs + 'style') | Where-Object { $_.Attribute($wNs + 'styleId').Value -ceq $id } | Select-Object -First 1
            if ($null -eq $style) { continue }
            $copy = [System.Xml.Linq.XElement]::new($style)
            foreach ($element in @($copy.Descendants($wNs + 'rsid'))) { $element.Remove() }
            $named += $copy
        }

        return [pscustomobject]@{ Body = $body; Links = $links; Styles = $named }
    }
    finally { $stream.Dispose() }
}

function Format-Visible([string]$text) {
    if ($null -eq $text) { return '' }
    return ($text -replace '\\', '\\' -replace "`r", '\r' -replace "`n", '\n' -replace "`f", '\f' -replace "`v", '\v' -replace "`t", '\t' -replace [char]7, '\a' -replace '[\x00-\x1f]', '?')
}

function Get-Compact($element) {
    # Only for the console: a part serialized alone gets made-up prefixes, which are named w here.
    return ($element.ToString([System.Xml.Linq.SaveOptions]::DisableFormatting) -replace ' xmlns(:\w+)?="[^"]*"', '' -replace '\bp\d+:', 'w:')
}

# ---------------------------------------------------------------- a case and its steps

$script:current = $null

function Add-Facts([System.Xml.Linq.XElement]$step, [string]$name, [string]$value) {
    $step.SetAttributeValue($name, $value)
    '  {0}: {1}' -f $name, $value
}

# Saves the document and records one step. Writes the console block and appends the step to the fixture of the current case.
function Save-Step($document, [string]$name, [hashtable]$More = @{}, [switch]$ReadOnly) {
    $step = [System.Xml.Linq.XElement]::new('step', [System.Xml.Linq.XAttribute]::new('name', $name))
    '-- step {0}' -f $name
    $document.Repaginate()
    Add-Facts $step 'pages' ([string]$document.ComputeStatistics(2))
    Add-Facts $step 'paragraphPages' ((@(foreach ($paragraph in $document.Paragraphs) { $start = $document.Range($paragraph.Range.Start, $paragraph.Range.Start); [string]$start.Information(3) })) -join ' ')
    if (-not $ReadOnly) {
        $selection = $word.Selection
        $paragraph = $selection.Paragraphs.Item(1)
        $before = $document.Range(0, $paragraph.Range.End).Paragraphs.Count
        Add-Facts $step 'caretParagraph' ([string]$before)
        Add-Facts $step 'caretOffset' ([string]($selection.Start - $paragraph.Range.Start))
        if ($selection.End -ne $selection.Start) { Add-Facts $step 'selectionLength' ([string]($selection.End - $selection.Start)) }
        Add-Facts $step 'caretPosition' ([string]$selection.Start)
        Add-Facts $step 'textBeforeCaret' (Format-Visible $document.Range($paragraph.Range.Start, $selection.Start).Text)
        Add-Facts $step 'caretParagraphStyle' ([string]$paragraph.Style.NameLocal)
        Add-Facts $step 'caretPage' ([string]$selection.Information(3))
    }

    $index = 0
    foreach ($link in $document.Hyperlinks) {
        $index++
        $shown = try { $result = Get-LinkResult $link; if ($result.Text -ceq $link.Range.Text) { '{0}-{1}' -f $result.Start, $result.End } else { 'unknown' } } catch { 'unknown' }
        Add-Facts $step "link$index" ('address=[{0}] subAddress=[{1}] range={2}-{3} result={4} text=[{5}]' -f $link.Address, $link.SubAddress, $link.Range.Start, $link.Range.End, $shown, (Format-Visible $link.Range.Text))
    }

    foreach ($key in ($More.Keys | Sort-Object)) { Add-Facts $step $key ([string]$More[$key]) }

    if ($ReadOnly) { $path = $script:readPath }
    else {
        $path = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
        # SaveAs2(FileName, FileFormat, LockComments, Password, AddToRecentFiles)
        $document.SaveAs2($path, 12, $false, '', $false)
    }

    $package = Read-Package $path
    $step.Add($package.Body)
    '  body: ' + (@($package.Body.Elements() | ForEach-Object { Get-Compact $_ }) -join "`n        ")
    if ($package.Links.Count -gt 0) {
        $step.Add([System.Xml.Linq.XElement]::new('relationships', [object[]]$package.Links))
        foreach ($relationship in $package.Links) { '  relationship: ' + (Get-Compact $relationship) }
    }

    if ($package.Styles.Count -gt 0) {
        $step.Add([System.Xml.Linq.XElement]::new('styles', @([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w', $wNs.NamespaceName)) + $package.Styles))
        foreach ($style in $package.Styles) {
            '  style: id={0} type={1} name={2} basedOn={3} next={4}' -f $style.Attribute($wNs + 'styleId').Value, $style.Attribute($wNs + 'type').Value,
            $style.Element($wNs + 'name').Attribute($wNs + 'val').Value, $style.Element($wNs + 'basedOn')?.Attribute($wNs + 'val').Value, $style.Element($wNs + 'next')?.Attribute($wNs + 'val').Value
        }
    }

    $script:current.Add($step)
}

function Write-Fixture([System.Xml.Linq.XElement]$root, [string]$path) {
    $settings = [System.Xml.XmlWriterSettings]::new()
    $settings.Indent = $true
    $settings.NewLineChars = "`n"
    $settings.Encoding = [System.Text.UTF8Encoding]::new($false)
    $writer = [System.Xml.XmlWriter]::Create($path, $settings)
    try { $root.Save($writer) } finally { $writer.Dispose() }
    [System.IO.File]::AppendAllText($path, "`n")
}

$script:failed = 0

function Invoke-Case([string]$name, [string]$action, [scriptblock]$run) {
    if ($name -notlike $Only) { return }
    ''
    '=== case {0}: {1}' -f $name, $action
    $script:current = [System.Xml.Linq.XElement]::new('word-case', @(
            [System.Xml.Linq.XAttribute]::new('name', $name),
            [System.Xml.Linq.XAttribute]::new('action', $action),
            [System.Xml.Linq.XAttribute]::new('word', "$($word.Version) build $($word.Build)"),
            [System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w', $wNs.NamespaceName),
            [System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'r', $rNs.NamespaceName)))
    $document = $null
    try {
        $document = $word.Documents.Add()
        $script:current.SetAttributeValue('compatibilityMode', [string]$document.CompatibilityMode)
        & $run $document
        Write-Fixture $script:current (Join-Path $OutDir "$name.xml")
    }
    catch {
        $script:failed++
        'CASE FAILED: {0} (line {1})' -f $_.Exception.Message.Trim(), $_.InvocationInfo.ScriptLineNumber
    }
    finally {
        if ($null -ne $document) { $document.Close($false) }
    }
}

# Runs an operation whose refusal by Word is an answer: returns 'ok' or Word's message.
function Invoke-Recorded([scriptblock]$operation) {
    try { & $operation | Out-Null; return 'ok' } catch { return 'Word refused: ' + $_.Exception.Message.Trim() }
}

# ---------------------------------------------------------------- building documents

function Set-Paragraphs($document, [string[]]$texts) { $document.Content.Text = ($texts -join "`r") }

function Get-Paragraph($document, [int]$number) { return $document.Paragraphs.Item($number).Range }

# The positions of the shown text of a hyperlink: it lies directly before the field end character.
function Get-LinkResult($link) {
    $whole = $link.Range
    $end = $whole.End - 1
    return $whole.Document.Range($end - $whole.Text.Length, $end)
}

# The range of the first occurrence of a text, found without Find (so that no Find option of the session changes). Positions inside the code of a hyperlink field
# (which holds the address as text) are never taken.
function Get-TextRange($document, [string]$text) {
    $codes = @(foreach ($link in $document.Hyperlinks) { , @($link.Range.Start, (Get-LinkResult $link).Start) })
    for ($start = 0; $start + $text.Length -le $document.Content.End; $start++) {
        if ($codes | Where-Object { $start -ge $_[0] -and $start -lt $_[1] }) { continue }
        $candidate = $document.Range($start, $start + $text.Length)
        if ($candidate.Text -ceq $text) { return $candidate }
    }

    throw "Text not found in the probe document: $text"
}
function Set-Caret([int]$position) { $word.Selection.SetRange($position, $position) }

# ---------------------------------------------------------------- breaks

$pageBase = {
    param($document, $kind)
    switch ($kind) {
        'plain' {
            Set-Paragraphs $document 'First paragraph.', 'Alpha bravo charlie delta.', 'Last paragraph.'
            $middle = Get-Paragraph $document 2
            $middle.ParagraphFormat.Alignment = 1
            $middle.ParagraphFormat.SpaceAfter = 18
            (Get-TextRange $document 'charlie delta.').Bold = 1
        }
        'heading' {
            Set-Paragraphs $document 'First paragraph.', 'Chapter title', 'Last paragraph.'
            (Get-Paragraph $document 2).Style = -2
        }
        'empty' { Set-Paragraphs $document 'First paragraph.', '', 'Last paragraph.' }
        'list' {
            Set-Paragraphs $document 'First paragraph.', 'Item one', 'Item two words', 'Item three', 'Last paragraph.'
            $document.Range((Get-Paragraph $document 2).Start, (Get-Paragraph $document 4).End).ListFormat.ApplyNumberDefault()
        }
        'cell' {
            Set-Paragraphs $document 'First paragraph.', '', 'Last paragraph.'
            $table = $document.Tables.Add((Get-Paragraph $document 2), 2, 2)
            $table.Cell(1, 1).Range.Text = 'Cell alpha bravo'
            $table.Cell(1, 2).Range.Text = 'Cell two'
            $table.Cell(2, 1).Range.Text = 'Cell three'
            $table.Cell(2, 2).Range.Text = 'Cell four'
        }
    }
}

# name, base document, caret, description
$pageCases = @(
    @('page-break-middle', 'plain', { param($d) (Get-TextRange $d 'charlie').Start }, 'in the middle of a centred paragraph (space after 18 pt), before its bold half'),
    @('page-break-start', 'plain', { param($d) (Get-Paragraph $d 2).Start }, 'at the start of a paragraph'),
    @('page-break-end', 'plain', { param($d) (Get-Paragraph $d 2).End - 1 }, 'at the end of a paragraph (bold end) that another paragraph follows'),
    @('page-break-document-end', 'plain', { param($d) $d.Content.End - 1 }, 'at the end of the last paragraph of the document'),
    @('page-break-heading-end', 'heading', { param($d) (Get-Paragraph $d 2).End - 1 }, 'at the end of a Heading 1'),
    @('page-break-heading-middle', 'heading', { param($d) (Get-TextRange $d 'title').Start }, 'in the middle of a Heading 1'),
    @('page-break-heading-start', 'heading', { param($d) (Get-Paragraph $d 2).Start }, 'at the start of a Heading 1'),
    @('page-break-empty', 'empty', { param($d) (Get-Paragraph $d 2).Start }, 'in an empty paragraph'),
    @('page-break-list-end', 'list', { param($d) (Get-Paragraph $d 3).End - 1 }, 'at the end of a numbered list item'),
    @('page-break-list-middle', 'list', { param($d) (Get-TextRange $d 'words').Start }, 'in the middle of a numbered list item'),
    @('page-break-list-start', 'list', { param($d) (Get-Paragraph $d 3).Start }, 'at the start of a numbered list item'),
    @('page-break-cell', 'cell', { param($d) (Get-TextRange $d 'bravo').Start }, 'in the middle of the text of the first table cell'),
    @('page-break-cell-second-row', 'cell', { param($d) (Get-TextRange $d 'three').Start }, 'in the middle of the text of a cell of the second table row')
)

# ---------------------------------------------------------------- links

$linkSentence = 'Go to the example page now.'

function New-LinkDocument($document, [string]$text, [string]$linked) {
    Set-Paragraphs $document $text, 'Second paragraph.'
    $document.Hyperlinks.Add((Get-TextRange $document $linked), 'https://example.org/page') | Out-Null
}

# ---------------------------------------------------------------- the run

$word = New-Object -ComObject Word.Application
try {
    $word.Visible = $false
    $word.DisplayAlerts = 0
    'Word {0} build {1}, language {2}' -f $word.Version, $word.Build, $word.Language
    'Options (read only): SmartCutPaste={0} CorrectSentenceCaps={1} AutoFormatAsYouTypeReplaceHyperlinks={2} ReplaceSelection={3} CtrlClickHyperlinkToOpen={4}' -f $word.Options.SmartCutPaste, $word.AutoCorrect.CorrectSentenceCaps, $word.Options.AutoFormatAsYouTypeReplaceHyperlinks, $word.Options.ReplaceSelection, $word.Options.CtrlClickHyperlinkToOpen

    if ($ReadFiles) {
        foreach ($file in $ReadFiles) {
            $full = (Resolve-Path -LiteralPath $file).Path
            $name = [System.IO.Path]::GetFileNameWithoutExtension($full)
            ''
            '=== read {0}' -f $name
            $script:readPath = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
            Copy-Item -LiteralPath $full -Destination $script:readPath
            $script:current = [System.Xml.Linq.XElement]::new('word-case', @(
                    [System.Xml.Linq.XAttribute]::new('name', $name),
                    [System.Xml.Linq.XAttribute]::new('action', 'a file Write saved, opened read-only in Word; one that is not in compatibility mode 15 also switched to it, saved and opened again'),
                    [System.Xml.Linq.XAttribute]::new('word', "$($word.Version) build $($word.Build)"),
                    [System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w', $wNs.NamespaceName),
                    [System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'r', $rNs.NamespaceName)))
            $document = $null
            try {
                $missing = [Type]::Missing
                $document = $word.Documents.Open($script:readPath, $false, $true, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $false, $false)
                $script:current.SetAttributeValue('compatibilityMode', [string]$document.CompatibilityMode)
                Save-Step $document 'opened' @{ compatibilityMode = $document.CompatibilityMode } -ReadOnly
                if ($document.CompatibilityMode -ne 15) {
                    # The same file in the mode of a new document: switched, saved to a second file and opened again, so that the layout is that of a file in mode 15.
                    $document.SetCompatibilityMode(15)
                    $path = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
                    $document.SaveAs2($path, 12, $false, '', $false)
                    $document.Close($false)
                    $document = $null
                    $script:readPath = $path
                    $document = $word.Documents.Open($path, $false, $true, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $false, $false)
                    Save-Step $document 'saved-in-mode-15' @{ compatibilityMode = $document.CompatibilityMode } -ReadOnly
                }

                Write-Fixture $script:current (Join-Path $OutDir "$name.xml")
            }
            catch {
                $script:failed++
                'CASE FAILED: {0}' -f $_.Exception.Message.Trim()
            }
            finally {
                if ($null -ne $document) { $document.Close($false) }
            }
        }
    }
    else {
        # Page breaks: the break, one Enter after it, then typing; and, from the same start, typing right after the break.
        foreach ($case in $pageCases) {
            $name, $kind, $caret, $action = $case
            Invoke-Case $name "InsertBreak(7) $action; TypeParagraph; TypeText" {
                param($document)
                & $pageBase $document $kind
                Set-Caret (& $caret $document)
                Save-Step $document 'before'
                $result = Invoke-Recorded { $word.Selection.InsertBreak(7) }
                Save-Step $document 'break' @{ result = $result }
                $result = Invoke-Recorded { $word.Selection.TypeParagraph() }
                Save-Step $document 'enter' @{ result = $result }
                $word.Selection.TypeText('typed')
                Save-Step $document 'typed'
            }
            Invoke-Case "$name-type" "InsertBreak(7) $action; TypeText at once" {
                param($document)
                & $pageBase $document $kind
                Set-Caret (& $caret $document)
                $result = Invoke-Recorded { $word.Selection.InsertBreak(7) }
                $word.Selection.TypeText('typed')
                Save-Step $document 'break-typed' @{ result = $result }
            }
        }

        Invoke-Case 'page-break-selection' 'InsertBreak(7) over a selected word in the middle of a paragraph' {
            param($document)
            & $pageBase $document 'plain'
            (Get-TextRange $document 'bravo ').Select()
            $word.Selection.InsertBreak(7)
            Save-Step $document 'break'
        }

        Invoke-Case 'page-break-backspace' 'InsertBreak(7) in the middle of a paragraph, then TypeBackspace twice' {
            param($document)
            & $pageBase $document 'plain'
            Set-Caret ((Get-TextRange $document 'charlie').Start)
            $word.Selection.InsertBreak(7)
            $word.Selection.TypeBackspace()
            Save-Step $document 'backspace-1'
            $word.Selection.TypeBackspace()
            Save-Step $document 'backspace-2'
        }

        Invoke-Case 'page-break-ribbon' "the ribbon command PageBreakInsertWord (ExecuteMso) in the middle of a paragraph" {
            param($document)
            & $pageBase $document 'plain'
            $word.Visible = $true
            try {
                Set-Caret ((Get-TextRange $document 'charlie').Start)
                $result = Invoke-Recorded { $word.CommandBars.ExecuteMso('PageBreakInsertWord'); Start-Sleep -Milliseconds 800 }
                Save-Step $document 'break' @{ result = $result }
            }
            finally { $word.Visible = $false }
        }

        # A paragraph that carries a page break at its end (as in files from elsewhere), put there with TypeText of a form feed, then Enter beside it.
        foreach ($case in @(
                @('trailing-break-enter-after', { param($d) (Get-Paragraph $d 2).End - 1 }, 'behind the break, at the end of its paragraph'),
                @('trailing-break-enter-before', { param($d) (Get-Paragraph $d 2).End - 2 }, 'in front of the break, at the end of the text'),
                @('trailing-break-enter-next', { param($d) (Get-Paragraph $d 3).Start }, 'at the start of the paragraph that follows'))) {
            $name, $caret, $action = $case
            Invoke-Case $name "a paragraph that ends in an inline page break (TypeText of a form feed), then TypeParagraph $action" {
                param($document)
                Set-Paragraphs $document 'First paragraph.', 'Last line of the page.', 'Last paragraph.'
                Set-Caret ((Get-Paragraph $document 2).End - 1)
                $word.Selection.TypeText([string][char]12)
                Save-Step $document 'inline-break'
                Set-Caret (& $caret $document)
                Save-Step $document 'caret'
                $word.Selection.TypeParagraph()
                Save-Step $document 'enter'
            }
        }

        # Line breaks.
        foreach ($case in @(
                @('line-break-middle', { param($d) (Get-TextRange $d 'charlie').Start }, 'in the middle of a paragraph, before its bold half'),
                @('line-break-start', { param($d) (Get-Paragraph $d 2).Start }, 'at the start of a paragraph'),
                @('line-break-end', { param($d) (Get-Paragraph $d 2).End - 1 }, 'at the end of a paragraph'))) {
            $name, $caret, $action = $case
            Invoke-Case $name "InsertBreak(6) $action; TypeText" {
                param($document)
                & $pageBase $document 'plain'
                Set-Caret (& $caret $document)
                $word.Selection.InsertBreak(6)
                Save-Step $document 'break'
                $word.Selection.TypeText('typed')
                Save-Step $document 'typed'
            }
        }

        Invoke-Case 'line-break-selection' 'InsertBreak(6) over a selected word' {
            param($document)
            & $pageBase $document 'plain'
            (Get-TextRange $document 'bravo ').Select()
            $word.Selection.InsertBreak(6)
            Save-Step $document 'break'
        }

        foreach ($case in @(@('line-break-plain-control', 1, $false), @('line-break-multiline-control', 1, $true), @('line-break-rich-control', 0, $false))) {
            $name, $type, $multi = $case
            Invoke-Case $name "TypeText('X'), TypeText of a vertical tab (a line break), InsertBreak(6), TypeParagraph and InsertBreak(7) inside a content control (type $type, multiline $multi)" {
                param($document)
                Set-Paragraphs $document 'Start inside words end.', 'Second paragraph.'
                $control = $document.ContentControls.Add($type, (Get-TextRange $document 'inside words'))
                if ($multi) { $control.MultiLine = $true }
                Set-Caret ((Get-TextRange $document 'words').Start)
                $result = Invoke-Recorded { $word.Selection.TypeText('X') }
                Save-Step $document 'typed' @{ result = $result }
                $result = Invoke-Recorded { $word.Selection.TypeText([string][char]11) }
                Save-Step $document 'typed-vertical-tab' @{ result = $result }
                $result = Invoke-Recorded { $word.Selection.InsertBreak(6) }
                Save-Step $document 'line-break' @{ result = $result }
                $result = Invoke-Recorded { $word.Selection.TypeParagraph() }
                Save-Step $document 'enter' @{ result = $result }
                $result = Invoke-Recorded { $word.Selection.InsertBreak(7) }
                Save-Step $document 'page-break' @{ result = $result }
            }
        }
        # Hyperlinks.Add.
        foreach ($case in @(
                @('link-https', 'https://example.org/page', ''),
                @('link-hash', 'https://example.org/page#section', ''),
                @('link-query-hash', 'https://example.org/page?q=a&r=b#part-two', ''),
                @('link-address-and-subaddress', 'https://example.org/page', 'section'),
                @('link-two-hashes', 'https://example.org/page#one#two', ''),
                @('link-trailing-hash', 'https://example.org/page#', ''),
                @('link-mailto', 'mailto:someone@example.org', ''),
                @('link-mailto-subject', 'mailto:someone@example.org?subject=A%20question', ''))) {
            $name, $address, $sub = $case
            Invoke-Case $name "Hyperlinks.Add on a selection: Address=[$address] SubAddress=[$sub]" {
                param($document)
                Set-Paragraphs $document $linkSentence, 'Second paragraph.'
                $range = Get-TextRange $document 'example page'
                if ($sub) { $document.Hyperlinks.Add($range, $address, $sub) | Out-Null } else { $document.Hyperlinks.Add($range, $address) | Out-Null }
                Save-Step $document 'added'
            }
        }

        Invoke-Case 'link-bookmark' 'Hyperlinks.Add with SubAddress of a bookmark (empty Address)' {
            param($document)
            Set-Paragraphs $document $linkSentence, 'Target heading'
            $document.Bookmarks.Add('Target_1', (Get-TextRange $document 'Target heading')) | Out-Null
            $document.Hyperlinks.Add((Get-TextRange $document 'example page'), '', 'Target_1') | Out-Null
            Save-Step $document 'added'
        }

        Invoke-Case 'link-hidden-bookmark' 'Hyperlinks.Add with SubAddress of a hidden _Ref bookmark' {
            param($document)
            Set-Paragraphs $document $linkSentence, 'Target heading'
            (Get-Paragraph $document 2).Style = -2
            $result = Invoke-Recorded { $document.Bookmarks.Add('_Ref100000001', (Get-TextRange $document 'Target heading')) }
            $document.Hyperlinks.Add((Get-TextRange $document 'example page'), '', '_Ref100000001') | Out-Null
            Save-Step $document 'added' @{ bookmarkResult = $result }
        }

        Invoke-Case 'link-caret-text' 'Hyperlinks.Add at a caret with TextToDisplay' {
            param($document)
            Set-Paragraphs $document 'Go to  now.', 'Second paragraph.'
            Set-Caret 6
            $document.Hyperlinks.Add($word.Selection.Range, 'https://example.org/page', [Type]::Missing, [Type]::Missing, 'the example page') | Out-Null
            Save-Step $document 'added'
        }

        Invoke-Case 'link-formatted-selection' 'Hyperlinks.Add on a selection with a bold and an italic word, without TextToDisplay, then with a changed TextToDisplay' {
            param($document)
            Set-Paragraphs $document 'Go to the bold slanted plain page now.', 'Second paragraph.'
            (Get-TextRange $document 'bold').Bold = 1
            (Get-TextRange $document 'slanted').Italic = 1
            $link = $document.Hyperlinks.Add((Get-TextRange $document 'bold slanted plain'), 'https://example.org/page')
            Save-Step $document 'added'
            $link.TextToDisplay = 'other words'
            Save-Step $document 'text-changed'
            $link = $document.Hyperlinks.Item(1)
            $link.Address = 'https://example.org/other#part'
            Save-Step $document 'address-changed'
            $link = $document.Hyperlinks.Item(1)
            $link.Address = ''
            $link.SubAddress = 'Target_1'
            Save-Step $document 'changed-to-place'
        }

        Invoke-Case 'link-two-paragraphs' 'Hyperlinks.Add on a selection over two paragraphs' {
            param($document)
            Set-Paragraphs $document 'First paragraph words.', 'Second paragraph words.'
            $range = $document.Range((Get-TextRange $document 'words.').Start, (Get-TextRange $document 'Second').End)
            $result = Invoke-Recorded { $document.Hyperlinks.Add($range, 'https://example.org/page') }
            Save-Step $document 'added' @{ result = $result }
        }

        Invoke-Case 'link-remove' 'Hyperlinks.Add, then Hyperlink.Delete' {
            param($document)
            Set-Paragraphs $document 'Go to the bold example page now.', 'Second paragraph.'
            (Get-TextRange $document 'bold').Bold = 1
            $document.Hyperlinks.Add((Get-TextRange $document 'bold example page'), 'https://example.org/page') | Out-Null
            Save-Step $document 'added'
            $document.Hyperlinks.Item(1).Delete()
            Save-Step $document 'removed'
        }

        # How Word reads a relationship target with '#' together with w:anchor: the saved package is edited and opened again.
        foreach ($case in @(
                @('read-link-target-hash-and-anchor', 'https://example.org/page#one', 'two'),
                @('read-link-target-and-anchor', 'https://example.org/page', 'two'),
                @('read-link-target-hash', 'https://example.org/page#one', ''))) {
            $name, $target, $anchor = $case
            Invoke-Case $name "a file whose relationship target is [$target] and whose w:anchor is [$anchor], opened and saved by Word" {
                param($document)
                Set-Paragraphs $document $linkSentence, 'Second paragraph.'
                $document.Hyperlinks.Add((Get-TextRange $document 'example page'), 'https://example.org/page') | Out-Null
                $path = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
                $document.SaveAs2($path, 12, $false, '', $false)
                # A second save releases the first file, which is edited and opened again.
                $document.SaveAs2((Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')), 12, $false, '', $false)
                $zip = [System.IO.Compression.ZipFile]::Open($path, 'Update')
                try {
                    foreach ($part in 'word/_rels/document.xml.rels', 'word/document.xml') {
                        $xml = Read-Part $zip $part
                        if ($part -like '*rels') {
                            $xml.Root.Elements() | Where-Object { $_.Attribute('Type').Value.EndsWith('/hyperlink') } | ForEach-Object { $_.SetAttributeValue('Target', $target) }
                        }
                        elseif ($anchor) {
                            $xml.Descendants($wNs + 'hyperlink') | ForEach-Object { $_.SetAttributeValue($wNs + 'anchor', $anchor) }
                        }

                        $zip.GetEntry($part).Delete()
                        $stream = $zip.CreateEntry($part).Open()
                        try { $xml.Save($stream) } finally { $stream.Dispose() }
                    }
                }
                finally { $zip.Dispose() }

                $reopened = $word.Documents.Open($path, $false, $false, $false)
                try {
                    $reopened.Activate()
                    Save-Step $reopened 'reopened-and-saved'
                }
                finally { $reopened.Close($false) }
            }
        }

        # Typing at the edges of a link and inside it: Selection.TypeText, with the caret put there in different ways.
        $typing = @(
            @('type-link-start-set', $linkSentence, { param($d, $l) Set-Caret $l.Range.Start }, 'mid-paragraph, SetRange to the start of the link range (before the field)'),
            @('type-link-start-result', $linkSentence, { param($d, $l) Set-Caret (Get-LinkResult $l).Start }, 'mid-paragraph, SetRange to the start of the shown text (inside the field)'),
            @('type-link-start-right', $linkSentence, { param($d, $l) Set-Caret 0; $word.Selection.MoveRight(1, 10) | Out-Null }, 'mid-paragraph, MoveRight from the paragraph start up to the link'),
            @('type-link-start-left', $linkSentence, { param($d, $l) Set-Caret ((Get-LinkResult $l).Start + 1); $word.Selection.MoveLeft(1, 1) | Out-Null }, 'mid-paragraph, MoveLeft from behind the first shown character'),
            @('type-link-end-set', $linkSentence, { param($d, $l) Set-Caret $l.Range.End }, 'mid-paragraph, SetRange to the end of the link range (behind the field)'),
            @('type-link-end-result', $linkSentence, { param($d, $l) Set-Caret (Get-LinkResult $l).End }, 'mid-paragraph, SetRange to the end of the shown text (inside the field)'),
            @('type-link-end-right', $linkSentence, { param($d, $l) Set-Caret ((Get-LinkResult $l).End - 1); $word.Selection.MoveRight(1, 1) | Out-Null }, 'mid-paragraph, MoveRight over the last shown character'),
            @('type-link-end-left', $linkSentence, { param($d, $l) Set-Caret ($l.Range.End + 1); $word.Selection.MoveLeft(1, 1) | Out-Null }, 'mid-paragraph, MoveLeft from behind the space after the link'),
            @('type-link-paragraph-end-set', 'Go to the example page', { param($d, $l) Set-Caret $l.Range.End }, 'link at the paragraph end, SetRange to the end of the link range'),
            @('type-link-paragraph-end-result', 'Go to the example page', { param($d, $l) Set-Caret (Get-LinkResult $l).End }, 'link at the paragraph end, SetRange to the end of the shown text'),
            @('type-link-paragraph-end-endkey', 'Go to the example page', { param($d, $l) Set-Caret 0; $word.Selection.EndKey(5) | Out-Null }, 'link at the paragraph end, EndKey(line)'),
            @('type-link-paragraph-start-set', 'example page is here.', { param($d, $l) Set-Caret $l.Range.Start }, 'link at the paragraph start, SetRange to the start of the link range'),
            @('type-link-paragraph-start-result', 'example page is here.', { param($d, $l) Set-Caret (Get-LinkResult $l).Start }, 'link at the paragraph start, SetRange to the start of the shown text'),
            @('type-link-paragraph-start-homekey', 'example page is here.', { param($d, $l) Set-Caret ((Get-LinkResult $l).Start + 5); $word.Selection.HomeKey(5) | Out-Null }, 'link at the paragraph start, HomeKey(line)'),
            @('type-link-inside', $linkSentence, { param($d, $l) Set-Caret ((Get-TextRange $d 'page').Start) }, 'inside the link'),
            @('type-link-inside-first', $linkSentence, { param($d, $l) Set-Caret ((Get-LinkResult $l).Start + 1) }, 'inside the link, behind its first character'),
            @('type-link-inside-right', $linkSentence, { param($d, $l) Set-Caret 0; $word.Selection.MoveRight(1, 18) | Out-Null }, 'inside the link, MoveRight 18 times from the paragraph start')
        )
        foreach ($case in $typing) {
            $name, $text, $place, $action = $case
            Invoke-Case $name "TypeText('XY') $action" {
                param($document)
                New-LinkDocument $document $text 'example page'
                & $place $document $document.Hyperlinks.Item(1)
                Save-Step $document 'caret'
                $word.Selection.TypeText('XY')
                Save-Step $document 'typed'
            }
        }

        foreach ($case in @(
                @('enter-link-paragraph-end', 'Go to the example page', { param($d, $l) Set-Caret 0; $word.Selection.EndKey(5) | Out-Null }, 'at the end of a link that ends its paragraph'),
                @('enter-link-inside', $linkSentence, { param($d, $l) Set-Caret ((Get-TextRange $d 'page').Start) }, 'inside a link'),
                @('enter-link-end', $linkSentence, { param($d, $l) Set-Caret $l.Range.End }, 'at the end of a link mid-paragraph (behind the field)'),
                @('enter-link-end-result', $linkSentence, { param($d, $l) Set-Caret (Get-LinkResult $l).End }, 'at the end of the shown text of a link mid-paragraph (inside the field)'),
                @('enter-link-paragraph-start', 'example page is here.', { param($d, $l) Set-Caret 0; $word.Selection.HomeKey(5) | Out-Null }, 'at the start of a paragraph that begins with a link'))) {
            $name, $text, $place, $action = $case
            Invoke-Case $name "TypeParagraph $action, then TypeText" {
                param($document)
                New-LinkDocument $document $text 'example page'
                & $place $document $document.Hyperlinks.Item(1)
                $word.Selection.TypeParagraph()
                Save-Step $document 'enter'
                $word.Selection.TypeText('XY')
                Save-Step $document 'typed'
            }
        }

        foreach ($case in @(
                @('type-link-backspace-end', { param($d, $l) Set-Caret $l.Range.End }, 'Backspace at the end of a link (behind the field), then TypeText'),
                @('type-link-backspace-end-result', { param($d, $l) Set-Caret (Get-LinkResult $l).End }, 'Backspace at the end of the shown text of a link, then TypeText'),
                @('type-link-delete-last', { param($d, $l) (Get-TextRange $d 'page').Select() }, 'a selection of the last word of a link replaced by TypeText'),
                @('type-link-select-first', { param($d, $l) (Get-TextRange $d 'example').Select() }, 'a selection of the first word of a link replaced by TypeText'),
                @('type-link-select-result', { param($d, $l) (Get-LinkResult $l).Select() }, 'the whole shown text of a link selected and replaced by TypeText'),
                @('type-link-select-all', { param($d, $l) $l.Range.Select() }, 'the whole link range selected and replaced by TypeText'),
                @('type-link-select-over-end', { param($d, $l) $d.Range((Get-TextRange $d 'page').Start, (Get-TextRange $d 'now').End).Select() }, 'a selection from inside a link over its end replaced by TypeText'),
                @('type-link-select-over-start', { param($d, $l) $d.Range((Get-TextRange $d 'the').Start, (Get-TextRange $d 'example').End).Select() }, 'a selection from before a link into it replaced by TypeText'))) {
            $name, $place, $action = $case
            Invoke-Case $name $action {
                param($document)
                New-LinkDocument $document $linkSentence 'example page'
                & $place $document $document.Hyperlinks.Item(1)
                Save-Step $document 'caret'
                if ($name -like 'type-link-backspace*') { $word.Selection.TypeBackspace(); Save-Step $document 'backspace' }
                $word.Selection.TypeText('XY')
                Save-Step $document 'typed'
            }
        }

        # Replace.
        $replacements = @(
            @('replace-link-inside', 'link', 'ample pa', 'NEWTEXT', 'a hit wholly inside a link'),
            @('replace-link-whole', 'link', 'example page', 'NEWTEXT', 'a hit that is the whole link text'),
            @('replace-link-whole-empty', 'link', 'example page', '', 'the whole link text replaced by nothing'),
            @('replace-link-from-start', 'link', 'example', 'NEWTEXT', 'a hit at the start of a link, wholly inside'),
            @('replace-link-to-end', 'link', 'page', 'NEWTEXT', 'a hit at the end of a link, wholly inside'),
            @('replace-link-over-end', 'link', 'page now', 'NEWTEXT', 'a hit that starts inside a link and ends behind it'),
            @('replace-link-over-end-long', 'link', 'page now', 'A MUCH LONGER REPLACEMENT', 'a hit over the end of a link, longer replacement'),
            @('replace-link-over-end-short', 'link', 'page now', 'Z', 'a hit over the end of a link, one character'),
            @('replace-link-over-start', 'link', 'the example', 'NEWTEXT', 'a hit that starts before a link and ends inside'),
            @('replace-link-around', 'link', 'the example page now', 'NEWTEXT', 'a hit around a whole link'),
            @('replace-control-inside', 'control', 'side wo', 'NEWTEXT', 'a hit wholly inside a content control'),
            @('replace-control-whole', 'control', 'inside words', 'NEWTEXT', 'a hit that is the whole text of a content control'),
            @('replace-control-over-end', 'control', 'words end', 'NEWTEXT', 'a hit that starts inside a content control and ends behind it'),
            @('replace-control-over-start', 'control', 'Start inside', 'NEWTEXT', 'a hit that starts before a content control and ends inside'),
            @('replace-control-around', 'control', 'Start inside words end', 'NEWTEXT', 'a hit around a whole content control'),
            @('replace-plain-control-over-end', 'plaincontrol', 'words end', 'NEWTEXT', 'a hit over the end of a plain-text content control'),
            @('replace-plain-control-over-start', 'plaincontrol', 'Start inside', 'NEWTEXT', 'a hit over the start of a plain-text content control'),
            @('replace-mixed-bold-first', 'mixed', 'bold slanted', 'A MUCH LONGER REPLACEMENT', 'a hit whose first character is bold, the rest plain and italic'),
            @('replace-mixed-plain-first', 'mixed', 'in bold', 'A MUCH LONGER REPLACEMENT', 'a hit whose first characters are plain, then bold'),
            @('replace-mixed-inside-word', 'mixed', 'ld slan', 'NEW', 'a hit from inside the bold word into the italic one'),
            @('replace-bookmark-inside', 'bookmark', 'bravo charlie delta', 'NEWTEXT', 'a hit that holds a whole bookmark'),
            @('replace-bookmark-over', 'bookmark', 'bravo char', 'NEWTEXT', 'a hit that crosses the start of a bookmark'),
            @('replace-bookmark-over-end', 'bookmark', 'lie delta', 'NEWTEXT', 'a hit that crosses the end of a bookmark'),
            @('replace-comment-inside', 'comment', 'bravo charlie delta', 'NEWTEXT', 'a hit that holds a whole comment range')
        )
        foreach ($case in $replacements) {
            $name, $kind, $find, $replacement, $action = $case
            Invoke-Case $name "Find.Execute(wdReplaceAll) of [$find] by [$replacement]: $action" {
                param($document)
                switch ($kind) {
                    'link' { New-LinkDocument $document $linkSentence 'example page' }
                    'control' {
                        Set-Paragraphs $document 'Start inside words end.', 'Second paragraph.'
                        $document.ContentControls.Add(0, (Get-TextRange $document 'inside words')) | Out-Null
                    }
                    'plaincontrol' {
                        Set-Paragraphs $document 'Start inside words end.', 'Second paragraph.'
                        $document.ContentControls.Add(1, (Get-TextRange $document 'inside words')) | Out-Null
                    }
                    'mixed' {
                        Set-Paragraphs $document 'Plain bold slanted plain.', 'Second paragraph.'
                        (Get-TextRange $document 'bold').Bold = 1
                        (Get-TextRange $document 'slanted').Italic = 1
                    }
                    'bookmark' {
                        Set-Paragraphs $document 'Say alpha bravo charlie delta echo.', 'Second paragraph.'
                        $document.Bookmarks.Add('Mark_1', (Get-TextRange $document 'charlie')) | Out-Null
                    }
                    'comment' {
                        Set-Paragraphs $document 'Say alpha bravo charlie delta echo.', 'Second paragraph.'
                        $document.Comments.Add((Get-TextRange $document 'charlie'), 'A note') | Out-Null
                    }
                }

                Save-Step $document 'before'
                $range = $document.Content
                $range.Find.ClearFormatting()
                $range.Find.Replacement.ClearFormatting()
                # Execute(FindText, MatchCase, MatchWholeWord, MatchWildcards, MatchSoundsLike, MatchAllWordForms, Forward, Wrap, Format, ReplaceWith, Replace)
                $found = $range.Find.Execute($find, $true, $false, $false, $false, $false, $true, 0, $false, $replacement, 2)
                $more = @{ found = $found }
                if ($kind -eq 'bookmark') {
                    $more.bookmarks = (@(foreach ($mark in $document.Bookmarks) { '{0}=[{1}] {2}-{3}' -f $mark.Name, $mark.Range.Text, $mark.Range.Start, $mark.Range.End }) -join '; ')
                }

                if ($kind -like '*control') {
                    $more.controls = (@(foreach ($control in $document.ContentControls) { '[{0}]' -f $control.Range.Text }) -join '; ')
                }

                if (-not $found) {
                    # Not replaced: is the hit found at all (a search without a replacement), and what does wdReplaceOne through the selection do?
                    Set-Caret 0
                    $word.Selection.Find.ClearFormatting()
                    $word.Selection.Find.Replacement.ClearFormatting()
                    $more.findOnly = $word.Selection.Find.Execute($find, $true, $false, $false, $false, $false, $true, 0, $false)
                    $more.findOnlySelects = '{0}-{1} [{2}]' -f $word.Selection.Start, $word.Selection.End, (Format-Visible $word.Selection.Text)
                    Set-Caret 0
                    $more.selectionReplaceOne = $word.Selection.Find.Execute($find, $true, $false, $false, $false, $false, $true, 0, $false, $replacement, 1)
                }

                Save-Step $document 'replaced' $more
            }
        }
    }
}
finally {
    # Quit(SaveChanges = wdDoNotSaveChanges): only this instance, and nothing of it (the Normal template neither) is written.
    $word.Quit(0)
    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($word) | Out-Null
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

''
'failed cases: {0}' -f $script:failed
exit $script:failed
