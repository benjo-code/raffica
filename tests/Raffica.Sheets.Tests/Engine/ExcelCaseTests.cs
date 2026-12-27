using System.Security.Cryptography;
using Raffica.Sheets.Engine.Values;
using Xunit;

namespace Raffica.Sheets.Tests.Engine;

/// <summary>Upper and lower case of every character below U+10000 are those Excel gave (probed 2026-12-27): their hash, as .NET's tables may change.</summary>
public sealed class ExcelCaseTests
{
    // The characters Excel was asked for: all but surrogates, the apostrophe and the second set of control characters.
    private static IEnumerable<char> Asked() =>
        Enumerable.Range(0x20, 0xFFFD - 0x20 + 1).Where(c => c is (< 0xD800 or > 0xDFFF) and not 0x27 and (< 0x7F or > 0x9F)).Select(c => (char)c);

    private static string HashOf(Func<string, string> map) =>
        Convert.ToHexString(SHA256.HashData(Asked().SelectMany(c => BitConverter.GetBytes(map(c.ToString())[0])).ToArray()));

    [Fact]
    public void UpperIsExcels() => Assert.Equal("8B13FD88E1BF088D2395259EA8B97B4995A771E5F02565F5628264EFAF63897D", HashOf(ExcelCase.Upper));

    [Fact]
    public void LowerIsExcels() => Assert.Equal("1616E7F142870B2853442C4A369299C3449456BDFF3333100C2DD16AFE041BB2", HashOf(ExcelCase.Lower));
}
