using System.Net;
using InfraPulse.Application.Common;
using InfraPulse.Application.Services;
using Microsoft.Extensions.DependencyInjection;

namespace InfraPulse.IntegrationTests;

/// <summary>Single sign-on from the web app into the Operations Portal via single-use tickets.</summary>
[Collection(ApiCollection.Name)]
public class PortalSsoTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<string> TicketForAsync(string email)
    {
        var client = await factory.ClientForAsync(email);
        var r = await client.PostJsonAsync("/api/auth/portal-ticket", new { });
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var body = await r.JsonAsync();
        Assert.True(body.GetProperty("expiresAt").GetDateTimeOffset() <= DateTimeOffset.UtcNow.AddSeconds(65));
        return body.GetProperty("ticket").GetString()!;
    }

    private async Task<(Guid UserId, string Role)> RedeemAsync(string? ticket)
    {
        using var scope = factory.Services.CreateScope();
        var (user, role) = await scope.ServiceProvider.GetRequiredService<AuthService>().RedeemPortalTicketAsync(ticket, Ct);
        return (user.Id, role);
    }

    [Fact]
    public async Task Only_staff_can_get_a_portal_ticket()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var anonymous = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.PostJsonAsync("/api/auth/portal-ticket", new { })).StatusCode);
        var citizen = await factory.ClientForAsync("citizen1@infrapulse.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await citizen.PostJsonAsync("/api/auth/portal-ticket", new { })).StatusCode);

        // Field workers use the Portal's field-work section.
        var (_, role) = await RedeemAsync(await TicketForAsync("worker.roads1@infrapulse.example"));
        Assert.Equal("FieldWorker", role);
    }

    [Fact]
    public async Task Ticket_signs_the_officer_in_once_and_cannot_be_replayed()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var ticket = await TicketForAsync("officer.roads@infrapulse.example");

        var (_, role) = await RedeemAsync(ticket);
        Assert.Equal("Officer", role);

        var replay = await Assert.ThrowsAsync<UnauthorizedException>(() => RedeemAsync(ticket));
        Assert.Equal("invalid_ticket", replay.Code);
        await Assert.ThrowsAsync<UnauthorizedException>(() => RedeemAsync("not-a-real-ticket"));
        await Assert.ThrowsAsync<UnauthorizedException>(() => RedeemAsync(null));
    }

    [Fact]
    public async Task Ticket_is_refused_after_the_account_is_deactivated()
    {
        Assert.SkipUnless(ApiFactory.Enabled, "INFRAPULSE_TEST_SQL not set");
        var ticket = await TicketForAsync("officer.water@infrapulse.example");

        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Domain.Entities.ApplicationUser>>();
            var user = (await users.FindByEmailAsync("officer.water@infrapulse.example"))!;
            user.IsActive = false;
            await users.UpdateAsync(user);
            try
            {
                await Assert.ThrowsAsync<UnauthorizedException>(() => RedeemAsync(ticket));
            }
            finally
            {
                user.IsActive = true;
                await users.UpdateAsync(user);
            }
        }
    }
}
