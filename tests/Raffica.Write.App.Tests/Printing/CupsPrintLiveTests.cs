using Raffica.Core.Pdf;
using Raffica.Core.Printing;
using Raffica.Write.Printing;
using Xunit;

namespace Raffica.WriteApp.Tests.Printing;

/// <summary>
/// Prints a page of the thesis to a real CUPS queue; runs only where <c>RAFFICA_TEST_CUPS_PRINTER</c> names one (Linux and macOS). When
/// <c>RAFFICA_TEST_CUPS_OUTPUT</c> names the folder a <c>cups-pdf</c> queue writes to, the printed file is found there and read back.
/// </summary>
public sealed class CupsPrintLiveTests : IClassFixture<PrintedThesis>
{
    private const string PrinterVariable = "RAFFICA_TEST_CUPS_PRINTER";
    private const string OutputVariable = "RAFFICA_TEST_CUPS_OUTPUT";

    private readonly PrintedThesis _thesis;

    public CupsPrintLiveTests(PrintedThesis thesis) => _thesis = thesis;

    private static string Letters(string text) => new([.. text.Where(char.IsLetterOrDigit)]);

    [Fact]
    public async Task AWritePrintReachesTheQueueWithText()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "CUPS needs Linux or macOS.");
        var printer = Environment.GetEnvironmentVariable(PrinterVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(printer), $"{PrinterVariable} names no queue.");
        var output = Environment.GetEnvironmentVariable(OutputVariable);
        var started = DateTime.UtcNow.AddSeconds(-2);

        using var ticket = new PrintTicket(new PrintSettings { Printer = printer!, Pages = PrintPageChoice.Range, Range = "3" });
        await CupsPagePrinter.PrintAsync(ticket, _thesis.Print, new Progress<PrintProgress>(), TestContext.Current.CancellationToken);

        if (string.IsNullOrEmpty(output))
        {
            return;
        }

        var deadline = DateTime.UtcNow.AddSeconds(30);
        string? printed = null;
        while (printed is null && DateTime.UtcNow < deadline)
        {
            await Task.Delay(500, TestContext.Current.CancellationToken);
            printed = Directory.Exists(output)
                ? Directory.EnumerateFiles(output, "*.pdf").Where(file => File.GetLastWriteTimeUtc(file) >= started).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault()
                : null;
        }

        Assert.True(printed is not null, "cups-pdf wrote no new PDF within 30 seconds.");
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        await using var document = await new PdfEngine().OpenAsync(printed!, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal(1, document.PageCount);
        var text = await document.GetTextAsync(0, TestContext.Current.CancellationToken);
        Assert.Equal(Letters(_thesis.Pages[2].Text), Letters(text));
    }
}
