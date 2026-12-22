using Microsoft.EntityFrameworkCore;

namespace Invites;

public class InviteStore(InvitesDb db)
{
    /// <summary>The pending invites of a person.</summary>
    public async Task<List<Invite>> PendingFor(string invitee) =>
        await db.Invites.AsNoTracking()
            .Where(i => i.Invitee == invitee && i.Pending)
            .OrderBy(i => i.CreatedAt)
            .ToListAsync();
}
