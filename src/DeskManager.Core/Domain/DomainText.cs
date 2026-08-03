using System.Globalization;

namespace DeskManager.Core.Domain;

public static class DomainText
{
    public static string NormalizeRequired(string? value, int maximumCharacters, string fieldName)
    {
        var normalized = value?.Trim() ?? string.Empty;
        var characterCount = StringInfo.ParseCombiningCharacters(normalized).Length;

        if (characterCount is < 1 || characterCount > maximumCharacters)
        {
            throw new DomainRuleException(
                DomainErrorCodes.ValidationFailed,
                $"{fieldName} must contain between 1 and {maximumCharacters} Unicode characters after trimming.");
        }

        return normalized;
    }

    public static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
