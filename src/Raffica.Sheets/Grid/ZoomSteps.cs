namespace Raffica.Sheets.Grid;

/// <summary>The zoom of a sheet in percent and the steps that the wheel and the zoom commands take.</summary>
internal static class ZoomSteps
{
    public const int Least = 10;
    public const int Most = 400;

    private static readonly int[] s_steps = [Least, 25, 50, 75, 90, 100, 125, 150, 200, 300, Most];

    /// <summary>The first step above a zoom, the largest one when there is none.</summary>
    public static int Next(int percent)
    {
        foreach (var step in s_steps)
        {
            if (step > percent)
            {
                return step;
            }
        }

        return Most;
    }

    /// <summary>The last step below a zoom, the smallest one when there is none.</summary>
    public static int Previous(int percent)
    {
        for (var i = s_steps.Length - 1; i >= 0; i--)
        {
            if (s_steps[i] < percent)
            {
                return s_steps[i];
            }
        }

        return Least;
    }
}
