using System.Globalization;

namespace JackcessDotNet.Util;

/// <summary>
/// Text taken to a Double or a Single, and a Double or a Single taken to text, as Access takes them (#124): the same
/// on every target, whatever the runtime's own parsing and formatting do.
/// <list type="bullet">
/// <item>Text is read as the runtime reads it - its forms and separators - with two forms Access reads besides
/// (<see cref="AsAccessReads"/>), and an exponent Access does not read refused; and then to the number Access stores
/// for it: the nearest double to the number its first 20 significant digits make, and the nearest single to the
/// number its first 12 make, a tie to the even significand, the digits after those left out. ACE 16 stores that
/// for text in an <c>INSERT</c>, as a literal and as a parameter, and DAO for a field's value and a property's
/// (measured: <c>tools/ace-text-to-float.ps1</c>). .NET Framework's own parse is not that in either kind of
/// process, nor .NET's, which rounds every digit.</item>
/// <item>A number is written as Access writes one in a Text column: rounded to 15 significant digits for a
/// double and 7 for a single, a half away from zero; written out unless it is 10^15 or more (10^7 for a single),
/// or has more than 15 places after the point (7), when it is written with an exponent of two digits or more:
/// 0.00001, 1E+15, 1.23456789012345E-05. .NET Framework writes 1E-05, and .NET the round-trip form,
/// 0.30000000000000004 where Access writes 0.3.</item>
/// </list>
/// </summary>
internal static class NumberText
{
    /// <summary>How many significant digits of text Access reads for a Double.</summary>
    internal const int DoubleDigitsRead = 20;

    /// <summary>How many significant digits of text Access reads for a Single.</summary>
    internal const int SingleDigitsRead = 12;

    /// <summary>
    /// The largest exponent Access reads in text, either way: text with a larger one, such as 1e-1073741820, is not
    /// a number to Access, whatever its digits (#138).
    /// </summary>
    internal const long ExponentRead = 1_073_741_819;

    /// <summary>
    /// The double Access stores for <paramref name="text"/>, which is read with <paramref name="styles"/> in the
    /// format of <paramref name="provider"/> (null: the current culture's), in the forms Access reads that the
    /// runtime does not (<see cref="AsAccessReads"/>). Text the runtime reads as NaN or an infinity by their symbols
    /// is that.
    /// </summary>
    /// <exception cref="FormatException">
    /// <paramref name="text"/> is not a number, or its exponent is past <see cref="ExponentRead"/>.
    /// </exception>
    /// <exception cref="OverflowException"><paramref name="text"/> is a number past what a double holds.</exception>
    internal static double ToDouble(string text, NumberStyles styles, IFormatProvider? provider)
    {
        if (Read(text, styles, provider, DoubleDigitsRead, out double symbol) is not { } number) return symbol;
        return number.Cut(DoubleDigitsRead).NearestDouble()
               ?? throw new OverflowException($"'{text}' is a number past what a Double holds.");
    }

    /// <summary>The single Access stores for <paramref name="text"/>, read as for <see cref="ToDouble"/>.</summary>
    /// <exception cref="FormatException">
    /// <paramref name="text"/> is not a number, or its exponent is past <see cref="ExponentRead"/>.
    /// </exception>
    /// <exception cref="OverflowException"><paramref name="text"/> is a number past what a single holds.</exception>
    internal static float ToSingle(string text, NumberStyles styles, IFormatProvider? provider)
    {
        if (Read(text, styles, provider, SingleDigitsRead, out double symbol) is not { } number) return (float)symbol;
        return number.Cut(SingleDigitsRead).NearestSingle()
               ?? throw new OverflowException($"'{text}' is a number past what a Single holds.");
    }

    /// <summary>
    /// The decimal <paramref name="text"/> is, read as for <see cref="ToDouble"/> but every digit kept, for a column
    /// of a whole number, a Currency or a Decimal. Access refuses a zero written with a power of ten - its exponent
    /// less the digits after the point - of <paramref name="zeroPowerRefused"/> or more ("0e10" for a Long Integer),
    /// as past the column, though it is 0; and so is it refused here.
    /// </summary>
    /// <exception cref="FormatException">
    /// <paramref name="text"/> is not a number, or its exponent is past <see cref="ExponentRead"/>.
    /// </exception>
    /// <exception cref="OverflowException">
    /// <paramref name="text"/> is a number past what a decimal holds, or a zero Access refuses.
    /// </exception>
    internal static decimal ToDecimal(string text, NumberStyles styles, IFormatProvider? provider, long zeroPowerRefused)
    {
        var info = NumberFormatInfo.GetInstance(provider);
        text = AsAccessReads(text, info);
        OverflowException? past = null;
        decimal value = 0;
        try { value = decimal.Parse(text, styles, info); }
        catch (OverflowException e) { past = e; }
        // Only whether the number is zero, its exponent and its places are wanted: one significant digit is kept, so
        // that text of any length is read in time in proportion to it.
        if (ExactNumber.TryRead(text, styles, info, out ExactNumber number, out long exponent, out long places, keep: 1))
        {
            RefuseExponent(text, exponent);
            if (number.IsZero && exponent - places >= zeroPowerRefused)
                throw new OverflowException($"'{text}' is a zero Access takes for a number past what the column holds.");
        }
        if (past is not null) throw past;
        return value;
    }

    // The white space Access reads before and after a number: OLE Automation's (VarR8FromStr and its kin), which
    // ACE's OLE DB provider and DAO read text for a number with: every character of the Basic Multilingual Plane
    // VarR8FromStr leaves out before and after "1.5", nine of them confirmed through ACE and DAO. The runtime's own
    // is the first two ranges.
    private static bool IsAccessWhite(char c)
        => c == ' ' || (c >= '\t' && c <= '\r')
           || (int)c is 0x85 or 0xA0 or 0x1680 or 0x180E or (>= 0x2000 and <= 0x200A) or 0x2028 or 0x2029 or 0x202F
                     or 0x205F or 0x3000;

    /// <summary>
    /// <paramref name="text"/> in a form the runtime reads, for two forms Access reads that it does not (measured with
    /// ACE 16 and 12 and DAO: <c>tools/ace-text-to-float.ps1 -Forms</c>, #138): white space before and after the
    /// number - a no-break space, U+202F, U+3000 and the other spaces Access takes - is left out, and an exponent
    /// written with d or D, as in 1.5d3, is read as one written with e or E. Other forms Access reads, such as
    /// &amp;H10 and white space between a sign and the digits, are left as they are, for the runtime to refuse.
    /// </summary>
    internal static string AsAccessReads(string text, NumberFormatInfo info)
    {
        int start = 0, end = text.Length;
        while (start < end && IsAccessWhite(text[start])) start++;
        while (end > start && IsAccessWhite(text[end - 1])) end--;
        if (start > 0 || end < text.Length) text = text.Substring(start, end - start);

        // A d after a digit or the decimal separator, with a digit after it or a sign and a digit: an exponent.
        for (int i = 1; i < text.Length - 1; i++)
        {
            char c = text[i];
            if (c != 'd' && c != 'D') continue;
            char before = text[i - 1];
            if (!(before >= '0' && before <= '9') && !EndsAt(text, i, info.NumberDecimalSeparator)
                && !EndsAt(text, i, info.CurrencyDecimalSeparator))
                continue;
            int after = i + 1;
            if (StartsAt(text, after, info.PositiveSign)) after += info.PositiveSign.Length;
            else if (StartsAt(text, after, info.NegativeSign)) after += info.NegativeSign.Length;
            else if (text[after] is '+' or '-') after++;
            if (after < text.Length && text[after] >= '0' && text[after] <= '9')
                return text.Substring(0, i) + (c == 'd' ? 'e' : 'E') + text.Substring(i + 1);
        }
        return text;
    }

    private static bool StartsAt(string text, int at, string value)
        => value.Length > 0 && at + value.Length <= text.Length && string.CompareOrdinal(text, at, value, 0, value.Length) == 0;

    private static bool EndsAt(string text, int at, string value)
        => value.Length > 0 && at >= value.Length && string.CompareOrdinal(text, at - value.Length, value, 0, value.Length) == 0;

    // Text whose exponent is past what Access reads is not a number to Access.
    private static void RefuseExponent(string text, long exponent)
    {
        if (exponent > ExponentRead || exponent < -ExponentRead)
            throw new FormatException($"'{text}' has an exponent past 1073741819 either way, which Access does not read.");
    }

    // The number of the first 'digits' significant digits of text, in the forms Access reads (AsAccessReads), cut
    // toward zero - read in time in proportion to the text, however long; or null, with the runtime's own number, for
    // text it reads as NaN or an infinity by their symbols - and for any text the digits are not read from to its
    // end, a form of a culture ExactNumber.TryRead does not follow, which is taken as the runtime takes it rather than
    // read in part. Whether it is a number at all is the runtime's to say: .NET Framework refuses one past a double's
    // range, which is a number all the same. An exponent past what Access reads is refused.
    private static ExactNumber? Read(string text, NumberStyles styles, IFormatProvider? provider, int digits, out double symbol)
    {
        var info = NumberFormatInfo.GetInstance(provider);
        text = AsAccessReads(text, info);
        bool past = false;
        try { symbol = double.Parse(text, styles, info); }
        catch (OverflowException)
        {
            symbol = double.NaN;
            past = true;
        }
        if (ExactNumber.TryRead(text, styles, info, out ExactNumber number, out long exponent, out _, keep: digits))
        {
            RefuseExponent(text, exponent);
            return number;
        }
        if (past) throw new OverflowException($"'{text}' is a number past what a Double holds.");
        return null;
    }

    /// <summary>
    /// <paramref name="value"/> as Access writes it in a Text column, in the format of
    /// <paramref name="provider"/> (null: the current culture's): its decimal separator and negative sign.
    /// </summary>
    internal static string Text(double value, IFormatProvider? provider)
    {
        long bits = BitConverter.DoubleToInt64Bits(value);
        if (double.IsNaN(value)) return bits < 0 ? "-nan(ind)" : "nan";
        if (double.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        return Text(ExactNumber.Of(value), 15, NumberFormatInfo.GetInstance(provider));
    }

    /// <summary><paramref name="value"/> as Access writes it in a Text column, as for a double.</summary>
    internal static string Text(float value, IFormatProvider? provider)
    {
        if (float.IsNaN(value)) return BitConverter.ToInt32(BitConverter.GetBytes(value), 0) < 0 ? "-nan(ind)" : "nan";
        if (float.IsInfinity(value)) return value > 0 ? "inf" : "-inf";
        return Text(ExactNumber.Of(value), 7, NumberFormatInfo.GetInstance(provider));
    }

    private static string Text(ExactNumber number, int precision, NumberFormatInfo info)
    {
        string sign = number.IsNegative ? info.NegativeSign : "";
        if (number.IsZero) return sign + "0";

        ExactNumber rounded = number.RoundedAway(precision);
        string digits = System.Numerics.BigInteger.Abs(rounded.Unscaled).ToString(CultureInfo.InvariantCulture);
        int exponent = rounded.Exponent;
        string point = info.NumberDecimalSeparator;

        // A number of 10^precision or more before it is rounded is written with an exponent, and so is one that
        // has more than 'precision' places after the point once it is rounded.
        if (number.Exponent >= precision || (exponent < 0 && -exponent - 1 + digits.Length > precision))
            return sign + digits.Substring(0, 1) + (digits.Length > 1 ? point + digits.Substring(1) : "")
                 + "E" + (exponent < 0 ? "-" : "+") + Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture);
        if (exponent < 0) return sign + "0" + point + new string('0', -exponent - 1) + digits;
        if (digits.Length <= exponent + 1) return sign + digits + new string('0', exponent + 1 - digits.Length);
        return sign + digits.Substring(0, exponent + 1) + point + digits.Substring(exponent + 1);
    }
}
