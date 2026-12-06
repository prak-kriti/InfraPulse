using System.Net;

namespace InfraPulse.IntegrationTests;

/// <summary>Own profile for every role, and administrator account monitoring.</summary>
[Collection(ApiCollection.Name)]
public class AccountTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpClient> AdminAsync()
    {
        var admin = factory.CreateClient();
        var login = await admin.PostJsonAsync("/api/auth/login", new { email = ApiFactory.AdminEmail, password = ApiFactory.AdminBootstrapPassword });
        string token;
        if (login.StatusCode == HttpStatusCode.OK)
        {
            admin.DefaultRequestHeaders.Authorization = new("Bearer", (await login.JsonAsync()).GetProperty("accessToken").GetString());
            var changed = await admin.PostJsonAsync("/api/auth/change-password", new { currentPassword = ApiFactory.AdminBootstrapPassword, newPassword = "Admin-Changed-2026" });
            token = (await changed.JsonAsync()).GetProperty("accessToken").GetString()!;
        }
        else
        {
            var again = await admin.PostJsonAsync("/api/auth/login", new { email = ApiFactory.AdminEmail, password = "Admin-Changed-2026" });
            token = (await again.JsonAsync()).GetProperty("accessToken").GetString()!;
        }
        admin.DefaultRequestHeaders.Authorization = new("Bearer", token);
        return admin;
    }

    [Theory]
    [InlineData("citizen3@infrapulse.example", "Citizen")]
    [InlineData("officer.light@infrapulse.example", "Officer")]
    [InlineData("worker.roads2@infrapulse.example", "FieldWorker")]
    public async Task Every_role_can_view_and_edit_its_own_profile(string email, string role)
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var client = await factory.ClientForAsync(email);
        var me = await (await client.GetAsync("/api/profile", Ct)).JsonAsync();
        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal(role, me.GetProperty("role").GetString());
        var originalName = me.GetProperty("fullName").GetString()!;

        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutJsonAsync("/api/profile", new { fullName = "X", phoneNumber = (string?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PutJsonAsync("/api/profile", new { fullName = originalName, phoneNumber = "call me" })).StatusCode);

        var saved = await client.PutJsonAsync("/api/profile", new { fullName = originalName + " Edited", phoneNumber = "+91 50000 00999" });
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var body = await saved.JsonAsync();
        Assert.Equal(originalName + " Edited", body.GetProperty("fullName").GetString());
        Assert.Equal("+91 50000 00999", body.GetProperty("phoneNumber").GetString());

        // Editing the profile does not end the session; role and email cannot be changed here.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/auth/me", Ct)).StatusCode);
        Assert.Equal(role, (await (await client.GetAsync("/api/profile", Ct)).JsonAsync()).GetProperty("role").GetString());
        await client.PutJsonAsync("/api/profile", new { fullName = originalName, phoneNumber = (string?)null });
    }

    [Fact]
    public async Task Admin_monitors_an_account_and_can_sign_it_out_everywhere()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var worker = await factory.ClientForAsync("worker.sanit1@infrapulse.example");
        var admin = await AdminAsync();

        var id = (await (await admin.GetAsync("/api/admin/users?search=worker.sanit1@infrapulse.example", Ct)).JsonAsync())
            .GetProperty("items")[0].GetProperty("id").GetGuid();
        var detail = await admin.GetAsync($"/api/admin/users/{id}", Ct);
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        var d = await detail.JsonAsync();
        Assert.Equal("FieldWorker", d.GetProperty("user").GetProperty("role").GetString());
        Assert.True(d.GetProperty("activeSessions").GetInt32() >= 1);
        Assert.Equal(System.Text.Json.JsonValueKind.String, d.GetProperty("lastSignInAt").ValueKind);
        Assert.Contains(d.GetProperty("workload").EnumerateArray(), w => w.GetProperty("label").GetString() == "Active assignments");
        Assert.Contains(d.GetProperty("recentActivity").EnumerateArray(), e => e.GetProperty("eventType").GetString() == "auth.login.succeeded");
        Assert.DoesNotContain("\"entityId\"", d.GetRawText()); // activity carries no record identifiers

        // Only administrators may monitor accounts.
        var officer = await factory.ClientForAsync("officer.roads@infrapulse.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await officer.GetAsync($"/api/admin/users/{id}", Ct)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostJsonAsync($"/api/admin/users/{id}/sign-out-everywhere", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await worker.GetAsync("/api/worker/assignments", Ct)).StatusCode);
        var after = await (await admin.GetAsync($"/api/admin/users/{id}", Ct)).JsonAsync();
        Assert.Equal(0, after.GetProperty("activeSessions").GetInt32());
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PostJsonAsync($"/api/admin/users/{id}/unlock", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/admin/users/{Guid.NewGuid()}", Ct)).StatusCode);
    }
}
