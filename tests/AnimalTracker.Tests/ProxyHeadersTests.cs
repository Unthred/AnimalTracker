using System.Net;
using AnimalTracker.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalTracker.Tests;

public sealed class ProxyHeadersTests(AnimalTrackerWebAppFactory factory) : IClassFixture<AnimalTrackerWebAppFactory>
{
    [Theory]
    [InlineData("192.0.2.1", "X-Forwarded-Proto", "https", "https")]
    [InlineData("192.0.2.2", "X-Forwarded-Proto", "https", "http")]
    [InlineData("127.0.0.1", "X-Forwarded-Proto", "https", "http")]
    [InlineData("192.0.2.1", "Forwarded", "proto=https;for=198.51.100.7", "https")]
    [InlineData("192.0.2.2", "Forwarded", "proto=https;for=198.51.100.7", "http")]
    [InlineData("192.0.2.1", "Forwarded", "proto=https;for=203.0.113.9, proto=http;for=198.51.100.7", "http")]
    public async Task Only_the_proxy_is_believed_about_https(string caller, string header, string value, string expectedScheme)
    {
        using var app = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(ProxyHeaders.SettingName, "192.0.2.1");
            builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter>(new CallsFrom(IPAddress.Parse(caller))));
        });
        var client = app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        client.DefaultRequestHeaders.Add(header, value);

        var answer = await client.GetAsync("/sightings/new");

        Assert.Equal(HttpStatusCode.Redirect, answer.StatusCode);
        Assert.StartsWith($"{expectedScheme}://localhost/Account/Login", answer.Headers.Location!.ToString());
    }

    private sealed class CallsFrom(IPAddress address) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use((context, following) =>
            {
                context.Connection.RemoteIpAddress = address;
                return following(context);
            });
            next(app);
        };
    }
}
