#!/usr/bin/env dotnet
#:package Microsoft.Extensions.AI.OpenAI@11.0.0
#:property PublishAot=false
#:project src/LlamaDecisions/LlamaDecisions.csproj

// Let a chat model call a llama.cpp decision model as a tool. The decision definition becomes an AIFunction with
// AsAIFunction, and FunctionInvokingChatClient runs it whenever the chat model asks for it.
// CHAT_ENDPOINT and CHAT_MODEL pick a tool-capable chat model (Ollama's qwen2.5:3b by default).
// LLAMA_ENDPOINT and LLAMA_DECISION_MODEL pick the decision model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.ClientModel;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using OpenAI;

var chatEndpoint = Environment.GetEnvironmentVariable("CHAT_ENDPOINT") ?? "http://localhost:11434/v1";
var chatModel = Environment.GetEnvironmentVariable("CHAT_MODEL") ?? "qwen2.5:3b";
var decisionEndpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var decisionModel = Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL");

using IDecisionClient decisions = new LlamaDecisionClient(new Uri(decisionEndpoint), decisionModel);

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

AIFunction triage = definition.AsAIFunction<SupportTicket>(
    decisions,
    new AIFunctionFactoryOptions { Name = "triage_ticket", Description = "Decide which team handles a support ticket, how urgent it is, and whether to contact the customer." });

Console.WriteLine($"Tool schema for {triage.Name}:\n{triage.JsonSchema}\n");

IChatClient chat = new OpenAIClient(new ApiKeyCredential("no-key-required"), new OpenAIClientOptions { Endpoint = new Uri(chatEndpoint) })
    .GetChatClient(chatModel)
    .AsIChatClient()
    .AsBuilder()
    .UseFunctionInvocation()
    .Build();

string[] tickets =
[
    "Subject: Export broken. Plan: Enterprise. Body: The export button fails with error 503. Our report is due in one hour. Please contact me.",
    "Subject: Change billing email. Plan: Free. Body: Please update the billing email on my account to new@example.com. No rush.",
    "Hi, can you triage this? Someone says the dashboard is slow sometimes.",
];

foreach (string ticket in tickets)
{
    Console.WriteLine($"User: {ticket}");
    ChatResponse response = await chat.GetResponseAsync(
        [
            // Small models tend to flatten the "state" wrapper and send Subject/Body/Plan at the top level, so spell out the shape.
            new(ChatRole.System, "You are a support assistant. Use the triage_ticket tool to triage tickets. Pass the ticket as a single object argument named state, like {\"state\": {\"Subject\": ..., \"Body\": ..., \"Plan\": ...}}. Then summarize the result in one sentence."),
            new(ChatRole.User, ticket),
        ],
        new ChatOptions { Tools = [triage], Temperature = 0 });

    foreach (AIContent content in response.Messages.SelectMany(m => m.Contents))
    {
        switch (content)
        {
            case FunctionCallContent call:
                Console.WriteLine($"  tool call {call.Name}: {JsonSerializer.Serialize(call.Arguments, AIJsonUtilities.DefaultOptions)}");
                break;
            case FunctionResultContent result:
                Console.WriteLine($"  tool result: {(result.Exception is { } ex ? $"{ex.GetType().Name}: {ex.Message}" : JsonSerializer.Serialize(result.Result, AIJsonUtilities.DefaultOptions))}");
                break;
        }
    }

    Console.WriteLine($"Assistant: {response.Text}\n");
}

public sealed record SupportTicket(
    [property: Description("The ticket subject line")] string Subject,
    [property: Description("The ticket body")] string Body,
    [property: Description("The customer's plan, such as Free or Enterprise")] string Plan);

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

