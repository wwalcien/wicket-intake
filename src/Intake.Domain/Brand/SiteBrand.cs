namespace Intake.Domain.Brand;

public static class SiteBrand
{
    public static bool IsHex(string? value) =>
        value is { Length: 7 } && value[0] == '#' && value[1..].All(Uri.IsHexDigit);
}
