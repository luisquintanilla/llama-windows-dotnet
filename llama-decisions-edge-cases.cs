#!/usr/bin/env dotnet
#:project src/LlamaDecisions/LlamaDecisions.csproj

// Shows how LlamaDecisionClient maps requests that don't fit llama.cpp's /v1/systemone shape one-to-one.
// Set LLAMA_ENDPOINT to change the server, and pass a model name as the first argument to pick a model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.Text.Json;
using Microsoft.Extensions.AI;

var endpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var model = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL");

using IDecisionClient client = new LlamaDecisionClient(new Uri(endpoint), model);

const string Ticket = "The export button fails with error 503. Our report is due in one hour. Please contact me.";
JsonElement state = JsonSerializer.SerializeToElement(Ticket, SampleJsonContext.Default.String);
DecisionCandidate[] teams = [new("technical", "Software errors and failed operations"), new("other", "Anything else")];

await Run("Binary question with only true/false descriptions (sent as instructions)", () => new([
    new BinaryDecisionQuestion("contact", instructions: null,
        trueDescription: "The customer asks to be contacted.", falseDescription: "The customer doesn't ask to be contacted.")])
    { State = state });

await Run("Choice question without instructions (llama.cpp requires them)", () => new([
    new ChoiceDecisionQuestion("team", teams)]) { State = state });

await Run("Text contents without state (sent as the state string)", () => new([
    new ChoiceDecisionQuestion("team", teams, "Which team should handle this ticket?")])
    { Contents = [new TextContent(Ticket)] });

await Run("Text contents and state together (no place for the text)", () => new([
    new ChoiceDecisionQuestion("team", teams, "Which team should handle this ticket?")])
    { State = state, Contents = [new TextContent("Customer is on the Enterprise plan.")] });

using var http = new HttpClient();
byte[] photo = await http.GetByteArrayAsync("https://huggingface.co/datasets/huggingface/documentation-images/resolve/main/llama.cpp/example-inputs/broken-bag.png");
await Run("Image without state (sent with a null state)", () => new([
    new BinaryDecisionQuestion("bag", "Does this photo show a bag?")])
    { Contents = [new DataContent(photo, "image/png")] });

await Run("Score question with 11 levels (llama.cpp supports 2 to 10)", () => new([
    new ScoreDecisionQuestion("rating", [.. Enumerable.Range(0, 11).Select(i => new DecisionScoreLevel($"l{i}", $"{i} out of 10"))],
        "How satisfied is the customer?")]) { State = state });

async Task Run(string title, Func<DecisionRequest> createRequest)
{
    Console.WriteLine($"\n{title}");
    try
    {
        DecisionResponse response = await client.GetDecisionAsync(createRequest());
        foreach (DecisionAnswer answer in response.Answers)
        {
            Console.WriteLine(answer switch
            {
                BinaryDecisionAnswer binary => $"  {answer.QuestionId}: {binary.TrueProbability:0.000}",
                ChoiceDecisionAnswer choice => $"  {answer.QuestionId}: {choice.SelectedCandidateId} ({string.Join(", ", choice.Probabilities.Select(p => $"{p.Id}={p.Value:0.000}"))})",
                _ => $"  {answer.QuestionId}: {answer.Kind}",
            });
        }
    }
    catch (Exception ex) when (ex is NotSupportedException or ArgumentException or DecisionClientException)
    {
        Console.WriteLine($"  {ex.GetType().Name}: {ex.Message}");
    }
}

[System.Text.Json.Serialization.JsonSerializable(typeof(string))]
internal sealed partial class SampleJsonContext : System.Text.Json.Serialization.JsonSerializerContext;
