using Invites;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

public class InvitesDbTests
{
    [Fact]
    public void Saves_and_reads_an_invite()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        var options = new DbContextOptionsBuilder<InvitesDb>().UseSqlite(connection).Options;
        using (var db = new InvitesDb(options))
        {
            db.Database.EnsureCreated();
            db.Invites.Add(new Invite { Invitee = "ana", Pending = true, CreatedAt = DateTimeOffset.UnixEpoch });
            db.SaveChanges();
        }
        using var again = new InvitesDb(options);
        Assert.Equal("ana", again.Invites.Single().Invitee);
    }
}
