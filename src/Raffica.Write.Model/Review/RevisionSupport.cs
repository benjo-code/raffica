namespace Raffica.Write.Model;

/// <summary>Whether Write can accept and reject a listed revision, and if not, why.</summary>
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

    /// <summary>A move whose other half (same <c>w:name</c> of the range markers) is missing.</summary>
    UnpairedMove,
}
