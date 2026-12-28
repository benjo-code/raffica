namespace Raffica.Sheets.Engine.Functions;

/// <summary>How the text and date functions read a number that stands for a whole one.</summary>
internal static class WholeNumber
{
    /// <summary>Excel takes a number that is this little below a whole one for it: LEFT("abc",2.9999999) has three characters.</summary>
    private const double Below = 1.0 / (1 << 22);

    public static double Of(double number) => Math.Floor(number + Below);
}
