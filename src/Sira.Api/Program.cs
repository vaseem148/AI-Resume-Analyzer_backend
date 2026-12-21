using System.Globalization;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Sira.Api;
using Sira.Api.Ai;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Features;
using Sira.Api.Web;
using Sira.Api.Work;
using Sira.Core.Reading;
using Sira.Samples;

// Numbers and dates look the same on every machine. ICU stays, because Arabic text has to be normalised.
CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

var command = args.FirstOrDefault(a => !a.StartsWith('-')) ?? "serve";
switch (command)
{
    case "read":
        // The process that opens files of strangers. It reads no configuration and is told no secrets.
        await SandboxReader.ServeAsync(Console.OpenStandardInput(), Console.OpenStandardOutput());
        return 0;
    case "measure":
        Commands.PrintMeasurements(args.Length > 1 && int.TryParse(args[1], out var seed) ? seed : Measure.PublishedSeed);
        return 0;
}

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration["PORT"] is { } port) builder.WebHost.UseUrls($"http://0.0.0.0:{port}");
var settings = Settings.From(builder.Configuration, builder.Environment);
LocalPostgres? local = null;
if (settings.Database is null && command != "openapi")
{
    local = await LocalPostgres.StartAsync(Path.Combine(Commands.ProjectFolder(), ".pgdata"), Settings.LocalPort, keep: true);
    settings = settings with { Database = local.Connection };
}

builder.WebHost.ConfigureKestrel(k =>
{
    k.AddServerHeader = false;
    k.Limits.MaxRequestBodySize = FileCheck.MaxBytes + 64 * 1024;
});
builder.Services.Configure<FormOptions>(f => f.MultipartBodyLengthLimit = FileCheck.MaxBytes + 64 * 1024);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<Db>(o => Db.Configure(o, settings.Database ?? "Host=nowhere"));
builder.Services.AddScoped<CurrentUser>().AddScoped<Sessions>().AddScoped<LoginGate>().AddScoped<Demo>();
builder.Services.AddScoped<WorkQueue>().AddScoped<Handlers>();
builder.Services.AddSingleton<IFileReader>(s => settings.Sandbox ? ActivatorUtilities.CreateInstance<SandboxReader>(s) : new DirectReader());
builder.Services.AddHttpClient("claude");
builder.Services.AddSingleton<Claude>().AddSingleton<AdService>().AddSingleton<RewriteService>();
if (command == "serve") builder.Services.AddHostedService<Workers>().AddHostedService<Cleaner>();
builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
    o.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
    // "skills": null is a mistake of the caller and not a crash of the server.
    o.SerializerOptions.RespectNullableAnnotations = true;
});
// In development the framework throws for a body that it cannot read. Here it is a 400 everywhere.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = false);
builder.Services.AddValidation();
builder.Services.AddProblemDetails(o => o.CustomizeProblemDetails = Problems.Fill);
builder.Services.AddOpenApi(o =>
{
    o.AddDocumentTransformer((document, _, _) =>
    {
        document.Info = new OpenApiInfo { Title = "Sira", Version = "1", Description = "Reads a CV, compares it with a job and proves every point." };
        document.Servers = [];
        return Task.CompletedTask;
    });
    // Answers always carry all of their fields. Only in requests can a field with a default be left out.
    o.AddSchemaTransformer((schema, context, _) =>
    {
        var type = Nullable.GetUnderlyingType(context.JsonTypeInfo.Type) ?? context.JsonTypeInfo.Type;
        if (schema.Properties is { Count: > 0 } properties && type.Namespace?.StartsWith("Sira", StringComparison.Ordinal) == true
            && !type.Name.EndsWith("Request", StringComparison.Ordinal)) schema.Required = properties.Keys.ToHashSet();
        return Task.CompletedTask;
    });
});
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = Sessions.Issuer,
        ValidAudience = Sessions.Issuer,
        IssuerSigningKey = new SymmetricSecurityKey(settings.JwtSecret),
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        ClockSkew = TimeSpan.FromSeconds(5),
    };
    o.Events = new JwtBearerEvents
    {
        OnTokenValidated = async context =>
        {
            var services = context.HttpContext.RequestServices;
            if (await services.GetRequiredService<Sessions>().FindAsync(context.Principal!) is { } user) services.GetRequiredService<CurrentUser>().Set(user);
            else context.Fail("The session has ended.");
        },
    };
});
builder.Services.AddAuthorizationBuilder().AddPolicy(Policies.Recruiter, p => p.RequireAuthenticatedUser().RequireAssertion(c =>
    c.Resource is HttpContext http && http.RequestServices.GetRequiredService<CurrentUser>().IsRecruiter));
Limits.Add(builder.Services);
if (settings.ProxyHops > 0)
{
    builder.Services.Configure<ForwardedHeadersOptions>(o =>
    {
        o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        o.ForwardLimit = settings.ProxyHops;
        o.KnownIPNetworks.Clear();
        o.KnownProxies.Clear();
    });
}

var app = builder.Build();
if (settings.ProxyHops > 0) app.UseForwardedHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
app.Use(async (http, next) =>
{
    var headers = http.Response.Headers;
    headers.XContentTypeOptions = "nosniff";
    headers.XFrameOptions = "DENY";
    headers["Referrer-Policy"] = "no-referrer";
    headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'; sandbox";
    headers["Cross-Origin-Resource-Policy"] = "same-origin";
    headers.CacheControl = "no-store";
    if (settings.SecureCookies) headers.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
    await next();
});
app.UseAuthentication();
app.UseRateLimiter();
app.UseAuthorization();

app.MapGet("/api/health", async (Db db, CancellationToken stop) =>
    await db.Database.CanConnectAsync(stop) ? Results.Ok(new { status = "ok" }) : Results.Json(new { status = "no database" }, statusCode: (int)HttpStatusCode.ServiceUnavailable))
    .ExcludeFromDescription();
app.MapOpenApi();
app.MapAuth();
app.MapCvs();
app.MapAds();
app.MapMatches();
app.MapHirings();

try
{
    if (command == "openapi")
    {
        // The list of endpoints exists once the app has started.
        app.Urls.Clear();
        app.Urls.Add("http://127.0.0.1:0");
        await app.StartAsync();
        await Commands.OpenApiAsync(app, Path.Combine(Commands.ProjectFolder(), args.ElementAtOrDefault(1) ?? "openapi.json"));
        await app.StopAsync();
        return 0;
    }
    await using (var scope = app.Services.CreateAsyncScope())
    {
        var db = scope.ServiceProvider.GetRequiredService<Db>();
        await db.Database.MigrateAsync();
        if (command == "seed" || command == "serve" && settings.SeedDemo) await scope.ServiceProvider.GetRequiredService<Demo>().SeedAsync(command == "seed");
        if (command == "disable") return await Commands.DisableAsync(db, args.ElementAtOrDefault(1));
    }
    if (command == "serve") await app.RunAsync();
    else if (command is not ("seed" or "migrate")) Console.Error.WriteLine($"Unknown command {command}. Known are serve, seed, migrate, disable <address>, measure [seed] and openapi [file].");
    return 0;
}
finally
{
    if (local is not null) await local.DisposeAsync();
}

namespace Sira.Api
{
    public static class Policies
    {
        public const string Recruiter = "recruiter";
    }
}
