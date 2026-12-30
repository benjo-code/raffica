using System.Collections.Specialized;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Raffica.Fonts;
using Raffica.Hosting;
using Raffica.Sheets.Bars;
using Raffica.Sheets.Commands;
using Raffica.Sheets.Dialogs;
using Raffica.Sheets.Documents;
using Raffica.Sheets.Grid;
using Raffica.Sheets.Reading;
using Raffica.Shell.Controls;
using Raffica.Shell.Frame;

namespace Raffica.Sheets;

/// <summary>The open files: a chip in the title bar and a page in the document slot for each, and the cards for those that did not open.</summary>
internal sealed partial class SheetsWindow
{
    private TextShaper? _shaper;
    private bool _isSettingChip;

    internal SheetsWorkspace Workspace { get; } = new();

    internal OpenFlow Flow { get; }

    /// <summary>The first picture of a file with cells in it is on screen. Once for each tab.</summary>
    internal event Action? FirstCellsDrawn;

    /// <summary>A file did not open, or the rest of one cannot be read, and why.</summary>
    internal event Action<OpenError>? FileFailed;

    /// <summary>Runs something on this thread after a time, unless it is disposed before (tests replace it).</summary>
    internal Func<Action, TimeSpan, IDisposable> RunLater { get; set; } = static (run, after) => DispatcherTimer.RunOnce(run, after);

    /// <summary>Whether the fonts of the cells were asked for: the first file does it.</summary>
    internal bool HasShaper => _shaper is not null;

    private OpenFlow CreateFlow()
    {
        Workspace.TabsChanged += OnTabsChanged;
        Workspace.ActiveChanged += ShowActiveTab;
        Workspace.Selected += HideStart;
        HasWorkbook = () => Workspace.Active is not null;
        return new OpenFlow(
            Workspace,
            static (path, isCsv, csv, token) => WorkbookSession.OpenAsync(
                path, isCsv, csv, CultureInfo.CurrentCulture, DateOnly.FromDateTime(DateTime.Now), null, null, token, WorkbookSession.RestHold),
            CreateTab,
            ReportFailures);
    }

    private void AttachChips()
    {
        Tabs.CloseRequested += chip =>
        {
            if (TabOf(chip) is { } tab)
            {
                CloseTab(tab);
            }
        };
        Tabs.MoveRequested += (chip, index) =>
        {
            if (TabOf(chip) is { } tab)
            {
                Workspace.Move(tab, index);
            }
        };
        Tabs.PropertyChanged += (_, e) =>
        {
            if (e.Property == DocumentTabs.SelectedProperty && !_isSettingChip && TabOf(Tabs.Selected) is { } tab)
            {
                Workspace.Select(tab);
            }
        };
    }

    private SheetsTab? TabOf(DocumentTab? chip) => Workspace.Tabs.FirstOrDefault(t => ReferenceEquals(t.Chip, chip));

    private SheetsTab CreateTab(string path, WorkbookSession session)
    {
        var tab = new SheetsTab(path, session, (p, isCsv, csv, token) => Flow.Opener(p, isCsv, csv, token), _shaper ??= new TextShaper(FontCatalog.CreateShipped()), RunLater);
        tab.View.Cells.FirstCellsDrawn += () =>
        {
            ReleaseBandInTwoFrames();
            FirstCellsDrawn?.Invoke();
        };
        tab.View.Cells.FirstFrameDrawn += () =>
        {
            // The rest of the file was waiting for this picture.
            tab.Session.ReleaseRead();

            // An empty sheet has no cells to wait for.
            if (tab.View.Cells.Scene?.Sheet is { IsComplete: true, UsedRows: 0 })
            {
                ReleaseBandInTwoFrames();
            }
        };
        tab.View.FormulaBar = new FormulaBar(tab, place => GoToTyped(tab, place), () => LeaveBar(tab), (run, after) => RunLater(run, after));
        AttachCells(tab);
        AttachEntries(tab);
        AttachClipboard(tab);
        AttachStatus(tab);
        AttachCalculation(tab);
        AttachFixBar(tab);
        AttachNotes(tab);
        AttachSheetTabs(tab);
        if (_options.IsMeasuring)
        {
            // The bar with the notes is made later and gets the same; the one of a text file speaks only of what was chosen in it.
            tab.View.Cells.Announcer.Release();
        }

        tab.ReadFailed += error =>
        {
            FileFailed?.Invoke(error);
            ShowCard(done => OpenErrorCard.CreateForRest(ShownName(path), error, done));
        };
        tab.ReopenFailed += error => ShowCard(done => OpenErrorCard.Create(ShownName(path), error, done));
        tab.Changed += () =>
        {
            if (ReferenceEquals(Workspace.Active, tab))
            {
                PlaceNavigator();
                RefreshCommandStates();
            }
        };
        return tab;
    }

    private void OnTabsChanged(NotifyCollectionChangedEventArgs e)
    {
        switch (e.Action)
        {
            case NotifyCollectionChangedAction.Add:
                var added = (SheetsTab)e.NewItems![0]!;
                _recent.Touch(added.Path);
                Tabs.Items.Insert(Math.Min(e.NewStartingIndex, Tabs.Items.Count), added.Chip);
                HideStart();
                break;
            case NotifyCollectionChangedAction.Remove:
                var closed = (SheetsTab)e.OldItems![0]!;
                Tabs.Items.Remove(closed.Chip);
                Clips?.Forget(closed);
                break;
            case NotifyCollectionChangedAction.Move:
                Tabs.Items.Move(e.OldStartingIndex, e.NewStartingIndex);
                break;
        }
    }

    // A file that is closed while Start shows leaves Start where it is; the last one closed gives way to it.
    private void ShowActiveTab()
    {
        DocumentPane.Content = Workspace.Active?.View;

        // Not the name box, which comes first.
        DocumentPane.FocusTarget = Workspace.Active?.View.Cells;
        if (Workspace.Active is null)
        {
            ShowStart();
        }
        else if (!IsStartShown)
        {
            ShowCurrentChip();
            FocusDocument(evenFromAnotherPart: true);
        }

        PlaceNavigator();
        Status.Message = Workspace.Active?.EntriesIfMade?.Reason;
        ShowCounts(null);
        ShowWorking();
        ShowZoom();
        ShowCalculation();
        ShowFigures();
        UpdateTitle();
        RefreshCommandStates();
    }

    private void ShowCurrentChip()
    {
        _isSettingChip = true;
        Tabs.Selected = Workspace.Active?.Chip;
        _isSettingChip = false;
    }

    private void UpdateTitle() =>
        Title = !IsStartShown && Workspace.Active is { } tab ? $"{ShownName(tab.Path)} - {SheetsStrings.WindowTitle}" : SheetsStrings.WindowTitle;

    /// <summary>
    /// The page takes the keyboard once it is on screen, without a ring: nobody moved there with a key. A text box keeps it, and without <paramref name="evenFromAnotherPart"/> every control that is still there.
    /// </summary>
    private void FocusDocument(bool evenFromAnotherPart) => Dispatcher.Post(
        () =>
        {
            var focused = FocusedElement() as Control;
            var isKept = focused is { IsEffectivelyVisible: true } && (!evenFromAnotherPart || focused is TextBox);
            if (!IsStartShown && Workspace.Active is not null && !Host.IsOpen && !isKept)
            {
                _paneFocus.Follow(DocumentPane);
                DocumentPane.FocusFirst(NavigationMethod.Unspecified);
            }
        },
        DispatcherPriority.Background);

    /// <summary>What Cmd+W does on a Mac: it closes the document, and a window without documents.</summary>
    private void CloseTabOrWindow()
    {
        if (Tabs.Items.Count == 0)
        {
            Close();
        }
        else
        {
            RunCommand(SheetsCommandIds.CloseTab);
        }
    }

    // The document of the chip that has the keyboard, else the one on screen.
    private void CloseTab()
    {
        if ((FocusedElement() is DocumentTabItem chip ? TabOf(chip.Model) : Workspace.Active) is { } tab)
        {
            CloseTab(tab);
        }
    }

    // Without an entry it is gone at once.
    private void CloseTab(SheetsTab tab)
    {
        if (tab.EntriesIfMade?.HasAny != true)
        {
            Workspace.Close(tab);
            return;
        }

        _ = GuardAsync(async () =>
        {
            if (await EndEntriesAsync(tab))
            {
                Workspace.Close(tab);
            }
        });
    }

    // ---- files that did not open ----

    // A card that opened over Start, or while the page was on its way, gives the keyboard back to nobody. The next card in the queue opens before this is run.
    private void AttachCardFocus() => Host.PropertyChanged += (_, e) =>
    {
        if (e.Property == DialogHost.ActiveDialogProperty && e.NewValue is null)
        {
            FocusStart();
            FocusDocument(evenFromAnotherPart: false);
        }
    };

    private void ReportFailures(IReadOnlyList<OpenFailure> failures)
    {
        foreach (var failure in failures)
        {
            FileFailed?.Invoke(failure.Error);
            if (failure.Error == OpenError.NotFound)
            {
                _recent.Remove(failure.Path);
            }
        }

        if (failures.Count > 1)
        {
            ShowCard(done => OpenFailuresCard.Create([.. failures.Select(f => ShownName(f.Path))], done));
        }
        else if (failures.Count == 1)
        {
            ShowCard(done => OpenErrorCard.Create(ShownName(failures[0].Path), failures[0].Error, done));
        }
    }

    private void ShowCard(Func<Action, Dialog> create)
    {
        // Nobody is there to answer one in a measurement.
        if (!IsClosing && !_options.IsMeasuring)
        {
            _ = Dialogs.ShowAsync<bool>(done => create(() => done(true)));
        }
    }

    /// <summary>The name of a file as a card and the title show it: cut, because a path can come from anywhere.</summary>
    private static string ShownName(string path)
    {
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return HandoverQueue.Shorten(string.IsNullOrEmpty(name) ? path : name);
    }

    string IHandoverTarget.ShownName(string path) => ShownName(path);

    void IHandoverTarget.ForgetMissing(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            _recent.Remove(path);
        }
    }

    void IHandoverTarget.ReportMissing(IReadOnlyList<string> names) => ReportFailures([.. names.Select(n => new OpenFailure(n, OpenError.NotFound))]);
}
