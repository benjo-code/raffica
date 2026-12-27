using System.Globalization;

namespace Raffica.Sheets.Engine.Calculation;

/// <summary>What the results of formulas depend on besides the workbook: the culture that reads and writes numbers in texts, and the time.</summary>
public sealed record CalcOptions(CultureInfo Culture, Func<DateTime> Now);
