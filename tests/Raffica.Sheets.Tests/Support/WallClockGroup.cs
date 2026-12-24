using Xunit;

namespace Raffica.Sheets.Tests.Support;

/// <summary>Tests that assert a time and must keep the bound run alone, not beside the other tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class WallClockGroup
{
    public const string Name = "wall clock";
}
