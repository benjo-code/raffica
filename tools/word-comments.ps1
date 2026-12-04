<#
.SYNOPSIS
  Prints the comments Word sees in a DOCX file and compares them with the list the model wrote down (Windows only, needs Word).

.DESCRIPTION
  The Word check of milestone 4.6b (Docs/write-word-check.md, "Comments (milestone 4.6b)"). The file is copied to a temporary file and opened through Word's COM
  automation (repair switched off) in a visible Word instance of its own (a hidden window does not report every property). For each comment in Word's
  collection it prints one line "<index>|<author>|<initials>|<done>|<ancestor index or 0>|<scope text>" (carriage returns of a scope written as \r), then compares the
  list with the model's, a JSON array of {author, initials, scope, done, ancestor} in the same order; <Model> defaults to the file's name with the extension
  .model.json (the test WordCheckCommentFilesTests writes both). Use it on generated files only: it prints the text of the comments' scopes.
  Word is always ended with Quit in a finally block, never killed; the output of the automation is never piped into a command that ends early. Exit 0: the
  lists are equal; 1: Word could not open the file or the lists differ; 2: bad input.

.EXAMPLE
  pwsh tools/word-comments.ps1 C:\temp\check\reply.docx
#>
param(
    [Parameter(Mandatory = $true)][string]$File,
    [string]$Model
)

$full = (Resolve-Path -LiteralPath $File -ErrorAction SilentlyContinue).Path
if (-not $full) { Write-Error 'Give an existing .docx file.'; exit 2 }
if (-not $Model) { $Model = [IO.Path]::ChangeExtension($full, 'model.json') }
$modelFull = (Resolve-Path -LiteralPath $Model -ErrorAction SilentlyContinue).Path
if (-not $modelFull) { Write-Error 'Give an existing model .json file (or leave -Model out for <file>.model.json).'; exit 2 }
$expected = @(Get-Content -LiteralPath $modelFull -Raw -Encoding UTF8 | ConvertFrom-Json)

$word = New-Object -ComObject Word.Application
$word.Visible = $true
$word.DisplayAlerts = 0
$work = Join-Path ([IO.Path]::GetTempPath()) ('word-comments-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$status = 0
try {
    $copy = Join-Path $work ([guid]::NewGuid().ToString('N') + '.docx')
    Copy-Item -LiteralPath $full -Destination $copy
    $missing = [Type]::Missing
    $document = $null
    try {
        $document = $word.Documents.Open($copy, $false, $true, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $true, $false)
        $actual = @()
        $count = $document.Comments.Count
        for ($i = 1; $i -le $count; $i++) {
            $c = $document.Comments.Item($i)
            $ancestor = 0
            try { if ($null -ne $c.Ancestor) { $ancestor = [int]$c.Ancestor.Index } } catch { $ancestor = -1 }
            $scope = ''
            try { $scope = [string]$c.Scope.Text } catch { $scope = '<error>' }
            $line = [pscustomobject]@{
                author   = [string]$c.Author
                initials = [string]$c.Initial
                scope    = $scope
                done     = [bool]$c.Done
                ancestor = $ancestor
            }
            $actual += $line
            '{0}|{1}|{2}|{3}|{4}|{5}' -f $i, $line.author, $line.initials, $line.done.ToString().ToLowerInvariant(), $line.ancestor, ($scope -replace "`r", '\r')
        }

        if ($actual.Count -ne $expected.Count) {
            $status = 1
            'DIFFERENT: Word has {0} comments, the model {1}' -f $actual.Count, $expected.Count
        }

        for ($i = 0; $i -lt [Math]::Min($actual.Count, $expected.Count); $i++) {
            foreach ($field in @('author', 'initials', 'scope', 'done', 'ancestor')) {
                $a = $actual[$i].$field
                $e = $expected[$i].$field
                if ("$a" -cne "$e") {
                    $status = 1
                    'DIFFERENT: comment {0} {1}: Word "{2}", model "{3}"' -f ($i + 1), $field, ("$a" -replace "`r", '\r'), ("$e" -replace "`r", '\r')
                }
            }
        }

        if ($status -eq 0) { '{0}: {1} comments, equal to the model' -f (Split-Path $full -Leaf), $count }
    }
    catch {
        $status = 1
        '{0}: Word did not open it - {1}' -f (Split-Path $full -Leaf), $_.Exception.Message.Trim()
    }
    finally {
        if ($null -ne $document) { try { $document.Close($false) } catch { } }
    }
}
finally {
    $word.Quit()
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}
exit $status
