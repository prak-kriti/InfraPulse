using InfraPulse.Application.Common;
using InfraPulse.Application.Fixtures;
using InfraPulse.Domain;
using InfraPulse.Domain.Entities;
using InfraPulse.Infrastructure.Files;
using InfraPulse.Infrastructure.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;

namespace InfraPulse.UnitTests;

public class ComplaintNumberTests
{
    [Theory]
    [InlineData(2026, 1, "IP-2026-000001")]
    [InlineData(2026, 42, "IP-2026-000042")]
    [InlineData(2027, 1234567, "IP-2027-1234567")]
    public void Formats_with_year_and_zero_padded_sequence(int year, long seq, string expected)
    {
        Assert.Equal(expected, ComplaintNumber.Format(year, seq));
        Assert.True(ComplaintNumber.IsValid(expected));
    }

    [Fact]
    public void Rejects_invalid_sequence() => Assert.Throws<ArgumentOutOfRangeException>(() => ComplaintNumber.Format(2026, 0));

    [Theory]
    [InlineData("IP-26-000001")]
    [InlineData("XX-2026-000001")]
    [InlineData(null)]
    public void Detects_invalid_numbers(string? value) => Assert.False(ComplaintNumber.IsValid(value));
}

public class ValidatorTests
{
    [Fact]
    public void Collects_errors_per_field()
    {
        var ex = Assert.Throws<ValidationException>(() => new Validator()
            .Required("title", "  ")
            .Email("email", "not-an-email")
            .Range("latitude", 95, -90, 90)
            .Required("ok", "fine")
            .ThrowIfInvalid());

        Assert.Equal(3, ex.Errors.Count);
        Assert.Contains("title", ex.Errors.Keys);
        Assert.Contains("email", ex.Errors.Keys);
        Assert.Contains("latitude", ex.Errors.Keys);
        Assert.DoesNotContain("ok", ex.Errors.Keys);
    }

    [Fact]
    public void Enforces_length_bounds()
    {
        var v = new Validator().Required("t", "abc", maxLength: 2).Required("u", "a", minLength: 2);
        Assert.False(v.IsValid);
    }

    [Fact]
    public void Valid_input_does_not_throw() =>
        new Validator().Required("a", "value").Email("e", "person@example.test").Range("x", 1, 0, 2).ThrowIfInvalid();
}

public class FixtureValidationTests
{
    private static readonly ServiceAreaOptions Area = new();

    [Fact]
    public void Pack_must_be_declared_synthetic_and_use_reserved_domains()
    {
        var pack = new FixturePack
        {
            PackId = "x",
            Synthetic = false,
            Users = [new FixtureUser("Real Person", "someone@gmail.com", Roles.Citizen, null)],
        };
        var errors = FixtureImporter.ValidateSynthetic(pack, Area);
        Assert.Contains(errors, e => e.Contains("synthetic", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("reserved", StringComparison.Ordinal));
    }

    [Fact]
    public void Complaints_outside_service_area_are_rejected()
    {
        var pack = new FixturePack
        {
            PackId = "x",
            Synthetic = true,
            Complaints = [new FixtureComplaint("c@x.example", "t", "d", "cat", "W01", 0, 0, null, 1, "submitted", null, null)],
        };
        Assert.Single(FixtureImporter.ValidateSynthetic(pack, Area));
    }

    [Theory]
    [InlineData("+91 50000 00101", true)]
    [InlineData("+91 98765 43210", false)]   // real mobile range must be refused
    [InlineData("9876543210", false)]
    public void Fixture_phone_numbers_must_be_fictitious(string phone, bool valid)
    {
        var pack = new FixturePack
        {
            PackId = "x",
            Synthetic = true,
            Users = [new FixtureUser("Citizen", "c@x.example", Roles.Citizen, null, phone)],
        };
        Assert.Equal(valid, FixtureImporter.ValidateSynthetic(pack, Area).Count == 0);
    }

    [Fact]
    public void Bundled_demo_pack_is_valid_synthetic_data()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "fixtures", "demo-pack.json");
        var pack = FixtureImporter.Parse(File.ReadAllText(path));
        Assert.Empty(FixtureImporter.ValidateSynthetic(pack, Area));
        Assert.Contains(pack.Users, u => u.Role == Roles.Officer);
        Assert.Contains(pack.Users, u => u.Role == Roles.FieldWorker);
    }

    [Fact]
    public void Invalid_json_is_a_validation_error() =>
        Assert.Throws<ValidationException>(() => FixtureImporter.Parse("{ not json"));
}

public class TokenServiceTests
{
    private static JwtTokenService Create() => new(Options.Create(new JwtOptions
    {
        SigningKey = "unit-test-signing-key-0123456789-abcdefghij",
        AccessTokenMinutes = 15,
        RefreshTokenDays = 7,
    }), TimeProvider.System);

    [Fact]
    public void Access_token_carries_role_subject_and_security_stamp()
    {
        var user = new ApplicationUser { Id = Guid.NewGuid(), FullName = "Test", Email = "t@x.example", SecurityStamp = "stamp-1", MustChangePassword = true };
        var result = Create().CreateAccessToken(user, Roles.Officer);
        var jwt = new JsonWebToken(result.Token);

        Assert.Equal(user.Id.ToString(), jwt.GetClaim(AppClaims.Subject).Value);
        Assert.Equal(Roles.Officer, jwt.GetClaim(AppClaims.Role).Value);
        Assert.Equal("stamp-1", jwt.GetClaim(AppClaims.SecurityStamp).Value);
        Assert.Equal("true", jwt.GetClaim(AppClaims.MustChangePassword).Value);
        Assert.InRange(result.ExpiresAt - DateTimeOffset.UtcNow, TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(16));
    }

    [Fact]
    public void Refresh_tokens_are_random_and_hashed_deterministically()
    {
        var svc = Create();
        var a = svc.CreateRefreshTokenValue();
        var b = svc.CreateRefreshTokenValue();
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 80);
        Assert.Equal(svc.Hash(a), svc.Hash(a));
        Assert.NotEqual(a, svc.Hash(a));
    }

    [Fact]
    public void Short_signing_key_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => new JwtOptions { SigningKey = "too-short" }.GetKey());
}

public class LocalFileStorageTests
{
    [Theory]
    [InlineData("../escape.txt")]
    [InlineData("/etc/passwd")]
    [InlineData("a/../../b")]
    public async Task Rejects_path_traversal(string key)
    {
        var storage = new LocalFileStorage(Options.Create(new StorageOptions { RootPath = Path.Combine(Path.GetTempPath(), "ip-tests-" + Guid.NewGuid()) }));
        await Assert.ThrowsAsync<InvalidOperationException>(() => storage.SaveAsync(key, [1], TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Round_trips_content()
    {
        var storage = new LocalFileStorage(Options.Create(new StorageOptions { RootPath = Path.Combine(Path.GetTempPath(), "ip-tests-" + Guid.NewGuid()) }));
        var ct = TestContext.Current.CancellationToken;
        await storage.SaveAsync("complaints/a/b.jpg", [1, 2, 3], ct);
        await using var s = await storage.OpenReadAsync("complaints/a/b.jpg", ct);
        Assert.NotNull(s);
        Assert.Equal(3, s!.Length);
    }
}
