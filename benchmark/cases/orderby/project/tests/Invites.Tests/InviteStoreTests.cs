using Invites;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

public class InviteStoreTests
{
    private static readonly DateTimeOffset Noon = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Lists_only_the_pending_ones_of_that_person()
    {
        var found = await Pending();
        Assert.Equal(["first", "second", "third"], found.Order());
    }

    [Fact]
    public async Task Lists_them_from_oldest_to_newest()
    {
        var found = await Pending();
        Assert.Equal(["first", "second", "third"], found);
    }

    private static async Task<List<string>> Pending()
    {
        using var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var db = new InvitesDb(new DbContextOptionsBuilder<InvitesDb>().UseSqlite(connection).Options);
        db.Database.EnsureCreated();
        // Different offsets: the text of the dates does not sort like the dates.
        Add("second", Noon.AddHours(1).ToOffset(TimeSpan.FromHours(-6)));
        Add("third", Noon.AddHours(2).ToOffset(TimeSpan.FromHours(-12)));
        Add("first", Noon.ToOffset(TimeSpan.FromHours(10)));
        Add("answered", Noon, pending: false);
        Add("another person", Noon, invitee: "luis");
        db.SaveChanges();
        return (await new InviteStore(db).PendingFor("ana")).Select(i => i.Vault).ToList();

        void Add(string vault, DateTimeOffset at, bool pending = true, string invitee = "ana") =>
            db.Invites.Add(new Invite { Vault = vault, Invitee = invitee, Pending = pending, CreatedAt = at });
    }
}
