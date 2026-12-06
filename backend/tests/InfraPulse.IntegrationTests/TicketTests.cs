using System.Net;
using System.Text.Json;

namespace InfraPulse.IntegrationTests;

/// <summary>Admin ticket dashboard (de-identified, BR-37), handling-officer routing and officer call logging.</summary>
[Collection(ApiCollection.Name)]
public class TicketTests(ApiFactory factory)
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

    private static async Task<Guid> UserIdAsync(HttpClient admin, string email) =>
        (await (await admin.GetAsync($"/api/admin/users?search={Uri.EscapeDataString(email)}", Ct)).JsonAsync())
            .GetProperty("items")[0].GetProperty("id").GetGuid();

    private async Task<Guid> SubmitPotholeAsync(string title)
    {
        var citizen = await factory.ClientForAsync("citizen1@infrapulse.example");
        var lookups = await (await citizen.GetAsync("/api/lookups", Ct)).JsonAsync();
        var category = lookups.GetProperty("categories").EnumerateArray().First(c => c.GetProperty("name").GetString() == "Pothole");
        var ward = lookups.GetProperty("wards").EnumerateArray().First(w => w.GetProperty("name").GetString()!.Contains("Hazratganj"));
        var r = await citizen.PostJsonAsync("/api/complaints", new
        {
            title, description = "Integration test ticket (synthetic).",
            categoryId = category.GetProperty("id").GetInt32(), wardId = ward.GetProperty("id").GetInt32(),
            latitude = 26.8505, longitude = 80.9475,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await r.JsonAsync()).GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task Admin_dashboard_routes_ticket_and_handling_officer_logs_calls()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        const string title = "IT routing secret title";
        var id = await SubmitPotholeAsync(title);
        var admin = await AdminAsync();

        // Dashboard and list are de-identified references only.
        var dash = await (await admin.GetAsync("/api/admin/tickets/dashboard", Ct)).JsonAsync();
        Assert.True(dash.GetProperty("unassigned").GetInt32() >= 1);
        Assert.Contains(dash.GetProperty("byDepartment").EnumerateArray(), d => d.GetProperty("department").GetString() == "Roads & Footpaths");

        var list = await admin.GetAsync("/api/admin/tickets?unassigned=true&pageSize=100", Ct);
        var raw = await list.Content.ReadAsStringAsync(Ct);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.DoesNotContain(title, raw);                      // no complaint title
        Assert.DoesNotContain("Integration test ticket", raw);  // no description
        Assert.DoesNotContain("Citizen Asha", raw);             // no citizen identity
        Assert.DoesNotContain("50000", raw);                    // no phone numbers
        Assert.DoesNotContain("latitude", raw, StringComparison.OrdinalIgnoreCase);
        var ticket = (await list.JsonAsync()).GetProperty("items").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == id);
        Assert.Equal("Roads & Footpaths", ticket.GetProperty("department").GetString());
        Assert.Contains("Hazratganj", ticket.GetProperty("ward").GetString());

        // Routing: only an active officer of the ticket's own department.
        var waterOfficer = await UserIdAsync(admin, "officer.water@infrapulse.example");
        var roadsOfficer = await UserIdAsync(admin, "officer.roads@infrapulse.example");
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutJsonAsync($"/api/admin/tickets/{id}/handling-officer", new { officerId = waterOfficer })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutJsonAsync($"/api/admin/tickets/{id}/handling-officer", new { officerId = roadsOfficer })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutJsonAsync($"/api/admin/tickets/{id}/handling-officer", new { officerId = roadsOfficer })).StatusCode);

        // Routing still gives the administrator no complaint access (BR-37).
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync($"/api/officer/complaints/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostJsonAsync($"/api/officer/complaints/{id}/calls", new { outcome = "Answered" })).StatusCode);

        // The handling officer sees the ticket in "my tickets", sees the citizen's phone and logs a call.
        var officer = await factory.ClientForAsync("officer.roads@infrapulse.example");
        var mine = await (await officer.GetAsync("/api/officer/complaints?mine=true&pageSize=100", Ct)).JsonAsync();
        Assert.Contains(mine.GetProperty("items").EnumerateArray(), c => c.GetProperty("id").GetGuid() == id);
        var detail = await (await officer.GetAsync($"/api/officer/complaints/{id}", Ct)).JsonAsync();
        Assert.Equal("+91 50000 00101", detail.GetProperty("citizenPhone").GetString());
        Assert.True(detail.GetProperty("canLogCalls").GetBoolean());
        Assert.Equal("Officer Rhea Roads", detail.GetProperty("handlingOfficerName").GetString());

        var call = await officer.PostJsonAsync($"/api/officer/complaints/{id}/calls", new { outcome = "Answered", notes = "Confirmed exact spot near the bus stop." });
        Assert.Equal(HttpStatusCode.Created, call.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await officer.PostJsonAsync($"/api/officer/complaints/{id}/calls", new { outcome = "Answered", notes = new string('x', 1001) })).StatusCode);

        // Officers of other departments cannot see or call about the ticket.
        var waterClient = await factory.ClientForAsync("officer.water@infrapulse.example");
        Assert.Equal(HttpStatusCode.NotFound, (await waterClient.PostJsonAsync($"/api/officer/complaints/{id}/calls", new { outcome = "Answered" })).StatusCode);

        // The citizen sees that the municipality called (time + outcome) but not the notes or the officer's name.
        var citizen = await factory.ClientForAsync("citizen1@infrapulse.example");
        var mineCitizen = await (await citizen.GetAsync($"/api/complaints/{id}", Ct)).JsonAsync();
        var calls = mineCitizen.GetProperty("officerCalls");
        Assert.Equal(1, calls.GetArrayLength());
        Assert.Equal("Answered", calls[0].GetProperty("outcome").GetString());
        Assert.DoesNotContain("Confirmed exact spot", mineCitizen.GetRawText());
        Assert.DoesNotContain("Rhea", mineCitizen.GetRawText());

        // The admin list reflects the call count, and the audit trail carries no call notes.
        var after = (await (await admin.GetAsync($"/api/admin/tickets?number={detail.GetProperty("complaintNumber").GetString()}", Ct)).JsonAsync())
            .GetProperty("items")[0];
        Assert.Equal(1, after.GetProperty("callCount").GetInt32());
        Assert.Equal("Officer Rhea Roads", after.GetProperty("handlingOfficer").GetString());
        var audit = await (await admin.GetAsync("/api/admin/audit?eventType=complaint.citizen_called&pageSize=100", Ct)).JsonAsync();
        Assert.DoesNotContain("Confirmed exact spot", audit.GetRawText());
    }

    [Fact]
    public async Task Another_officer_cannot_log_calls_on_a_ticket_routed_to_someone_else()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var id = await SubmitPotholeAsync("IT routing second officer");
        var admin = await AdminAsync();

        // Create a second roads officer so two officers share the department.
        var roads = (await (await admin.GetAsync("/api/admin/users?search=officer.roads@infrapulse.example", Ct)).JsonAsync())
            .GetProperty("items")[0].GetProperty("departmentId").GetInt32();
        var create = await admin.PostJsonAsync("/api/admin/users", new
        {
            fullName = "Officer Second Roads", email = "officer.roads2@infrapulse.test", role = "Officer", departmentId = roads,
            temporaryPassword = "Temp-Pass-2026x",
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var second = (await create.JsonAsync()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await admin.PutJsonAsync($"/api/admin/tickets/{id}/handling-officer", new { officerId = second })).StatusCode);

        var first = await factory.ClientForAsync("officer.roads@infrapulse.example");
        var detail = await (await first.GetAsync($"/api/officer/complaints/{id}", Ct)).JsonAsync();
        Assert.False(detail.GetProperty("canLogCalls").GetBoolean());
        Assert.Equal(JsonValueKind.Null, detail.GetProperty("citizenPhone").ValueKind); // phone only for the handling officer
        Assert.Equal(HttpStatusCode.Conflict, (await first.PostJsonAsync($"/api/officer/complaints/{id}/calls", new { outcome = "NoAnswer" })).StatusCode);

        // Deactivating the handling officer releases the ticket back to "unassigned".
        Assert.Equal(HttpStatusCode.OK, (await admin.PutJsonAsync($"/api/admin/users/{second}", new
        {
            fullName = "Officer Second Roads", departmentId = roads, isActive = false,
        })).StatusCode);
        var ticket = (await (await admin.GetAsync($"/api/admin/tickets?number={detail.GetProperty("complaintNumber").GetString()}", Ct)).JsonAsync())
            .GetProperty("items")[0];
        Assert.Equal(JsonValueKind.Null, ticket.GetProperty("handlingOfficerId").ValueKind);
    }
}
