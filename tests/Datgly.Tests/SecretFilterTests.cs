using Datgly.Core;

namespace Datgly.Tests;

public class SecretFilterTests
{
    // Fake values, split so that secret scanners (GitHub push protection, gitleaks) do not flag this file.
    private const string R20 = "a1B2c3D4e5F6g7H8i9J0";
    private const string R36 = "a1B2c3D4e5F6g7H8i9J0k1L2m3N4o5P6q7R8";

    public static TheoryData<string, string> KnownShapes => new()
    {
        { "sk_" + "live_" + R20, "Stripe key" },
        { "rk_" + "test_" + R20, "Stripe key" },
        { "xo" + "xb-1234567890-" + R20, "Slack token" },
        { "AI" + "za" + "SyA1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q", "Google API key" },
        { "ey" + "JhbGciOiJIUzI1NiJ9.ey" + "JzdWIiOiIxMjM0NTY3ODkwIn0.dozjgNryP4J3jVmNHl0w5N_XgL0n3I9PlFUP0THsR8U", "JWT" },
        { "DefaultEndpointsProtocol=https;AccountName=x;Account" + "Key=" + R36 + "==", "Azure key" },
        { "Endpoint=sb://x.servicebus.windows.net/;SharedAccess" + "Key=" + R36, "Azure key" },
        { "postgres://admin:" + "s3cr3tPw@db.example.com:5432/app", "user:password@ in a URL" },
        { "https://deploy:" + "abc123@github.com/org/repo.git", "user:password@ in a URL" },
        { "gl" + "pat-" + R20, "GitLab token" },
        { "np" + "m_" + R36, "npm token" },
        { "gh" + "p_" + R36, "GitHub token" },
        { "gh" + "s_" + R36, "GitHub token" },
        { "AS" + "IA" + "IOSFODNN7EXAMPLE", "AWS key" },
        { "https://hooks.slack.com/" + "services/T00000000/B00000000/" + R20, "Slack webhook" },
        { "Password=" + "hunter2", "password=" },
    };

    [Theory]
    [MemberData(nameof(KnownShapes))]
    public void KnownShapes_AreFound_AndTheSecretIsNotEchoed(string secret, string kind)
    {
        Assert.Equal(kind, SecretFilter.Find("Fixed it by setting " + secret + " in the config"));
        var ex = Assert.Throws<AttemptValidationException>(() => SecretFilter.Check(Rec("Used " + secret)));
        Assert.Contains($"({kind})", ex.Message);
        Assert.DoesNotContain(secret, ex.Message);
    }

    [Theory]
    [InlineData("postgres://user:***@localhost/app")]
    [InlineData("postgres://user:<password>@localhost/app")]
    [InlineData("postgres://user:${DB_PASSWORD}@localhost/app")]
    [InlineData("https://github.com/org/repo.git")]
    [InlineData("Background task-runner kept the file open; the bearer of the lock never released it")]
    [InlineData("Set sk_max to 5 and use the desk-lamp layout")]
    [InlineData("Upgraded npm_config_cache and the eyJ prefix check")]
    [InlineData("Added index on Products.CategoryId; commit 3f9a1c2b7d8e4f6a9b0c1d2e3f4a5b6c7d8e9f0a")]
    public void HarmlessText_IsNotFlagged(string text)
    {
        Assert.Null(SecretFilter.Find(text));
        SecretFilter.CheckForPublish(Rec(text));
    }

    [Theory]
    [InlineData("api_key = \"Zx8Kq2Lm9Rt4Vw7Yb3Nc\"")]
    [InlineData("\"client_secret\": \"Qm4Xr8Tz2Kp6Wn9Ls3Hv\"")]
    [InlineData("used token Pq7Rs2Tu9Vw4Xy8Za3Bc6De1Fg5Hi0Jk3Lm")]
    public void RandomValues_AreOnlyRejectedWhenPublishing(string text)
    {
        SecretFilter.Check(Rec(text));
        var ex = Assert.Throws<AttemptValidationException>(() => SecretFilter.CheckForPublish(Rec(text)));
        Assert.Contains("high-entropy", ex.Message);
    }

    [Theory]
    [InlineData("api_key = \"your-api-key-goes-here\"")]
    [InlineData("token: aaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("integrity sha512-Zx8Kq2Lm9Rt4Vw7Yb3NcQm4Xr8Tz2Kp6Wn9Ls3HvPq7Rs2Tu9Vw4Xy8Za3Bc")]
    [InlineData("record id 019b2f3c-8d4e-7a1b-9c2d-3e4f5a6b7c8d")]
    [InlineData("Microsoft.Extensions.DependencyInjection.Abstractions")]
    public void LowEntropyOrKnownSafeValues_ArePublished(string text) =>
        SecretFilter.CheckForPublish(Rec(text));

    [Fact]
    public void Entropy_OfRepeatedCharacter_IsZero_AndOfRandomKey_IsHigh()
    {
        Assert.Equal(0, SecretFilter.Entropy("aaaaaaaa"));
        Assert.True(SecretFilter.Entropy(R36) > SecretFilter.TokenEntropy);
    }

    private static AttemptRecord Rec(string cause) => new()
    {
        Goal = "Fix the build",
        Attempt = "Changed the config",
        Outcome = AttemptOutcome.Worked,
        Cause = cause,
    };
}
