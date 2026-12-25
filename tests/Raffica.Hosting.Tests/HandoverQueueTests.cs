using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Raffica.Shell.Controls;
using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>What a window does with the files of a later launch: they wait behind a card or a close question, open when it is gone, and are kept for the next window when this one goes away.</summary>
public sealed class HandoverQueueTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("raffica-handover-queue-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // The system cleans the temp folder.
        }
    }

    private class FakeTarget(DialogHost host) : IHandoverTarget
    {
        public bool AsksToClose { get; set; }

        public bool IsBusy => host.IsOpen || AsksToClose;

        public bool IsClosing { get; set; }

        public int Fronts { get; private set; }

        public List<IReadOnlyList<string>> Opened { get; } = [];

        public List<IReadOnlyList<string>> Missing { get; } = [];

        public void BringToFront() => Fronts++;

        public Task OpenAsync(IReadOnlyList<string> paths)
        {
            Opened.Add(paths);
            return Task.CompletedTask;
        }

        // As the apps do: the card of a missing file opens at once, before the good files next to it.
        public void ReportMissing(IReadOnlyList<string> names)
        {
            Missing.Add(names);
            if (!host.IsOpen)
            {
                host.Show(Card());
            }
        }
    }

    private sealed class CuttingTarget(DialogHost host) : FakeTarget(host), IHandoverTarget
    {
        public int HostChanges { get; private set; }

        string IHandoverTarget.ShownName(string path) => path[..5];

        public List<string> Forgotten { get; } = [];

        void IHandoverTarget.ForgetMissing(IReadOnlyList<string> paths)
        {
            Assert.Empty(Missing);
            Forgotten.AddRange(paths);
        }

        void IHandoverTarget.HostChanged() => HostChanges++;
    }

    private static DialogHost NewHost() => new() { Content = new Border() };

    private static Dialog Card() => new() { Title = "Card" };

    private string NewFile(string name)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, "x");
        return path;
    }

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    // As the pipe calls it: on a pool thread.
    private static async Task ReceiveAsync(HandoverQueue queue, params string[] paths)
    {
        await Task.Run(() => queue.Receive(paths), TestContext.Current.CancellationToken);
        Pump();
    }

    [AvaloniaFact]
    public async Task FilesThatArriveBehindACardOpenWhenItCloses()
    {
        var host = NewHost();
        var target = new FakeTarget(host);
        var queue = new HandoverQueue(target, host);
        var (first, second) = (NewFile("a.txt"), NewFile("b.txt"));
        host.Show(Card());

        await ReceiveAsync(queue, first);
        await ReceiveAsync(queue, second);

        Assert.Empty(target.Opened);
        Assert.Equal([first, second], queue.Pending);
        Assert.Equal(2, target.Fronts);

        host.Close();
        Pump();

        Assert.Equal([first, second], Assert.Single(target.Opened));
        Assert.Empty(queue.Pending);
    }

    [AvaloniaFact]
    public async Task FilesThatArriveDuringTheCloseQuestionsOpenWithTheDrainAfterThem()
    {
        var host = NewHost();
        var target = new FakeTarget(host) { AsksToClose = true };
        var queue = new HandoverQueue(target, host);
        var path = NewFile("a.txt");

        await ReceiveAsync(queue, path);
        queue.Drain();
        Assert.Empty(target.Opened);
        Assert.Equal([path], queue.Pending);

        target.AsksToClose = false;
        queue.Drain();
        Assert.Equal([path], Assert.Single(target.Opened));
    }

    [AvaloniaFact]
    public async Task AMissingFileIsReportedAndTheOthersOpen()
    {
        var host = NewHost();
        var target = new FakeTarget(host);
        var queue = new HandoverQueue(target, host);
        var path = NewFile("a.txt");
        var missing = Path.Combine(_folder, "missing.txt");

        await ReceiveAsync(queue, missing, path, _folder);

        // The card about the missing file is open and does not hold back the good file of the same hand-over.
        Assert.Equal([missing, _folder], Assert.Single(target.Missing));
        Assert.True(host.IsOpen);
        Assert.Equal([path], Assert.Single(target.Opened));
        Assert.Equal(1, target.Fronts);
    }

    [AvaloniaFact]
    public async Task ManyMissingFilesAreReportedAsThreeAndALongNameIsCut()
    {
        var host = NewHost();
        var target = new FakeTarget(host);
        var queue = new HandoverQueue(target, host);

        // The 120th character is the first half of a pair: the pair goes as a whole.
        var split = new string('x', HandoverQueue.MaxShownNameLength - 1) + "\uD83D\uDE00 and more";
        await ReceiveAsync(queue, [split, .. Enumerable.Range(0, 64).Select(i => $"nope-{i}")]);

        Assert.Equal([new string('x', HandoverQueue.MaxShownNameLength - 1), "nope-0", "nope-1"], Assert.Single(target.Missing));
        Assert.Empty(target.Opened);
        Assert.Equal(1, target.Fronts);
    }

    [AvaloniaFact]
    public async Task ATargetCanCutTheNamesItselfAndHearsOfTheCardsOnceFilesHaveWaited()
    {
        var host = NewHost();
        var target = new CuttingTarget(host);
        var queue = new HandoverQueue(target, host);

        await ReceiveAsync(queue, "missing.txt");
        Assert.Equal(["missi"], Assert.Single(target.Missing));
        Assert.Equal(["missing.txt"], target.Forgotten);
        Assert.Equal(0, target.HostChanges);

        // The card of the missing file is open: the next file waits, and from now on every card that opens or closes is told.
        await ReceiveAsync(queue, NewFile("a.txt"));
        Assert.Equal(1, target.HostChanges);
        host.Close();
        Pump();
        Assert.Equal(2, target.HostChanges);
        host.Show(Card());
        Assert.Equal(3, target.HostChanges);
    }

    [AvaloniaFact]
    public async Task AClosingWindowKeepsWhatItNeverOpened()
    {
        var host = NewHost();
        var target = new FakeTarget(host);
        var queue = new HandoverQueue(target, host);
        var (waiting, late, crossing) = (NewFile("waiting.txt"), NewFile("late.txt"), NewFile("crossing.txt"));
        host.Show(Card());
        await ReceiveAsync(queue, waiting);

        // Checked before the close was confirmed, delivered after it. Received on this thread: with an await in between, the posted answer could run before the flag is set.
        queue.Receive([crossing]);
        target.IsClosing = true;
        Pump();
        await ReceiveAsync(queue, late);
        host.Close();
        Pump();

        Assert.Empty(target.Opened);
        Assert.Equal(1, target.Fronts);
        Assert.Equal([waiting, crossing, late], queue.TakeUndelivered());
        Assert.Empty(queue.TakeUndelivered());
        Assert.Empty(queue.Pending);
    }
}
