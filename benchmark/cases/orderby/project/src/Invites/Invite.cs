namespace Invites;

public class Invite
{
    public int Id { get; set; }
    public required string Vault { get; set; }
    public required string Invitee { get; set; }
    public bool Pending { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}
