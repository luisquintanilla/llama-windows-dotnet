#!/usr/bin/env dotnet
#:package Microsoft.Extensions.AI.OpenAI@11.0.0
#:project src/LlamaDecisions/LlamaDecisions.csproj

// Route each chat request to a fast or a strong chat model, using a local decision model to decide before any chat
// model runs. RoutingChatClient calls the routing callback for every request; the callback asks d1 one yes/no question
// about the last user message and returns the chat client to use.
// LLAMA_ENDPOINT and LLAMA_DECISION_MODEL pick the decision model. CHAT_ENDPOINT, FAST_MODEL and STRONG_MODEL pick the
// chat models (Ollama's qwen2.5:3b and qwen2.5:7b by default).

#pragma warning disable MEAI001 // The decision and routing APIs are experimental.

using System.ClientModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;
using OpenAI;

var decisionEndpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var decisionModel = Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL");
var chatEndpoint = Environment.GetEnvironmentVariable("CHAT_ENDPOINT") ?? "http://localhost:11434/v1";
var fastModel = Environment.GetEnvironmentVariable("FAST_MODEL") ?? "qwen2.5:3b";
var strongModel = Environment.GetEnvironmentVariable("STRONG_MODEL") ?? "qwen2.5:7b";

using IDecisionClient decisions = new LlamaDecisionClient(new Uri(decisionEndpoint), decisionModel);
var openAI = new OpenAIClient(new ApiKeyCredential("no-key-required"), new OpenAIClientOptions { Endpoint = new Uri(chatEndpoint) });
using IChatClient fast = openAI.GetChatClient(fastModel).AsIChatClient();
using IChatClient strong = openAI.GetChatClient(strongModel).AsIChatClient();

var routing = DecisionDefinition<RouteDecision>.Create(
    builder => builder.BinaryProbability(result => result.NeedsReasoning),
    RoutingJsonContext.Default.Options);

// Below Low goes to the fast model, at or above High to the strong one. llama.cpp always answers, even when the model
// isn't sure, so the uncertain band in between goes to the strong model: sending an easy request there only costs
// time, but sending a hard one to the fast model costs answer quality.
const double Low = 0.35, High = 0.65;

RouteLog? lastRoute = null; // The callback's choice, for printing. RoutingChatClient doesn't report which client it picked.

using IChatClient chat = RoutingChatClient.Create(async (context, cancellationToken) =>
{
    string request = context.Messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? "";
    var stopwatch = Stopwatch.StartNew();
    try
    {
        DecisionResponse<RouteDecision> decision = await decisions.GetDecisionAsync(request, routing, cancellationToken: cancellationToken);
        double p = decision.Result.NeedsReasoning;
        (string route, IChatClient client) = p switch
        {
            < Low => ("fast", fast),
            >= High => ("strong", strong),
            _ => ("strong (uncertain)", strong),
        };
        lastRoute = new(route, p, stopwatch.Elapsed);
        return client;
    }
    catch (HttpRequestException)
    {
        // If the decision model is down, keep chatting on the strong model.
        lastRoute = new("strong (no decision)", null, stopwatch.Elapsed);
        return strong;
    }
});

string[] prompts =
[
    "What is the capital of Australia?",
    "Rewrite this to sound friendlier: \"Send me the report by 5.\"",
    "Hi there! How's it going?",
    "A bat and a ball cost $1.10 in total. The bat costs $1.00 more than the ball. How much does the ball cost?",
    "Plan a zero-downtime migration that renames a column in a busy PostgreSQL table used by three services.",
    "Write a C# method that returns the longest palindromic substring of a string, and explain its time complexity.",
    "In C#, should I store about 100 user settings in a List or a Dictionary?",
    "Convert 72 degrees Fahrenheit to Celsius.",
];

// Load every model once so the timings below don't include model load time.
Console.WriteLine($"Decision model: {decisionModel ?? "(server default)"} at {decisionEndpoint}");
Console.WriteLine($"Chat models: fast {fastModel}, strong {strongModel} at {chatEndpoint}");
try
{
    await decisions.GetDecisionAsync("warm up", routing);
}
catch (HttpRequestException ex)
{
    Console.WriteLine($"Decision model unavailable ({ex.Message}); every request will use the strong model.");
}
await fast.GetResponseAsync("Hi", new ChatOptions { MaxOutputTokens = 1 });
await strong.GetResponseAsync("Hi", new ChatOptions { MaxOutputTokens = 1 });

var options = new ChatOptions { Temperature = 0 };
TimeSpan totalDecision = TimeSpan.Zero, totalChat = TimeSpan.Zero;

foreach (string prompt in prompts)
{
    var stopwatch = Stopwatch.StartNew();
    ChatResponse response = await chat.GetResponseAsync(
        [new(ChatRole.System, "Answer in at most 150 words."), new(ChatRole.User, prompt)], options);
    TimeSpan total = stopwatch.Elapsed;

    RouteLog route = lastRoute!;
    TimeSpan chatTime = total - route.DecisionTime;
    totalDecision += route.DecisionTime;
    totalChat += chatTime;

    string reply = string.Join(' ', response.Text.Split((char[])['\r', '\n'], StringSplitOptions.RemoveEmptyEntries));
    Console.WriteLine($"\n> {prompt}");
    Console.WriteLine($"  route: {route.Route} -> {response.ModelId}, P(reasoning) = {(route.Probability is double p ? p.ToString("0.000") : "n/a")}");
    Console.WriteLine($"  decision {route.DecisionTime.TotalMilliseconds:0} ms, chat {chatTime.TotalMilliseconds:0} ms, " +
        $"{response.Usage?.InputTokenCount} in / {response.Usage?.OutputTokenCount} out tokens");
    Console.WriteLine($"  reply: {(reply.Length > 100 ? reply[..100] + "..." : reply)}");
}

Console.WriteLine($"\nRouting took {totalDecision.TotalMilliseconds:0} ms of {(totalDecision + totalChat).TotalMilliseconds:0} ms " +
    $"({totalDecision / (totalDecision + totalChat):P1}), {totalDecision.TotalMilliseconds / prompts.Length:0} ms per request.");

public sealed record RouteDecision(
    [property: Description("Does answering this request need careful, multi-step reasoning, such as math, planning, writing code, or weighing tradeoffs?")]
    double NeedsReasoning);

internal sealed record RouteLog(string Route, double? Probability, TimeSpan DecisionTime);

[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(RouteDecision))]
internal sealed partial class RoutingJsonContext : JsonSerializerContext;
