#!/usr/bin/env dotnet
#:package Microsoft.Extensions.AI@11.1.0
#:package Minos.NET.Extensions.AI.Decisions@2.1.4
#:package Minos.NET.SystemOne@2.1.4
#:property PublishAot=false

// Ask a llama.cpp decision model the same support-ticket questions as llama-decisions.cs, but through Minos.NET
// (https://github.com/MarcelRoozekrans/Minos.NET). Minos.NET.SystemOne calls llama.cpp's /v1/systemone route, and
// Minos.NET.Extensions.AI.Decisions adapts it to Microsoft.Extensions.AI's IDecisionClient.
// Set LLAMA_ENDPOINT to change the server, and pass a model name as the first argument to pick a model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
// Not "using Minos;": Minos has its own IDecisionClient, DecisionRequest and DecisionResponse, which clash with
// Microsoft.Extensions.AI's.
using Minos.Extensions.AI.Decisions;
using Minos.SystemOne;

var endpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var model = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL") ?? "d1";

// Minos wants the server root and adds v1/systemone itself.
var root = endpoint.TrimEnd('/');
if (root.EndsWith("/v1", StringComparison.OrdinalIgnoreCase)) root = root[..^3];

using IDecisionClient client = new SystemOneDecisionClient(new SystemOneDecisionClientOptions
{
    Provider = SystemOneProvider.Custom,
    BaseAddress = new Uri(root + "/"),
    Model = model,
}).AsUpstreamDecisionClient();

const string Ticket = "The export button fails with error 503. Our report is due in one hour. Please contact me.";

// 1. Untyped: questions built by hand.
var stopwatch = Stopwatch.StartNew();
DecisionResponse response = await client.GetDecisionAsync(new DecisionRequest(
[
    new ChoiceDecisionQuestion("team",
    [
        new("accounts", "Account details and subscription changes"),
        new("technical", "Software errors and failed operations"),
        new("other", "Requests outside these categories"),
    ], "Which team should handle this ticket?"),
    new ScoreDecisionQuestion("priority",
    [
        new("none", "No deadline"),
        new("week", "Within a week"),
        new("day", "Within a day"),
        new("hour", "Within an hour"),
    ], "How soon does the customer need help?"),
    new BinaryDecisionQuestion("contact", "Does the customer explicitly ask for contact?"),
])
{
    State = System.Text.Json.JsonSerializer.SerializeToElement(Ticket, TicketJsonContext.Default.String),
});
Console.WriteLine($"Minos decision from {response.ModelId} in {stopwatch.ElapsedMilliseconds} ms");

if (response.GetAnswer("team") is ChoiceDecisionAnswer team)
{
    Console.WriteLine($"  team:     {team.SelectedCandidateId} ({Format(team.Probabilities)})");
}

if (response.GetAnswer("priority") is ScoreDecisionAnswer priority)
{
    Console.WriteLine($"  priority: {priority.Score:0.00} of 3 ({Format(priority.Probabilities)})");
}

if (response.GetAnswer("contact") is BinaryDecisionAnswer contact)
{
    Console.WriteLine($"  contact:  {contact.TrueProbability:0.000}");
}

// 2. Typed: the same DecisionDefinition as llama-decisions.cs.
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
Console.WriteLine($"\nTyped decision through Minos in {stopwatch.ElapsedMilliseconds} ms: {typed.Result}");
Console.WriteLine($"  team distribution: {string.Join(", ", typed.GetChoiceDistribution(r => r.Team).Select(p => $"{p.Key}={p.Value:0.000}"))}");

static string Format(IEnumerable<DecisionProbability> probabilities) =>
    string.Join(", ", probabilities.Select(p => $"{p.Id}={p.Value:0.000}"));

public sealed record SupportTicket(string Subject, string Body, string Plan);

public sealed record TicketDecision(
    [Description("Which team should handle this ticket?")] Team Team,
    [Description("How soon does the customer need help?")] double Priority,
    [Description("Does the customer explicitly ask for contact?")] double Contact);

[JsonConverter(typeof(JsonStringEnumConverter<Team>))]
public enum Team
{
    [Description("Account details and subscription changes")] Accounts,
    [Description("Software errors and failed operations")] Technical,
    [Description("Requests outside these categories")] Other,
}

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(SupportTicket))]
[JsonSerializable(typeof(TicketDecision))]
internal sealed partial class TicketJsonContext : JsonSerializerContext;
