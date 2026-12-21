using System.Text.Json;
using Anthropic;
using Anthropic.Exceptions;
using Anthropic.Models.Beta.Messages;

namespace Sira.Api.Ai;

public enum NoAnswer { NoKey, Budget, Refused, Cut, Failed }

/// <param name="Value">Null when Claude gave no usable answer; then the rules do the work.</param>
public sealed record Answer<T>(T? Value, NoAnswer? Reason) where T : class;

/// <summary>
/// One question, one answer in a fixed form. Text from advertisements and CVs is passed as data, and nothing that
/// comes back is believed: callers look every quote and every fact up again.
/// </summary>
public sealed class Claude(Settings settings, IHttpClientFactory http, ILogger<Claude> log)
{
    public const string Model = "claude-opus-5-5";

    /// <summary>For the whole server, so that a public demo has a price that is known before.</summary>
    public const int CallsPerDay = 400;

    private static readonly Lock Counting = new();
    private static DateOnly _day;
    private static int _calls;

    public bool IsOn => settings.AnthropicKey is not null;

    public async Task<Answer<T>> AskAsync<T>(string instructions, string data, string schema, CancellationToken stop) where T : class
    {
        if (settings.AnthropicKey is not { } key) return new Answer<T>(null, NoAnswer.NoKey);
        if (!Take()) return new Answer<T>(null, NoAnswer.Budget);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(TimeSpan.FromSeconds(45));
        try
        {
            using var transport = http.CreateClient("claude");
            var client = new AnthropicClient { ApiKey = key, HttpClient = transport, MaxRetries = 1 };
            var message = await client.Beta.Messages.Create(new MessageCreateParams
            {
                Model = Model,
                MaxTokens = 8000,
                // A question that the model declines is asked again to another one inside the same call.
                Betas = ["server-side-fallback-2026-07-01"],
                Fallbacks = new Default(),
                System = instructions,
                OutputConfig = new BetaOutputConfig
                {
                    Effort = Effort.Low,
                    Format = new BetaJsonOutputFormat { Schema = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(schema)! },
                },
                Messages = [new BetaUserMessageParam { Content = data }],
            }, limit.Token);
            if (message.StopReason == "refusal") return new Answer<T>(null, NoAnswer.Refused);
            if (message.StopReason == "max_tokens") return new Answer<T>(null, NoAnswer.Cut);
            var text = string.Concat(message.Content.Select(b => b.TryPickText(out var t) ? t.Text : ""));
            var value = JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web);
            return new Answer<T>(value, value is null ? NoAnswer.Failed : null);
        }
        catch (Exception e) when (!stop.IsCancellationRequested
            && e is AnthropicException or JsonException or HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            // Without the message, which can repeat what was sent.
            log.LogWarning("Claude gave no answer ({Error}), the rules take over", e.GetType().Name);
            return new Answer<T>(null, NoAnswer.Failed);
        }
    }

    private static bool Take()
    {
        lock (Counting)
        {
            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            if (today != _day) (_day, _calls) = (today, 0);
            return ++_calls <= CallsPerDay;
        }
    }
}
