using System.Diagnostics;
using System.Reflection;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Headless.XUnit;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Raffica.Core.Hosting;
using Raffica.Hosting;
using Xunit;

namespace Raffica.Hosting.Tests;

/// <summary>The way of files into a macOS app: the block that wires it runs on macOS only, so it is proven here with a lifetime of its own.</summary>
public sealed class HostedInputTests
{
    private static readonly TimeSpan NoAnswer = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan Answer = TimeSpan.FromSeconds(5);

    /// <summary>The system's activation events (Avalonia lets no other assembly implement the interface, so it is a proxy).</summary>
    public class LifetimeProxy : DispatchProxy
    {
        private EventHandler<ActivatedEventArgs>? _activated;

        public void OpenFile(string path)
        {
            var file = Create<IStorageFile, FileProxy>();
            ((FileProxy)(object)file).Path = new Uri(path);
            _activated?.Invoke(this, new FileActivatedEventArgs([file]));
        }

        public void Reopen() => _activated?.Invoke(this, new ActivatedEventArgs(ActivationKind.Reopen));

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod?.Name)
            {
                case "add_Activated":
                    _activated += (EventHandler<ActivatedEventArgs>?)args![0];
                    return null;
                case "remove_Activated":
                    _activated -= (EventHandler<ActivatedEventArgs>?)args![0];
                    return null;
                default:
                    throw new NotSupportedException(targetMethod?.Name);
            }
        }
    }

    /// <summary>A file of the system: its path and nothing else.</summary>
    public class FileProxy : DispatchProxy
    {
        public Uri? Path { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
            targetMethod?.Name == "get_Path" ? Path : throw new NotSupportedException(targetMethod?.Name);
    }

    private sealed class HostedWindow : IHostedWindow
    {
        public List<string> Files { get; } = [];

        public int Fronts { get; private set; }

        public bool IsClosing => false;

        public bool QuitRequested => false;

        public event EventHandler? Closed;

        public void Handover(IReadOnlyList<string> paths) => Files.AddRange(paths);

        public void BringToFront() => Fronts++;

        public IReadOnlyList<string> TakeUndelivered() => [];

        public void Close() => Closed?.Invoke(this, EventArgs.Empty);
    }

    private sealed class Rig : IDisposable
    {
        public Rig()
        {
            Host = new WindowHost(_ => throw new InvalidOperationException("no window is made here"), () => { }, Dispatcher.UIThread);
            Host.Adopt(Hosted);
        }

        public Window First { get; } = new();

        public HostedWindow Hosted { get; } = new();

        public WindowHost Host { get; }

        public IActivatableLifetime Lifetime { get; } = DispatchProxy.Create<IActivatableLifetime, LifetimeProxy>();

        public LifetimeProxy System => (LifetimeProxy)(object)Lifetime;

        public void Dispose() => First.Close();
    }

    private static string PathOf(string name) => Path.Combine(Path.GetTempPath(), name);

    // A name of its own per test: never the name of a product, so a running app or another test cannot interfere.
    private static string UniqueName() => "raffica-test-" + Guid.NewGuid().ToString("N");

    private static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static async Task WaitAsync(Func<bool> done)
    {
        var watch = Stopwatch.StartNew();
        while (!done())
        {
            Assert.True(watch.Elapsed < Answer, "nothing arrived");
            Pump();
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }
    }

    [AvaloniaFact]
    public void FilesOfTheSystemWaitForTheFirstWindowToOpen()
    {
        using var rig = new Rig();
        HostedInput.Start(rig.First, rig.Host, rig.Lifetime, instance: null);

        rig.System.OpenFile(PathOf("early.csv"));
        Pump();
        Assert.Empty(rig.Hosted.Files);

        rig.First.Show();
        Pump();
        Assert.Equal([PathOf("early.csv")], rig.Hosted.Files);

        rig.System.OpenFile(PathOf("late.csv"));
        Pump();
        Assert.Equal([PathOf("early.csv"), PathOf("late.csv")], rig.Hosted.Files);
    }

    [AvaloniaFact]
    public async Task ALaterLaunchIsHeardFromTheFirstOpenedOn()
    {
        using var rig = new Rig();
        var name = UniqueName();
        using var instance = SingleInstance.TryBecomePrimary(name);
        Assert.NotNull(instance);
        HostedInput.Start(rig.First, rig.Host, activatable: null, instance);

        Assert.False(SingleInstance.TrySend(name, ["early.csv"], NoAnswer));

        rig.First.Show();
        Assert.True(await Task.Run(() => SingleInstance.TrySend(name, ["late.csv"], Answer), TestContext.Current.CancellationToken));
        await WaitAsync(() => rig.Hosted.Files.Count > 0);
        Assert.Equal(["late.csv"], rig.Hosted.Files);
    }

    [AvaloniaFact]
    public void AWindowThatOpensAgainStartsNothingASecondTime()
    {
        using var rig = new Rig();
        using var instance = SingleInstance.TryBecomePrimary(UniqueName());
        var opened = 0;
        rig.First.Opened += (_, _) => opened++;
        HostedInput.Start(rig.First, rig.Host, rig.Lifetime, instance);

        // A second attach of the bridge would throw out of Opened.
        rig.First.Show();
        rig.First.Hide();
        rig.First.Show();
        Assert.Equal(2, opened);

        rig.System.OpenFile(PathOf("once.csv"));
        Pump();
        Assert.Single(rig.Hosted.Files);
    }

    [AvaloniaFact]
    public void AListenerThatFailsDoesNotStopTheFilesOfTheSystem()
    {
        using var rig = new Rig();
        var instance = SingleInstance.TryBecomePrimary(UniqueName());
        Assert.NotNull(instance);
        instance.Dispose();
        Assert.Throws<ObjectDisposedException>(() => instance.StartListening(_ => { }));
        HostedInput.Start(rig.First, rig.Host, rig.Lifetime, instance);
        rig.System.OpenFile(PathOf("a.csv"));

        rig.First.Show();
        Pump();

        Assert.Equal([PathOf("a.csv")], rig.Hosted.Files);
    }

    [AvaloniaFact]
    public void TheDockBringsTheWindowForward()
    {
        using var rig = new Rig();
        HostedInput.Start(rig.First, rig.Host, rig.Lifetime, instance: null);

        rig.System.Reopen();
        Pump();

        Assert.Equal(1, rig.Hosted.Fronts);
    }

    [AvaloniaFact]
    public void WithoutALifetimeAndWithoutAnInstanceTheWindowJustOpens()
    {
        using var rig = new Rig();
        HostedInput.Start(rig.First, rig.Host, activatable: null, instance: null);

        rig.First.Show();
        Pump();

        Assert.Empty(rig.Hosted.Files);
        Assert.Equal(0, rig.Hosted.Fronts);
    }
}
