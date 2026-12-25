using AnimalTracker.Data;
using AnimalTracker.Data.Entities;
using AnimalTracker.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace AnimalTracker.Tests;

public sealed class SpeciesCatalogSyncServiceCacheTests : IClassFixture<SqliteServiceTestFixture>
{
    private readonly SqliteServiceTestFixture _fixture;

    public SpeciesCatalogSyncServiceCacheTests(SqliteServiceTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task SyncRegionAsync_returns_cache_hit_without_http_call()
    {
        await using var db = await _fixture.CreateContextAsync();
        var (appSettings, http) = CreateDeps(db, handler: new CountingHttpMessageHandler());
        var svc = new SpeciesCatalogSyncService(db, appSettings, http, NullLogger<SpeciesCatalogSyncService>.Instance);

        var speciesId = await AddSpeciesAsync(db, "Cached");
        db.SpeciesRegionCaches.Add(new SpeciesRegionCache
        {
            RegionKey = "inat-place:1",
            RegionName = "Region",
            SpeciesId = speciesId,
            SyncedAtUtc = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var result = await svc.SyncRegionAsync("inat-place:1", "Region", forceRefresh: false);

        Assert.True(result.UsedCache);
        Assert.Equal(0, result.UpdatedCount);
        Assert.Equal(0, ((CountingHttpMessageHandler)http.Handler).CallCount);
    }

    [Fact]
    public async Task SyncRegionAsync_force_refresh_keeps_the_list_when_http_fails()
    {
        await using var db = await _fixture.CreateContextAsync();
        var (appSettings, http) = CreateDeps(db, new CountingHttpMessageHandler { AlwaysThrow = true });
        var svc = new SpeciesCatalogSyncService(db, appSettings, http, NullLogger<SpeciesCatalogSyncService>.Instance);

        var oldSpeciesId = await AddSpeciesAsync(db, "Old");
        db.SpeciesRegionCaches.Add(new SpeciesRegionCache
        {
            RegionKey = "inat-place:2",
            RegionName = "Region",
            SpeciesId = oldSpeciesId,
            SyncedAtUtc = DateTime.UtcNow.AddDays(-1)
        });
        await db.SaveChangesAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => svc.SyncRegionAsync("inat-place:2", "Region", forceRefresh: true));

        var kept = await db.SpeciesRegionCaches.Where(x => x.RegionKey == "inat-place:2").Select(x => x.SpeciesId).ToListAsync();
        Assert.Equal([oldSpeciesId], kept);
    }

    [Fact]
    public async Task SyncRegionAsync_fallback_list_does_not_overwrite_known_species()
    {
        await using var db = await _fixture.CreateContextAsync();
        var (appSettings, http) = CreateDeps(db, new CountingHttpMessageHandler { AlwaysThrow = true });
        var svc = new SpeciesCatalogSyncService(db, appSettings, http, NullLogger<SpeciesCatalogSyncService>.Instance);

        await db.Species.Where(x => x.Name == "Badger").ExecuteDeleteAsync();
        db.Species.Add(new Species { Name = "Badger", ImageUrl = "https://example.test/badger.jpg", CatalogSourceId = "56829" });
        await db.SaveChangesAsync();

        await svc.SyncRegionAsync("inat-place:3", "Region");

        var badger = await db.Species.AsNoTracking().SingleAsync(x => x.Name == "Badger");
        Assert.Equal(("https://example.test/badger.jpg", "56829"), (badger.ImageUrl, badger.CatalogSourceId));
        Assert.Equal(7, await db.SpeciesRegionCaches.CountAsync(x => x.RegionKey == "inat-place:3"));
    }

    private (AppSettingsService AppSettings, TestHttpClientFactory Http) CreateDeps(ApplicationDbContext db, CountingHttpMessageHandler handler)
    {
        var env = _fixture.CreateWebHostEnvironment();
        var user = _fixture.CreatePrimaryUserAccessor();
        var photos = new PhotoStorageService(env, user);
        var appSettings = new AppSettingsService(db, photos);
        var http = new TestHttpClientFactory(handler);
        return (appSettings, http);
    }

    private static async Task<int> AddSpeciesAsync(ApplicationDbContext db, string name)
    {
        var s = new Species { Name = name };
        db.Species.Add(s);
        await db.SaveChangesAsync();
        return s.Id;
    }

    private sealed class TestHttpClientFactory(CountingHttpMessageHandler handler) : IHttpClientFactory
    {
        public CountingHttpMessageHandler Handler => handler;
        public HttpClient CreateClient(string name) => new(handler) { BaseAddress = new Uri("http://test/") };
    }

    private sealed class CountingHttpMessageHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        public bool AlwaysThrow { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            CallCount++;
            if (AlwaysThrow)
                throw new HttpRequestException("boom");

            return Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent("""{"results":[]}""")
            });
        }
    }
}

