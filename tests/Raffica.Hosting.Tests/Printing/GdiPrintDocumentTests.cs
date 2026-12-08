using System.Runtime.Versioning;
using Raffica.Core.Pdf;
using Raffica.Core.Printing;
using Raffica.Hosting.Printing.Windows;
using Xunit;

namespace Raffica.Hosting.Tests.Printing;

/// <summary>Prints for real on Windows into a file through "Microsoft Print to PDF"; skipped where that printer is absent.</summary>
[SupportedOSPlatform("windows")]
public sealed class GdiPrintDocumentTests : IDisposable
{
    private const string PdfPrinter = "Microsoft Print to PDF";

    private readonly string _work = Directory.CreateTempSubdirectory("raffica-gdidoc-").FullName;

    public void Dispose() => Directory.Delete(_work, recursive: true);

    [Fact]
    public async Task FinishWritesOnePagePerStartedPage()
    {
        var output = Path.Combine(_work, "printed.pdf");
        using (var ticket = Ticket(output))
        {
            using var document = GdiPrintDocument.Start(ticket.DeviceContext, "three pages", output);
            Assert.True(document.Area.WidthPixels > 0 && document.Area.HeightPixels > 0);
            Assert.True(document.Area.Points.Width > 0 && document.Area.Points.Height > 0);
            for (var i = 0; i < 3; i++)
            {
                document.StartPage();
                document.EndPage();
            }

            document.Finish();
        }

        await using var printed = await new PdfEngine().OpenAsync(output, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(3, printed.PageCount);
    }

    [Fact]
    public void DisposeWithoutFinishLeavesNoPrintedPdf()
    {
        var output = Path.Combine(_work, "aborted.pdf");
        using (var ticket = Ticket(output))
        {
            var document = GdiPrintDocument.Start(ticket.DeviceContext, "aborted", output);
            document.StartPage();
            document.EndPage();
            document.Dispose();
        }

        Assert.False(File.Exists(output));
    }

    private static WindowsPrintTicket Ticket(string output)
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Printing needs Windows.");
        try
        {
            return WindowsPrintService.CreateTicket(PdfPrinter, new PrintSettings(), output);
        }
        catch (PrintException)
        {
            Assert.Skip($"The printer \"{PdfPrinter}\" is not installed.");
            throw;
        }
    }
}
