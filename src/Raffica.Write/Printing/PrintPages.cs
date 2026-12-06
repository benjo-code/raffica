using Raffica.Write.Layout;

namespace Raffica.Write.Printing;

/// <summary>
/// What a print or a PDF export draws: the immutable pages of a complete pages layout with the fields settled and the markup off (<see cref="PrintSnapshot.TakeAsync"/>). Nothing of it belongs to the model, so it may be
/// drawn on any thread without the editing lease; overlays (spelling marks, comment fill, section chips, the selection) are not in it.
/// </summary>
/// <param name="Pages">Every page of the document, in order.</param>
/// <param name="CurrentPage">The page (from 0) of the caret's top-level body block, 0 without a caret in the body.</param>
/// <param name="DocumentName">The tab's title (the file name or the untitled name), never document text: the job title and the suggested file name come from it.</param>
/// <param name="ImageBytes">Reads a picture of the package by its id (the tab's image reader: thread-safe, throws once the tab is closed).</param>
internal sealed record PrintPages(IReadOnlyList<LaidOutPage> Pages, int CurrentPage, string DocumentName, Func<string, ReadOnlyMemory<byte>> ImageBytes);
