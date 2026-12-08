using Avalonia.Headless.XUnit;
using Raffica.Write.Documents;
using Raffica.Write.Layout;
using Raffica.Write.Viewing;
using Raffica.WriteApp.Tests.Documents;
using SkiaSharp;
using Xunit;

namespace Raffica.WriteApp.Tests.Viewing;

/// <summary>The net around a page draw on the render thread (Task 7 of milestone 4.8): a page that cannot be drawn is the marked box, the failure is reported once per layout, and the next frame draws again.</summary>
public sealed class PageDrawGuardTests
{
    private const string Secret = "ZXQSECRETPARAGRAPHTEXT";

    private static async Task<(WriteTab Tab, LaidOutPage Page)> PageAsync(WindowFixture fixture)
    {
        var window = fixture.Show();
        var (tab, _) = await SaveHarness.OpenCopyAsync(fixture, window);
        Assert.True(tab.Layout.TryGetPage(0, out var page));
        return (tab, page!);
    }

    private static SKBitmap Frame(PageDrawGuard guard, LaidOutPage page, ImageCache images, object key)
    {
        var bitmap = new SKBitmap((int)Math.Ceiling(page.Width), (int)Math.Ceiling(page.Height));
        using var canvas = new SKCanvas(bitmap);
        canvas.Clear(SKColors.White);
        guard.Draw(canvas, page, 1f, images, key);
        return bitmap;
    }

    private static bool SameBytes(SKBitmap a, SKBitmap b) => a.GetPixelSpan().SequenceEqual(b.GetPixelSpan());

    [AvaloniaFact]
    public async Task AThrowingPageDrawsAMarkedBoxAndTheNextFrameStillDraws()
    {
        using var fixture = new WindowFixture();
        var (tab, page) = await PageAsync(fixture);
        var reported = new List<Exception>();
        var guard = new PageDrawGuard(reported.Add);
        var layout = tab.Layout;
        var fail = true;
        guard.Drawer = (canvas, p, scale, images) =>
        {
            if (fail)
            {
                // What the renderer might throw on a damaged page: no text of the document in the message.
                throw new InvalidOperationException("the renderer failed");
            }

            PageRenderer.Draw(canvas, p, scale, images);
        };

        using var good = Frame(new PageDrawGuard(null), page, tab.Pictures, layout);
        using var failed = Frame(guard, page, tab.Pictures, layout);

        // The marked box: the grey box with its diagonals, so the middle of the page is no longer paper white, and the page differs from the real draw.
        var middle = failed.GetPixel(failed.Width / 2, failed.Height / 2);
        Assert.True(middle.Red < 0xF0, "the diagonal of the box passes through the middle of the page");
        Assert.False(SameBytes(failed, good));
        Assert.Equal(1, guard.Failures);

        // The next frame, with the cause gone, draws the real page again.
        fail = false;
        using var next = Frame(guard, page, tab.Pictures, layout);
        Assert.True(SameBytes(next, good));
        Assert.Equal(1, guard.Failures);
        Assert.Single(reported);
    }

    [AvaloniaFact]
    public async Task AFailureIsReportedOncePerLayoutAndNotPerFrame()
    {
        using var fixture = new WindowFixture();
        var (tab, page) = await PageAsync(fixture);
        var reported = new List<Exception>();
        var guard = new PageDrawGuard(reported.Add) { Drawer = (_, _, _, _) => throw new InvalidOperationException("boom") };
        var first = new object();
        var second = new object();

        for (var i = 0; i < 5; i++)
        {
            using var frame = Frame(guard, page, tab.Pictures, first);
        }

        Assert.Equal(5, guard.Failures);
        Assert.Equal(1, guard.Reports);
        Assert.Single(reported);

        using (var other = Frame(guard, page, tab.Pictures, second))
        {
        }

        Assert.Equal(2, guard.Reports);
        Assert.Equal(2, reported.Count);
        Assert.All(reported, ex => Assert.DoesNotContain(Secret, ex.Message, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task ALackOfMemoryIsNotHandledAndASinkThatThrowsIsSwallowed()
    {
        using var fixture = new WindowFixture();
        var (tab, page) = await PageAsync(fixture);
        var oom = new PageDrawGuard(null) { Drawer = (_, _, _, _) => { GC.KeepAlive(new byte[int.MaxValue]); } };
        Assert.Throws<OutOfMemoryException>(() => Frame(oom, page, tab.Pictures, new object()));

        var failing = new PageDrawGuard(_ => throw new InvalidOperationException("the sink failed")) { Drawer = (_, _, _, _) => throw new InvalidOperationException("boom") };
        using var frame = Frame(failing, page, tab.Pictures, new object());
        Assert.Equal(1, failing.Failures);
    }

    [AvaloniaFact]
    public async Task AViewReportsThroughItsSinkWhenTheDrawerFails()
    {
        using var fixture = new WindowFixture();
        var (tab, page) = await PageAsync(fixture);
        var reported = new List<Exception>();
        var view = new PageView(tab);
        view.RenderFailureSink = reported.Add;
        view.DrawGuard.Drawer = (_, _, _, _) => throw new InvalidOperationException("boom");

        using var frame = Frame(view.DrawGuard, page, tab.Pictures, tab.Layout);
        using var again = Frame(view.DrawGuard, page, tab.Pictures, tab.Layout);

        Assert.Single(reported);
        Assert.Equal(2, view.DrawGuard.Failures);
    }
}
