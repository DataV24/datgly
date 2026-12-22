using Microsoft.EntityFrameworkCore;

namespace Invites;

public class InvitesDb(DbContextOptions<InvitesDb> options) : DbContext(options)
{
    public DbSet<Invite> Invites => Set<Invite>();
}
