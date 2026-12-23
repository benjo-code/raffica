namespace SheetsCorpus.Generate;

/// <summary>The styles of the generated files, as the XML inside of the styles part.</summary>
internal static class StyleSheets
{
    /// <summary>The cell formats of <see cref="Plain"/>, which <see cref="Rich"/> has too.</summary>
    public const int Bold = 1;
    public const int Date = 2;
    public const int DateAndTime = 3;

    private const string Fonts = """
        <font><sz val="11"/><name val="Calibri"/><family val="2"/></font><font><b/><sz val="11"/><name val="Calibri"/><family val="2"/></font>
        """;

    private const string Fills = """
        <fill><patternFill patternType="none"/></fill><fill><patternFill patternType="gray125"/></fill>
        """;

    private const string Border = "<border><left/><right/><top/><bottom/><diagonal/></border>";

    private const string Formats = """
        <xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/><xf numFmtId="0" fontId="1" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="14" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="22" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/>
        """;

    // What conditional formats use.
    private const string Differential = """
        <dxfs count="3"><dxf><font><color rgb="FF9C0006"/></font><fill><patternFill><bgColor rgb="FFFFC7CE"/></patternFill></fill></dxf><dxf><font><b/><color rgb="FF9C5700"/></font><fill><patternFill><bgColor rgb="FFFFEB9C"/></patternFill></fill></dxf><dxf><numFmt numFmtId="170" formatCode="0.0&quot; k&quot;"/><border><left style="thin"><color rgb="FF595959"/></left><right/><top/><bottom/></border></dxf></dxfs><tableStyles count="0" defaultTableStyle="TableStyleMedium2" defaultPivotStyle="PivotStyleLight16"/>
        """;

    private const string NormalStyle = """
        <cellStyles count="1"><cellStyle name="Normal" xfId="0" builtinId="0"/></cellStyles>
        """;

    private const string NormalFormat = """
        <cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
        """;

    public const string Plain = $"""
        <fonts count="2">{Fonts}</fonts><fills count="2">{Fills}</fills><borders count="1">{Border}</borders>{NormalFormat}<cellXfs count="4">{Formats}</cellXfs>{NormalStyle}{Differential}
        """;

    /// <summary>Formats of its own behind those of <see cref="Plain"/>.</summary>
    public const string Rich = $"""
        <numFmts count="5"><numFmt numFmtId="164" formatCode="#,##0.00\ &quot;€&quot;;[Red]\-#,##0.00\ &quot;€&quot;"/><numFmt numFmtId="165" formatCode="yyyy\-mm\-dd\ hh:mm:ss"/><numFmt numFmtId="166" formatCode="[&gt;=1000]#,##0.0,&quot; k&quot;;0"/><numFmt numFmtId="167" formatCode="[h]:mm"/><numFmt numFmtId="168" formatCode="0.000E+00;@"/></numFmts>
        <fonts count="7">{Fonts}<font><i/><u val="double"/><sz val="14"/><color rgb="FF1F4E79"/><name val="Cambria"/><family val="1"/></font><font><strike/><sz val="8.5"/><color indexed="10"/><name val="Arial"/><family val="2"/></font><font><vertAlign val="superscript"/><sz val="11"/><name val="Calibri"/><family val="2"/></font><font><sz val="11"/><color rgb="FFFFFFFF"/><name val="Calibri"/><family val="2"/></font><font><u/><sz val="11"/><color rgb="FF0563C1"/><name val="Calibri"/><family val="2"/></font></fonts>
        <fills count="5">{Fills}<fill><patternFill patternType="solid"><fgColor rgb="FF1F4E79"/><bgColor indexed="64"/></patternFill></fill><fill><patternFill patternType="lightUp"><fgColor rgb="FFC00000"/><bgColor rgb="FFFFFFFF"/></patternFill></fill><fill><gradientFill degree="90"><stop position="0"><color rgb="FFFFFFFF"/></stop><stop position="1"><color rgb="FF92D050"/></stop></gradientFill></fill></fills>
        <borders count="4">{Border}<border><left style="thin"><color rgb="FF000000"/></left><right style="thin"><color rgb="FF000000"/></right><top style="thin"><color rgb="FF000000"/></top><bottom style="thin"><color rgb="FF000000"/></bottom><diagonal/></border><border><left/><right/><top/><bottom style="double"><color indexed="12"/></bottom><diagonal/></border><border diagonalUp="1" diagonalDown="1"><left style="mediumDashDot"><color auto="1"/></left><right/><top style="hair"><color auto="1"/></top><bottom/><diagonal style="thin"><color rgb="FFC00000"/></diagonal></border></borders>
        <cellStyleXfs count="3"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/><xf numFmtId="9" fontId="0" fillId="0" borderId="0" applyFont="0" applyFill="0" applyBorder="0" applyAlignment="0" applyProtection="0"/><xf numFmtId="0" fontId="5" fillId="2" borderId="0" applyNumberFormat="0" applyBorder="0"/></cellStyleXfs>
        <cellXfs count="19">{Formats}<xf numFmtId="164" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="165" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="166" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="167" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="168" fontId="0" fillId="0" borderId="0" xfId="0" applyNumberFormat="1"/><xf numFmtId="9" fontId="0" fillId="0" borderId="0" xfId="1" applyFont="1"/><xf numFmtId="0" fontId="5" fillId="2" borderId="0" xfId="2"/><xf numFmtId="0" fontId="2" fillId="0" borderId="1" xfId="0" applyFont="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf><xf numFmtId="0" fontId="3" fillId="3" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" indent="2" readingOrder="1"/></xf><xf numFmtId="0" fontId="0" fillId="4" borderId="3" xfId="0" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="top" textRotation="45" shrinkToFit="1"/></xf><xf numFmtId="0" fontId="4" fillId="0" borderId="0" xfId="0" applyFont="1" applyProtection="1"><protection locked="0" hidden="1"/></xf><xf numFmtId="49" fontId="0" fillId="0" borderId="0" xfId="0" quotePrefix="1" applyNumberFormat="1"/><xf numFmtId="0" fontId="6" fillId="0" borderId="0" xfId="0" applyFont="1"/><xf numFmtId="3" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1"/><xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0" applyAlignment="1"><alignment textRotation="255"/></xf></cellXfs>
        <cellStyles count="3"><cellStyle name="Accent1" xfId="2" builtinId="29" customBuiltin="1"/><cellStyle name="Normal" xfId="0" builtinId="0"/><cellStyle name="Percent" xfId="1" builtinId="5"/></cellStyles>{Differential}<colors><mruColors><color rgb="FF1F4E79"/><color rgb="FF92D050"/></mruColors></colors>
        """;

    /// <summary>The first of the formats <see cref="Rich"/> adds, and how many it has in all.</summary>
    public const int FirstRich = 4;
    public const int RichCount = 19;

    public const int Link = 16;
}
