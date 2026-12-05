using Raffica.Hosting.Printing.Cups;
using Raffica.TestSupport;
using Xunit;

namespace Raffica.Hosting.Tests.Printing;

/// <summary>Streams a small PDF to a real CUPS queue; runs only where <c>RAFFICA_TEST_CUPS_PRINTER</c> names one (Linux and macOS).</summary>
public sealed class CupsLiveTests
{
    private const string PrinterVariable = "RAFFICA_TEST_CUPS_PRINTER";

    [Fact]
    public async Task StreamsAPdfToARealQueue()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() || OperatingSystem.IsMacOS(), "CUPS needs Linux or macOS.");
        var printer = Environment.GetEnvironmentVariable(PrinterVariable);
        Assert.SkipWhen(string.IsNullOrEmpty(printer), $"{PrinterVariable} names no queue.");

        await using var stream = File.OpenRead(TestData.Pdf("print-mixed.pdf"));
        var job = await CupsSubmission.SubmitAsync(printer!, "print-mixed.pdf", [], stream, TestContext.Current.CancellationToken);

        Assert.True(job > 0);
    }
}
