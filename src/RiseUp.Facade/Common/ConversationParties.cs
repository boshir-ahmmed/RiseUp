using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Investors;
using RiseUp.Entities.Startups;

namespace RiseUp.Facade.Common;

/// <summary>Resolve account closure from the current profiles, even for messages saved before closure.</summary>
internal sealed record ConversationParties(Startup? Startup, InvestorProfile? Investor)
{
    public static async Task<ConversationParties> LoadAsync(Conversation chat, IStartupRepository startups,
        IInvestorRepository investors, CancellationToken ct) =>
        new(await startups.GetByIdAsync(chat.StartupId, ct), await investors.GetByIdAsync(chat.InvestorId, ct));

    public bool StartupClosed => Startup is not { IsDeleted: false };
    public bool InvestorClosed => Investor is not { IsDeleted: false };
    public bool Closed => StartupClosed || InvestorClosed;
    public bool AuthorClosed(MemberKind kind) => kind == MemberKind.Investor ? InvestorClosed : StartupClosed;
    public string Title(Actor viewer) => viewer.IsInvestor ? Startup?.Name ?? "Startup" : Investor?.DisplayName ?? "Investor";
}
