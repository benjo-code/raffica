using Raffica.Sheets.Editing.Structure;
using Raffica.Sheets.Model;

namespace Raffica.Sheets.Editing.Fill;

/// <summary>
/// What copied cells take along of the lists of their sheet: colour rules, validations and links. The target loses its own first. A rule whose cells are filled on, or
/// overwritten in part, gets the copies too; its formulas are those of the first of all its cells, so they are written anew for another one. Cells copied elsewhere get
/// a rule of their own, as in Excel: a colour scale over both places would have other colours.
/// </summary>
internal static class CopiedRules
{
    private const string Gone = "#REF!";

    // More ranges of a rule than this, or links, are refused.
    private const int MostRanges = 4_096;
    private const int MostLinks = 100_000;

    /// <param name="from">The sheet of the copied cells.</param>
    /// <param name="to">The sheet they go to.</param>
    /// <param name="tiling">The cells, and those they go to.</param>
    /// <param name="names">The names that mean something else on the other sheet.</param>
    /// <param name="isFill">Whether the cells are filled on, so that the copies belong to their rules.</param>
    /// <param name="formats">The colour rules of the target sheet afterwards.</param>
    public static EditRefusal Paste(Worksheet from, Worksheet to, Tiling tiling, SheetNames names, bool isFill, out List<ConditionalFormat> formats)
    {
        if (HasPivotRule(from, tiling.Source))
        {
            formats = [];
            return EditRefusal.CannotMove;
        }

        var refusal = Paste([.. from.ConditionalFormats], from == to ? null : [.. to.ConditionalFormats], tiling, format => format.Ranges, With,
            (format, images) => isFill || images.Exists(image => format.Ranges.Any(image.Overlaps)), out var kept, out var added);
        formats = [.. kept, .. Behind(to, added)];
        return refusal != EditRefusal.None ? refusal : added.Exists(format => Has(format, names)) ? EditRefusal.CannotMove : EditRefusal.None;
    }

    /// <summary>
    /// Gives the sheet that cells move to the rules and validations that they bring from another one. What it has itself for these cells stays, as in Excel.
    /// </summary>
    /// <param name="from">The sheet that the cells leave.</param>
    /// <param name="to">The one they come to.</param>
    /// <param name="tiling">The cells and their places there.</param>
    /// <param name="names">The names that mean something else there.</param>
    /// <param name="formats">The colour rules that the sheet has besides; those of the cells are added.</param>
    /// <param name="validations">Its validations.</param>
    public static EditRefusal Take(Worksheet from, Worksheet to, Tiling tiling, SheetNames names, List<ConditionalFormat> formats, List<DataValidation> validations)
    {
        if (HasPivotRule(from, tiling.Source))
        {
            return EditRefusal.CannotMove;
        }

        var refusal = Paste([.. from.ConditionalFormats], [], tiling, format => format.Ranges, With, (_, _) => false, out _, out var added);
        var addedValidations = new List<DataValidation>();
        refusal = refusal != EditRefusal.None ? refusal
            : Paste([.. from.Validations], [], tiling, validation => validation.Ranges, With, (_, _) => false, out _, out addedValidations);
        if (refusal != EditRefusal.None)
        {
            return refusal;
        }

        // Excel keeps a rule that reads another sheet in a part of the file that Sheets does not write.
        if (added.SelectMany(format => format.Rules).Any(rule => rule.Formulas.Any(NamesSheet) || (rule.ChildXml is { } xml && NamesSheet(xml)))
            || addedValidations.Exists(validation => NamesSheet(validation.Formula1) || NamesSheet(validation.Formula2))
            || added.Exists(format => Has(format, names)) || addedValidations.Exists(validation => Has(validation, names)))
        {
            return EditRefusal.CannotMove;
        }

        formats.AddRange(Behind(to, added));
        validations.AddRange(addedValidations);
        return EditRefusal.None;
    }

    private static bool NamesSheet(string? formula) => formula?.Contains('!') == true;

    private static bool Has(ConditionalFormat format, SheetNames names) =>
        !names.IsEmpty && format.Rules.Any(rule => rule.Formulas.Any(names.AreIn) || !RuleLists.TryLimits(rule.ChildXml, out var limits) || limits.Exists(names.AreIn));

    private static bool Has(DataValidation validation, SheetNames names) => names.AreIn(validation.Formula1) || names.AreIn(validation.Formula2);

    // A rule of a pivot table belongs to its cells there.
    private static bool HasPivotRule(Worksheet sheet, CellRange range) =>
        sheet.ConditionalFormats.Any(format => format.OtherAttributes.Any(a => a.LocalName == "pivot" && a.Value is not ("0" or "false")) && format.Ranges.Any(range.Overlaps));

    /// <summary>New rules with their places behind those that a sheet has, in the order that they have.</summary>
    private static List<ConditionalFormat> Behind(Worksheet sheet, List<ConditionalFormat> added)
    {
        var last = sheet.ConditionalFormats.SelectMany(format => format.Rules).Select(rule => rule.Priority).DefaultIfEmpty(0).Max();
        var ranks = new Dictionary<ConditionalRule, int>(ReferenceEqualityComparer.Instance);
        foreach (var rule in added.SelectMany(format => format.Rules).OrderBy(rule => rule.Priority))
        {
            ranks[rule] = last = Math.Min(last, int.MaxValue - 1) + 1;
        }

        return added.ConvertAll(format => format with { Rules = [.. format.Rules.Select(rule => rule with { Priority = ranks[rule] })] });
    }

    public static EditRefusal Paste(Worksheet from, Worksheet to, Tiling tiling, SheetNames names, out List<DataValidation> validations)
    {
        var refusal = Paste([.. from.Validations], from == to ? null : [.. to.Validations], tiling, validation => validation.Ranges, With, (_, _) => true, out var kept, out var added);
        validations = [.. kept, .. added];
        return refusal != EditRefusal.None ? refusal : added.Exists(validation => Has(validation, names)) ? EditRefusal.CannotMove : EditRefusal.None;
    }

    /// <summary>The links of a sheet with those of copied cells. One of the target goes with its last cell, and otherwise only where a new one is.</summary>
    public static EditRefusal Paste(Worksheet from, Worksheet to, Tiling tiling, out List<Hyperlink> links)
    {
        var added = new List<Hyperlink>();
        links = [];
        foreach (var link in from.Hyperlinks)
        {
            if (Rectangles.Common(link.Range, tiling.Source) is not { } part)
            {
                continue;
            }

            if (added.Count + tiling.CountImages(part, joined: true) > MostLinks)
            {
                return EditRefusal.TooLarge;
            }

            added.AddRange(tiling.ImagesOf(part, joined: true).Select(image => link with { Range = image }));
        }

        foreach (var link in to.Hyperlinks)
        {
            if (!link.Range.Overlaps(tiling.Target))
            {
                links.Add(link);
            }
            else if (!tiling.Target.Contains(link.Range))
            {
                List<CellRange> left = [link.Range];
                foreach (var other in added.Where(other => other.Range.Overlaps(link.Range)))
                {
                    left = [.. left.SelectMany(range => Rectangles.Without(range, other.Range))];
                }

                links.AddRange(left.Count == 1 && left[0] == link.Range ? [link] : left.Select(range => link with { Range = range }));
            }

            if (links.Count + added.Count > MostLinks)
            {
                return EditRefusal.TooLarge;
            }
        }

        links.AddRange(added);
        return EditRefusal.None;
    }

    /// <summary>The ranges of the target that some ranges are copied to; null when they are too many.</summary>
    public static List<CellRange>? Images(IReadOnlyList<CellRange> ranges, Tiling tiling)
    {
        var (images, count) = (new List<CellRange>(), 0L);
        foreach (var range in ranges)
        {
            if (Rectangles.Common(range, tiling.Source) is not { } part)
            {
                continue;
            }

            count += tiling.CountImages(part, joined: true);
            if (count > MostRanges)
            {
                return null;
            }

            images.AddRange(tiling.ImagesOf(part, joined: true));
        }

        return images;
    }

    /// <summary>Takes the target out of all rules and gives them their copies.</summary>
    /// <param name="source">The rules of the sheet that is copied from.</param>
    /// <param name="target">Those of the sheet that is copied to, null when it is the same.</param>
    /// <param name="tiling">Where the cells go.</param>
    /// <param name="rangesOf">The ranges of a rule.</param>
    /// <param name="with">The same rule for other ranges, null when its formulas would leave the sheet there.</param>
    /// <param name="extends">Whether copies on the same sheet, in these ranges, belong to the rule itself.</param>
    /// <param name="kept">The rules that were there, as they are afterwards.</param>
    /// <param name="added">The new rules.</param>
    private static EditRefusal Paste<T>(List<T> source, List<T>? target, Tiling tiling, Func<T, IReadOnlyList<CellRange>> rangesOf, Func<T, List<CellRange>, CellRef, CellRef, T?> with, Func<T, List<CellRange>, bool> extends, out List<T> kept,
        out List<T> added)
        where T : class
    {
        (kept, added) = ([], []);
        var isHere = target is null;
        foreach (var rule in target ?? [])
        {
            if (Keep(rule, [], kept) is var refusal and not EditRefusal.None)
            {
                return refusal;
            }
        }

        foreach (var rule in source)
        {
            var before = rangesOf(rule);
            if (Images(before, tiling) is not { } images)
            {
                return EditRefusal.TooLarge;
            }

            var isOne = isHere && images.Count > 0 && extends(rule, images);
            if (isHere && Keep(rule, isOne ? images : [], kept) is var refusal and not EditRefusal.None)
            {
                return refusal;
            }

            if (images.Count == 0 || isOne)
            {
                continue;
            }

            if (with(rule, Rectangles.Joined(images), Rectangles.Corner(before), Rectangles.Corner(images)) is not { } now)
            {
                return EditRefusal.CannotMove;
            }

            added.Add(now);
        }

        return EditRefusal.None;

        EditRefusal Keep(T rule, List<CellRange> images, List<T> kept)
        {
            var before = rangesOf(rule);
            if (images.Count == 0 && !before.Any(tiling.Target.Overlaps))
            {
                kept.Add(rule);
                return EditRefusal.None;
            }

            if (Rectangles.Joined([.. before.SelectMany(range => Rectangles.Without(range, tiling.Target)), .. images]) is not { Count: > 0 } after)
            {
                return EditRefusal.None;
            }

            if (with(rule, after, Rectangles.Corner(before), Rectangles.Corner(after)) is not { } now)
            {
                return EditRefusal.CannotMove;
            }

            kept.Add(now);
            return EditRefusal.None;
        }
    }

    private static ConditionalFormat? With(ConditionalFormat format, List<CellRange> ranges, CellRef from, CellRef to)
    {
        if (from == to)
        {
            return format with { Ranges = ranges };
        }

        var rules = new List<ConditionalRule>();
        foreach (var rule in format.Rules)
        {
            var formulas = new List<string>();
            foreach (var formula in rule.Formulas)
            {
                if (Shifted(formula, from, to) is not { } now)
                {
                    return null;
                }

                formulas.Add(now);
            }

            rules.Add(rule with { Formulas = formulas });
        }

        return format with { Ranges = ranges, Rules = rules };
    }

    private static DataValidation? With(DataValidation validation, List<CellRange> ranges, CellRef from, CellRef to)
    {
        var (first, second) = (validation.Formula1 is null ? null : Shifted(validation.Formula1, from, to), validation.Formula2 is null ? null : Shifted(validation.Formula2, from, to));
        return first is null != validation.Formula1 is null || second is null != validation.Formula2 is null ? null : validation with { Ranges = ranges, Formula1 = first, Formula2 = second };
    }

    // Excel goes on at the other end of the sheet when a reference of a rule leaves it.
    private static string? Shifted(string formula, CellRef from, CellRef to) =>
        FormulaShift.Shift(formula, to.Row - from.Row, to.Col - from.Col) is var now && now.AsSpan().Count(Gone) == formula.AsSpan().Count(Gone) ? now : null;
}
