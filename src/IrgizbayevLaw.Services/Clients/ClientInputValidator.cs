using System.Text.RegularExpressions;

namespace IrgizbayevLaw.Services.Clients;

public sealed record ClientInput(string FullName, string? Iin, string? BirthDate, string? Address);
public sealed record ValidationIssue(string Field, string Message);

/// <summary>Validates client input before it is persisted. Optional fields remain optional.</summary>
public static partial class ClientInputValidator
{
    public static IReadOnlyList<ValidationIssue> Validate(ClientInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var issues = new List<ValidationIssue>();
        if (string.IsNullOrWhiteSpace(input.FullName))
            issues.Add(new("FullName", "Укажите ФИО клиента."));
        else if (input.FullName.Trim().Length > 300)
            issues.Add(new("FullName", "ФИО не должно превышать 300 символов."));

        var iin = input.Iin?.Trim();
        if (!string.IsNullOrEmpty(iin) && (!IinPattern().IsMatch(iin) || !HasValidIinDate(iin)))
            issues.Add(new("Iin", "ИИН должен содержать 12 цифр и иметь допустимую дату рождения."));

        if (!string.IsNullOrWhiteSpace(input.BirthDate) &&
            !DateOnly.TryParseExact(input.BirthDate, "yyyy-MM-dd", out _))
            issues.Add(new("BirthDate", "Дата рождения должна быть в формате ГГГГ-ММ-ДД."));

        return issues;
    }

    private static bool HasValidIinDate(string iin)
    {
        var year = int.Parse(iin[..2]);
        var month = int.Parse(iin.Substring(2, 2));
        var day = int.Parse(iin.Substring(4, 2));
        var century = iin[6] switch { '1' or '2' => 1800, '3' or '4' => 1900, '5' or '6' => 2000, _ => 0 };
        if (century == 0) return false;
        try { _ = new DateOnly(century + year, month, day); return true; }
        catch (ArgumentOutOfRangeException) { return false; }
    }

    [GeneratedRegex("^[0-9]{12}$", RegexOptions.CultureInvariant)]
    private static partial Regex IinPattern();
}
