using Microsoft.EntityFrameworkCore;
using RiseUp.Entities.Abstractions;
using RiseUp.Entities.Common;
using RiseUp.Entities.Connections;
using RiseUp.Entities.Conversations;
using RiseUp.Entities.Media;
using RiseUp.Entities.Pitching;
using RiseUp.Entities.Profiles;
using RiseUp.Entities.Social;

namespace RiseUp.DataAccess.Repositories;

public sealed class MeetingRepository(RiseUpDbContext db) : Repository<Meeting>(db), IMeetingRepository
{
    // Decisions use a conditional update so two simultaneous replies cannot both win.
    public override Task<Meeting?> GetByIdAsync(int id, CancellationToken ct = default) =>
        Set.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, ct);

    public async Task<bool> TryTransitionAsync(int id, MeetingStatus expected, MeetingStatus next, DateTime? confirmedSlotUtc,
        DateTime now, CancellationToken ct) =>
        await Set.Where(m => m.Id == id && m.Status == expected)
            .ExecuteUpdateAsync(update => update.SetProperty(m => m.Status, next)
                .SetProperty(m => m.ConfirmedSlotUtc, confirmedSlotUtc)
                .SetProperty(m => m.UpdatedAtUtc, now), ct) == 1;

    public async Task<IReadOnlyList<Meeting>> ListForConversationAsync(int conversationId, CancellationToken ct = default) =>
        await Set.AsNoTracking().Where(m => m.ConversationId == conversationId).OrderByDescending(m => m.CreatedAtUtc).ThenByDescending(m => m.Id).ToListAsync(ct);
}
