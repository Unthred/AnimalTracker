using AnimalTracker.Data;
using AnimalTracker.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalTracker.Tests;

public sealed class AdminUserServiceTests(AnimalTrackerWebAppFactory factory) : IClassFixture<AnimalTrackerWebAppFactory>
{
    [Fact]
    public async Task The_password_that_a_reset_makes_up_is_accepted_and_works()
    {
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = "forgot@example.com", Email = "forgot@example.com" };
        await users.CreateAsync(user);

        var password = await scope.ServiceProvider.GetRequiredService<AdminUserService>().ResetPasswordAsync(user.Id);

        Assert.True(await users.CheckPasswordAsync(user, password));
    }
}
