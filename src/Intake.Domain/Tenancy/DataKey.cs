namespace Intake.Domain.Tenancy;

/// <summary>Path keys with a trailing dot, so "1.1." does not match "1.10.".</summary>
public static class DataKey
{
    public const string Platform = "1.";

    public static bool IsValid(string? dataKey)
    {
        if (string.IsNullOrWhiteSpace(dataKey) || dataKey.Length > 64 || !dataKey.EndsWith('.'))
            return false;
        var body = dataKey[..^1];
        if (body.Length == 0)
            return false;
        foreach (var part in body.Split('.'))
        {
            if (part.Length == 0 || !part.All(char.IsDigit))
                return false;
            if (part.Length > 1 && part[0] == '0')
                return false;
        }

        return true;
    }

    public static string Child(string parent, int number)
    {
        if (!IsValid(parent) || number < 1)
            throw new ArgumentOutOfRangeException(nameof(number));
        return parent + number.ToString() + ".";
    }

    public static int NextChild(IEnumerable<string> keys, string parent)
    {
        var max = 0;
        foreach (var key in keys)
        {
            if (string.IsNullOrEmpty(key) || !key.StartsWith(parent, StringComparison.Ordinal) || key.Length <= parent.Length)
                continue;
            var rest = key[parent.Length..].TrimEnd('.');
            if (rest.Contains('.') || !int.TryParse(rest, out var number))
                continue;
            if (number > max)
                max = number;
        }

        return max + 1;
    }
}
