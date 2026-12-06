using System.Net;
using System.Text.Json;

namespace InfraPulse.IntegrationTests;

[Collection(ApiCollection.Name)]
public class WorkflowTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(HttpClient Citizen, Guid ComplaintId)> SubmitAsync(string title)
    {
        var citizen = await factory.ClientForAsync("citizen3@infrapulse.example");
        var lookups = await (await citizen.GetAsync("/api/lookups", Ct)).JsonAsync();
        var category = lookups.GetProperty("categories").EnumerateArray().First(c => c.GetProperty("name").GetString() == "Pothole");
        var ward = lookups.GetProperty("wards")[0];
        var r = await citizen.PostJsonAsync("/api/complaints", new
        {
            title, description = "Integration test complaint (synthetic).",
            categoryId = category.GetProperty("id").GetInt32(), wardId = ward.GetProperty("id").GetInt32(),
            latitude = 26.85, longitude = 80.95,
        });
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (citizen, (await r.JsonAsync()).GetProperty("id").GetGuid());
    }

    private static async Task<JsonElement> WorkerByName(HttpClient officer, Guid id, string name) =>
        (await (await officer.GetAsync($"/api/officer/complaints/{id}/eligible-workers", Ct)).JsonAsync())
            .EnumerateArray().First(w => w.GetProperty("fullName").GetString() == name);

    [Fact]
    public async Task Full_lifecycle_from_submission_to_resolution_and_reopening()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var (citizen, id) = await SubmitAsync("IT full lifecycle");
        Assert.Equal(HttpStatusCode.Created, (await citizen.PostAsync($"/api/complaints/{id}/photos", HttpExtensions.ImageForm(), Ct)).StatusCode);

        var officer = await factory.ClientForAsync("officer.roads@infrapulse.example");
        Assert.Equal(HttpStatusCode.NoContent, (await officer.PostJsonAsync($"/api/officer/complaints/{id}/verify", new { priority = "High" })).StatusCode);
        var worker = await WorkerByName(officer, id, "Worker Bina Builder");
        Assert.Equal(HttpStatusCode.NoContent, (await officer.PostJsonAsync($"/api/officer/complaints/{id}/assign", new { workerId = worker.GetProperty("id").GetGuid() })).StatusCode);

        var w = await factory.ClientForAsync("worker.roads2@infrapulse.example");
        var assignment = (await (await w.GetAsync("/api/worker/assignments", Ct)).JsonAsync()).EnumerateArray()
            .First(a => a.GetProperty("complaintId").GetGuid() == id).GetProperty("assignmentId").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await w.PostAsync($"/api/worker/assignments/{assignment}/accept", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.PostAsync($"/api/worker/assignments/{assignment}/start", null, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await w.PostAsync($"/api/worker/assignments/{assignment}/photos?kind=Before", HttpExtensions.ImageForm(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await w.PostJsonAsync($"/api/worker/assignments/{assignment}/submit", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await w.PostAsync($"/api/worker/assignments/{assignment}/photos?kind=After", HttpExtensions.ImageForm(), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await w.PostJsonAsync($"/api/worker/assignments/{assignment}/submit", new { note = "done" })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await officer.PostJsonAsync($"/api/officer/complaints/{id}/review", new { approve = true })).StatusCode);

        var detail = await (await citizen.GetAsync($"/api/complaints/{id}", Ct)).JsonAsync();
        Assert.Equal("Resolved", detail.GetProperty("status").GetString());
        Assert.True(detail.GetProperty("canRequestReopen").GetBoolean());
        Assert.DoesNotContain("Bina", detail.GetRawText()); // worker identity not disclosed to citizen

        var rr = await citizen.PostJsonAsync($"/api/complaints/{id}/reopen-requests", new { reason = "It came back after rain" });
        Assert.Equal(HttpStatusCode.Created, rr.StatusCode);
        var requestId = (await rr.JsonAsync()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await officer.PostJsonAsync($"/api/officer/reopen-requests/{requestId}/decide", new { approve = true })).StatusCode);

        var after = await (await officer.GetAsync($"/api/officer/complaints/{id}", Ct)).JsonAsync();
        Assert.Equal("Reopened", after.GetProperty("status").GetString());
        Assert.Equal(1, after.GetProperty("reopenCount").GetInt32());
    }

    [Fact]
    public async Task Concurrent_assignment_requests_have_exactly_one_winner()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var (_, id) = await SubmitAsync("IT concurrency");
        var officer = await factory.ClientForAsync("officer.roads@infrapulse.example");
        await officer.PostJsonAsync($"/api/officer/complaints/{id}/verify", new { priority = "Medium" });
        var detail = await (await officer.GetAsync($"/api/officer/complaints/{id}", Ct)).JsonAsync();
        var rowVersion = detail.GetProperty("rowVersion").GetString();
        var w1 = (await WorkerByName(officer, id, "Worker Arjun Asphalt")).GetProperty("id").GetGuid();
        var w2 = (await WorkerByName(officer, id, "Worker Bina Builder")).GetProperty("id").GetGuid();

        var officer2 = await factory.ClientForAsync("officer.roads@infrapulse.example");
        var results = await Task.WhenAll(
            officer.PostJsonAsync($"/api/officer/complaints/{id}/assign", new { workerId = w1, rowVersion }),
            officer2.PostJsonAsync($"/api/officer/complaints/{id}/assign", new { workerId = w2, rowVersion }));

        Assert.Single(results, r => r.StatusCode == HttpStatusCode.NoContent);
        Assert.Single(results, r => r.StatusCode == HttpStatusCode.Conflict);
        var final = await (await officer.GetAsync($"/api/officer/complaints/{id}", Ct)).JsonAsync();
        Assert.Single(final.GetProperty("assignments").EnumerateArray(), a => a.GetProperty("status").GetString() == "Pending");
    }

    [Fact]
    public async Task Object_level_access_is_enforced_across_citizens_departments_and_workers()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var (_, id) = await SubmitAsync("IT object access");

        var otherCitizen = await factory.ClientForAsync("citizen2@infrapulse.example");
        Assert.Equal(HttpStatusCode.NotFound, (await otherCitizen.GetAsync($"/api/complaints/{id}", Ct)).StatusCode);

        var otherDept = await factory.ClientForAsync("officer.water@infrapulse.example");
        Assert.Equal(HttpStatusCode.NotFound, (await otherDept.GetAsync($"/api/officer/complaints/{id}", Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await otherDept.PostJsonAsync($"/api/officer/complaints/{id}/verify", new { priority = "Low" })).StatusCode);

        var unassignedWorker = await factory.ClientForAsync("worker.water1@infrapulse.example");
        var mine = await (await unassignedWorker.GetAsync("/api/worker/assignments?activeOnly=false", Ct)).JsonAsync();
        Assert.DoesNotContain(mine.EnumerateArray(), a => a.GetProperty("complaintId").GetGuid() == id);
    }

    [Fact]
    public async Task Administrator_has_no_operational_complaint_access()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var (_, id) = await SubmitAsync("IT admin restriction");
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

        Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/admin/users", Ct)).StatusCode);
        foreach (var url in new[] { $"/api/officer/complaints/{id}", $"/api/complaints/{id}", "/api/map/complaints", "/api/officer/complaints" })
            Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(url, Ct)).StatusCode);

        var analytics = await (await admin.GetAsync("/api/analytics/summary", Ct)).JsonAsync();
        Assert.Equal(JsonValueKind.Null, analytics.GetProperty("workload").ValueKind);

        var audit = await (await admin.GetAsync("/api/admin/audit?pageSize=100", Ct)).JsonAsync();
        Assert.DoesNotContain("IT admin restriction", audit.GetRawText());
    }

    [Fact]
    public async Task Invalid_uploads_are_rejected()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var (citizen, id) = await SubmitAsync("IT uploads");
        var bad = await citizen.PostAsync($"/api/complaints/{id}/photos", HttpExtensions.ImageForm("<?php echo 1; ?>"u8.ToArray()), Ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
