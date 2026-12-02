#!/usr/bin/env dotnet
#:project src/LlamaDecisions/LlamaDecisions.csproj

// Ask a llama.cpp decision model (such as LiquidAI/d1-3B-GGUF) three questions about a support ticket in a single pass.
// Set LLAMA_ENDPOINT to change the server, and pass a model name as the first argument to pick a model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

var endpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var model = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL");

using IDecisionClient client = new LlamaDecisionClient(new Uri(endpoint), model);

const string Ticket = "The export button fails with error 503. Our report is due in one hour. Please contact me.";

// 1. Untyped: build the questions yourself and read each answer.
DecisionRequest request = new(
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
};

var stopwatch = Stopwatch.StartNew();
DecisionResponse response = await client.GetDecisionAsync(request);
Console.WriteLine($"Untyped decision from {response.ModelId} in {stopwatch.ElapsedMilliseconds} ms ({response.Usage?.InputTokenCount} input tokens)");

var team = (ChoiceDecisionAnswer)response.GetAnswer("team");
Console.WriteLine($"  team:     {team.SelectedCandidateId} ({Format(team.Probabilities)})");

var priority = (ScoreDecisionAnswer)response.GetAnswer("priority");
Console.WriteLine($"  priority: {priority.Score:0.00} of 3 ({Format(priority.Probabilities)})");

var contact = (BinaryDecisionAnswer)response.GetAnswer("contact");
Console.WriteLine($"  contact:  {contact.TrueProbability:0.000}");

// 2. Typed: declare the questions from a result type, send any state object, and get the result back.
//    ExpectedScore computes the score from the level probabilities; Score uses the score llama.cpp reports.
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
    builder.Score(result => result.Impact,
    [
        new("one", "One person is affected"),
        new("team", "A team is affected"),
        new("company", "The whole company is affected"),
    ]);
    builder.BinaryProbability(result => result.Contact);
}, TicketJsonContext.Default.Options);

var ticket = new SupportTicket("Export broken", Ticket, Plan: "Enterprise");

stopwatch.Restart();
DecisionResponse<TicketDecision> typed = await client.GetDecisionAsync(ticket, definition);
Console.WriteLine($"\nTyped decision from {typed.ModelId} in {stopwatch.ElapsedMilliseconds} ms ({typed.Usage?.InputTokenCount} input tokens): {typed.Result}");
Console.WriteLine($"  team distribution: {string.Join(", ", typed.GetChoiceDistribution(r => r.Team).Select(p => $"{p.Key}={p.Value:0.000}"))}");

static string Format(IEnumerable<DecisionProbability> probabilities) =>
    string.Join(", ", probabilities.Select(p => $"{p.Id}={p.Value:0.000}"));

public sealed record SupportTicket(string Subject, string Body, string Plan);

public sealed record TicketDecision(
    [property: Description("Which team should handle this ticket?")] Team Team,
    [property: Description("How soon does the customer need help?")] double Priority,
    [property: Description("How many people are affected?")] double Impact,
    [property: Description("Does the customer explicitly ask for contact?")] double Contact);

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
