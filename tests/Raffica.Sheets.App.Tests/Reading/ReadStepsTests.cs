using Raffica.Sheets.Reading;
using Xunit;

namespace Raffica.SheetsApp.Tests.Reading;

public sealed class ReadStepsTests
{
    [Fact]
    public void ASheetIsReadInFiveSteps()
    {
        var steps = new List<int>();
        for (var loaded = 0; loaded != int.MaxValue; steps.Add(loaded))
        {
            loaded = ReadSteps.Next(loaded);
        }

        Assert.Equal([200, 2_000, 20_000, 200_000, int.MaxValue], steps);
    }

    [Theory]
    [InlineData(1, 200)]
    [InlineData(199, 200)]
    [InlineData(201, 2_000)]
    [InlineData(1_048_576, int.MaxValue)]
    public void EveryStepGoesOnFromWhereTheRowsEnd(int loaded, int next) => Assert.Equal(next, ReadSteps.Next(loaded));
}
