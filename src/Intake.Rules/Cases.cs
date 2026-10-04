namespace Intake.Rules;

public enum CasePhase
{
    Draft,
    Submitted,
    ChangesRequested,
    Accepted,
    Withdrawn
}

public enum FirmRole
{
    PlatformAdmin,
    FirmAdmin,
    Professional,
    Assistant,
    Applicant
}

public static class Commands
{
    public const string Save = "save";
    public const string Submit = "submit";
    public const string RequestChanges = "request-changes";
    public const string Accept = "accept";
    public const string Withdraw = "withdraw";
}

public abstract record Admission
{
    private Admission() { }
    public sealed record Stay(CasePhase Phase) : Admission;
    public sealed record Move(CasePhase From, CasePhase To) : Admission;
    public sealed record Deny(string Reason) : Admission;
}

public static class CaseRules
{
    public static Admission Admit(CasePhase phase, FirmRole role, string command)
    {
        if (!RoleAllows(role, command))
            return new Admission.Deny("This role cannot do that.");

        return command switch
        {
            Commands.Save => phase is CasePhase.Draft or CasePhase.ChangesRequested
                ? new Admission.Stay(phase)
                : new Admission.Deny("Answers can be saved while the file is in draft or changes have been requested."),
            Commands.Submit => phase switch
            {
                CasePhase.Draft or CasePhase.ChangesRequested => new Admission.Move(phase, CasePhase.Submitted),
                CasePhase.Submitted => new Admission.Stay(phase),
                _ => new Admission.Deny("This file cannot be submitted from its current phase.")
            },
            Commands.RequestChanges => phase switch
            {
                CasePhase.Submitted => new Admission.Move(phase, CasePhase.ChangesRequested),
                CasePhase.ChangesRequested => new Admission.Stay(phase),
                _ => new Admission.Deny("Ask for changes after the applicant has submitted.")
            },
            Commands.Accept => phase switch
            {
                CasePhase.Submitted => new Admission.Move(phase, CasePhase.Accepted),
                CasePhase.Accepted => new Admission.Stay(phase),
                _ => new Admission.Deny("Accept a file after it has been submitted.")
            },
            Commands.Withdraw => phase switch
            {
                CasePhase.Draft or CasePhase.Submitted or CasePhase.ChangesRequested => new Admission.Move(phase, CasePhase.Withdrawn),
                CasePhase.Withdrawn => new Admission.Stay(phase),
                _ => new Admission.Deny("An accepted file is not withdrawn from here.")
            },
            _ => new Admission.Deny("Unknown command.")
        };
    }

    public static CasePhase Next(Admission admission, CasePhase current) => admission switch
    {
        Admission.Stay stay => stay.Phase,
        Admission.Move move => move.To,
        Admission.Deny => current,
        _ => current
    };

    private static bool RoleAllows(FirmRole role, string command)
    {
        if (role == FirmRole.PlatformAdmin)
            return false;
        if (command == Commands.RequestChanges || command == Commands.Accept)
            return role is FirmRole.Professional or FirmRole.FirmAdmin;
        if (command == Commands.Save)
            return role is FirmRole.Applicant or FirmRole.Professional or FirmRole.Assistant or FirmRole.FirmAdmin;
        if (command == Commands.Submit || command == Commands.Withdraw)
            return role is FirmRole.Applicant or FirmRole.Professional or FirmRole.FirmAdmin;
        return false;
    }
}
