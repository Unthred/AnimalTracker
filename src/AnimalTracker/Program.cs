using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Authentication;
using Microsoft.EntityFrameworkCore;
using AnimalTracker.Components;
using AnimalTracker.Components.Account;
using AnimalTracker.Data;
using AnimalTracker.Services;
using AnimalTracker.State;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
using Microsoft.Extensions.Options;
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

builder.Services.AddAuthentication(options =>
    {
        options.DefaultScheme = IdentityConstants.ApplicationScheme;
        options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
    })
    .AddIdentityCookies();

builder.Services.ConfigureApplicationCookie(options =>
{
    // Public internet: always require HTTPS at the edge/proxy.
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
});

// Use an absolute SQLite path so running from different working directories
// doesn't silently create multiple databases (which breaks login persistence).
// Tests may override via configuration (AnimalTracker:SqlitePath).
var dbPath = builder.Configuration["AnimalTracker:SqlitePath"];
if (string.IsNullOrWhiteSpace(dbPath))
{
    dbPath = Path.Combine(builder.Environment.ContentRootPath, "Data", "app.db");
    Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
}
else
{
    dbPath = Path.GetFullPath(dbPath);
    var dbDir = Path.GetDirectoryName(dbPath);
    if (!string.IsNullOrEmpty(dbDir))
        Directory.CreateDirectory(dbDir);
}

var connectionString = $"Data Source={dbPath};Cache=Shared";
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlite(connectionString));
builder.Services.AddDatabaseDeveloperPageExceptionFilter();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.SignIn.RequireConfirmedAccount = true;
        // Internet-facing defaults: lockout can be used by admins and also limits brute force.
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 10;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.Stores.SchemaVersion = IdentitySchemaVersions.Version3;
    })
    // IMPORTANT: AddRoles must come before AddEntityFrameworkStores so EF registers IRoleStore.
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddScoped<IdentityNoOpEmailSender>();
builder.Services.AddScoped<SmtpIdentityEmailSender>();
builder.Services.AddScoped<IEmailSender<ApplicationUser>, ConfigurableIdentityEmailSender>();
builder.Services.AddScoped<IClaimsTransformation, RoleClaimsTransformation>();

// Persist keys so auth cookies survive container restarts.
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "App_Data", "keys")))
    .SetApplicationName("AnimalTracker");

builder.Services.AddHttpContextAccessor();
builder.Services.AddHttpClient(nameof(SpeciesCatalogSyncService), client =>
{
    client.BaseAddress = new Uri("https://api.inaturalist.org/");
    client.Timeout = TimeSpan.FromSeconds(15);
});
builder.Services.Configure<RecognitionOptions>(builder.Configuration.GetSection(RecognitionOptions.SectionName));
builder.Services.Configure<PhotoImportOptions>(builder.Configuration.GetSection(PhotoImportOptions.SectionName));
builder.Services.Configure<SmtpEmailOptions>(builder.Configuration.GetSection(SmtpEmailOptions.SectionName));
builder.Services.AddScoped<EmailSettingsService>();
builder.Services.AddScoped<ExifMetadataService>();
builder.Services.AddScoped<PhotoImportService>();
builder.Services.AddHttpClient(nameof(LocalAnimalRecognitionClient), (sp, client) =>
{
    var options = sp.GetRequiredService<IOptions<RecognitionOptions>>().Value;
    if (!string.IsNullOrWhiteSpace(options.BaseUrl))
        client.BaseAddress = new Uri(options.BaseUrl.TrimEnd('/') + "/");
    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(options.TimeoutSeconds, 5, 120));
});
builder.Services.AddScoped<IAnimalRecognitionService, LocalAnimalRecognitionClient>();
builder.Services.AddScoped<CurrentUserService>();
builder.Services.AddScoped<ICurrentUserAccessor>(sp => sp.GetRequiredService<CurrentUserService>());
builder.Services.AddScoped<LoginAuditService>();
builder.Services.AddScoped<LocationService>();
builder.Services.AddScoped<SpeciesService>();
builder.Services.AddScoped<SpeciesLookupService>();
builder.Services.AddScoped<SpeciesCatalogSyncService>();
builder.Services.AddScoped<AnimalService>();
builder.Services.AddScoped<SightingService>();
builder.Services.AddScoped<TerritoryInsightsService>();
builder.Services.AddScoped<StatsService>();
builder.Services.AddScoped<PhotoStorageService>();
builder.Services.AddScoped<TimelineFilterState>();
builder.Services.AddScoped<UserSettingsService>();
builder.Services.AddScoped<UserPreferencesState>();
builder.Services.AddScoped<UiProgressState>();
builder.Services.AddScoped<AdminUserService>();
builder.Services.AddScoped<AppSettingsService>();

var ukCulture = new CultureInfo("en-GB");
CultureInfo.DefaultThreadCurrentCulture = ukCulture;
CultureInfo.DefaultThreadCurrentUICulture = ukCulture;

builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(ukCulture);
    options.SupportedCultures = [ukCulture];
    options.SupportedUICultures = [ukCulture];
});

var app = builder.Build();

// Ensure schema + seed data exist for dev/MVP.
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
    await db.Database.MigrateAsync();
    await EnsureSqliteUserSettingsColumnsAsync(db);
    await EnsureSqliteAppSettingsTableAsync(db);
    await EnsureSqliteAppSettingsColumnsAsync(db);
    var adminUsers = scope.ServiceProvider.GetRequiredService<AdminUserService>();
    await adminUsers.EnsureAdminRoleAsync();
    await EnsureAdminUserAsync(scope.ServiceProvider);
    var catalogSync = scope.ServiceProvider.GetRequiredService<SpeciesCatalogSyncService>();
    await catalogSync.SyncActiveRegionAsync(forceRefresh: false);
}

// Configure the HTTP request pipeline.
// Reverse proxy (HAProxy) support: required for correct scheme/IP and Secure cookies.
app.Use((context, next) =>
{
    ProxyHeaders.CopyForwardedProto(context.Request.Headers);
    return next(context);
});
app.UseForwardedHeaders(ProxyHeaders.OptionsFor(app.Configuration[ProxyHeaders.SettingName]));

// Without these lines they would run before the one above, and the way to the sign-in page would begin with http.
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.UseRequestLocalization();
if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

// Required by OpenStreetMap tile usage policy so browsers send Referer on tile requests.
// (Tiles may return "Access blocked: Referer is required" without this.)
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        if (!context.Response.Headers.ContainsKey("Referrer-Policy"))
            context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";

        return Task.CompletedTask;
    });

    await next();

    // Defensive: some endpoints (e.g. redirects) may not trigger header materialization
    // the way we expect in all hosts; ensure it's present if we still can.
    if (!context.Response.HasStarted && !context.Response.Headers.ContainsKey("Referrer-Policy"))
        context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
});

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseHttpsRedirection();

// Local/dev resilience:
// when the DB is reset, an old auth cookie can reference a deleted user id.
// That breaks Account/Manage pages and can hide admin nav checks. Detect and
// clear stale cookies early so the user can re-authenticate cleanly.
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        var userManager = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.GetUserAsync(context.User);
        if (user is null)
        {
            await context.SignOutAsync(IdentityConstants.ApplicationScheme);
            var returnUrl = Uri.EscapeDataString(context.Request.Path + context.Request.QueryString);
            context.Response.Redirect($"/Account/Login?returnUrl={returnUrl}");
            return;
        }
    }

    await next();
});

// Keep the theme cookie aligned with effective preference on full-page requests.
// This ensures auth pages (excluded from interactive routing) render with the
// correct theme on first paint after login/logout/refresh.
app.Use(async (context, next) =>
{
    if (HttpMethods.IsGet(context.Request.Method))
    {
        var path = context.Request.Path.Value ?? string.Empty;
        var isStaticAssetRequest =
            path.StartsWith("/_framework", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/css", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/js", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/images", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/photos", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/app/default-auth-image", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/user/background-image", StringComparison.OrdinalIgnoreCase);

        if (!isStaticAssetRequest)
        {
            var db = context.RequestServices.GetRequiredService<ApplicationDbContext>();
            var userManager = context.RequestServices.GetRequiredService<UserManager<ApplicationUser>>();

            string? desiredThemeMode = null;
            if (context.User.Identity?.IsAuthenticated == true)
            {
                var user = await userManager.GetUserAsync(context.User);
                if (user is not null)
                {
                    desiredThemeMode = await db.UserSettings
                        .AsNoTracking()
                        .Where(x => x.OwnerUserId == user.Id)
                        .Select(x => x.ThemeMode)
                        .FirstOrDefaultAsync(context.RequestAborted);
                }
            }

            desiredThemeMode ??= await db.AppSettings
                .AsNoTracking()
                .OrderByDescending(x => x.UpdatedAtUtc)
                .ThenByDescending(x => x.Id)
                .Select(x => x.DefaultThemeMode)
                .FirstOrDefaultAsync(context.RequestAborted)
                ?? "system";

            desiredThemeMode = NormalizeThemeMode(desiredThemeMode);
            var currentThemeCookie = context.Request.Cookies["animaltracker_theme"];
            var shouldWriteThemeCookie = true;

            // When app default is "system", preserve the visitor's current cookie
            // instead of forcing "system" on login/register/logout pages.
            if (context.User.Identity?.IsAuthenticated != true &&
                string.Equals(desiredThemeMode, "system", StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(currentThemeCookie))
            {
                desiredThemeMode = NormalizeThemeMode(currentThemeCookie);
                shouldWriteThemeCookie = false;
            }

            context.Items["animaltracker_resolved_theme"] = desiredThemeMode;

            if (shouldWriteThemeCookie &&
                !string.Equals(currentThemeCookie, desiredThemeMode, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Cookies.Append("animaltracker_theme", desiredThemeMode, new CookieOptions
                {
                    Path = "/",
                    SameSite = SameSiteMode.Lax,
                    HttpOnly = false,
                    IsEssential = true,
                    MaxAge = TimeSpan.FromDays(180),
                    Secure = context.Request.IsHttps
                });
            }
        }
    }

    await next();
});

app.UseAntiforgery();

// Production fallback: serve wwwroot static files directly (including /_framework/*)
// so Blazor runtime scripts are available behind varied proxy/container setups.
app.UseStaticFiles();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapGet("/user/background-image", [Authorize] async (
    ApplicationDbContext db,
    ICurrentUserAccessor currentUser,
    PhotoStorageService storage,
    CancellationToken cancellationToken) =>
{
    var userId = await currentUser.GetRequiredUserIdAsync(cancellationToken);
    var path = await db.UserSettings.AsNoTracking()
        .Where(x => x.OwnerUserId == userId)
        .Select(x => x.BackgroundImageRelativePath)
        .FirstOrDefaultAsync(cancellationToken);

    if (string.IsNullOrWhiteSpace(path))
        return Results.NotFound();

    var stream = storage.OpenRead(path);
    var contentType = PhotoStorageService.GetContentTypeForStoredPath(path);
    return Results.File(stream, contentType, enableRangeProcessing: true);
});

app.MapGet("/app/default-auth-image", async (
    AppSettingsService settingsService,
    PhotoStorageService storage,
    CancellationToken cancellationToken) =>
{
    var settings = await settingsService.GetOrCreateAsync(cancellationToken);
    if (string.IsNullOrWhiteSpace(settings.DefaultAuthImageRelativePath))
        return Results.NotFound();

    var stream = storage.OpenRead(settings.DefaultAuthImageRelativePath);
    var contentType = PhotoStorageService.GetContentTypeForStoredPath(settings.DefaultAuthImageRelativePath);
    return Results.File(stream, contentType, enableRangeProcessing: true);
});

app.MapGet("/photos/{id:int}", [Authorize] async (
    int id,
    ApplicationDbContext db,
    ICurrentUserAccessor currentUser,
    PhotoStorageService storage,
    CancellationToken cancellationToken) =>
{
    var userId = await currentUser.GetRequiredUserIdAsync(cancellationToken);
    var photo = await db.SightingPhotos
        .AsNoTracking()
        .Where(x => x.Id == id)
        .Include(x => x.Sighting)
        .Select(x => new
        {
            x.Id,
            x.StoredPath,
            x.ContentType,
            x.OriginalFileName,
            x.Sighting.OwnerUserId
        })
        .FirstOrDefaultAsync(cancellationToken);

    if (photo is null || photo.OwnerUserId != userId)
        return Results.NotFound();

    var stream = storage.OpenRead(photo.StoredPath);
    return Results.File(stream, contentType: photo.ContentType, fileDownloadName: photo.OriginalFileName);
});

// Add additional endpoints required by the Identity /Account Razor components.
app.MapAdditionalIdentityEndpoints();

app.Run();

static async Task EnsureSqliteUserSettingsColumnsAsync(ApplicationDbContext db)
{
    // Defensive schema repair:
    // We had earlier migrations created/removed during development; a local DB can end up missing
    // new columns even if the migration history looks "up to date". These ALTERs are safe to run
    // on SQLite at startup, but we avoid attempting ALTER when the column already exists because
    // EF logs those failures loudly even if we catch the exception.
    if (!db.Database.IsSqlite())
        return;

    static async Task<HashSet<string>> GetColumnNamesAsync(ApplicationDbContext db)
    {
        await using var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA table_info('UserSettings');";

        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            // PRAGMA table_info columns: cid, name, type, notnull, dflt_value, pk
            var name = reader["name"]?.ToString();
            if (!string.IsNullOrWhiteSpace(name))
                cols.Add(name);
        }

        return cols;
    }

    async Task TryAddAsync(string columnName, string sql)
    {
        var cols = await GetColumnNamesAsync(db);
        if (cols.Contains(columnName))
            return;

        await db.Database.ExecuteSqlRawAsync(sql);
    }

    await TryAddAsync("BackgroundImageRelativePath", "ALTER TABLE UserSettings ADD COLUMN BackgroundImageRelativePath TEXT NULL");
    await TryAddAsync("ThemeMode", "ALTER TABLE UserSettings ADD COLUMN ThemeMode TEXT NOT NULL DEFAULT 'system'");
    await TryAddAsync("SurfaceOpacityPercent", "ALTER TABLE UserSettings ADD COLUMN SurfaceOpacityPercent INTEGER NOT NULL DEFAULT 93");
    await TryAddAsync("DarkSurfaceOpacityPercent", "ALTER TABLE UserSettings ADD COLUMN DarkSurfaceOpacityPercent INTEGER NOT NULL DEFAULT 50");
}

static async Task EnsureSqliteAppSettingsTableAsync(ApplicationDbContext db)
{
    if (!db.Database.IsSqlite())
        return;

    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS AppSettings (
            Id INTEGER NOT NULL CONSTRAINT PK_AppSettings PRIMARY KEY AUTOINCREMENT,
            DefaultThemeMode TEXT NOT NULL DEFAULT 'system',
            DefaultAuthImageRelativePath TEXT NULL,
            ActiveSpeciesRegionKey TEXT NULL,
            ActiveSpeciesRegionName TEXT NULL,
            EmailEnabled INTEGER NOT NULL DEFAULT 0,
            EmailHost TEXT NULL,
            EmailPort INTEGER NULL DEFAULT 587,
            EmailUserNameProtected TEXT NULL,
            EmailPasswordProtected TEXT NULL,
            EmailFromEmail TEXT NULL,
            EmailFromName TEXT NULL DEFAULT 'AnimalTracker',
            EmailEnableSsl INTEGER NOT NULL DEFAULT 1,
            CreatedAtUtc TEXT NOT NULL DEFAULT (CURRENT_TIMESTAMP),
            UpdatedAtUtc TEXT NOT NULL DEFAULT (CURRENT_TIMESTAMP)
        );
        """);
}

static async Task EnsureSqliteAppSettingsColumnsAsync(ApplicationDbContext db)
{
    if (!db.Database.IsSqlite())
        return;

    static async Task<HashSet<string>> GetColumnNamesAsync(ApplicationDbContext db)
    {
        await using var conn = db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open)
            await conn.OpenAsync();

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA table_info('AppSettings');";

        var cols = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var name = reader["name"]?.ToString();
            if (!string.IsNullOrWhiteSpace(name))
                cols.Add(name);
        }

        return cols;
    }

    async Task TryAddAsync(string columnName, string sql)
    {
        var cols = await GetColumnNamesAsync(db);
        if (cols.Contains(columnName))
            return;

        await db.Database.ExecuteSqlRawAsync(sql);
    }

    await TryAddAsync("ActiveSpeciesRegionKey", "ALTER TABLE AppSettings ADD COLUMN ActiveSpeciesRegionKey TEXT NULL");
    await TryAddAsync("ActiveSpeciesRegionName", "ALTER TABLE AppSettings ADD COLUMN ActiveSpeciesRegionName TEXT NULL");
    await TryAddAsync("EmailEnabled", "ALTER TABLE AppSettings ADD COLUMN EmailEnabled INTEGER NOT NULL DEFAULT 0");
    await TryAddAsync("EmailHost", "ALTER TABLE AppSettings ADD COLUMN EmailHost TEXT NULL");
    await TryAddAsync("EmailPort", "ALTER TABLE AppSettings ADD COLUMN EmailPort INTEGER NULL DEFAULT 587");
    await TryAddAsync("EmailUserNameProtected", "ALTER TABLE AppSettings ADD COLUMN EmailUserNameProtected TEXT NULL");
    await TryAddAsync("EmailPasswordProtected", "ALTER TABLE AppSettings ADD COLUMN EmailPasswordProtected TEXT NULL");
    await TryAddAsync("EmailFromEmail", "ALTER TABLE AppSettings ADD COLUMN EmailFromEmail TEXT NULL");
    await TryAddAsync("EmailFromName", "ALTER TABLE AppSettings ADD COLUMN EmailFromName TEXT NULL DEFAULT 'AnimalTracker'");
    await TryAddAsync("EmailEnableSsl", "ALTER TABLE AppSettings ADD COLUMN EmailEnableSsl INTEGER NOT NULL DEFAULT 1");
}

static async Task EnsureAdminUserAsync(IServiceProvider sp)
{
    var config = sp.GetRequiredService<IConfiguration>();
    var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();

    var email = config["AnimalTracker:AdminEmail"] ?? config["ADMIN_EMAIL"];
    var password = config["AnimalTracker:AdminPassword"] ?? config["ADMIN_PASSWORD"];
    if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        return; // No admin configured.

    var existing = await userManager.FindByEmailAsync(email);
    if (existing is null)
    {
        var created = new ApplicationUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true
        };
        var result = await userManager.CreateAsync(created, password);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
        existing = created;
    }
    else if (!existing.EmailConfirmed)
    {
        // Keep configured admin usable without email confirmation blockers.
        existing.EmailConfirmed = true;
        var result = await userManager.UpdateAsync(existing);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
    }

    if (!await userManager.IsInRoleAsync(existing, AdminUserService.AdminRoleName))
    {
        var result = await userManager.AddToRoleAsync(existing, AdminUserService.AdminRoleName);
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(e => e.Description)));
    }
}

static string NormalizeThemeMode(string? mode)
{
    var normalized = (mode ?? string.Empty).Trim().ToLowerInvariant();
    return normalized is "light" or "dark" ? normalized : "system";
}

public partial class Program
{
}
