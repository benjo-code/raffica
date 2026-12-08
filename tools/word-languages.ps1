<#
.SYNOPSIS
  Asks Microsoft Word for the language of ranges in a DOCX file Write saved (Windows only, needs Word).

.DESCRIPTION
  For each line of <name>.languages.txt next to the file (the language id Word must report, a tab, the text of the range) the script finds the
  text in the document through Word's COM automation and reads Range.LanguageID (en-GB 2057, en-US 1033, de-DE 1031, fr-FR 1036). The file is
  opened read-only on a temporary copy with repair switched off. Prints the line number, the id Word reports and the expected one, never the
  text, and exits with the number of differences (2 for bad input). Word is never stopped by force: the application is quit in a finally block.

.EXAMPLE
  pwsh tools/word-languages.ps1 C:\temp\check\language.docx
#>
param([Parameter(Mandatory = $true)][string]$File)

$full = (Resolve-Path -LiteralPath $File).Path
$expectedPath = [IO.Path]::ChangeExtension($full, '.languages.txt')
if (-not (Test-Path -LiteralPath $expectedPath)) { Write-Error "Missing $expectedPath."; exit 2 }
$lines = @(Get-Content -LiteralPath $expectedPath | Where-Object { $_.Trim().Length -gt 0 })

$word = New-Object -ComObject Word.Application
$word.Visible = $false
$word.DisplayAlerts = 0
$work = Join-Path ([IO.Path]::GetTempPath()) ('word-languages-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$differences = 0
try {
    $copy = Join-Path $work 'check.docx'
    Copy-Item -LiteralPath $full -Destination $copy
    $missing = [Type]::Missing
    $document = $word.Documents.Open($copy, $false, $true, $false, $missing, $missing, $false, $missing, $missing, $missing, $missing, $false, $false)
    $number = 0
    foreach ($line in $lines) {
        $number++
        $parts = $line -split "`t", 2
        $expected = [int]$parts[0]
        $range = $document.Content
        $found = $range.Find.Execute($parts[1], $true)
        if (-not $found) {
            "line ${number}: text not found"
            $differences++
            continue
        }

        $actual = [int]$range.LanguageID
        if ($actual -eq $expected) {
            "line ${number}: Word reports $actual (as written)"
        }
        else {
            "line ${number}: Word reports $actual, Write wrote $expected"
            $differences++
        }
    }

    $document.Close($false)
}
finally {
    $word.Quit()
    Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue
}

exit $differences
