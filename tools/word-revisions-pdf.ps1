<#
.SYNOPSIS
  Makes the three reference PDFs of a DOCX file with tracked changes through Microsoft Word (Windows only, needs Word).

.DESCRIPTION
  For the corpus of Raffica Write (testdata/write-corpus, milestone 4.6a): the file is copied to a temporary folder and opened through Word's COM automation
  (visible document window, hidden application, repair switched off) three times. word.pdf is the file as saved with the markup switched off (revisions view
  Final), word-accept.pdf after AcceptAllRevisions and word-reject.pdf after RejectAllRevisions, each exported with ExportAsFixedFormat. The original file is
  never changed. Word is started by this script and always ended with Quit, never killed. The exit code is 0 when all three PDFs were written, 1 when Word
  could not open the file or an export failed, 2 on bad input. The text of a document is never printed.

.EXAMPLE
  pwsh tools/word-revisions-pdf.ps1 testdata/write-corpus/poi-tika-792/poi-tika-792.docx testdata/write-corpus/poi-tika-792
#>
param(
    [Parameter(Mandatory = $true)][string]$File,
    [Parameter(Mandatory = $true)][string]$OutDir
)

$full = (Resolve-Path -LiteralPath $File -ErrorAction SilentlyContinue).Path
if (-not $full) { Write-Error 'Give an existing .docx file.'; exit 2 }
if (-not (Test-Path -LiteralPath $OutDir -PathType Container)) { Write-Error 'Give an existing output folder.'; exit 2 }
$out = (Resolve-Path -LiteralPath $OutDir).Path

$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
$work = Join-Path ([IO.Path]::GetTempPath()) ('word-revisions-pdf-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$failed = 0
try {
    $missing = [Type]::Missing
    foreach ($step in @(@('word.pdf', 'none'), @('word-accept.pdf', 'accept'), @('word-reject.pdf', 'reject'))) {
        $name = $step[0]
        $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
        Copy-Item -LiteralPath $full -Destination $copy
        try {
            # Open(FileName, ConfirmConversions, ReadOnly, AddToRecentFiles, PasswordDocument, PasswordTemplate, Revert, WritePasswordDocument, WritePasswordTemplate, Format, Encoding, Visible, OpenAndRepair)
            $document = $word.Documents.Open($copy, $false, $false, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $true, $false)
            $document.TrackRevisions = $false
            if ($step[1] -eq 'accept') { $document.AcceptAllRevisions() }
            elseif ($step[1] -eq 'reject') { $document.RejectAllRevisions() }
            $view = $document.ActiveWindow.View
            $view.ShowRevisionsAndComments = $false
            $view.RevisionsView = 0   # wdRevisionsViewFinal
            $target = Join-Path $out $name
            $document.ExportAsFixedFormat($target, 17)   # wdExportFormatPDF
            '{0}: {1} revisions left, {2} pages' -f $name, $document.Revisions.Count, $document.ComputeStatistics(2)
            $document.Close($false)
        }
        catch {
            $failed++
            '{0}: failed - {1}' -f $name, $_.Exception.Message.Trim()
        }
    }
}
finally {
    $word.Quit()
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failed -gt 0) { exit 1 }
exit 0
