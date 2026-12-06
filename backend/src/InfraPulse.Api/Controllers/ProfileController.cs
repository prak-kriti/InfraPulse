using InfraPulse.Application.Common;
using InfraPulse.Application.Contracts;
using InfraPulse.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace InfraPulse.Api.Controllers;

/// <summary>The signed-in user's own profile. Available to every role.</summary>
[ApiController]
[Route("api/profile")]
[Authorize]
public sealed class ProfileController(AuthService auth, ICurrentUser currentUser) : ControllerBase
{
    [HttpGet]
    public Task<ProfileDto> Get(CancellationToken ct) => auth.GetMyProfileAsync(currentUser.UserId, ct);

    [HttpPut]
    public Task<ProfileDto> Update(UpdateProfileRequest request, CancellationToken ct) => auth.UpdateMyProfileAsync(currentUser.UserId, request, ct);
}
