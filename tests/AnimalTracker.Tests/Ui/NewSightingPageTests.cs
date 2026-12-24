using AnimalTracker.Components.Pages.Sightings;
using AnimalTracker.Components.UI;
using AnimalTracker.Data;
using AnimalTracker.Data.Entities;
using AnimalTracker.Services;
using Bunit;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace AnimalTracker.Tests.Ui;

public sealed class NewSightingPageTests : BunitTestBase, IClassFixture<SqliteServiceTestFixture>
{
    private readonly SqliteServiceTestFixture _fixture;

    public NewSightingPageTests(SqliteServiceTestFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task Trying_again_after_a_failed_photo_makes_one_sighting()
    {
        await using var db = await RegisterServicesAsync();
        var cut = await RenderWithSpeciesAsync(db);
        var photo = InputFileContent.CreateFromBinary(ExifMetadataServiceTests.PhotoWithPlace(), "good.jpg", contentType: "image/jpeg");
        var noPhoto = InputFileContent.CreateFromText("no picture", "bad.jpg", contentType: "image/jpeg");

        cut.FindComponent<InputFile>().UploadFiles(photo, noPhoto);
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Contains("Could not read image", cut.Markup));
        Assert.Equal(0, await db.Sightings.CountAsync());

        cut.FindComponent<InputFile>().UploadFiles(photo);
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal(1, db.Sightings.Count()));
        cut.WaitForAssertion(() => Assert.Equal(1, db.SightingPhotos.Count()));
    }

    [Fact]
    public async Task Trying_again_after_a_failed_save_makes_one_sighting()
    {
        await using var db = await RegisterServicesAsync();
        var cut = await RenderWithSpeciesAsync(db);
        await db.Database.ExecuteSqlRawAsync(
            "CREATE TRIGGER refuse BEFORE INSERT ON Sightings BEGIN SELECT RAISE(ABORT, 'refused'); END");

        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Contains("saving the entity changes", cut.Markup));

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER refuse");
        cut.Find("form").Submit();
        cut.WaitForAssertion(() => Assert.Equal(1, db.Sightings.Count()));
    }

    [Fact]
    public async Task More_than_ten_photos_can_be_chosen()
    {
        await using var db = await RegisterServicesAsync();
        var cut = await RenderWithSpeciesAsync(db);
        var photos = Enumerable.Range(1, 11)
            .Select(n => InputFileContent.CreateFromBinary(ExifMetadataServiceTests.PhotoWithPlace(), $"{n}.jpg", contentType: "image/jpeg"))
            .ToArray();

        cut.FindComponent<InputFile>().UploadFiles(photos);

        cut.WaitForAssertion(() => Assert.Contains("11 selected", cut.Markup));
    }

    private async Task<ApplicationDbContext> RegisterServicesAsync()
    {
        var db = await _fixture.CreateContextAsync();
        Services.AddSingleton(db);
        Services.AddSingleton<IWebHostEnvironment>(_fixture.CreateWebHostEnvironment());
        Services.AddSingleton<ICurrentUserAccessor>(_fixture.CreatePrimaryUserAccessor());
        Services.AddScoped<PhotoStorageService>();
        Services.AddScoped<AppSettingsService>();
        Services.AddScoped<LocationService>();
        Services.AddScoped<SpeciesService>();
        Services.AddScoped<AnimalService>();
        Services.AddScoped<SightingService>();
        Services.AddScoped<ExifMetadataService>();
        return db;
    }

    private async Task<IRenderedComponent<New>> RenderWithSpeciesAsync(ApplicationDbContext db)
    {
        var fox = new Species { Name = "Test fox" };
        db.Species.Add(fox);
        await db.SaveChangesAsync();

        var cut = Render<New>();
        await cut.InvokeAsync(() => cut.FindComponent<UISpeciesSelect>().Instance.ValueChanged.InvokeAsync(fox.Id));
        return cut;
    }
}
