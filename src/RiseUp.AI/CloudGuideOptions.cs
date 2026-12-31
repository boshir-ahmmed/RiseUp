namespace RiseUp.AI;

/// <summary>Settings under Ai:Cloud. Off unless Enabled is true, because questions leave the server and each one costs money.</summary>
public sealed class CloudGuideOptions
{
    public bool Enabled { get; set; }
    /// <summary>Keep this in user secrets or the environment. When empty, the SDK uses ANTHROPIC_API_KEY or an `ant auth login` sign-in.</summary>
    public string? ApiKey { get; set; }
    public string Model { get; set; } = "claude-opus-5-6";
    /// <summary>Answers for everyone together in one UTC day. Later questions get the prepared guides.</summary>
    public int DailyLimit { get; set; } = 200;
    /// <summary>Answers for one signed-in person in a day. Guests share twice this number.</summary>
    public int MemberDailyLimit { get; set; } = 30;
}
