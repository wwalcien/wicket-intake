using Intake.Rules;

namespace Intake.Web;

public static class Posts
{
    public static Dictionary<string, string> Answers(IFormCollection form)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var key in form.Keys)
        {
            if (!key.StartsWith("q.", StringComparison.Ordinal))
                continue;
            var name = key[2..];
            if (CanonicalKey.IsValid(name))
                map[name] = form[key].ToString();
        }
        return map;
    }
}
