using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Raffica.Shell.Controls;

namespace Raffica.Hosting.Tests.Printing;

/// <summary>A window with a dialog host to show a card in, and the helpers to look into it.</summary>
internal sealed class PrintCardHost : IDisposable
{
    public PrintCardHost()
    {
        Host = new DialogHost { Content = new Border() };
        Window = new Window { Content = new DockPanel { Children = { Host } }, Width = 800, Height = 600 };
        Window.Show();
        Pump();
    }

    public Window Window { get; }

    public DialogHost Host { get; }

    public static void Pump()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
        }
    }

    /// <summary>Runs the dispatcher until <paramref name="condition"/> holds, for at most ten seconds.</summary>
    public static async Task UntilAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("The condition did not become true in time.");
            }

            Pump();
            await Task.Delay(10);
        }
    }

    public static T Find<T>(Control root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().Single(c => c.Name == name);

    public void Dispose() => Window.Close();
}
