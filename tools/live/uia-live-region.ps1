<#
.SYNOPSIS
  Records which UI Automation events the Native AOT Write app raises when the caret moves (milestone 4.8, the caret announcement).

.DESCRIPTION
  Starts the app on a small test document with its own settings folder, finds the page view (the element of type Document), reads which patterns it supports,
  registers a handler for LiveRegionChangedEvent and for Name changes on the whole window, types two letters (nothing may be announced) and then presses Right,
  Ctrl+Right and Down (each is an announcement). Prints every event with the name of the element it came from, then closes the app.
  Windows only. Run it with Windows PowerShell 5.1 (powershell.exe): the managed UI Automation client is there. The script sends keys to the app window (it focuses the window and types into it), so leave the keyboard alone while it runs.
  The names printed are the screen reader strings of the test document ("Hello brave new world"), nothing else.

  -ReadOnStructureChange makes the script behave like a screen reader: when the children of the page view are invalidated it reads them again, which creates the node of the new live region.
  Without it nothing reads the new child, and the announcement of the first navigation key is lost (the later ones arrive when something has walked the tree once, see the children listing).

.EXAMPLE
  powershell.exe -NoProfile -File tools/live/uia-live-region.ps1 -Exe artifacts/spike-live/RafficaWrite.exe
#>
param(
    [Parameter(Mandatory = $true)][string]$Exe,
    [int]$SettleMilliseconds = 700,
    [switch]$ReadOnStructureChange
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, WindowsBase, System.Windows.Forms, System.IO.Compression, System.IO.Compression.FileSystem

Add-Type -ReferencedAssemblies UIAutomationClient, UIAutomationTypes, WindowsBase -TypeDefinition @'
using System;
using System.Collections.Concurrent;
using System.Windows.Automation;

public sealed class LiveCollector
{
    public readonly ConcurrentQueue<string> Items = new ConcurrentQueue<string>();

    private static string Describe(object sender)
    {
        var element = sender as AutomationElement;
        if (element == null) { return "name='?' type='?' class='?'"; }
        try
        {
            return "name='" + element.Current.Name + "' type=" + element.Current.ControlType.ProgrammaticName + " class='" + element.Current.ClassName + "'";
        }
        catch (Exception ex)
        {
            return "unreadable (" + ex.GetType().Name + ")";
        }
    }

    public AutomationEventHandler EventHandler { get { return OnEvent; } }

    public AutomationPropertyChangedEventHandler PropertyHandler { get { return OnProperty; } }

    public void OnEvent(object sender, AutomationEventArgs e)
    {
        Items.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " EVENT " + e.EventId.ProgrammaticName + " " + Describe(sender));
    }

    public StructureChangedEventHandler StructureHandler { get { return OnStructure; } }

    // Like a screen reader: when the children of the page view are invalidated, read them again (this creates the nodes of new children).
    public void OnStructure(object sender, StructureChangedEventArgs e)
    {
        var element = sender as AutomationElement;
        string cls = "?";
        try { cls = element.Current.ClassName; } catch { }
        Items.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " STRUCTURE " + e.StructureChangeType + " on class='" + cls + "'");
        if (cls == "PageView")
        {
            try
            {
                var walker = TreeWalker.RawViewWalker;
                for (var child = walker.GetFirstChild(element); child != null; child = walker.GetNextSibling(child))
                {
                    var unused = child.Current.Name;
                }
            }
            catch (Exception) { }
        }
    }

    public void OnProperty(object sender, AutomationPropertyChangedEventArgs e)
    {
        Items.Enqueue(DateTime.Now.ToString("HH:mm:ss.fff") + " PROPERTY " + e.Property.ProgrammaticName + " new='" + e.NewValue + "' " + Describe(sender));
    }
}

public static class Native
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
}
'@

function New-TestDocx([string]$path) {
    if (Test-Path $path) { Remove-Item $path }
    $zip = [System.IO.Compression.ZipFile]::Open($path, 'Create')
    $entries = [ordered]@{
        '[Content_Types].xml' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="xml" ContentType="application/xml"/><Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/></Types>'
        '_rels/.rels' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/></Relationships>'
        'word/document.xml' = '<?xml version="1.0" encoding="UTF-8" standalone="yes"?><w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main"><w:body><w:p><w:r><w:t>Hello brave new world</w:t></w:r></w:p><w:p><w:r><w:t>Second line of text here</w:t></w:r></w:p><w:sectPr><w:pgSz w:w="12240" w:h="15840"/><w:pgMar w:top="1440" w:right="1440" w:bottom="1440" w:left="1440" w:header="720" w:footer="720" w:gutter="0"/></w:sectPr></w:body></w:document>'
    }
    foreach ($name in $entries.Keys) {
        $entry = $zip.CreateEntry($name)
        $writer = New-Object System.IO.StreamWriter($entry.Open(), (New-Object System.Text.UTF8Encoding($false)))
        $writer.Write($entries[$name])
        $writer.Dispose()
    }
    $zip.Dispose()
}

$work = Join-Path ([System.IO.Path]::GetTempPath()) ('raffica-uia-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $work | Out-Null
$docx = Join-Path $work 'live.docx'
New-TestDocx $docx
$exePath = (Resolve-Path $Exe).Path
$process = $null
$collector = New-Object LiveCollector

try {
    $quoted = @('--settings-file', (Join-Path $work 's.json'), '--lang', 'en', $docx) | ForEach-Object { '"' + $_ + '"' }
    $process = Start-Process -FilePath $exePath -ArgumentList $quoted -PassThru
    $deadline = (Get-Date).AddSeconds(30)
    while ($process.MainWindowHandle -eq [IntPtr]::Zero -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 200; $process.Refresh() }
    if ($process.MainWindowHandle -eq [IntPtr]::Zero) { throw 'The app showed no window.' }
    [Native]::SetWindowPos($process.MainWindowHandle, [IntPtr]::Zero, 80, 60, 1300, 850, 0x0040) | Out-Null
    Start-Sleep -Milliseconds 2500
    $window = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)

    # The page view: the element of type Document.
    $typeCondition = New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Document)
    $view = $null
    $deadline = (Get-Date).AddSeconds(20)
    while ($view -eq $null -and (Get-Date) -lt $deadline) {
        $view = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $typeCondition)
        if ($view -eq $null) { Start-Sleep -Milliseconds 300 }
    }
    if ($view -eq $null) { throw 'No Document element found.' }
    Write-Output ("PAGEVIEW name='" + $view.Current.Name + "' class='" + $view.Current.ClassName + "' focusable=" + $view.Current.IsKeyboardFocusable)
    $patterns = $view.GetSupportedPatterns() | ForEach-Object { $_.ProgrammaticName }
    Write-Output ("PAGEVIEW patterns: " + ($(if ($patterns) { $patterns -join ', ' } else { '(none)' })))
    Write-Output ("PAGEVIEW ValuePattern available: " + [bool]$view.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::IsValuePatternAvailableProperty))
    Write-Output ("PAGEVIEW TextPattern available: " + [bool]$view.GetCurrentPropertyValue([System.Windows.Automation.AutomationElement]::IsTextPatternAvailableProperty))

    # The live region (made at the first navigation key), listed before and after the keys.
    $eventId = [System.Windows.Automation.AutomationEvent]::LookupById(20024)
    [System.Windows.Automation.Automation]::AddAutomationEventHandler($eventId, $window, [System.Windows.Automation.TreeScope]::Subtree, $collector.EventHandler)
    if ($ReadOnStructureChange) { [System.Windows.Automation.Automation]::AddStructureChangedEventHandler($window, [System.Windows.Automation.TreeScope]::Subtree, $collector.StructureHandler) }
    [System.Windows.Automation.Automation]::AddAutomationPropertyChangedEventHandler($window, [System.Windows.Automation.TreeScope]::Subtree, $collector.PropertyHandler, [System.Windows.Automation.AutomationElement]::NameProperty)

    [Native]::SetForegroundWindow($process.MainWindowHandle) | Out-Null
    $view.SetFocus()
    Start-Sleep -Milliseconds $SettleMilliseconds

    function ListChildren([string]$when) {
        Write-Output ("--- children of the page view (" + $when + ")")
        $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
        $child = $walker.GetFirstChild($view)
        while ($child -ne $null) {
            Write-Output ("child: type=" + $child.Current.ControlType.ProgrammaticName + " name='" + $child.Current.Name + "' class='" + $child.Current.ClassName + "' offscreen=" + $child.Current.IsOffscreen + " rect=" + $child.Current.BoundingRectangle)
            $child = $walker.GetNextSibling($child)
        }
    }

    function Step([string]$label, [string]$keys) {
        Write-Output ("--- " + $label)
        $before = $collector.Items.Count
        [System.Windows.Forms.SendKeys]::SendWait($keys)
        Start-Sleep -Milliseconds $SettleMilliseconds
        $all = $collector.Items.ToArray()
        if ($all.Length -eq $before) { Write-Output '(no event)' }
        for ($i = $before; $i -lt $all.Length; $i++) { Write-Output $all[$i] }
    }

    Step 'type "ab" (nothing may be announced)' 'ab'
    Step 'Ctrl+Home (start of the document)' '^{HOME}'
    if (-not $ReadOnStructureChange) { ListChildren "after the first navigation key: a reader that walks the tree creates the nodes now" }
    Step 'Right' '{RIGHT}'
    Step 'Right again' '{RIGHT}'
    Step 'Ctrl+Right' '^{RIGHT}'
    Step 'Down' '{DOWN}'
    Step 'Shift+Right' '+{RIGHT}'

    ListChildren "final"
}
finally {
    try { [System.Windows.Automation.Automation]::RemoveAllEventHandlers() } catch { }
    if ($process -ne $null -and -not $process.HasExited) {
        $null = $process.CloseMainWindow()
        if (-not $process.WaitForExit(8000)) {
            # Unsaved typed letters: the app asks to save; it is our own scratch copy, so end it.
            Stop-Process -Id $process.Id -Force
        }
    }
    Start-Sleep -Milliseconds 500
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
}
