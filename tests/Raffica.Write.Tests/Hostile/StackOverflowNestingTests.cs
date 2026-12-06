using Raffica.Write.Docx;
using Xunit;
using static Raffica.Write.Tests.Hostile.XmlLimitTests;

namespace Raffica.Write.Tests.Hostile;

/// <summary>
/// Files nested far beyond the XML depth limit. On a regression (a reader without the depth limit) a recursive walker of the model overflows the stack and ends the whole test process, which nothing can catch:
/// these tests have a class of their own so that a crashed run is attributable to this one (run it with <c>--filter-class "*StackOverflowNestingTests"</c>).
/// </summary>
public sealed class StackOverflowNestingTests
{
    [Fact]
    public void TwoThousandNestedTablesAreRefusedNotAStackOverflow() => Refused(Package(Tables(2000)), DocxLimitKind.Depth);

    [Fact]
    public void TwoThousandNestedContentControlsAreRefused() => Refused(Package(Controls(2000)), DocxLimitKind.Depth);

    [Fact]
    public void HundredThousandNestedRawElementsAreRefused()
    {
        var package = Package(Nested("<x:e>", "</x:e>", 100_000, string.Empty) + Leaf);
        Refused(package, DocxLimitKind.Depth);
        var prefix = Assert.Throws<DocxLimitException>(() => DocxFile.OpenPrefix(package, 4).Dispose());
        Assert.Equal(DocxLimitKind.Depth, prefix.Kind);
    }

    [Fact]
    public void ARefusalNamesNoDocumentText()
    {
        var ex = Refused(Package(Controls(2000).Replace("leaf", "secret-words", StringComparison.Ordinal)), DocxLimitKind.Depth);
        Assert.DoesNotContain("secret", ex.Message, StringComparison.Ordinal);
    }
}
