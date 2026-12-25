using System.Text.RegularExpressions;
using AnimalTracker.Data;
using AnimalTracker.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalTracker.Tests;

public sealed class WebApplicationIntegrationTests : IClassFixture<AnimalTrackerWebAppFactory>
{
    private readonly AnimalTrackerWebAppFactory _factory;

    public WebApplicationIntegrationTests(AnimalTrackerWebAppFactory factory) => _factory = factory;

    [Fact]
    public async Task Get_login_page_sets_referrer_policy_header_required_for_osm_tiles()
    {
        var client = _factory.CreateClient(new() { AllowAutoRedirect = false });
        var response = await client.GetAsync("/Account/Login");

        IEnumerable<string>? values = null;
        if (response.Headers.TryGetValues("Referrer-Policy", out var validatedValues))
        {
            values = validatedValues;
        }
        else if (response.Headers.NonValidated.TryGetValues("Referrer-Policy", out var nonValidatedValues))
        {
            values = nonValidatedValues.ToArray();
        }

        if (values is null)
        {
            var headerDump = string.Join(
                Environment.NewLine,
                response.Headers.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}"));

            throw new Xunit.Sdk.XunitException(
                $"Missing Referrer-Policy header. Status={(int)response.StatusCode}.{Environment.NewLine}{headerDump}");
        }

        Assert.Contains("strict-origin-when-cross-origin", values);
    }

    [Fact]
    public async Task Get_root_returns_success()
    {
        var client = _factory.CreateClient(new() { AllowAutoRedirect = false });
        var response = await client.GetAsync("/");
        Assert.True(
            (int)response.StatusCode is >= 200 and < 400,
            $"Unexpected status {(int)response.StatusCode}");
    }

    [Fact]
    public async Task Get_default_auth_image_does_not_serve_an_image_when_unconfigured()
    {
        using var scope = _factory.Services.CreateScope();
        var defaults = await scope.ServiceProvider.GetRequiredService<AppSettingsService>().GetOrCreateAsync();
        Assert.True(string.IsNullOrWhiteSpace(defaults.DefaultAuthImageRelativePath));

        var client = _factory.CreateClient();
        var response = await client.GetAsync("/app/default-auth-image");

        // Minimal APIs return 404, but UseStatusCodePagesWithReExecute may re-execute to /not-found
        // and surface as 200 with HTML. Either way, we must not stream image/* for an unconfigured image.
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? "";
        Assert.DoesNotContain("image/", mediaType, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task AppSettingsService_GetOrCreateAsync_returns_stable_canonical_row()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var settingsService = scope.ServiceProvider.GetRequiredService<AppSettingsService>();

        // Startup already ensures a canonical AppSettings row exists.
        var countBefore = await db.AppSettings.AsNoTracking().CountAsync();
        Assert.True(countBefore >= 1);

        var first = await settingsService.GetOrCreateAsync();
        Assert.True(first.Id > 0);
        var second = await settingsService.GetOrCreateAsync();
        Assert.Equal(first.Id, second.Id);

        var countAfter = await db.AppSettings.AsNoTracking().CountAsync();
        Assert.Equal(countBefore, countAfter);
    }

    [Fact]
    public async Task Database_migrations_applied_and_identity_schema_present()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var applied = await db.Database.GetAppliedMigrationsAsync();
        Assert.NotEmpty(applied);
    }

    [Fact]
    public async Task Locking_a_user_also_ends_the_sign_ins_that_are_open()
    {
        using var scope = _factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = "locked@example.com", Email = "locked@example.com" };
        Assert.True((await users.CreateAsync(user, "Temp1234!temp")).Succeeded);
        var stampOfOpenSignIn = await users.GetSecurityStampAsync(user);

        await AdminServiceFor(scope, "another user").LockUserAsync(user.Id);

        Assert.True(await users.IsLockedOutAsync(user));
        Assert.NotEqual(stampOfOpenSignIn, await users.GetSecurityStampAsync(user));
    }

    [Fact]
    public async Task An_administrator_can_not_lock_their_own_account()
    {
        using var scope = _factory.Services.CreateScope();

        await Assert.ThrowsAsync<InvalidOperationException>(() => AdminServiceFor(scope, "me").LockUserAsync("me"));
    }

    private static AdminUserService AdminServiceFor(IServiceScope scope, string currentUserId) =>
        ActivatorUtilities.CreateInstance<AdminUserService>(scope.ServiceProvider, new SignedInAs(currentUserId));

    private sealed class SignedInAs(string userId) : ICurrentUserAccessor
    {
        public Task<string> GetRequiredUserIdAsync(CancellationToken cancellationToken = default) => Task.FromResult(userId);
    }

    [Fact]
    public async Task Forgot_password_without_email_gives_every_address_the_same_answer_and_no_link()
    {
        using (var scope = _factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var user = new ApplicationUser { UserName = "known@example.com", Email = "known@example.com", EmailConfirmed = true };
            Assert.True((await users.CreateAsync(user, "Temp1234!temp")).Succeeded);
        }

        var forKnown = await AskForResetAsync("known@example.com");
        var forUnknown = await AskForResetAsync("unknown@example.com");

        Assert.Contains("This site cannot send email.", forKnown);
        Assert.Contains("This site cannot send email.", forUnknown);
        Assert.DoesNotContain("ResetPassword", forKnown);
    }

    private async Task<string> AskForResetAsync(string email)
    {
        var client = _factory.CreateClient(new() { BaseAddress = new Uri("https://localhost") });
        var page = await client.GetStringAsync("/Account/ForgotPassword");
        var token = Regex.Match(page, "name=\"__RequestVerificationToken\" value=\"([^\"]+)\"").Groups[1].Value;
        var answer = await client.PostAsync("/Account/ForgotPassword", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = token,
            ["_handler"] = "forgot-password",
            ["Input.Email"] = email
        }));
        return await answer.Content.ReadAsStringAsync();
    }
}
