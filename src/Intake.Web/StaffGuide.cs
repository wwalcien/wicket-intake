namespace Intake.Web;

public static class StaffGuide
{
    public static string Phase(string? phase) => phase switch
    {
        "Draft" => "With the applicant",
        "Submitted" => "Ready for you",
        "ChangesRequested" => "Waiting on them",
        "Accepted" => "Accepted",
        "Withdrawn" => "Withdrawn",
        _ => string.IsNullOrWhiteSpace(phase) ? "In progress" : phase
    };

    public static string Headline(string phase, string name) => phase switch
    {
        "Submitted" => $"{name} is ready for you",
        "ChangesRequested" => $"Check what you asked {name}",
        "Accepted" => $"{name}'s intake is accepted",
        "Withdrawn" => $"{name}'s file was withdrawn",
        _ => $"{name} is still answering"
    };

    public static string Next(string phase, string name, int missing, int openRequests) => phase switch
    {
        "Submitted" => "Open the file, read the gaps, then accept the intake or ask for a change.",
        "ChangesRequested" => openRequests == 1
            ? "One request is still open. The applicant answers it, then you review again."
            : openRequests > 1
                ? $"{openRequests} requests are still open. The applicant answers them, then you review again."
                : $"You asked {name} for changes. Open the file to see what is still out.",
        "Accepted" => "The interview is accepted. Open the form pack when you want to fill the PDF.",
        "Withdrawn" => "Nothing else happens on a withdrawn file.",
        _ => missing == 1
            ? "One item is still missing. Open the file to see the gap."
            : missing > 1
                ? $"{missing} items are still missing. Open the file to see the gaps."
                : "The draft is on the desk. Open it to see the interview."
    };

    public static int Rank(string phase) => phase switch
    {
        "Submitted" => 0,
        "ChangesRequested" => 1,
        "Draft" => 2,
        "Accepted" => 3,
        _ => 4
    };
}
