using System.Globalization;

namespace Raffica.Sheets.Engine.Formats;

/// <summary>Writes a number through a section. Only the finished text is allocated.</summary>
internal ref struct NumberRenderer : IDisposable
{
    /// <summary>The largest numerator Excel shows over a denominator that the format names.</summary>
    private const double LargestFixedNumerator = short.MaxValue;

    /// <summary>The largest product Excel takes on the way to the numerator of a denominator it looks for: the numerator itself may be larger.</summary>
    private const double LargestNumerator = int.MaxValue;

    /// <summary>How far below a half, as a part of the number, Excel may take it for one. The largest distance found is 4.4E-16.</summary>
    private const double HalfTolerance = 6E-16;

    private readonly FormatSection _section;
    private readonly string _decimalSeparator;
    private readonly string _groupSeparator;
    private readonly int _generalWidth;
    private TextBuffer _text;
    private int _fillAt = -1;
    private char _fillCharacter;

    private NumberRenderer(FormatSection section, in FormatContext context, Span<char> buffer)
    {
        var numbers = (context.Culture ?? CultureInfo.InvariantCulture).NumberFormat;
        _section = section;
        _decimalSeparator = numbers.NumberDecimalSeparator;
        _groupSeparator = numbers.NumberGroupSeparator;
        _generalWidth = context.GeneralWidth;
        _text = new TextBuffer(buffer);
    }

    /// <param name="section">The section chosen for the number.</param>
    /// <param name="value">The number without its sign.</param>
    /// <param name="hasSign">Whether a minus sign goes in front of everything.</param>
    /// <param name="context">What the text depends on besides the section.</param>
    public static FormattedValue Render(FormatSection section, double value, bool hasSign, in FormatContext context)
    {
        var renderer = new NumberRenderer(section, context, stackalloc char[128]);
        try
        {
            return renderer.Write(value, hasSign)
                ? new FormattedValue(renderer._text.ToString(), section.Color, renderer._fillAt, renderer._fillCharacter, false)
                : new FormattedValue(NumberFormat.OverflowText, section.Color, -1, '\0', true);
        }
        finally
        {
            renderer.Dispose();
        }
    }

    /// <summary>Whether a number other than zero has no digit but zeros in a section, so that it shows no sign there.</summary>
    public static bool ShowsZero(FormatSection section, double value) => section.Shape switch
    {
        SectionShape.Number => Rounded(section, value).IsZero,
        SectionShape.Fraction => section.Integers == 0 && FractionOf(section, value) is { Numerator: 0 },
        _ => false,
    };

    /// <summary>
    /// Whether the rest of a number lies a hair below the half between two numerators over a denominator that is a number. Excel shows 4.7665
    /// as 4 767/1000 and 27.6495 as 27 649/1000; no rule was found, so such a number is not shown as a fraction.
    /// </summary>
    public static bool IsUncertain(FormatSection section, double value)
    {
        if (section is not { Integers: > 0, Fraction.FixedDenominator: > 0 and var denominator })
        {
            return false;
        }

        value *= Math.Pow(10, section.Scale);
        var raised = ((value - Math.Floor(value)) * denominator) + 0.5;
        var next = Math.Ceiling(raised);
        return next > raised && next - raised < raised * HalfTolerance;
    }

    public void Dispose() => _text.Dispose();

    private bool Write(double value, bool hasSign)
    {
        switch (_section.Shape)
        {
            case SectionShape.General:
                return WriteGeneral(value, hasSign);
            case SectionShape.Scientific:
                WriteScientific(value, hasSign);
                return true;
            case SectionShape.Fraction:
                return WriteFraction(value, hasSign);
            case SectionShape.Number:
                WriteSign(hasSign);
                WriteDigits(Rounded(_section, value), 0);
                return true;
            default:
                WriteSign(hasSign);
                WriteDigits(default, 0);
                return true;
        }
    }

    private static DecimalDigits Rounded(FormatSection section, double value) =>
        DecimalDigits.Of(value).Shifted(section.Scale).Rounded(section.Decimals);

    private void WriteSign(bool hasSign)
    {
        if (hasSign)
        {
            _text.Append('-');
        }
    }

    private bool WriteGeneral(double value, bool hasSign)
    {
        WriteSign(hasSign);
        foreach (var token in _section.Tokens)
        {
            if (token.Kind != TokenKind.General)
            {
                WriteLiteral(token);
            }
            else if (!GeneralFormat.Append(ref _text, value, hasSign, _generalWidth, _decimalSeparator))
            {
                return false;
            }
        }

        return true;
    }

    private void WriteScientific(double value, bool hasSign)
    {
        WriteSign(hasSign);
        var digits = DecimalDigits.Of(value);
        if (digits.IsZero)
        {
            WriteDigits(digits, 0);
            return;
        }

        // With several places before the separator the exponent is a multiple of their number (of at least four with a thousands separator);
        // with none the number is below one.
        var step = Math.Max(_section.Integers, _section.HasThousands ? 4 : 1);
        var exponent = _section.Integers == 0 ? digits.Point : (int)Math.Floor((digits.Point - 1) / (double)step) * step;
        var rounded = digits.Shifted(-exponent).Rounded(_section.Decimals);
        if (rounded.Point > (_section.Integers == 0 ? 0 : step))
        {
            exponent += step;
            rounded = rounded.Shifted(-step);
        }

        WriteDigits(rounded, exponent);
    }

    /// <summary>The tokens of a number that is rounded already.</summary>
    private void WriteDigits(DecimalDigits digits, int exponent)
    {
        var isFirst = true;
        var isScientific = _section.Shape == SectionShape.Scientific;
        foreach (var token in _section.Tokens)
        {
            switch (token.Kind)
            {
                case TokenKind.Integer:
                    // Excel shows the whole number of a scientific zero in full, with thousands separators as 0,000 at least.
                    var isFull = isScientific && digits.IsZero;
                    for (var power = 3; isFull && isFirst && _section.HasThousands && power > token.Index; power--)
                    {
                        WriteInteger(digits, new FormatToken(TokenKind.Integer, '0', power), false);
                    }

                    var place = isFull ? '0' : token.Character;
                    WriteInteger(digits, token with { Character = place }, isFirst);
                    isFirst = false;
                    break;
                case TokenKind.Decimal when token.Index == 0 && _section.Shape != SectionShape.Literal:
                    if (_section.Integers == 0)
                    {
                        WriteLeadingDigits(digits, 0);
                    }

                    _text.Append(_decimalSeparator);
                    break;
                case TokenKind.Fraction:
                    WritePlace(token.Character, digits.DigitAt(-1 - token.Index), token.Index < digits.Count - digits.Point);
                    break;
                case TokenKind.Exponent:
                    _text.Append('E');
                    if (exponent < 0 || token.Character == '+')
                    {
                        _text.Append(exponent < 0 ? '-' : '+');
                    }

                    isFirst = true;
                    break;
                case TokenKind.ExponentDigit:
                    WriteCount(Math.Abs(exponent), token, isFirst);
                    isFirst = false;
                    break;
                default:
                    WriteLiteral(token);
                    break;
            }
        }
    }

    private void WriteLiteral(FormatToken token)
    {
        switch (token.Kind)
        {
            case TokenKind.Fill:
                // Excel fills at the last one only.
                _fillAt = _text.Length;
                _fillCharacter = token.Character;
                break;
            case TokenKind.Decimal:
                _text.Append(_decimalSeparator);
                break;
            case TokenKind.Group:
                _text.Append(_groupSeparator);
                break;
            default:
                _text.Append(token.Character);
                break;
        }
    }

    /// <summary>One place: its digit, or what the place shows when the number has none there.</summary>
    private void WritePlace(char place, int digit, bool hasDigit)
    {
        if (hasDigit || place == '0')
        {
            _text.Append((char)('0' + digit));
        }
        else if (place == '?')
        {
            _text.Append(' ');
        }
    }

    /// <summary>One place of the whole number, the first with all digits before it, and the thousands separator behind it.</summary>
    private void WriteInteger(DecimalDigits digits, FormatToken token, bool isFirst)
    {
        if (isFirst)
        {
            WriteLeadingDigits(digits, token.Index + 1);
        }

        var hasDigit = token.Index < digits.IntegerDigits;
        WritePlace(token.Character, digits.DigitAt(token.Index), hasDigit);
        if (IsBeforeGroup(token.Index))
        {
            if (hasDigit || token.Character == '0')
            {
                _text.Append(_groupSeparator);
            }
            else if (token.Character == '?')
            {
                _text.Append(' ');
            }
        }
    }

    /// <summary>The digits of the whole number from the highest down to a power of ten.</summary>
    private void WriteLeadingDigits(DecimalDigits digits, int lowest)
    {
        for (var power = digits.IntegerDigits - 1; power >= lowest; power--)
        {
            _text.Append((char)('0' + digits.DigitAt(power)));
            if (IsBeforeGroup(power))
            {
                _text.Append(_groupSeparator);
            }
        }
    }

    private readonly bool IsBeforeGroup(int power) => _section.HasThousands && power > 0 && power % 3 == 0;

    /// <summary>One place of a small whole number that shows at least one digit (an exponent).</summary>
    private void WriteCount(int number, FormatToken token, bool isFirst)
    {
        var digits = DecimalDigits.Of(number);
        var length = Math.Max(digits.IntegerDigits, 1);
        for (var power = length - 1; isFirst && power > token.Index; power--)
        {
            _text.Append((char)('0' + digits.DigitAt(power)));
        }

        WritePlace(token.Character, digits.DigitAt(token.Index), token.Index < length);
    }

    private bool WriteFraction(double value, bool hasSign)
    {
        var form = _section.Fraction!;
        var hasWhole = _section.Integers > 0;
        if (FractionOf(_section, value) is not { } parts)
        {
            return false;
        }

        var (whole, numerator, denominator) = parts;
        WriteSign(hasSign);

        // Without a rest the fraction leaves its room empty, or takes none when no place of it is a "?".
        var isHidden = hasWhole && numerator == 0 && !form.NumeratorHasZero;
        var isWholeEmpty = !isHidden && whole == 0 && !HasZeroPlace() && !(form.KeepsGap && numerator == 0);
        var wholeDigits = DecimalDigits.Of(whole);
        var numeratorDigits = DecimalDigits.Of(numerator);
        var numeratorLength = Math.Max(numeratorDigits.IntegerDigits, 1);
        var denominatorDigits = DecimalDigits.Of(denominator);
        var isFirst = true;
        for (var i = 0; i < _section.Tokens.Length; i++)
        {
            var token = _section.Tokens[i];
            if (token.Kind == TokenKind.Integer)
            {
                // A whole number without a rest shows at least its last digit.
                var isShown = token.Index == 0 && numerator == 0 && !isWholeEmpty;
                WriteInteger(wholeDigits, isShown ? token with { Character = '0' } : token, isFirst);
                isFirst = token.Index == 0;
            }
            else if (token.Kind == TokenKind.Fill || i < form.IntegerEnd || i >= form.End)
            {
                WriteLiteral(token);
            }
            else if (isHidden)
            {
                WriteHidden(token, form);
            }
            else if (i < form.Start)
            {
                if (!hasWhole || !isWholeEmpty)
                {
                    WriteLiteral(token);
                }
                else if (form.KeepsGap)
                {
                    _text.Append(' ');
                }
            }
            else if (token.Kind == TokenKind.Numerator)
            {
                for (var power = numeratorLength - 1; isFirst && power > token.Index; power--)
                {
                    _text.Append((char)('0' + numeratorDigits.DigitAt(power)));
                }

                WritePlace(token.Character, numeratorDigits.DigitAt(token.Index), token.Index < numeratorLength);
                isFirst = false;
            }
            else if (token.Kind == TokenKind.Denominator)
            {
                WriteDenominator(token, form, denominatorDigits);
            }
            else
            {
                WriteLiteral(token);
            }
        }

        return true;
    }

    private readonly bool HasZeroPlace()
    {
        foreach (var token in _section.Tokens)
        {
            if (token is { Kind: TokenKind.Integer, Character: '0' })
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>The empty room of a fraction that is not shown: a "#" keeps the room of the one digit it would have.</summary>
    private void WriteHidden(FormatToken token, FractionForm form)
    {
        var isEmptyPlace = token is { Kind: TokenKind.Numerator or TokenKind.Denominator, Character: '#', Index: > 0 };
        if (form.KeepsRoom && !isEmptyPlace)
        {
            _text.Append(' ');
        }
    }

    private void WriteDenominator(FormatToken token, FractionForm form, DecimalDigits denominator)
    {
        if (form.FixedDenominator > 0)
        {
            _text.Append(token.Character);
            return;
        }

        // The digits begin at the slash; zeros fill up from the left, spaces from the right.
        var length = denominator.IntegerDigits;
        var power = token.Character == '0' ? form.DenominatorDigits - 1 - token.Index : length - 1 - token.Index;
        if (power >= 0)
        {
            WritePlace(token.Character, denominator.DigitAt(power), power < length);
        }
        else if (token.Character == '?')
        {
            _text.Append(' ');
        }
    }

    /// <summary>
    /// The number as a fraction. The whole number is that of the 15 digits Excel has, the rest that of the number itself, so 99999999999999.98
    /// is 100000000000000 and 59/60. Without places for the whole number it is all in the numerator, which Excel does not show past a limit:
    /// then there is none.
    /// </summary>
    private static (double Whole, double Numerator, double Denominator)? FractionOf(FormatSection section, double value)
    {
        var form = section.Fraction!;
        value *= Math.Pow(10, section.Scale);
        var whole = Math.Floor(value);
        var rest = value - whole;
        var isImproper = section.Integers == 0;
        if (!double.IsFinite(whole) || (isImproper && whole >= LargestNumerator))
        {
            return null;
        }

        double numerator, denominator;
        if (form.FixedDenominator > 0)
        {
            denominator = form.FixedDenominator;

            // A half goes up. Excel takes the numerator with the whole number at its 15 digits; for a rest see IsUncertain.
            numerator = isImproper
                ? DecimalDigits.Of(value * denominator).Rounded(0).ToDouble()
                : Math.Floor((rest * denominator) + 0.5);
            if (isImproper && numerator > LargestFixedNumerator)
            {
                return null;
            }
        }
        else
        {
            (numerator, denominator) = Approximate(isImproper ? whole : 0, rest, Math.Pow(10, form.DenominatorDigits) - 1);
        }

        if (isImproper)
        {
            return (0, numerator, denominator);
        }

        if (numerator == denominator)
        {
            return (whole + 1, 0, denominator);
        }

        // A number exactly between two of 15 digits goes down, here too.
        return (DecimalDigits.Of(value).IsWhole ? Math.Ceiling(value - 0.5) : whole, numerator, denominator);
    }

    /// <summary>
    /// The last convergent of the continued fraction whose parts are not too large, in double arithmetic as in Excel. It is not always the
    /// nearest fraction: 0.456 is 1/2 with one digit, not 4/9.
    /// </summary>
    private static (double Numerator, double Denominator) Approximate(double whole, double rest, double largest)
    {
        double previousNumerator = 1, previousDenominator = 0, numerator = whole, denominator = 1;
        for (var value = rest; value != 0;)
        {
            value = 1 / value;
            var term = Math.Floor(value);
            value -= term;
            var nextNumerator = (term * numerator) + previousNumerator;
            var nextDenominator = (term * denominator) + previousDenominator;
            if (!(nextDenominator <= largest && term * numerator <= LargestNumerator))
            {
                // Without a denominator the number is rounded.
                return denominator == 1 && nextDenominator <= largest ? (Math.Floor(whole + rest + 0.5), 1) : (numerator, denominator);
            }

            (previousNumerator, numerator) = (numerator, nextNumerator);
            (previousDenominator, denominator) = (denominator, nextDenominator);
        }

        return (numerator, denominator);
    }
}
