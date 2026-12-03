namespace Raffica.Write.Model;

/// <summary>
/// Whether Write can accept and reject a listed revision, and if not, why. <see cref="RevisionScanner"/> is the one place that decides this (Word's rules are in <c>Docs/write-word-check.md</c>, "Tracked changes (milestone 4.6a)"):
/// the layout, the review pane and the commands read it from <see cref="RevisionItem.Support"/> and never detect the shapes again. Unless a member says otherwise, a revision that is not <see cref="Supported"/> is listed, shown, counted as
/// left by "Accept all", "Reject all" and the by-author operations, and not resolved by a single accept or reject either; it is never changed, merged or dropped.
/// <para>
/// <b>Do not read "not <see cref="Supported"/>" as "cannot be resolved".</b> The value says what the scan found in the file, not what an operation will do: <see cref="UnpairedMove"/> is resolved on its own, and the two mark
/// members are resolved by a single accept or reject in the way their summaries say. A consumer that needs to know what is left reads the outcome of the operation (<c>RevisionOutcome.Left</c>), never this value.
/// </para>
/// </summary>
public enum RevisionSupport
{
    /// <summary>Write reads, accepts and rejects it.</summary>
    Supported,

    /// <summary>A row item the model does not understand (a wrapper around rows or cells) holds an insertion or deletion.</summary>
    UnsupportedRowOrCell,

    /// <summary>A cell insertion, deletion or merge (<c>w:cellIns</c>, <c>w:cellDel</c>, <c>w:cellMerge</c>).</summary>
    UnsupportedCellChange,

    /// <summary>A change of list numbering (<c>w:numPr</c> with a revision, <c>w:numberingChange</c>).</summary>
    UnsupportedNumbering,

    /// <summary>The revision stands in a comment; Write lists it and does not resolve it.</summary>
    UnsupportedInComment,

    /// <summary>
    /// A move whose other half (same <c>w:name</c> of the range markers) is missing. A range open at a paragraph's end stays open into the next paragraphs until its end marker, so every wrapper in it has the name.
    /// <b>It is resolved:</b> Word resolves such a half on its own as a plain revision (a lone move-from goes when accepted and stays when rejected, a lone move-to the other way round), and so does Write, so this value does not mean
    /// "left" (the oracle test <c>AMoveHalfWithNoPartnerIsResolvedOnItsOwnAsWordDoes</c>). The member exists so that the pane can say the half has no partner.
    /// </summary>
    UnpairedMove,

    /// <summary>
    /// A deleted paragraph mark (a deletion or a moved-away mark) of a paragraph whose next sibling block is a table. Word moves the paragraph's text into the first cell of the table when it accepts this; Write never moves text into another container.
    /// "Accept all", "Accept" of this one revision and the by-author operations leave it and count it as left; "Reject" (all or this one) takes the marker away and leaves the paragraph, as Word does.
    /// </summary>
    UnsupportedMarkBeforeTable,

    /// <summary>
    /// A mark revision (insertion, deletion or move) on the paragraph mark of the last block of the body's top-level list. Such a mark can never take effect (there is no paragraph after it to merge with). "Accept all", "Reject all" and the
    /// by-author operations leave it and count it as left; accepting or rejecting this one revision from the pane removes the marker and merges nothing, as Word does.
    /// </summary>
    UnsupportedMarkAtBodyEnd,
}
