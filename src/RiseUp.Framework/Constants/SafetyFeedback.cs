namespace RiseUp.Framework.Constants;

public static class SafetyFeedback
{
    public static string For(string? reason) => reason switch
    {
        "insufficient_content" => $"Write at least {BusinessRules.SubmissionMin} characters explaining the opportunity.",
        "misleading_financial_claim" => "Remove promises of guaranteed or risk-free returns and off-platform solicitation, then resubmit.",
        _ => "The content did not pass the safety check. Review the community guidelines, revise it and resubmit."
    };
}
