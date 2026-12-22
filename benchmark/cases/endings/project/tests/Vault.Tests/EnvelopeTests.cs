using Vault;

public class EnvelopeTests
{
    [Fact]
    public void The_key_version_travels_with_the_envelope()
    {
        var envelope = new Envelope("v1", KeyVersion: 2, "abc");
        var ring = new KeyRing();
        ring.Add(2, "key two");
        var pending = new Pending();
        pending.Add(envelope);
        Assert.Equal(2, envelope.KeyVersion);
        Assert.True(envelope.IsCurrent(2));
        Assert.Equal("key two", ring.For(envelope));
        Assert.Equal(1, pending.Old(3));
    }
}
