<#
.SYNOPSIS
  Asks Microsoft Word what it writes for comments, replies, resolved threads and deleted comments (Windows only, needs Word).

.DESCRIPTION
  The probe of milestone 4.6b (Docs/write-word-check.md, "Comments (milestone 4.6b)"). Every case builds a document with made-up text through Word's COM
  automation, makes comments the way a person does (Comments.Add, Replies.Add, Done, Delete), opens nothing but its own documents in a visible Word of its own,
  and for each step saves a copy and records, as one <step> element: what Word's automation reports (count, author, initials, date, Done, ancestor, scope
  text), the clock at the time, the comment related package parts and relationships, the comment related styles, and the XML of word/comments.xml,
  word/commentsExtended.xml, word/commentsIds.xml, word/commentsExtensible.xml (whichever exist) and of the body of the main part.
  Everything goes into <OutDir>/<case>.xml (the fixtures of tests/Raffica.Write.Tests/TestData/Word46b). Revision session ids (rsid attributes and elements), the
  cached page break marks and text ids (w14:textId, all set to 77777777) are removed or normalized, paragraph ids and durable ids are renamed in order of
  appearance (the same value gets the same new one in every part of one step), and namespace declarations nothing uses (or that repeat one of an ancestor)
  are removed, so that a rerun gives the same shapes. **What differs between runs on purpose:** the clock element, every date (w:date, w16cex:dateUtc,
  w16du:dateUtc) and the automation dates; they are kept as Word wrote them. The author is set to "Probe Author" (initials "PA") for the run and the user's own
  name and options are restored afterwards. The script starts a Word instance of its own, closes the documents it made and quits that instance; it never ends a
  process. It prints one line per case and the number of cases. The exit code is the number of cases that failed; 2 when no case ran (a pattern of -Only that
  matches nothing, an empty -Only) or Word could not be started.

.EXAMPLE
  pwsh tools/word-comment-probe.ps1 -OutDir C:\temp\probe46b
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string[]]$Only = @('*')
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Xml.Linq

$Only = @($Only | ForEach-Object { $_ -split ',' })   # "-File" passes one string for a comma list
$OutDir = (New-Item -ItemType Directory -Force -Path $OutDir).FullName
$work = Join-Path $OutDir ('docx-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$wNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/wordprocessingml/2006/main'
$ctNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/package/2006/content-types'
$relNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/package/2006/relationships'
$missing = [Type]::Missing

# ---------------------------------------------------------------- reading a saved copy

function Read-PartXml($zip, [string]$name) {
    $entry = $zip.GetEntry($name)
    if ($null -eq $entry) { return $null }
    $reader = [System.IO.StreamReader]::new($entry.Open(), [System.Text.Encoding]::UTF8)
    try { return [System.Xml.Linq.XDocument]::Parse($reader.ReadToEnd()) }
    finally { $reader.Dispose() }
}

# Removes rsid attributes and cached page breaks; renames paragraph and durable ids in order of appearance (one map per step).
function Normalize-Tree($root, $paraMap, $durableMap) {
    foreach ($e in @($root.Descendants($wNs + 'rsid'))) { $e.Remove() }   # the w:rsid element of a style
    foreach ($e in $root.DescendantsAndSelf()) {
        $drop = @($e.Attributes() | Where-Object { $_.Name.LocalName -like 'rsid*' })
        foreach ($a in $drop) { $a.Remove() }
        foreach ($a in @($e.Attributes())) {
            $local = $a.Name.LocalName
            if ($local -eq 'textId') { $a.Value = '77777777' }
            elseif ($local -eq 'paraId' -or $local -eq 'paraIdParent') {
                if (-not $paraMap.ContainsKey($a.Value)) { $paraMap[$a.Value] = ('{0:X8}' -f (0x10000000 + $paraMap.Count + 1)) }
                $a.Value = $paraMap[$a.Value]
            }
            elseif ($local -eq 'durableId') {
                if (-not $durableMap.ContainsKey($a.Value)) { $durableMap[$a.Value] = ('{0:X8}' -f (0x20000000 + $durableMap.Count + 1)) }
                $a.Value = $durableMap[$a.Value]
            }
        }
    }
    foreach ($e in @($root.Descendants($wNs + 'lastRenderedPageBreak'))) { $e.Remove() }
    foreach ($e in @($root.Descendants($wNs + 'bookmarkStart') | Where-Object { $_.Attribute($wNs + 'name').Value -eq '_GoBack' })) {
        $id = $e.Attribute($wNs + 'id').Value
        foreach ($end in @($root.Descendants($wNs + 'bookmarkEnd') | Where-Object { $_.Attribute($wNs + 'id').Value -eq $id })) { $end.Remove() }
        $e.Remove()
    }
}

# Word's automation view of every comment, in Comments order.
function Get-Automation($doc) {
    $el = [System.Xml.Linq.XElement]::new('automation', [System.Xml.Linq.XAttribute]::new('count', $doc.Comments.Count))
    $i = 0
    foreach ($c in $doc.Comments) {
        $i++
        $ancestor = 'none'
        try { if ($null -ne $c.Ancestor) { $ancestor = [string]$c.Ancestor.Index } } catch { $ancestor = 'error' }
        $replies = -1
        try { $replies = $c.Replies.Count } catch { }
        $scope = ''
        try { $scope = $c.Scope.Text } catch { $scope = '<error>' }
        $scopeRange = ''
        try { $scopeRange = '{0}-{1}' -f $c.Scope.Start, $c.Scope.End } catch { }
        $dateText = ''
        try { $dateText = $c.Date.ToString('yyyy-MM-ddTHH:mm:ss') } catch { $dateText = '<error>' }
        $ce = [System.Xml.Linq.XElement]::new('comment',
            [System.Xml.Linq.XAttribute]::new('index', $i),
            [System.Xml.Linq.XAttribute]::new('author', [string]$c.Author),
            [System.Xml.Linq.XAttribute]::new('initial', [string]$c.Initial),
            [System.Xml.Linq.XAttribute]::new('date', [string]$dateText),
            [System.Xml.Linq.XAttribute]::new('done', ([string]$c.Done).ToLowerInvariant()),
            [System.Xml.Linq.XAttribute]::new('ancestor', $ancestor),
            [System.Xml.Linq.XAttribute]::new('replies', $replies),
            [System.Xml.Linq.XAttribute]::new('scope', [string]$scope),
            [System.Xml.Linq.XAttribute]::new('scopeRange', [string]$scopeRange),
            [System.Xml.Linq.XAttribute]::new('text', ([string]$c.Range.Text -replace "`r", '\r')))
        $el.Add($ce)
    }
    return $el
}

function Get-StepXml($doc, [string]$name) {
    $step = [System.Xml.Linq.XElement]::new('step', [System.Xml.Linq.XAttribute]::new('name', $name))
    $now = [DateTimeOffset]::Now
    $step.Add([System.Xml.Linq.XElement]::new('clock',
            [System.Xml.Linq.XAttribute]::new('local', $now.ToString('yyyy-MM-ddTHH:mm:ssK')),
            [System.Xml.Linq.XAttribute]::new('utc', $now.UtcDateTime.ToString('yyyy-MM-ddTHH:mm:ss') + 'Z'),
            [System.Xml.Linq.XAttribute]::new('timeZone', [TimeZoneInfo]::Local.Id)))
    $step.Add((Get-Automation $doc))
    if ($doc.Revisions.Count -gt 0) {
        $revs = [System.Xml.Linq.XElement]::new('revisions', [System.Xml.Linq.XAttribute]::new('count', $doc.Revisions.Count))
        foreach ($rev in $doc.Revisions) {
            $revs.Add([System.Xml.Linq.XElement]::new('revision',
                    [System.Xml.Linq.XAttribute]::new('type', [string]$rev.Type),
                    [System.Xml.Linq.XAttribute]::new('author', [string]$rev.Author),
                    [System.Xml.Linq.XAttribute]::new('date', $rev.Date.ToString('yyyy-MM-ddTHH:mm:ss'))))
        }
        $step.Add($revs)
    }
    $out = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
    $doc.SaveAs2($out, 12)
    # Word keeps the saved file open, so it is read through a stream that shares it.
    $fs = [System.IO.FileStream]::new($out, [System.IO.FileMode]::Open, [System.IO.FileAccess]::Read, [System.IO.FileShare]::ReadWrite)
    $zip = [System.IO.Compression.ZipArchive]::new($fs, [System.IO.Compression.ZipArchiveMode]::Read)
    try {
        $paraMap = @{}
        $durableMap = @{}
        # package: parts, content types and relationships that concern comments
        $pkg = [System.Xml.Linq.XElement]::new([System.Xml.Linq.XName]'package')
        foreach ($entry in $zip.Entries) {
            if ($entry.FullName -like 'word/*omment*') { $pkg.Add([System.Xml.Linq.XElement]::new('part', [System.Xml.Linq.XAttribute]::new('name', $entry.FullName))) }
        }
        $ct = Read-PartXml $zip '[Content_Types].xml'
        foreach ($o in $ct.Root.Elements($ctNs + 'Override')) {
            if ($o.Attribute('PartName').Value -like '*omment*') {
                $pkg.Add([System.Xml.Linq.XElement]::new('contentType', [System.Xml.Linq.XAttribute]::new('partName', $o.Attribute('PartName').Value), [System.Xml.Linq.XAttribute]::new('type', $o.Attribute('ContentType').Value)))
            }
        }
        $rels = Read-PartXml $zip 'word/_rels/document.xml.rels'
        foreach ($r in $rels.Root.Elements($relNs + 'Relationship')) {
            if ($r.Attribute('Type').Value -like '*omment*') {
                $pkg.Add([System.Xml.Linq.XElement]::new('relationship', [System.Xml.Linq.XAttribute]::new('type', $r.Attribute('Type').Value), [System.Xml.Linq.XAttribute]::new('target', $r.Attribute('Target').Value)))
            }
        }
        $step.Add($pkg)
        # the styles of the comment text and the reference run, found by their built-in names
        $styles = [System.Xml.Linq.XElement]::new([System.Xml.Linq.XName]'styles')
        $sdoc = Read-PartXml $zip 'word/styles.xml'
        $names = @('annotation reference', 'annotation text', 'annotation subject', 'Balloon Text', 'Comment Reference', 'Comment Text', 'Comment Subject')
        foreach ($s in $sdoc.Root.Elements($wNs + 'style')) {
            $n = $s.Element($wNs + 'name')
            $nameValue = $null
            if ($null -ne $n) { $nameValue = $n.Attribute($wNs + 'val').Value }
            if ($null -ne $nameValue -and ($names -contains $nameValue -or $nameValue -like 'annotation*' -or $nameValue -like 'Comment*')) { $styles.Add([System.Xml.Linq.XElement]::new($s)) }
        }
        # the character styles those paragraph styles are linked to (their names are localized, their ids are what the link names)
        $linked = @($styles.Elements($wNs + 'style') | ForEach-Object { $_.Element($wNs + 'link') } | Where-Object { $null -ne $_ } | ForEach-Object { $_.Attribute($wNs + 'val').Value })
        foreach ($s in $sdoc.Root.Elements($wNs + 'style')) {
            if ($linked -contains $s.Attribute($wNs + 'styleId').Value) { $styles.Add([System.Xml.Linq.XElement]::new($s)) }
        }
        Normalize-Tree $styles $paraMap $durableMap
        $step.Add($styles)
        foreach ($pair in @(@('word/comments.xml', 'comments'), @('word/commentsExtended.xml', 'commentsExtended'), @('word/commentsIds.xml', 'commentsIds'), @('word/commentsExtensible.xml', 'commentsExtensible'))) {
            $pd = Read-PartXml $zip $pair[0]
            $holder = [System.Xml.Linq.XElement]::new([System.Xml.Linq.XName]$pair[1])
            if ($null -eq $pd) { $holder.Add([System.Xml.Linq.XAttribute]::new('absent', 'true')) }
            else {
                Normalize-Tree $pd.Root $paraMap $durableMap
                $holder.Add([System.Xml.Linq.XElement]::new($pd.Root))
            }
            $step.Add($holder)
        }
        $body = (Read-PartXml $zip 'word/document.xml').Root.Element($wNs + 'body')
        Normalize-Tree $body $paraMap $durableMap
        $step.Add([System.Xml.Linq.XElement]::new($body))
    }
    finally { $zip.Dispose(); $fs.Dispose() }
    return $step
}

# ---------------------------------------------------------------- helpers for the cases

function New-Doc([string]$text) {
    $doc = $script:word.Documents.Add()
    $doc.TrackRevisions = $false
    $doc.Content.Text = $text
    $script:doc = $doc
    return $doc
}

function Find-Range($doc, [string]$text) {
    $r = $doc.Content
    if (-not $r.Find.Execute($text)) { throw "text '$text' not found" }
    return $r
}

function Snapshot([string]$name) {
    $script:steps.Add((Get-StepXml $script:doc $name)) | Out-Null
}

# Records what a failing call said, as a step of its own, and goes on.
function Try-Step([string]$name, [scriptblock]$block) {
    try { & $block }
    catch {
        $e = [System.Xml.Linq.XElement]::new('step', [System.Xml.Linq.XAttribute]::new('name', $name), [System.Xml.Linq.XAttribute]::new('error', $_.Exception.Message.Trim()))
        $script:steps.Add($e) | Out-Null
    }
}

$text3 = "Alpha one two three`rBeta four five six`rGamma seven"

$cases = [ordered]@{}

$cases['baseline-no-comments'] = {
    New-Doc $text3 | Out-Null
    Snapshot 'saved'
}
$cases['comment-on-word'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'two'), 'First comment') | Out-Null
    Snapshot 'saved'
}
$cases['comment-two-paragraphs'] = {
    $doc = New-Doc $text3
    $r = Find-Range $doc 'three'
    $r2 = Find-Range $doc 'four'
    $range = $doc.Range($r.Start, $r2.End)
    $doc.Comments.Add($range, 'Across two paragraphs') | Out-Null
    Snapshot 'saved'
}
$cases['comment-table-cell'] = {
    $doc = New-Doc 'Intro text'
    $r = $doc.Content; $r.Collapse(0)
    $t = $doc.Tables.Add($r, 2, 2)
    $t.Cell(1, 1).Range.Text = 'alpha beta'; $t.Cell(1, 2).Range.Text = 'b1'; $t.Cell(2, 1).Range.Text = 'a2'; $t.Cell(2, 2).Range.Text = 'b2'
    $c = $t.Cell(1, 1).Range
    $c.SetRange($c.Start, $c.End - 1)
    $doc.Comments.Add($c, 'On cell text') | Out-Null
    Snapshot 'whole-cell-text'
    $c2 = $t.Cell(2, 1).Range
    $c2.SetRange($c2.Start, $c2.Start + 1)
    $doc.Comments.Add($c2, 'On part of a cell') | Out-Null
    Snapshot 'plus-part-of-cell'
}
$cases['comment-empty-range'] = {
    $doc = New-Doc $text3
    $r = Find-Range $doc 'two'
    $p = $r.Start + 1
    $doc.Comments.Add($doc.Range($p, $p), 'On an empty range inside a word') | Out-Null
    Snapshot 'inside-word'
    $q = $doc.Paragraphs.Item(3).Range.End - 1
    $doc.Comments.Add($doc.Range($q, $q), 'On an empty range at a paragraph end') | Out-Null
    Snapshot 'plus-paragraph-end'
}
$cases['comment-empty-selection'] = {
    $doc = New-Doc $text3
    $doc.Activate()
    $r = Find-Range $doc 'two'
    $p = $r.Start + 1
    $script:word.Selection.SetRange($p, $p)
    $doc.Comments.Add($script:word.Selection.Range, 'On a collapsed selection inside a word') | Out-Null
    Snapshot 'saved'
}
$cases['comment-text-paragraphs-and-format'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'First paragraph')
    $c.Range.InsertParagraphAfter()
    $c.Range.InsertAfter('Second paragraph')
    Snapshot 'two-paragraphs'
    $c.Range.Words.Item(1).Font.Bold = 1
    Snapshot 'bold-word'
}
$cases['reply'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    Snapshot 'root'
    $c.Replies.Add($c.Scope, 'First reply') | Out-Null
    Snapshot 'one-reply'
    $doc.Comments.Item(1).Replies.Add($doc.Comments.Item(1).Scope, 'Second reply') | Out-Null
    Snapshot 'two-replies'
}
$cases['reply-to-reply'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    $r1 = $c.Replies.Add($c.Scope, 'First reply')
    Try-Step 'reply-to-reply' {
        $r1.Replies.Add($r1.Scope, 'Reply to the reply') | Out-Null
        Snapshot 'after'
    }
}
$cases['edit-text'] = {
    # What an edit of a comment's text does to its author and date (the automation: Range.Text, as the closest to a person typing): one minute later, as another user.
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Original text')
    Snapshot 'created'
    Start-Sleep -Seconds 70
    $script:word.UserName = 'Other Editor'
    $script:word.UserInitials = 'OE'
    $doc.Comments.Item(1).Range.Text = 'Edited text'
    Snapshot 'edited'
    $script:word.UserName = 'Probe Author'
    $script:word.UserInitials = 'PA'
}
$cases['comment-empty-range-edges'] = {
    $doc = New-Doc "Alpha  two`rBeta`r`r"
    $doc.Comments.Add($doc.Range(0, 0), 'Caret at the start of a word') | Out-Null
    Snapshot 'at-paragraph-start'
    $p = $doc.Paragraphs.Item(1).Range.Start + 6
    $doc.Comments.Add($doc.Range($p, $p), 'Caret between two spaces') | Out-Null
    Snapshot 'plus-between-spaces'
    $q = $doc.Paragraphs.Item(3).Range.Start
    Try-Step 'empty-paragraph' {
        $doc.Comments.Add($doc.Range($q, $q), 'Caret in an empty paragraph') | Out-Null
        Snapshot 'plus-empty-paragraph'
    }
}
$cases['comment-empty-range-boundaries'] = {
    $doc = New-Doc $text3
    $p = (Find-Range $doc 'four').Start
    $doc.Comments.Add($doc.Range($p, $p), 'Caret at the start of a word after a space') | Out-Null
    Snapshot 'word-start-after-space'
    $q = (Find-Range $doc 'five').End
    $doc.Comments.Add($doc.Range($q, $q), 'Caret at the end of a word before a space') | Out-Null
    Snapshot 'plus-word-end-before-space'
}
$cases['two-threads-and-a-plain-comment'] = {
    $doc = New-Doc $text3
    $a = $doc.Comments.Add((Find-Range $doc 'one'), 'Thread A root')
    $b = $doc.Comments.Add((Find-Range $doc 'five'), 'Plain comment B')
    $c = $doc.Comments.Add((Find-Range $doc 'seven'), 'Thread C root')
    $a.Replies.Add($a.Scope, 'A reply 1') | Out-Null
    $c.Replies.Add($c.Scope, 'C reply 1') | Out-Null
    Snapshot 'saved'
}
$cases['resolve'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    $c.Replies.Add($c.Scope, 'First reply') | Out-Null
    $doc.Comments.Item(1).Replies.Add($doc.Comments.Item(1).Scope, 'Second reply') | Out-Null
    $doc.Comments.Add((Find-Range $doc 'five'), 'Another plain comment') | Out-Null
    Snapshot 'open'
    $doc.Comments.Item(1).Done = $true
    Snapshot 'root-resolved'
    $doc.Comments.Item(1).Done = $false
    Snapshot 'reopened'
    $doc.Comments.Item(2).Done = $true
    Snapshot 'reply-resolved-alone'
    $doc.Comments.Item(2).Done = $false
    $doc.Comments.Item(4).Done = $true
    Snapshot 'plain-comment-resolved'
}
$cases['reply-to-resolved-thread'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    $c.Replies.Add($c.Scope, 'First reply') | Out-Null
    $doc.Comments.Item(1).Done = $true
    Snapshot 'resolved'
    $doc.Comments.Item(1).Replies.Add($doc.Comments.Item(1).Scope, 'Reply after resolving') | Out-Null
    Snapshot 'reply-added-to-resolved-thread'
}
$cases['comment-added-after-resolved-comment'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment') | Out-Null
    $doc.Comments.Item(1).Done = $true
    $doc.Comments.Add((Find-Range $doc 'five'), 'A new comment') | Out-Null
    Snapshot 'saved'
}
$cases['delete-parent'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    $c.Replies.Add($c.Scope, 'First reply') | Out-Null
    $doc.Comments.Item(1).Replies.Add($doc.Comments.Item(1).Scope, 'Second reply') | Out-Null
    $doc.Comments.Add((Find-Range $doc 'five'), 'Another plain comment') | Out-Null
    Snapshot 'before'
    # Word's automation refuses Delete on a comment that has replies (the message names DeleteRecursively). The user interface is not probed.
    Try-Step 'delete-refused' { $doc.Comments.Item(1).Delete() }
    $doc.Comments.Item(1).DeleteRecursively()
    Snapshot 'after-delete-recursively'
}
$cases['delete-reply'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    $c.Replies.Add($c.Scope, 'First reply') | Out-Null
    $doc.Comments.Item(1).Replies.Add($doc.Comments.Item(1).Scope, 'Second reply') | Out-Null
    Snapshot 'before'
    $doc.Comments.Item(2).Delete()
    Snapshot 'first-reply-deleted'
    $doc.Comments.Item(2).Delete()
    Snapshot 'both-replies-deleted'
}
$cases['delete-plain-comment'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'two'), 'Only comment') | Out-Null
    Snapshot 'before'
    $doc.Comments.Item(1).Delete()
    Snapshot 'after'
}
$cases['delete-commented-text'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'one two three'), 'Comment on three words')
    $c.Replies.Add($c.Scope, 'A reply') | Out-Null
    Snapshot 'before'
    (Find-Range $doc 'one two three').Delete() | Out-Null
    Snapshot 'whole-scope-deleted'
}
$cases['delete-commented-text-partial'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'one two three'), 'Comment on three words') | Out-Null
    Snapshot 'before'
    (Find-Range $doc 'two').Delete() | Out-Null
    Snapshot 'middle-word-deleted'
    (Find-Range $doc 'three').Delete() | Out-Null
    Snapshot 'end-word-deleted'
}
$cases['delete-commented-text-wider'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'two'), 'Comment on one word') | Out-Null
    Snapshot 'before'
    (Find-Range $doc 'Alpha one two three').Delete() | Out-Null
    Snapshot 'scope-inside-deleted-text'
}
$cases['delete-commented-text-tracked'] = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'one two three'), 'Comment on three words')
    $c.Replies.Add($c.Scope, 'A reply') | Out-Null
    $doc.Comments.Add((Find-Range $doc 'five'), 'Comment on five') | Out-Null
    Snapshot 'before'
    $doc.TrackRevisions = $true
    (Find-Range $doc 'one two three').Delete() | Out-Null
    Snapshot 'whole-scope-deleted-tracked'
    (Find-Range $doc 'five').Delete() | Out-Null
    Snapshot 'plus-second-comment-deleted-tracked'
    $doc.Revisions.Item(1).Reject()
    Snapshot 'first-revision-rejected'
}
$cases['delete-commented-text-partial-tracked'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'one two three'), 'Comment on three words') | Out-Null
    Snapshot 'before'
    $doc.TrackRevisions = $true
    (Find-Range $doc 'two').Delete() | Out-Null
    Snapshot 'middle-word-deleted-tracked'
    (Find-Range $doc 'three').Delete() | Out-Null
    Snapshot 'end-word-deleted-tracked'
}
$cases['tracked-changes-dates'] = {
    # what w:date Word writes for a tracked insertion and a tracked deletion, to compare with the clock (local or UTC digits)
    $doc = New-Doc $text3
    $doc.TrackRevisions = $true
    (Find-Range $doc 'two').InsertAfter(' inserted')
    (Find-Range $doc 'five').Delete() | Out-Null
    Snapshot 'insert-and-delete'
}
$cases['delete-paragraph-with-comment'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'five'), 'Comment in the second paragraph') | Out-Null
    Snapshot 'before'
    $doc.Paragraphs.Item(2).Range.Delete() | Out-Null
    Snapshot 'paragraph-deleted'
}
$cases['two-comments-same-range'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'two'), 'First on the word') | Out-Null
    $doc.Comments.Add((Find-Range $doc 'two'), 'Second on the same word') | Out-Null
    Snapshot 'saved'
}
$cases['two-comments-overlapping'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'one two'), 'First on two words') | Out-Null
    $doc.Comments.Add((Find-Range $doc 'two three'), 'Second overlapping') | Out-Null
    Snapshot 'saved'
}
$cases['two-comments-created-in-reverse'] = {
    $doc = New-Doc $text3
    $doc.Comments.Add((Find-Range $doc 'seven'), 'Created first, later in the text') | Out-Null
    $doc.Comments.Add((Find-Range $doc 'one'), 'Created second, earlier in the text') | Out-Null
    Snapshot 'saved'
    $doc.Comments.Item(1).Delete()
    Snapshot 'first-in-text-deleted'
}
$cases['author-initials-empty'] = {
    $script:word.UserInitials = ''
    New-Doc $text3 | Out-Null
    $script:doc.Comments.Add((Find-Range $script:doc 'two'), 'Comment with empty initials') | Out-Null
    Snapshot 'empty-initials'
    $script:word.UserInitials = 'PA'
}
$cases['author-initials-long-and-unicode'] = {
    $script:word.UserName = ('Probe ' + [char]0x00C4 + 'uthor <&> "q"')
    $script:word.UserInitials = ('P' + [char]0x00C4 + 'XYZ')
    New-Doc $text3 | Out-Null
    $script:doc.Comments.Add((Find-Range $script:doc 'two'), 'Comment with a long name') | Out-Null
    Snapshot 'saved'
    $script:word.UserName = 'Probe Author'
    $script:word.UserInitials = 'PA'
}

# ---------------------------------------------------------------- crafted cases: a package Word made, then changed by hand, opened again by Word

function Edit-Part([string]$path, [string]$part, [scriptblock]$edit) {
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Update')
    try {
        $entry = $zip.GetEntry($part)
        $reader = [System.IO.StreamReader]::new($entry.Open(), [System.Text.Encoding]::UTF8)
        $text = $reader.ReadToEnd()
        $reader.Dispose()
        $new = [string](& $edit $text)
        $entry.Delete()
        $created = $zip.CreateEntry($part)
        $writer = [System.IO.StreamWriter]::new($created.Open(), [System.Text.UTF8Encoding]::new($false))
        $writer.Write($new)
        $writer.Dispose()
    }
    finally { $zip.Dispose() }
}

function Replace-Nth([string]$text, [string]$pattern, [int]$n, [string]$replacement) {
    $script:nth = 0
    $nn = $n
    $rep = $replacement
    return [regex]::Replace($text, $pattern, [System.Text.RegularExpressions.MatchEvaluator] { param($m) $script:nth++; if ($script:nth -eq $nn) { $rep } else { $m.Value } })
}

# Removes the parts (word/<name>.xml), their content type overrides and their relationships from the package.
function Remove-Parts([string]$path, [string[]]$names) {
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Update')
    try { foreach ($n in $names) { $e = $zip.GetEntry("word/$n.xml"); if ($e) { $e.Delete() } } }
    finally { $zip.Dispose() }
    Edit-Part $path '[Content_Types].xml' { param($t) foreach ($n in $names) { $t = [regex]::Replace($t, "<Override PartName=`"/word/$n\.xml`"[^>]*/>", '') }; $t }
    Edit-Part $path 'word/_rels/document.xml.rels' { param($t) foreach ($n in $names) { $t = [regex]::Replace($t, "<Relationship [^>]*Target=`"$n\.xml`"[^>]*/>", '') }; $t }
}

# Builds a document with $build (it sets $script:doc), saves and closes it, and returns the package path.
function New-Base([scriptblock]$build) {
    $null = & $build
    $path = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
    $script:doc.SaveAs2($path, 12)
    $script:doc.Close(0)
    $script:doc = $null
    return $path
}

function Open-CraftedSnapshot([string]$path, [string]$name) {
    $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
    Copy-Item -LiteralPath $path -Destination $copy
    $script:doc = $script:word.Documents.Open($copy, $false, $false, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $true, $false)
    Snapshot $name
}

$threadBuild = {
    $doc = New-Doc $text3
    $c = $doc.Comments.Add((Find-Range $doc 'two'), 'Root comment')
    $c.Replies.Add($c.Scope, 'First reply') | Out-Null
    $doc.Comments.Item(1).Replies.Add($doc.Comments.Item(1).Scope, 'Second reply') | Out-Null
}
$fiveBuild = {
    $doc = New-Doc $text3
    foreach ($w in 'one', 'two', 'three', 'four', 'five') { $doc.Comments.Add((Find-Range $doc $w), "Comment on $w") | Out-Null }
}

$cases['crafted-no-extension-parts'] = {
    $path = New-Base $threadBuild
    Remove-Parts $path @('commentsExtended', 'commentsIds', 'commentsExtensible')
    Open-CraftedSnapshot $path 'only-comments-xml'
}
$cases['crafted-extended-only'] = {
    $path = New-Base $threadBuild
    Remove-Parts $path @('commentsIds', 'commentsExtensible')
    Open-CraftedSnapshot $path 'comments-and-extended'
}
$cases['crafted-dates'] = {
    $path = New-Base $fiveBuild
    Edit-Part $path 'word/comments.xml' { param($t)
        $t = Replace-Nth $t ' w:date="[^"]*"' 1 ' w:date="2026-01-15T12:00:00Z"'
        $t = Replace-Nth $t ' w:date="[^"]*"' 2 ' w:date="2026-01-15T12:00:00Z"'
        $t = Replace-Nth $t ' w:date="[^"]*"' 3 ' w:date="2026-01-15T12:00:00+02:00"'
        $t = Replace-Nth $t ' w:date="[^"]*"' 4 ' w:date="2026-01-15T12:00:00"'
        Replace-Nth $t ' w:date="[^"]*"' 5 '' }
    Edit-Part $path 'word/commentsExtensible.xml' { param($t)
        $t = Replace-Nth $t 'w16cex:dateUtc="[^"]*"' 1 'w16cex:dateUtc="2026-01-15T10:00:00Z"'
        # entries 2 to 5 lose their dateUtc, so that only the first one has one
        foreach ($i in 1..4) { $t = Replace-Nth $t ' w16cex:dateUtc="[^"]*"' 2 '' }
        $t }
    Open-CraftedSnapshot $path 'dates'
}
$cases['crafted-done-root-only'] = {
    $path = New-Base $threadBuild
    Edit-Part $path 'word/commentsExtended.xml' { param($t) Replace-Nth $t 'w15:done="0"' 1 'w15:done="1"' }
    Open-CraftedSnapshot $path 'root-done-in-file'
}
$cases['crafted-done-reply-only'] = {
    $path = New-Base $threadBuild
    Edit-Part $path 'word/commentsExtended.xml' { param($t) Replace-Nth $t 'w15:done="0"' 2 'w15:done="1"' }
    Open-CraftedSnapshot $path 'first-reply-done-in-file'
}
$cases['crafted-parent-missing'] = {
    $path = New-Base $threadBuild
    Edit-Part $path 'word/commentsExtended.xml' { param($t) [regex]::Replace($t, 'w15:paraIdParent="[0-9A-Fa-f]+"', 'w15:paraIdParent="7FFFFFF0"') }
    Open-CraftedSnapshot $path 'parent-id-points-nowhere'
}
$orphanBase = { $doc = New-Doc $text3; $doc.Comments.Add((Find-Range $doc 'two'), 'Whole comment') | Out-Null }
$cases['crafted-orphan-comment-without-markers'] = {
    $path = New-Base $orphanBase
    Edit-Part $path 'word/comments.xml' { param($t)
        $t.Replace('</w:comments>', '<w:comment w:id="5" w:author="Probe Author" w:date="2026-01-15T12:00:00Z" w:initials="PA"><w:p><w:r><w:t>No markers in the body</w:t></w:r></w:p></w:comment></w:comments>') }
    Open-CraftedSnapshot $path 'comment-without-markers'
}
$cases['crafted-orphan-markers-without-comment'] = {
    $path = New-Base $orphanBase
    Edit-Part $path 'word/document.xml' { param($t)
        $t.Replace('Gamma seven</w:t></w:r>', 'Gamma seven</w:t></w:r><w:commentRangeStart w:id="9"/><w:r><w:t>X</w:t></w:r><w:commentRangeEnd w:id="9"/>') }
    Open-CraftedSnapshot $path 'range-markers-without-comment'
}
$cases['crafted-orphan-reference-without-comment'] = {
    $path = New-Base $orphanBase
    Edit-Part $path 'word/document.xml' { param($t)
        $t.Replace('Gamma seven</w:t></w:r>', 'Gamma seven</w:t></w:r><w:r><w:commentReference w:id="8"/></w:r>') }
    # Word refuses this file (it calls it damaged), which is the answer: recorded as an error step, not a failure of the probe.
    Try-Step 'reference-without-comment' { Open-CraftedSnapshot $path 'reference-without-comment' }
}
$cases['crafted-orphan-reference-without-markers'] = {
    $path = New-Base $orphanBase
    Edit-Part $path 'word/document.xml' { param($t) $t.Replace('<w:commentRangeStart w:id="0"/>', '').Replace('<w:commentRangeEnd w:id="0"/>', '') }
    Open-CraftedSnapshot $path 'reference-run-without-range-markers'
}
$cases['crafted-orphan-markers-without-reference'] = {
    $path = New-Base $orphanBase
    Edit-Part $path 'word/document.xml' { param($t) [regex]::Replace($t, '<w:r(?: [^>]*)?>(?:(?!</w:r>).)*<w:commentReference w:id="0"/></w:r>', '') }
    Open-CraftedSnapshot $path 'range-markers-without-reference-run'
}
$cases['crafted-partial-parts'] = {
    $path = New-Base $fiveBuild
    Edit-Part $path 'word/commentsIds.xml' { param($t) Replace-Nth $t '<w16cid:commentId [^>]*/>' 2 '' }
    Edit-Part $path 'word/commentsExtensible.xml' { param($t) Replace-Nth $t '<w16cex:commentExtensible [^>]*/>' 3 '' }
    Edit-Part $path 'word/commentsExtended.xml' { param($t) Replace-Nth $t '<w15:commentEx [^>]*/>' 4 '' }
    Open-CraftedSnapshot $path 'entries-missing-in-the-three-parts'
}
$cases['crafted-stale-entries'] = {
    $path = New-Base { $doc = New-Doc $text3; $doc.Comments.Add((Find-Range $doc 'one'), 'Kept comment') | Out-Null; $doc.Comments.Add((Find-Range $doc 'two'), 'Removed by hand') | Out-Null }
    Edit-Part $path 'word/comments.xml' { param($t) [regex]::Replace($t, '<w:comment w:id="1" .*?</w:comment>', '', 'Singleline') }
    Edit-Part $path 'word/document.xml' { param($t)
        $t = $t.Replace('<w:commentRangeStart w:id="1"/>', '').Replace('<w:commentRangeEnd w:id="1"/>', '')
        [regex]::Replace($t, '<w:r(?: [^>]*)?>(?:(?!</w:r>).)*<w:commentReference w:id="1"/></w:r>', '') }
    Open-CraftedSnapshot $path 'comment-removed-entries-left'
}
$cases['crafted-extra-extended-entry'] = {
    $path = New-Base $threadBuild
    Edit-Part $path 'word/commentsExtended.xml' { param($t) $t.Replace('</w15:commentsEx>', '<w15:commentEx w15:paraId="12345678" w15:paraIdParent="7FFFFFF0" w15:done="1"/></w15:commentsEx>') }
    Open-CraftedSnapshot $path 'entry-for-no-comment'
}
$cases['crafted-end-before-start'] = {
    $path = New-Base { $doc = New-Doc $text3; $doc.Comments.Add((Find-Range $doc 'two'), 'Comment with swapped markers') | Out-Null }
    Edit-Part $path 'word/document.xml' { param($t)
        $t = $t.Replace('<w:commentRangeStart w:id="0"/>', '')
        $t.Replace('<w:commentReference w:id="0"/></w:r>', '<w:commentReference w:id="0"/></w:r><w:commentRangeStart w:id="0"/>') }
    Open-CraftedSnapshot $path 'end-before-start'
}
$cases['crafted-duplicate-id'] = {
    $path = New-Base { $doc = New-Doc $text3; $doc.Comments.Add((Find-Range $doc 'one'), 'First comment') | Out-Null; $doc.Comments.Add((Find-Range $doc 'two'), 'Second comment') | Out-Null }
    Edit-Part $path 'word/comments.xml' { param($t) $t.Replace('<w:comment w:id="1"', '<w:comment w:id="0"') }
    Edit-Part $path 'word/document.xml' { param($t) [regex]::Replace($t, '(<w:comment(?:RangeStart|RangeEnd|Reference) w:id=)"1"', '$1"0"') }
    Open-CraftedSnapshot $path 'two-comments-with-id-0'
}
$cases['crafted-no-author-initials-date'] = {
    $path = New-Base { $doc = New-Doc $text3; foreach ($w in 'one', 'two', 'three', 'four') { $doc.Comments.Add((Find-Range $doc $w), "Comment on $w") | Out-Null } }
    Edit-Part $path 'word/comments.xml' { param($t)
        $t = Replace-Nth $t ' w:initials="[^"]*"' 2 ' w:initials=""'
        $t = Replace-Nth $t ' w:initials="[^"]*"' 1 ''
        $t = Replace-Nth $t ' w:author="[^"]*"' 3 ''
        Replace-Nth $t ' w:date="[^"]*"' 4 '' }
    Open-CraftedSnapshot $path 'attributes-missing'
}

# ---------------------------------------------------------------- run

$mcNs = [System.Xml.Linq.XNamespace]'http://schemas.openxmlformats.org/markup-compatibility/2006'

function Test-NamespaceUsed($element, [string]$uri) {
    foreach ($d in $element.DescendantsAndSelf()) {
        if ($d.Name.NamespaceName -eq $uri) { return $true }
        foreach ($a in $d.Attributes()) { if (-not $a.IsNamespaceDeclaration -and $a.Name.NamespaceName -eq $uri) { return $true } }
    }
    return $false
}

# Removes the namespace declarations nothing uses and those that repeat one of an ancestor (the declarations of the root stay), and
# trims mc:Ignorable to the prefixes that are still used, so that a fixture shows the shape and not Word's thirty declarations per part.
function Optimize-Namespaces($root) {
    foreach ($e in @($root.DescendantsAndSelf())) {
        $ignorable = $e.Attribute($mcNs + 'Ignorable')
        if ($null -eq $ignorable) { continue }
        $keep = @($ignorable.Value -split '\s+' | Where-Object { $_ } | Where-Object {
                $ns = $e.GetNamespaceOfPrefix($_)
                $null -ne $ns -and (Test-NamespaceUsed $e $ns.NamespaceName) })
        if ($keep.Count -eq 0) { $ignorable.Remove() } else { $ignorable.Value = $keep -join ' ' }
    }
    foreach ($e in @($root.DescendantsAndSelf())) {
        if ([object]::ReferenceEquals($e, $root)) { continue }
        foreach ($a in @($e.Attributes() | Where-Object { $_.IsNamespaceDeclaration -and $_.Name.NamespaceName -ne '' })) {
            $prefix = $a.Name.LocalName
            $inherited = $e.Parent.GetNamespaceOfPrefix($prefix)
            if (($null -ne $inherited -and $inherited.NamespaceName -eq $a.Value) -or -not (Test-NamespaceUsed $e $a.Value)) { $a.Remove() }
        }
    }
}

$script:word = $null
$word = $null
$oldName = $null
$oldInitials = $null
$oldLocal = $null
$failed = 0
$ran = 0
$setupFailed = $false
try {
    try {
        $script:word = New-Object -ComObject Word.Application
        $word = $script:word
        $word.Visible = $true
        $word.DisplayAlerts = 0
        $oldName = $word.UserName
        $oldInitials = $word.UserInitials
        $oldLocal = $word.Options.UseLocalUserInfo
        $word.Options.UseLocalUserInfo = $true
        $word.UserName = 'Probe Author'
        $word.UserInitials = 'PA'
        $version = $word.Version + ' build ' + $word.Build
    }
    catch {
        $setupFailed = $true
        Write-Host ('Word could not be started or set up: ' + $_.Exception.Message.Trim())
    }
    foreach ($name in $cases.Keys) {
        if ($setupFailed) { break }
        if (-not (@($Only | Where-Object { $name -like $_ }))) { continue }
        $ran++
        $root = [System.Xml.Linq.XElement]::new('word-case', [System.Xml.Linq.XAttribute]::new('name', $name), [System.Xml.Linq.XAttribute]::new('word', $version))
        $root.Add([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w', $wNs.NamespaceName))
        $root.Add([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w14', 'http://schemas.microsoft.com/office/word/2010/wordml'))
        $root.Add([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w15', 'http://schemas.microsoft.com/office/word/2012/wordml'))
        $root.Add([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w16cid', 'http://schemas.microsoft.com/office/word/2016/wordml/cid'))
        $root.Add([System.Xml.Linq.XAttribute]::new([System.Xml.Linq.XNamespace]::Xmlns + 'w16cex', 'http://schemas.microsoft.com/office/word/2018/wordml/cex'))
        $script:steps = [System.Collections.ArrayList]::new()
        $script:doc = $null
        $caseFailed = $false
        try { & $cases[$name] }
        catch {
            $caseFailed = $true
            $failed++
            $root.Add([System.Xml.Linq.XAttribute]::new('failure', $_.Exception.Message.Trim()))
        }
        finally {
            try { if ($null -ne $script:doc) { $script:doc.Close(0) } } catch { }
            try { $word.UserName = 'Probe Author' } catch { }
            try { $word.UserInitials = 'PA' } catch { }
        }
        foreach ($s in $script:steps) { $root.Add($s) }
        Optimize-Namespaces $root
        $settings = [System.Xml.XmlWriterSettings]::new()
        $settings.Indent = $true
        $settings.NewLineChars = "`n"
        $settings.Encoding = [System.Text.UTF8Encoding]::new($false)
        $writer = [System.Xml.XmlWriter]::Create((Join-Path $OutDir ($name + '.xml')), $settings)
        $root.Save($writer)
        $writer.Dispose()
        "{0}: {1} steps{2}" -f $name, $script:steps.Count, $(if ($caseFailed) { ' (FAILED)' } else { '' })
    }
}
finally {
    if ($null -ne $word) {
        # each restore on its own, so that a failing one never keeps Word from quitting (Word is never ended as a process)
        try { if ($null -ne $oldName) { $word.UserName = $oldName } } catch { }
        try { if ($null -ne $oldInitials) { $word.UserInitials = $oldInitials } } catch { }
        try { if ($null -ne $oldLocal) { $word.Options.UseLocalUserInfo = $oldLocal } } catch { }
        try { $word.Quit(0) } catch { }
    }
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($setupFailed -or $ran -eq 0) {
    Write-Host ('No case ran (0 cases for -Only ''' + ($Only -join ',') + ''' or Word did not start).')
    exit 2
}
'{0} cases, {1} failed' -f $ran, $failed
exit $failed
