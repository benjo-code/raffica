using Raffica.Sheets.Model;

namespace Raffica.Sheets.Reading;

/// <summary>For tests: what they put in place of the clocks of a <see cref="WorkbookSession"/>, and where they can hold its worker behind an edit.</summary>
internal sealed record SessionSeams
{
    /// <summary>Called by the worker after it published something, <see cref="WorkbookSession.Changed"/> included. The token ends when something else is to be done.</summary>
    public Action<CancellationToken>? AfterPublish { get; init; }

    /// <summary>Called on the thread that has just given the worker something to do, with what becomes of it, before that thread goes on.</summary>
    public Action<Task>? AfterAsked { get; init; }

    /// <summary>The milliseconds by which the worker shares its time.</summary>
    public Func<double>? Clock { get; init; }

    /// <summary>What NOW gives.</summary>
    public Func<DateTime>? Now { get; init; }

    /// <summary>Called by the worker while it makes a scene of a sheet, or a new one of what is known of its cells, and can throw as that could.</summary>
    public Action<SheetId>? BeforeScene { get; init; }

    /// <summary>Called by the worker before it prepares the colour rules of a sheet, and can throw as that could.</summary>
    public Action<SheetId>? BeforeRules { get; init; }

    /// <summary>Called on the thread that writes a recovery copy, before it begins. The token ends with the copy.</summary>
    public Action<CancellationToken>? BeforeCopy { get; init; }
}
