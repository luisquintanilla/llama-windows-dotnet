#!/usr/bin/env dotnet
#:package JevSharp@0.2.0
#:project src/LlamaDecisions/LlamaDecisions.csproj
#:property PublishAot=false

// Ask a llama.cpp decision model the same support-ticket questions as llama-decisions.cs, but through JevSharp
// (https://github.com/bariskisir/JevSharp), a .NET SDK for TypeSafe, OpenRouter, and Vercel decision endpoints.
// llama.cpp's /v1/systemone route speaks the TypeSafe protocol, so JevSharp works against it unchanged.
// Set LLAMA_ENDPOINT to change the server, and pass a model name as the first argument to pick a model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using JevSharp.Abstractions.Clients;
using JevSharp.Abstractions.Exceptions;
using JevSharp.Abstractions.Models;
using JevSharp.Abstractions.Protocols;
using JevSharp.Abstractions.Requests;
using JevSharp.Abstractions.Responses;
using JevSharp.Core.Clients;
using JevSharp.Core.Configuration;
using Microsoft.Extensions.AI;

var endpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var model = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL") ?? "d1";

// JevSharp needs the full route and an explicit model. llama.cpp doesn't need an API key, so send no auth headers.
var options = new JevClientOptions().UseCustom(
    new Uri($"{endpoint.TrimEnd('/')}/systemone"), JevProtocol.TypeSafe, model, headers: new Dictionary<string, string>());
options.Retry.MaxAttempts = 1;

using var jev = new JevClient(options);

const string Ticket = "The export button fails with error 503. Our report is due in one hour. Please contact me.";

// 1. JevSharp directly.
var stopwatch = Stopwatch.StartNew();
JevResponse response = await jev.EvaluateAsync(new JevRequest(Ticket, new Dictionary<string, JevQuestion>
{
    ["team"] = new ChoiceQuestion("Which team should handle this ticket?", new Dictionary<string, JevValue>
    {
        ["accounts"] = "Account details and subscription changes",
        ["technical"] = "Software errors and failed operations",
        ["other"] = "Requests outside these categories",
    }),
    ["priority"] = new ScoreQuestion("How soon does the customer need help?",
        ["No deadline", "Within a week", "Within a day", "Within an hour"]),
    ["contact"] = new NoulQuestion("Does the customer explicitly ask for contact?"),
}));
Console.WriteLine($"JevSharp decision from {response.Model ?? response.RequestedModel} in {stopwatch.ElapsedMilliseconds} ms");

var team = response.GetAnswer<ChoiceAnswer>("team");
Console.WriteLine($"  team:     {team.Choice} (confidence {team.Confidence:0.000}; {Format(team.Probabilities)})");

var priority = response.GetAnswer<ScoreAnswer>("priority");
Console.WriteLine($"  priority: {priority.Score:0.00} of 3 (confidence {priority.Confidence:0.000}; {Format(priority.Probabilities)})");

Console.WriteLine($"  contact:  {response.GetAnswer<NoulAnswer>("contact").Probability:0.000}");

// 2. The same JevSharp client behind Microsoft.Extensions.AI's IDecisionClient, so the typed helpers work over it too.
using IDecisionClient client = new JevDecisionClient(jev, model);

var definition = DecisionDefinition<TicketDecision>.Create(builder =>
{
    builder.Choice(result => result.Team);
    builder.ExpectedScore(result => result.Priority,
    [
        new("none", "No deadline"),
        new("week", "Within a week"),
        new("day", "Within a day"),
        new("hour", "Within an hour"),
    ]);
    builder.BinaryProbability(result => result.Contact);
}, TicketJsonContext.Default.Options);

stopwatch.Restart();
DecisionResponse<TicketDecision> typed = await client.GetDecisionAsync(new SupportTicket("Export broken", Ticket, Plan: "Enterprise"), definition);
Console.WriteLine($"\nTyped decision through IDecisionClient + JevSharp in {stopwatch.ElapsedMilliseconds} ms: {typed.Result}");
Console.WriteLine($"  team distribution: {string.Join(", ", typed.GetDistribution(r => r.Team).Select(p => $"{p.Key}={p.Value:0.000}"))}");

static string Format(IReadOnlyDictionary<string, double>? probabilities) =>
    probabilities is null ? "" : string.Join(", ", probabilities.Select(p => $"{p.Key}={p.Value:0.000}"));

/// <summary>A minimal <see cref="IDecisionClient"/> over a JevSharp client. Text state and questions only; JevSharp has no media inputs.</summary>
internal sealed class JevDecisionClient(IJevClient jev, string modelId) : IDecisionClient
{
    public async Task<DecisionResponse> GetDecisionAsync(DecisionRequest request, DecisionOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        JevValue state;
        if (request.State is JsonElement json)
        {
            state = JevValue.FromJson(json.GetRawText());
        }
        else if (request.Contents.All(c => c is TextContent))
        {
            // Like LlamaDecisionClient: with no State, text contents become the state string.
            state = string.Join("\n", request.Contents.OfType<TextContent>().Select(t => t.Text));
        }
        else
        {
            throw new NotSupportedException("JevSharp doesn't support image, audio, or file inputs.");
        }

        Dictionary<string, JevQuestion> questions = [];
        foreach (DecisionQuestion question in request.Questions)
        {
            JevValue instructions = Text(question.Instructions);
            questions[question.Id] = question switch
            {
                BinaryDecisionQuestion b => new NoulQuestion(instructions,
                    b.TrueDescription is null && b.FalseDescription is null ? null :
                    new NoulCriteria(b.TrueDescription is null ? null : Text(b.TrueDescription), b.FalseDescription is null ? null : Text(b.FalseDescription))),
                ChoiceDecisionQuestion c => new ChoiceQuestion(instructions, c.Candidates.ToDictionary(x => x.Id, x => Text(x.Description))),
                ScoreDecisionQuestion s => new ScoreQuestion(instructions, s.Levels.Select(x => Text(x.Description)).ToList()),
                _ => throw new NotSupportedException($"Question type '{question.GetType().Name}' isn't supported."),
            };
        }

        JevResponse response;
        try
        {
            response = await jev.EvaluateAsync(new JevRequest(state, questions), cancellationToken);
        }
        catch (JevException ex)
        {
            bool transient = ex is JevTimeoutException or JevRateLimitException or JevCircuitOpenException or JevConcurrencyLimitException ||
                ex is JevTransportException { IsTransient: true } ||
                ex is JevApiException { StatusCode: >= System.Net.HttpStatusCode.InternalServerError and not System.Net.HttpStatusCode.InternalServerError };
            string details = ex is JevApiException { Details: { } d } ? $" {d}" : "";
            throw new DecisionClientException($"{ex.Message}{details}", transient, ex);
        }

        List<DecisionAnswer> answers = [];
        foreach (DecisionQuestion question in request.Questions)
        {
            DecisionAnswer answer = (question, response.Answers.GetValueOrDefault(question.Id)) switch
            {
                (BinaryDecisionQuestion, NoulAnswer a) => new BinaryDecisionAnswer(question.Id, Math.Clamp(a.Probability, 0, 1)),
                (ChoiceDecisionQuestion, ChoiceAnswer a) => new ChoiceDecisionAnswer(question.Id, a.Choice,
                    a.Probabilities?.Select(p => new DecisionProbability(p.Key, Math.Clamp(p.Value, 0, 1))).ToList() ?? []),
                // JevSharp keys score probabilities by level index; map them back to level IDs.
                (ScoreDecisionQuestion s, ScoreAnswer a) => new ScoreDecisionAnswer(question.Id, Math.Clamp(a.Score, 0, s.Levels.Count - 1),
                    a.Probabilities?.Select(p => new DecisionProbability(s.Levels[int.Parse(p.Key)].Id, Math.Clamp(p.Value, 0, 1))).ToList() ?? []),
                _ => new UnansweredDecisionAnswer(question.Id, question.Kind),
            };
            if (response.Answers.GetValueOrDefault(question.Id) is ChoiceAnswer { Confidence: { } cc }) answer.AdditionalProperties = new() { ["confidence"] = cc };
            if (response.Answers.GetValueOrDefault(question.Id) is ScoreAnswer { Confidence: { } sc }) answer.AdditionalProperties = new() { ["confidence"] = sc };
            answer.RawRepresentation = response.Answers.GetValueOrDefault(question.Id);
            answers.Add(answer);
        }

        return new DecisionResponse(answers)
        {
            ModelId = response.Model ?? response.RequestedModel,
            Usage = response.Usage is { } u ? new UsageDetails { InputTokenCount = u.InputTokens, OutputTokenCount = u.OutputTokens } : null,
            RawRepresentation = response,
        };
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is not null ? null :
        serviceType == typeof(DecisionClientMetadata) ? new DecisionClientMetadata("jevsharp", defaultModelId: modelId) :
        serviceType.IsInstanceOfType(jev) ? jev :
        serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose() { } // The caller owns the JevSharp client.

    private static JevValue Text(IList<AIContent> contents) =>
        contents.All(c => c is TextContent)
            ? string.Concat(contents.OfType<TextContent>().Select(t => t.Text))
            : throw new NotSupportedException("JevSharp questions only support text.");
}

public sealed record SupportTicket(string Subject, string Body, string Plan);

public sealed record TicketDecision(
    [property: Description("Which team should handle this ticket?")] Team Team,
    [property: Description("How soon does the customer need help?")] double Priority,
    [property: Description("Does the customer explicitly ask for contact?")] double Contact);

[JsonConverter(typeof(JsonStringEnumConverter<Team>))]
public enum Team
{
    [Description("Account details and subscription changes")] Accounts,
    [Description("Software errors and failed operations")] Technical,
    [Description("Requests outside these categories")] Other,
}

[JsonSerializable(typeof(SupportTicket))]
[JsonSerializable(typeof(TicketDecision))]
internal sealed partial class TicketJsonContext : JsonSerializerContext;
