using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Anton.Utilities.Wrappers;

namespace MoodleTestGen;

[StructLayout(LayoutKind.Sequential, Pack = 1, Size = 2)]
public readonly record struct LanguageCode : ISpanFormattable
{
    public byte First { get; }
    public byte Second { get; }

    public LanguageCode(byte first, byte second)
    {
        Debug.Assert(IsLowerAsciiLetter(first));
        Debug.Assert(IsLowerAsciiLetter(second));
        First = first;
        Second = second;
    }

    public static LanguageCode Parse(ReadOnlySpan<char> value)
    {
        if (!TryParse(value, out var code))
        {
            throw new FormatException("Language code must be exactly two ASCII letters.");
        }
        return code;
    }

    public static bool TryParse(ReadOnlySpan<char> value, out LanguageCode code)
    {
        if (value.Length == 2 && IsAsciiLetter(value[0]) && IsAsciiLetter(value[1]))
        {
            code = new(
                first: (byte) char.ToLowerInvariant(value[0]),
                second: (byte) char.ToLowerInvariant(value[1]));
            return true;
        }
        code = default;
        return false;
    }

    public override string ToString()
    {
        return string.Create(2, this, static (chars, code) =>
        {
            chars[0] = (char) code.First;
            chars[1] = (char) code.Second;
        });
    }

    public string ToString(string? format, IFormatProvider? formatProvider) => ToString();

    public bool TryFormat(Span<char> destination, out int charsWritten, ReadOnlySpan<char> format,
        IFormatProvider? provider)
    {
        if (destination.Length < 2)
        {
            charsWritten = 0;
            return false;
        }
        destination[0] = (char) First;
        destination[1] = (char) Second;
        charsWritten = 2;
        return true;
    }

    private static bool IsAsciiLetter(char value) => value is >= 'a' and <= 'z' or >= 'A' and <= 'Z';
    private static bool IsLowerAsciiLetter(byte value) => value is >= (byte) 'a' and <= (byte) 'z';
}

[Wrapper(OptionalType = typeof(OptionalLanguage))]
public readonly partial record struct Language(LanguageCode Value)
{
    public static Language En => new(LanguageCode.Parse("en"));
    public static Language Ro => new(LanguageCode.Parse("ro"));
    public static Language Ru => new(LanguageCode.Parse("ru"));

    public static Language Parse(string value) => new(LanguageCode.Parse(value));

    public static bool TryParse(string? value, out Language language)
    {
        if (value is not null && LanguageCode.TryParse(value, out var code))
        {
            language = new(code);
            return true;
        }
        language = default;
        return false;
    }
}

public readonly partial record struct OptionalLanguage;

/// <example>
/// <code>
/// extension(Language) { public static Language De =&gt; Language.Parse("de"); }
/// </code>
/// </example>
