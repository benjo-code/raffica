<#
.SYNOPSIS
  Asks Microsoft Word which pagination its page results (PAGEREF and a table of contents) follow when the document holds tracked deletions (Windows only, needs Word).

.DESCRIPTION
  The probe of the page-results ruling of milestone 4.6a (Docs/write-word-check.md, "Tracked changes"). A made-up document is built through Word's COM automation in a visible
  Word of its own: a table of contents, a first chapter, 120 short lines that are then deleted WITH TRACKING (they stay in the file as deletions), a second chapter with a
  bookmark and a PAGEREF to it. The deletion is long enough to move the second chapter by more than a page. For each view (all markup with deletions inline, all markup with
  deletions in balloons, simple markup, no markup, original, and the same after accepting everything) the script lets Word repaginate, records the page Word says the second
  chapter stands on (Range.Information), updates every field and the table of contents and records the PAGEREF result and the page number in the table of contents entry.
  With -PdfDir the document is also exported twice per view (document content, and document with markup) so that the pages Word prints can be counted. Output lines are "view|page of the chapter|PAGEREF result|TOC entry page". The script never prints document text beyond those made-up words, restores the view, the author and
  the user's options, closes the document it made without saving and ends only the Word it started with Quit, never a process. Exit 0, 1 when a step failed, 2 on bad input.

.EXAMPLE
  pwsh tools/word-revision-page-results.ps1 [-PdfDir <existing folder>]
#>
param([string]$PdfDir = '')

$ErrorActionPreference = 'Stop'
$word = New-Object -ComObject Word.Application
$word.Visible = $true
$word.DisplayAlerts = 0
$oldName = $word.UserName
$oldLocal = $word.Options.UseLocalUserInfo
$failed = 0
$doc = $null
try {
    $word.Options.UseLocalUserInfo = $true
    $word.UserName = 'Probe Author'
    $doc = $word.Documents.Add()
    $doc.TrackRevisions = $false

    $lines = New-Object System.Collections.Generic.List[string]
    $lines.Add('Contents')
    $lines.Add('Chapter One')
    for ($i = 1; $i -le 8; $i++) { $lines.Add("Kept line $i of the first chapter.") }
    $first = $lines.Count + 1
    for ($i = 1; $i -le 120; $i++) { $lines.Add("Removed line $i that will be deleted with tracking.") }
    $last = $lines.Count
    $lines.Add('Chapter Two')
    $lines.Add('Kept line of the second chapter.')
    $lines.Add('See chapter two on page PAGEREFHERE.')
    $doc.Content.Text = ($lines -join "`r")
    $doc.Paragraphs.Item(2).Style = $doc.Styles.Item(-2)
    $two = $last + 1
    $doc.Paragraphs.Item($two).Style = $doc.Styles.Item(-2)
    $bm = $doc.Paragraphs.Item($two).Range
    $doc.Bookmarks.Add('chapter_two', $bm) | Out-Null

    $r = $doc.Content
    if (-not $r.Find.Execute('PAGEREFHERE')) { throw 'marker not found' }
    $r.Text = ''
    $doc.Fields.Add($r, -1, 'PAGEREF chapter_two \h', $false) | Out-Null

    $toc = $doc.Paragraphs.Item(1).Range
    $toc.Collapse(0)
    $toc.InsertParagraphAfter()
    $tocRange = $doc.Paragraphs.Item(2).Range
    $tocRange.Collapse(1)
    $doc.TablesOfContents.Add($tocRange, $true, 1, 1) | Out-Null

    # Select the 120 lines by their text and delete them with tracking on.
    $start = $doc.Content
    if (-not $start.Find.Execute('Removed line 1 that')) { throw 'first removed line not found' }
    $startPos = $start.Start
    $end = $doc.Content
    if (-not $end.Find.Execute('Removed line 120 that will be deleted with tracking.')) { throw 'last removed line not found' }
    $endPos = $end.End + 1
    $block = $doc.Range($startPos, $endPos)
    $doc.TrackRevisions = $true
    $block.Delete() | Out-Null
    $doc.TrackRevisions = $false
    $doc.Repaginate()
    'revisions: {0}' -f $doc.Revisions.Count

    $window = $doc.ActiveWindow
    $view = $window.View
    $view.Type = 3   # wdPrintView
    $window.Activate()

    function Get-ChapterPage {
        $h = $doc.Bookmarks.Item('chapter_two').Range
        return $h.Information(3)
    }
    function Get-TocPage {
        $t = $doc.TablesOfContents.Item(1).Range.Text
        $m = [regex]::Match($t, 'Chapter Two[\s\S]*?(\d+)\s*$')
        $lines = $t -split "`r"
        foreach ($l in $lines) { if ($l -match 'Chapter Two') { return ($l -replace '^.*?(\d+)\s*$', '$1') } }
        return '?'
    }
    function Get-EndPage { return '{0} of {1}' -f $doc.Content.Characters.Last.Information(3), $doc.Content.Characters.Last.Information(4) }
    function Get-RefResult {
        foreach ($f in $doc.Fields) { if ($f.Code.Text -match 'PAGEREF chapter_two') { return $f.Result.Text.Trim() } }
        return '?'
    }
    function Measure-View([string]$label, [int]$markup, [int]$revView, [int]$mode, [bool]$edit = $false) {
        try {
            $view.MarkupMode = $mode
            $view.RevisionsFilter.Markup = $markup
            $view.RevisionsFilter.View = $revView
            if ($edit) { $r0 = $doc.Range(0, 0); $r0.InsertAfter('x'); $doc.Range(0, 1).Delete() | Out-Null }
            $word.ScreenRefresh()
            Start-Sleep -Milliseconds 1500
            $doc.Repaginate()
            $pagesBefore = $doc.ComputeStatistics(2)
            $before = Get-ChapterPage
            $set = '{0}/{1}/{2}' -f $view.MarkupMode, $view.RevisionsFilter.Markup, $view.RevisionsFilter.View
            $doc.Fields.Update() | Out-Null
            $doc.TablesOfContents.Item(1).Update()
            $doc.Fields.Update() | Out-Null
            $doc.Repaginate()
            Start-Sleep -Milliseconds 500
            if ($PdfDir -ne '') {
                $base = ($label -replace '[^A-Za-z0-9]+', '-')
                $doc.ExportAsFixedFormat((Join-Path $PdfDir ($base + '-content.pdf')), 17, $false, 0, 0, 1, 1, 0)
                $doc.ExportAsFixedFormat((Join-Path $PdfDir ($base + '-markup.pdf')), 17, $false, 0, 0, 1, 1, 7)
            }
            '{0}|view {1}|pages {2}/{3}|chapter page {4}/{5}|last page {6}|window shows {9} pages|PAGEREF {7}|TOC {8}' -f $label, $set, $pagesBefore, $doc.ComputeStatistics(2), $before, (Get-ChapterPage), (Get-EndPage), (Get-RefResult), (Get-TocPage), $window.Panes.Item(1).Pages.Count
        }
        catch { $script:failed++; '{0}: failed - {1}' -f $label, $_.Exception.Message.Trim() }
    }

    # Cells read "before the update/after it". View is MarkupMode/Markup/View: wdRevisionsMarkupNone 0, Simple 1, All 2; wdRevisionsViewFinal 0, Original 1; MarkupMode balloon 0, inline 1, mixed 2.
    $steps = @(
        @('all markup, deletions inline', 2, 0, 1), @('all markup, balloons', 2, 0, 0), @('simple markup', 1, 0, 1),
        @('no markup (final)', 0, 0, 1), @('original, no markup', 0, 1, 1), @('original, all markup', 2, 1, 1))
    'forward'
    foreach ($s in $steps) { Measure-View $s[0] $s[1] $s[2] $s[3] }
    'backward'
    for ($i = $steps.Count - 1; $i -ge 0; $i--) { Measure-View $steps[$i][0] $steps[$i][1] $steps[$i][2] $steps[$i][3] }
    'legacy properties (ShowRevisionsAndComments, RevisionsView)'
    foreach ($legacy in @(@('legacy final, markup hidden', $false, 0), @('legacy final, markup shown', $true, 0), @('legacy original, markup hidden', $false, 1))) {
        $view.ShowRevisionsAndComments = $legacy[1]; $view.RevisionsView = $legacy[2]
        Measure-View $legacy[0] $view.RevisionsFilter.Markup $view.RevisionsFilter.View $view.MarkupMode
    }
    'after a small untracked edit (invalidates the layout), then the update'
    Measure-View 'no markup (final), edited' 0 0 1 $true
    Measure-View 'simple markup, edited' 1 0 1 $true
    Measure-View 'all markup, edited' 2 0 1 $true
    'all markup again'
    Measure-View 'all markup, deletions inline' 2 0 1
    $doc.AcceptAllRevisions()
    Measure-View 'after accept all' 2 0 1
}
catch { $failed++; 'failed - ' + $_.Exception.Message.Trim() }
finally {
    try { if ($null -ne $doc) { $doc.Close(0) } } catch { }
    $word.UserName = $oldName
    $word.Options.UseLocalUserInfo = $oldLocal
    $word.Quit()
}
if ($failed -gt 0) { exit 1 }
exit 0
