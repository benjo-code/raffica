namespace Raffica.Write.Model;

/// <summary>Answers what formatting a run (or a paragraph mark) has after every style layer, so an editor can toggle it correctly. Model only: the layout supplies the implementation.</summary>
public interface IEffectiveFormat
{
    /// <summary>The effective formatting of a run of <paramref name="paragraph"/> in <paramref name="story"/>.</summary>
    EffectiveRun ForRun(StoryRef story, Paragraph paragraph, Run run);

    /// <summary>
    /// What <see cref="ForRun"/> answers for the runs of one paragraph, with the paragraph read once: for a walk over all of them, whose cost then does not grow with their number times the paragraph's own properties.
    /// Valid while the paragraph and the styles are not changed.
    /// </summary>
    Func<Run, EffectiveRun> RunsOf(StoryRef story, Paragraph paragraph);

    /// <summary>The effective formatting of the paragraph mark of <paramref name="paragraph"/>.</summary>
    EffectiveRun ForMark(StoryRef story, Paragraph paragraph);

    /// <summary>The style, list and outline level of <paramref name="paragraph"/> after every style layer (the one definition the page uses).</summary>
    EffectiveParagraph ForParagraph(StoryRef story, Paragraph paragraph);
}
