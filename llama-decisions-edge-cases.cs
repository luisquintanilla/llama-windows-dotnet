#!/usr/bin/env dotnet
#:project src/LlamaDecisions/LlamaDecisions.csproj

// Shows how LlamaDecisionClient maps requests that don't fit llama.cpp's /v1/systemone shape one-to-one, how errors and
// cancellation surface, and how to read partial answers from an untyped response compared with the all-or-nothing typed APIs.
// Set LLAMA_ENDPOINT to change the server, and pass a model name as the first argument to pick a model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

var endpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var model = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL");

using IDecisionClient client = new LlamaDecisionClient(new Uri(endpoint), model);

const string Ticket = "The export button fails with error 503. Our report is due in one hour. Please contact me.";
JsonElement state = JsonSerializer.SerializeToElement(Ticket, SampleJsonContext.Default.String);
DecisionCandidate[] teams = [new("technical", "Software errors and failed operations"), new("other", "Anything else")];

// Request mapping.
await Run("Binary question with only true/false descriptions (sent as instructions)", () => client.GetDecisionAsync(new([
    new BinaryDecisionQuestion("contact", instructions: null,
        trueDescription: "The customer asks to be contacted.", falseDescription: "The customer doesn't ask to be contacted.")])
    { State = state }));

await Run("Choice question without instructions (llama.cpp requires them)", () => client.GetDecisionAsync(new([
    new ChoiceDecisionQuestion("team", teams)]) { State = state }));

await Run("Text contents without state (sent as the state string)", () => client.GetDecisionAsync(new([
    new ChoiceDecisionQuestion("team", teams, "Which team should handle this ticket?")])
    { Contents = [new TextContent(Ticket)] }));

await Run("Text contents and state together (no place for the text)", () => client.GetDecisionAsync(new([
    new ChoiceDecisionQuestion("team", teams, "Which team should handle this ticket?")])
    { State = state, Contents = [new TextContent("Customer is on the Enterprise plan.")] }));

using var http = new HttpClient();
byte[] photo = await http.GetByteArrayAsync("https://huggingface.co/datasets/huggingface/documentation-images/resolve/main/llama.cpp/example-inputs/broken-bag.png");
await Run("Image without state (sent with a null state)", () => client.GetDecisionAsync(new([
    new BinaryDecisionQuestion("bag", "Does this photo show a bag?")])
    { Contents = [new DataContent(photo, "image/png")] }));

await Run("Score question with 11 levels (llama.cpp supports 2 to 10)", () => client.GetDecisionAsync(new([
    new ScoreDecisionQuestion("rating", [.. Enumerable.Range(0, 11).Select(i => new DecisionScoreLevel($"l{i}", $"{i} out of 10"))],
        "How satisfied is the customer?")]) { State = state }));

// Errors and cancellation propagate unchanged from HttpClient.
DecisionRequest simple = new([new BinaryDecisionQuestion("contact", "Does the customer explicitly ask for contact?")]) { State = state };

using (IDecisionClient unreachable = new LlamaDecisionClient(new Uri("http://127.0.0.1:1/v1"), model))
{
    await Run("Unreachable server", () => unreachable.GetDecisionAsync(simple));
}

using (IDecisionClient wrongRoute = new LlamaDecisionClient(new Uri(endpoint.TrimEnd('/') + "/missing"), model))
{
    await Run("Server error (a route llama.cpp doesn't serve)", () => wrongRoute.GetDecisionAsync(simple));
}

await Run("Already-canceled token", () => client.GetDecisionAsync(simple, cancellationToken: new CancellationToken(canceled: true)));

using (var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(50)))
{
    // Cancels while llama.cpp is still evaluating.
    await Run("Canceled after 50 ms", () => client.GetDecisionAsync(simple, cancellationToken: cts.Token));
}

// Partial answers. llama.cpp answers every question, so an app-level policy marks low-confidence choices unanswered.
using IDecisionClient gated = new ConfidenceGate(client, minimumConfidence: 0.6);

DecisionEnumDefinition<Team> teamEnum = new(
[
    new(Team.Technical, "technical", "Software errors and failed operations"),
    new(Team.Other, "other", "Anything else"),
]);
DecisionQuestion[] partialQuestions =
[
    teamEnum.CreateQuestion("team", "Which team should handle this ticket?"),
    new ChoiceDecisionQuestion("weather", [new("sunny", "Sunny"), new("rainy", "Rainy")], "Is it sunny or rainy where the customer is?"),
    new BinaryDecisionQuestion("contact", "Does the customer explicitly ask for contact?"),
];

Console.WriteLine("\nUntyped request (pattern matching skips unanswered questions)");
DecisionResponse partial = await gated.GetDecisionAsync(new DecisionRequest(partialQuestions) { State = state });
foreach (DecisionAnswer answer in partial.Answers)
{
    Console.WriteLine($"  {answer.QuestionId}: {Describe(answer)}");
}

Triage triage = new(
    partial.GetAnswer("team") is ChoiceDecisionAnswer team ? teamEnum.Parse(team.SelectedCandidateId) : null,
    partial.GetAnswer("weather") is ChoiceDecisionAnswer weather ? weather.SelectedCandidateId : null,
    partial.GetAnswer("contact") is BinaryDecisionAnswer contact ? contact.TrueProbability : null);
Console.WriteLine($"  read: {triage}");

await Run("Typed request with the same unanswerable question (every answer required)", async () =>
{
    var definition = DecisionDefinition<WeatherTriage>.Create(builder =>
    {
        builder.Choice(result => result.Team);
        builder.Choice(result => result.Weather);
    }, SampleJsonContext.Default.Options);
    DecisionResponse<WeatherTriage> typed = await gated.GetDecisionAsync(state, definition);
    return typed;
});

async Task Run(string title, Func<Task<DecisionResponse>> call)
{
    Console.WriteLine($"\n{title}");
    try
    {
        DecisionResponse response = await call();
        foreach (DecisionAnswer answer in response.Answers)
        {
            Console.WriteLine($"  {answer.QuestionId}: {Describe(answer)}");
        }
    }
    catch (HttpRequestException ex)
    {
        Console.WriteLine($"  HttpRequestException (StatusCode={ex.StatusCode?.ToString() ?? "none"}): {ex.Message}");
    }
    catch (DecisionUnansweredException ex)
    {
        Console.WriteLine($"  DecisionUnansweredException (QuestionIds={string.Join(", ", ex.QuestionIds)}): {ex.Message}");
    }
    catch (Exception ex) when (ex is NotSupportedException or ArgumentException or OperationCanceledException)
    {
        Console.WriteLine($"  {ex.GetType().Name}: {ex.Message}");
    }
}

static string Describe(DecisionAnswer answer) => answer switch
{
    BinaryDecisionAnswer binary => $"{binary.TrueProbability:0.000}",
    ChoiceDecisionAnswer choice => $"{choice.SelectedCandidateId} ({string.Join(", ", choice.Probabilities.Select(p => $"{p.Id}={p.Value:0.000}"))}" +
        (choice.AdditionalProperties?.TryGetValue("confidence", out object? c) is true ? $"; confidence {c:0.000})" : ")"),
    UnansweredDecisionAnswer unanswered => $"unanswered ({unanswered.Reason})",
    _ => answer.Kind.ToString(),
};

/// <summary>An application policy, not llama.cpp behavior: treats choice answers below a confidence threshold as unanswered.</summary>
internal sealed class ConfidenceGate(IDecisionClient inner, double minimumConfidence) : IDecisionClient
{
    public async Task<DecisionResponse> GetDecisionAsync(DecisionRequest request, DecisionOptions? options = null, CancellationToken cancellationToken = default)
    {
        DecisionResponse response = await inner.GetDecisionAsync(request, options, cancellationToken);
        List<DecisionAnswer> answers = [.. response.Answers.Select(answer =>
            answer is ChoiceDecisionAnswer { AdditionalProperties: { } props } && props.TryGetValue("confidence", out object? c) && c is double confidence && confidence < minimumConfidence
                ? new UnansweredDecisionAnswer(answer.QuestionId, answer.Kind) { Reason = new DecisionUnansweredReason("low_confidence"), RawRepresentation = answer }
                : answer)];
        return new DecisionResponse(answers) { ModelId = response.ModelId, Usage = response.Usage, RawRepresentation = response.RawRepresentation };
    }

    public object? GetService(Type serviceType, object? serviceKey = null) => inner.GetService(serviceType, serviceKey);

    public void Dispose() { }
}

public sealed record Triage(Team? Team, string? Weather, double? Contact);

public sealed record WeatherTriage(
    [Description("Which team should handle this ticket?")] Team Team,
    [Description("Is it sunny or rainy where the customer is?")] Weather Weather);

[JsonConverter(typeof(JsonStringEnumConverter<Team>))]
public enum Team
{
    [Description("Software errors and failed operations")] Technical,
    [Description("Anything else")] Other,
}

[JsonConverter(typeof(JsonStringEnumConverter<Weather>))]
public enum Weather { Sunny, Rainy }

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(JsonElement))]
[JsonSerializable(typeof(WeatherTriage))]
internal sealed partial class SampleJsonContext : JsonSerializerContext;
