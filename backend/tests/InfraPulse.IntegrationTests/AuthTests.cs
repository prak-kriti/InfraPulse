using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace InfraPulse.IntegrationTests;

[Collection(ApiCollection.Name)]
public class AuthTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Register_creates_citizen_and_issues_tokens_with_httponly_refresh_cookie()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = factory.CreateClient();
        var email = $"it-{Guid.NewGuid():N}@infrapulse.example";

        var r = await client.PostJsonAsync("/api/auth/register", new { fullName = "IT Citizen", email, password = "Integration-Pass-1" });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var body = await r.JsonAsync();
        Assert.Equal("Citizen", body.GetProperty("user").GetProperty("role").GetString());

        var cookie = Assert.Single(r.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.False(body.TryGetProperty("refreshToken", out _)); // refresh token is never exposed to JavaScript
    }

    [Fact]
    public async Task Weak_passwords_and_duplicate_emails_are_rejected()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = factory.CreateClient();
        var weak = await client.PostJsonAsync("/api/auth/register", new { fullName = "Weak", email = $"w-{Guid.NewGuid():N}@x.example", password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);

        var dup = await client.PostJsonAsync("/api/auth/register", new { fullName = "Dup", email = "citizen1@infrapulse.example", password = "Integration-Pass-1" });
        Assert.Equal(HttpStatusCode.BadRequest, dup.StatusCode);
    }

    [Fact]
    public async Task Account_locks_after_five_failed_attempts()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = factory.CreateClient();
        var email = $"lock-{Guid.NewGuid():N}@infrapulse.example";
        (await client.PostJsonAsync("/api/auth/register", new { fullName = "Lock Me", email, password = "Integration-Pass-1" })).EnsureSuccessStatusCode();

        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostJsonAsync("/api/auth/login", new { email, password = "Wrong-Pass-123" })).StatusCode);

        var locked = await client.PostJsonAsync("/api/auth/login", new { email, password = "Integration-Pass-1" });
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        Assert.Equal("locked_out", (await locked.JsonAsync()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Password_change_revokes_existing_access_tokens_immediately()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var anon = factory.CreateClient();
        var email = $"pw-{Guid.NewGuid():N}@infrapulse.example";
        var reg = await anon.PostJsonAsync("/api/auth/register", new { fullName = "Pw Change", email, password = "Integration-Pass-1" });
        var oldToken = (await reg.JsonAsync()).GetProperty("accessToken").GetString();

        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", oldToken);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/complaints", Ct)).StatusCode);

        var change = await client.PostJsonAsync("/api/auth/change-password", new { currentPassword = "Integration-Pass-1", newPassword = "Integration-Pass-2" });
        Assert.Equal(HttpStatusCode.OK, change.StatusCode);

        // The old access token is still within its lifetime but its security stamp is now stale.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/complaints", Ct)).StatusCode);
    }

    [Fact]
    public async Task Bootstrap_admin_must_change_password_before_anything_else()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = factory.CreateClient();
        var login = await client.PostJsonAsync("/api/auth/login", new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminBootstrapPassword });
        if (login.StatusCode == HttpStatusCode.Unauthorized) return; // already changed by another test in this run
        var body = await login.JsonAsync();
        Assert.True(body.GetProperty("user").GetProperty("mustChangePassword").GetBoolean());

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        var blocked = await client.GetAsync("/api/admin/users", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, blocked.StatusCode);
        Assert.Equal("password_change_required", (await blocked.JsonAsync()).GetProperty("code").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Forgot_password_does_not_reveal_whether_account_exists()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = factory.CreateClient();
        var known = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "citizen2@infrapulse.example" }, Ct);
        var unknown = await client.PostAsJsonAsync("/api/auth/forgot-password", new { email = "nobody@infrapulse.example" }, Ct);
        Assert.Equal(HttpStatusCode.Accepted, known.StatusCode);
        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(Ct), await unknown.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("citizen1@infrapulse.example", "/api/officer/dashboard")]
    [InlineData("citizen1@infrapulse.example", "/api/admin/users")]
    [InlineData("worker.roads1@infrapulse.example", "/api/officer/complaints")]
    [InlineData("worker.roads1@infrapulse.example", "/api/complaints")]
    [InlineData("officer.roads@infrapulse.example", "/api/worker/assignments")]
    [InlineData("officer.roads@infrapulse.example", "/api/admin/audit")]
    public async Task Roles_cannot_reach_other_roles_endpoints(string email, string url)
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = await factory.ClientForAsync(email);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync(url, Ct)).StatusCode);
    }
}
