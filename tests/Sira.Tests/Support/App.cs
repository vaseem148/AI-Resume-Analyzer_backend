using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sira.Api.Auth;
using Sira.Api.Data;
using Sira.Api.Features;

namespace Sira.Tests.Support;

/// <summary>The API as it runs, on a database of its own. Only what is said here is different.</summary>
public sealed class Host(string database, IReadOnlyDictionary<string, string>? settings = null, FakeClaude? claude = null) : WebApplicationFactory<Program>
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };

    private static int _address;

    public LogBook Log { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var all = new Dictionary<string, string>
        {
            ["DATABASE_URL"] = database,
            ["JWT_SECRET"] = "a secret that is only used inside of tests",
            ["SEED_DEMO"] = "false",
            ["SANDBOX"] = "false",
            ["PROXY_HOPS"] = "1",
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string>()) all[key] = value;
        foreach (var (key, value) in all) builder.UseSetting(key, value);
        builder.ConfigureLogging(l => l.ClearProviders().SetMinimumLevel(LogLevel.Trace).AddProvider(Log));
        builder.ConfigureTestServices(s =>
        {
            if (claude is not null) s.AddHttpClient("claude").ConfigurePrimaryHttpMessageHandler(() => claude);
        });
    }

    /// <summary>Somebody at a computer of their own, with an address that nobody else has.</summary>
    public Visitor Visitor() => new(CreateDefaultClient(new Uri("https://sira.test")), NewAddress());

    public static string NewAddress()
    {
        var n = Interlocked.Increment(ref _address);
        return $"10.{n >> 16 & 255}.{n >> 8 & 255}.{n & 255}";
    }

    public async Task<Visitor> SignUpAsync(Role role = Role.Candidate)
    {
        var visitor = Visitor();
        visitor.Email = $"{Guid.NewGuid():N}@example.com";
        var answer = await visitor.PostAsync("/api/auth/register", new { name = "Test Person", email = visitor.Email, password = Sira.Tests.Support.Visitor.Password, role });
        await visitor.SignedInAsync(answer);
        return visitor;
    }

    public async Task<T> WithDbAsync<T>(Func<Db, Task<T>> work)
    {
        await using var scope = Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<Db>());
    }
}

/// <summary>A browser: keeps the access token in memory and the cookie in its jar.</summary>
public sealed class Visitor(HttpClient http, string address)
{
    public const string Password = "correct horse 7";

    public string Email { get; set; } = "";
    public string? Token { get; set; }
    public string? Cookie { get; set; }

    public async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, HttpContent? content = null, string? from = null)
    {
        using var request = new HttpRequestMessage(method, path) { Content = content };
        request.Headers.Add("X-Forwarded-For", from ?? address);
        if (Token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Token);
        if (Cookie is not null && path.StartsWith("/api/auth", StringComparison.Ordinal)) request.Headers.Add("Cookie", $"{Sessions.Cookie}={Cookie}");
        var response = await http.SendAsync(request);
        return response;
    }

    public Task<HttpResponseMessage> GetAsync(string path) => SendAsync(HttpMethod.Get, path);
    public Task<HttpResponseMessage> DeleteAsync(string path) => SendAsync(HttpMethod.Delete, path);
    public Task<HttpResponseMessage> PostAsync(string path, object? body = null, string? from = null) =>
        SendAsync(HttpMethod.Post, path, body is null ? null : JsonContent.Create(body, options: Host.Json), from);
    public Task<HttpResponseMessage> PutAsync(string path, object body) => SendAsync(HttpMethod.Put, path, JsonContent.Create(body, options: Host.Json));
    public Task<HttpResponseMessage> PatchAsync(string path, object body) => SendAsync(HttpMethod.Patch, path, JsonContent.Create(body, options: Host.Json));

    public async Task<T> ReadAsync<T>(string path) => await Answers.OkAsync<T>(await GetAsync(path));

    public async Task SignedInAsync(HttpResponseMessage answer)
    {
        Token = (await Answers.OkAsync<SignedIn>(answer)).AccessToken;
        Cookie = CookieOf(answer);
    }

    public Task<HttpResponseMessage> LogInAsync(string? email = null, string password = Password, string? from = null) =>
        PostAsync("/api/auth/login", new { email = email ?? Email, password }, from);

    public static string? CookieOf(HttpResponseMessage answer) =>
        answer.Headers.TryGetValues("Set-Cookie", out var values) ? values.First().Split(';')[0][(Sessions.Cookie.Length + 1)..] : null;

    public async Task<HttpResponseMessage> UploadAsync(byte[] file, string name = "cv.pdf", string path = "/api/cvs")
    {
        using var form = new MultipartFormDataContent { { new ByteArrayContent(file), "file", name } };
        return await SendAsync(HttpMethod.Post, path, form);
    }

    /// <summary>Uploads a file and waits until the workers have looked at it.</summary>
    public async Task<CvDetail> UploadAndWaitAsync(byte[] file, string name = "cv.pdf")
    {
        var cv = await Answers.OkAsync<CvSummary>(await UploadAsync(file, name));
        return await Answers.UntilAsync(() => ReadAsync<CvDetail>($"/api/cvs/{cv.Id}"), c => c.Cv.Status != CvStatus.Queued);
    }

    /// <summary>A sample CV, its job, and the two compared.</summary>
    public async Task<MatchSummary> SampleMatchAsync(string sample = "backend")
    {
        var cv = await Answers.OkAsync<CvSummary>(await PostAsync("/api/cvs/sample", new { sample }));
        var text = (await ReadAsync<List<SampleView>>("/api/samples")).First(s => s.Id == sample).AdText;
        var ad = await Answers.OkAsync<AdView>(await PostAsync("/api/ads", new { text }));
        return await Answers.OkAsync<MatchSummary>(await PostAsync("/api/matches", new { cvId = cv.Id, adId = ad.Id }));
    }
}

public static class Answers
{
    public static async Task<T> OkAsync<T>(HttpResponseMessage answer)
    {
        var text = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.StatusCode == HttpStatusCode.OK, $"{(int)answer.StatusCode} {text[..Math.Min(400, text.Length)]}");
        return JsonSerializer.Deserialize<T>(text, Host.Json)!;
    }

    /// <summary>The answer is a problem in the form of RFC 9457 and says nothing about the inside of the server.</summary>
    public static async Task<JsonElement> ProblemAsync(HttpResponseMessage answer, HttpStatusCode status, string code)
    {
        var text = await answer.Content.ReadAsStringAsync();
        Assert.True(answer.StatusCode == status, $"{(int)answer.StatusCode} instead of {(int)status}: {text[..Math.Min(400, text.Length)]}");
        Assert.Equal("application/problem+json", answer.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Exception", text, StringComparison.Ordinal);
        var problem = JsonDocument.Parse(text).RootElement;
        Assert.Equal(code, problem.GetProperty("code").GetString());
        return problem;
    }

    public static async Task<T> UntilAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        for (var i = 0; ; i++)
        {
            var value = await read();
            if (done(value)) return value;
            Assert.True(i < 600, "The work was not done in time.");
            await Task.Delay(50);
        }
    }
}

/// <summary>Everything that is logged, to look for what must never be there.</summary>
public sealed class LogBook : ILoggerProvider
{
    public ConcurrentQueue<string> Lines { get; } = new();

    public ILogger CreateLogger(string categoryName) => new Page(this, categoryName);

    public void Dispose() { }

    private sealed class Page(LogBook book, string category) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Debug;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            book.Lines.Enqueue($"{logLevel} {category} {formatter(state, exception)} {exception}");
    }
}

/// <summary>Stands where the network would be. No test ever talks to the real service.</summary>
public sealed class FakeClaude : HttpMessageHandler
{
    public ConcurrentQueue<string> Asked { get; } = new();

    /// <summary>What comes back for a question: a status and the body of a message.</summary>
    public Func<string, (HttpStatusCode, string)> Answer { get; set; } = _ => (HttpStatusCode.OK, Message("{}"));

    public static string Message(string text, string stop = "end_turn") => JsonSerializer.Serialize(new
    {
        id = "msg_test",
        type = "message",
        role = "assistant",
        model = "claude-opus-5-5",
        content = new[] { new { type = "text", text } },
        stop_reason = stop,
        stop_sequence = (string?)null,
        usage = new { input_tokens = 10, output_tokens = 10 },
    });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var body = await request.Content!.ReadAsStringAsync(cancellationToken);
        Asked.Enqueue(body);
        var (status, text) = Answer(body);
        return new HttpResponseMessage(status) { Content = new StringContent(text, System.Text.Encoding.UTF8, "application/json"), RequestMessage = request };
    }

    // The client disposes of its transport after each question; this one is asked again.
    protected override void Dispose(bool disposing) => base.Dispose(false);
}

/// <summary>One API for the tests that do not disturb each other, with the demo accounts.</summary>
public sealed class SharedHost(Postgres postgres) : IAsyncLifetime
{
    public Host App { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        App = new Host(await postgres.CreateDatabaseAsync(), new Dictionary<string, string> { ["SEED_DEMO"] = "true" });
        _ = App.Server;
    }

    public ValueTask DisposeAsync() => App.DisposeAsync();
}

[CollectionDefinition]
public sealed class ApiCollection : ICollectionFixture<SharedHost>;
