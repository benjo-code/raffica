<#
.SYNOPSIS
  Prints the text of every body paragraph after Word accepts all revisions and after Word rejects all of them (Windows only, needs Word).

.DESCRIPTION
  For the comparison of Write's accept and reject with Word's (milestone 4.6a, Docs/write-word-check.md). The file is copied to a temporary file and opened
  through Word's COM automation (repair switched off), once per outcome. Output lines are "accept|<n>|<text>" and "reject|<n>|<text>" with the paragraph
  number from 1 in Word's own order (table cells count as paragraphs) and the text without its end mark and control characters. Use it on generated or
  corpus files only: it prints document text. Word is always ended with Quit, never killed. Exit 0, 1 when Word could not open the file, 2 on bad input.

.EXAMPLE
  pwsh tools/word-revisions.ps1 testdata/write-corpus/generated-revisions/generated-revisions.docx
#>
param([Parameter(Mandatory = $true)][string]$File)

$full = (Resolve-Path -LiteralPath $File -ErrorAction SilentlyContinue).Path
if (-not $full) { Write-Error 'Give an existing .docx file.'; exit 2 }

$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
$work = Join-Path ([IO.Path]::GetTempPath()) ('word-revisions-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$failed = 0
try {
    $missing = [Type]::Missing
    foreach ($outcome in @('accept', 'reject')) {
        $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
        Copy-Item -LiteralPath $full -Destination $copy
        try {
            $document = $word.Documents.Open($copy, $false, $false, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $true, $false)
            $document.TrackRevisions = $false
            if ($outcome -eq 'accept') { $document.AcceptAllRevisions() } else { $document.RejectAllRevisions() }
            $count = $document.Paragraphs.Count
            for ($i = 1; $i -le $count; $i++) {
                $text = $document.Paragraphs.Item($i).Range.Text -replace '[\x00-\x1F\x7F]', ''
                '{0}|{1}|{2}' -f $outcome, $i, $text
            }
            $document.Close($false)
        }
        catch {
            $failed++
            '{0}: failed - {1}' -f $outcome, $_.Exception.Message.Trim()
        }
    }
}
finally {
    $word.Quit()
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
if ($failed -gt 0) { exit 1 }
exit 0
