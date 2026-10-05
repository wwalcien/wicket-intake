using Intake.Rules;

namespace Intake.Web;

public sealed class DraftPanel
{
    public required DraftRules.Batch Batch { get; init; }
    public bool Interactive { get; init; }
    public IReadOnlyDictionary<string, DraftRules.AnswerState> States { get; init; } =
        new Dictionary<string, DraftRules.AnswerState>(StringComparer.Ordinal);
}
