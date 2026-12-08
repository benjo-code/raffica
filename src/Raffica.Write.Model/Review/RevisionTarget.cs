namespace Raffica.Write.Model;

/// <summary>What a listed revision is about. <see cref="RevisionItem.Kind"/> says what happened; this says to which part of the document.</summary>
public enum RevisionTarget
{
    /// <summary>Inline content: an insertion, deletion or move wrapper in a paragraph.</summary>
    Content,

    /// <summary>The paragraph mark (<c>w:rPr</c> in <c>w:pPr</c>).</summary>
    ParagraphMark,

    /// <summary>A whole table row (<c>w:ins</c> or <c>w:del</c> in <c>w:trPr</c>); the marks of its cell paragraphs belong to this one revision and are not listed.</summary>
    Row,

    /// <summary><c>w:pPrChange</c>.</summary>
    ParagraphProperties,

    /// <summary><c>w:rPrChange</c> of a run or of a paragraph mark.</summary>
    RunProperties,

    /// <summary><c>w:tblPrChange</c>.</summary>
    TableProperties,

    /// <summary><c>w:tblGridChange</c>.</summary>
    TableGrid,

    /// <summary><c>w:tblPrExChange</c> (what Word writes for a changed row property).</summary>
    TableRowExceptions,

    /// <summary><c>w:trPrChange</c>.</summary>
    RowProperties,

    /// <summary><c>w:tcPrChange</c>.</summary>
    CellProperties,

    /// <summary><c>w:sectPrChange</c>.</summary>
    SectionProperties,

    /// <summary>A revision of list numbering.</summary>
    Numbering,

    /// <summary><c>w:cellIns</c>, <c>w:cellDel</c> or <c>w:cellMerge</c>.</summary>
    CellChange,

    /// <summary>A row item the model does not understand that holds an insertion or deletion.</summary>
    RowItem,
}
