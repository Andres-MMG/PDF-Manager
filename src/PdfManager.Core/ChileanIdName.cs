using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace PdfManager.Core;

public static partial class ChileanIdName
{
    public static string? ConfirmPrintedName(string machineLine, string firstSurname, string secondSurname, string names)
    {
        if (!IsNamePart(firstSurname) || !IsNamePart(secondSurname) || !IsNamePart(names)) return null;

        // The TD1 name line has 30 positions, including padding, and can cut the last given name short.
        string Encode(string field) => RemoveDiacritics(field).ToUpperInvariant().Replace(' ', '<');
        string surnamePrefix = $"{Encode(firstSurname)}<{Encode(secondSurname)}<<";
        string printed = surnamePrefix + Encode(names);
        if (machineLine.Length != 30 || surnamePrefix.Length >= 29) return null;
        string expected = printed.PadRight(30, '<')[..30];
        int separatorErrors = 0;
        for (int i = 0; i < 30; i++)
        {
            if (expected[i] == machineLine[i]) continue;
            // A single misread filler between printed given names is harmless when every visible letter agrees.
            if (i <= surnamePrefix.Length || i >= printed.Length - 1 || expected[i] != '<' ||
                machineLine[i] is < 'A' or > 'Z' || ++separatorErrors > 1) return null;
        }
        if (printed.Length > 30 && printed.LastIndexOf('<') >= 28) return null;
        return $"{names} {firstSurname} {secondSurname}";
    }

    public static string? TryExtract(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        string[] lines = text.Replace("\r", "", StringComparison.Ordinal)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(CollapseWhitespace)
            .Where(static line => line.Length > 0)
            .ToArray();
        if (!IsIdentityCardHeading(string.Join(' ', lines))) return null;

        string? givenNames = FindUniqueField(lines, NamesLabel());
        string? combinedSurnames = FindUniqueField(lines, SurnamesLabel());
        string? firstSurname = FindUniqueField(lines, FirstSurnameLabel());
        string? secondSurname = FindUniqueField(lines, SecondSurnameLabel());
        if (!IsNamePart(givenNames) || (combinedSurnames is not null && (firstSurname is not null || secondSurname is not null))) return null;

        string? surnames = combinedSurnames ?? CombineSeparateSurnames(firstSurname, secondSurname);
        if (!IsNamePart(surnames)) return null;

        string fullName = $"{givenNames} {surnames}";
        return CountWords(fullName) >= 2 ? fullName : null;
    }

    private static string? FindUniqueField(IReadOnlyList<string> lines, Regex label)
    {
        var values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int index = 0; index < lines.Count; index++)
        {
            var match = label.Match(lines[index]);
            if (!match.Success) continue;

            var fieldLines = new List<string>();
            string inlineValue = CollapseWhitespace(match.Groups["value"].Value);
            if (inlineValue.Length > 0) fieldLines.Add(inlineValue);
            for (int next = index + 1; next < lines.Count && fieldLines.Count < 3 && !IsFieldHeader(lines[next]); next++)
                fieldLines.Add(lines[next]);

            string value = string.Join(' ', fieldLines);
            if (!IsNamePart(value)) return null;
            values.Add(value);
        }

        return values.Count == 1 ? values.Single() : null;
    }

    private static string? CombineSeparateSurnames(string? firstSurname, string? secondSurname) =>
        firstSurname is not null && secondSurname is not null ? $"{firstSurname} {secondSurname}" : null;

    private static bool IsIdentityCardHeading(string line)
    {
        string normalized = RemoveDiacritics(line).ToUpperInvariant();
        return normalized.Contains("CEDULA DE IDENTIDAD", StringComparison.Ordinal) ||
               normalized.Contains("CARNET DE IDENTIDAD", StringComparison.Ordinal);
    }

    private static bool IsFieldHeader(string line) => FieldHeader().IsMatch(RemoveDiacritics(line).ToUpperInvariant());

    private static bool IsNamePart(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 100 || value.Any(char.IsDigit)) return false;

        int words = 0;
        bool inWord = false;
        foreach (char character in value)
        {
            if (char.IsLetter(character))
            {
                if (!inWord) words++;
                inWord = true;
                continue;
            }

            inWord = false;
            if (character is not (' ' or '-' or '\'' or '’')) return false;
        }

        return words is >= 1 and <= 8;
    }

    private static int CountWords(string value) => value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static string CollapseWhitespace(string value) => Whitespace().Replace(value, " ").Trim();

    private static string RemoveDiacritics(string value)
    {
        var result = new StringBuilder(value.Length);
        foreach (char character in value.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark) result.Append(character);
        }
        return result.ToString().Normalize(NormalizationForm.FormC);
    }

    [GeneratedRegex(@"^\s*NOMBRES?\s*(?::|-)?\s*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NamesLabel();

    [GeneratedRegex(@"^\s*APELLIDOS?\s*(?::|-)?\s*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SurnamesLabel();

    [GeneratedRegex(@"^\s*PRIMER\s+APELLIDO\s*(?::|-)?\s*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FirstSurnameLabel();

    [GeneratedRegex(@"^\s*SEGUNDO\s+APELLIDO\s*(?::|-)?\s*(?<value>.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SecondSurnameLabel();

    [GeneratedRegex(@"^(?:NOMBRES?|APELLIDOS?|PRIMER\s+APELLIDO|SEGUNDO\s+APELLIDO|NACIONALIDAD|SEXO|FECHA(?:\s+DE)?\s+NACIMIENTO|RUN|RUT|NUMERO(?:\s+DE)?\s+DOCUMENTO|SERIE|FIRMA|DOMICILIO|EMISION|VENCIMIENTO|LUGAR(?:\s+DE)?\s+NACIMIENTO)\b")]
    private static partial Regex FieldHeader();

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();
}
