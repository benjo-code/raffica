namespace Raffica.Write.Editing;

/// <summary>What the last <see cref="TextEditor.ResolveRevisions"/> did: how many of the selected revisions it resolved and how many it left as they were (not supported, or refused by a rule of the editor).</summary>
/// <param name="Changed">The revisions resolved, each half of a move and each mark counted.</param>
/// <param name="Left">The selected revisions that stay.</param>
public sealed record RevisionOutcome(int Changed, int Left);
