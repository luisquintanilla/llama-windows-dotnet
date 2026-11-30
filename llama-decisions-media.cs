#!/usr/bin/env dotnet
#:project src/LlamaDecisions/LlamaDecisions.csproj

// Ask a multimodal llama.cpp decision model (such as LiquidAI/d1-Omni-2B-GGUF) about a photo and a voice recording.
// Set LLAMA_ENDPOINT to change the server, and pass a model name as the first argument to pick a model.

#pragma warning disable MEAI001 // The decision APIs are experimental.

using System.Diagnostics;
using Microsoft.Extensions.AI;

var endpoint = Environment.GetEnvironmentVariable("LLAMA_ENDPOINT") ?? "http://localhost:9931/v1";
var model = args.Length > 0 ? args[0] : Environment.GetEnvironmentVariable("LLAMA_DECISION_MODEL");

using IDecisionClient client = new LlamaDecisionClient(new Uri(endpoint), model);
using var http = new HttpClient();

const string Examples = "https://huggingface.co/datasets/huggingface/documentation-images/resolve/main/llama.cpp/example-inputs";

// A return photo: is the product damaged?
var photo = new DataContent(await http.GetByteArrayAsync($"{Examples}/broken-bag.png"), "image/png");
await DecideAsync("Return photo", "A customer submitted this product photo with a return request in a shopping app.", photo,
    new ChoiceDecisionQuestion("damage",
    [
        new("damaged", "No, the product shows visible damage"),
        new("good_condition", "Yes, the product appears to be in good condition with no visible damage"),
        new("cannot_assess", "The photo does not show enough detail to assess the condition of the product"),
    ], "Is this product in good condition?"));

// A voice report: which maintenance team should handle it? Models without audio support return an error.
var recording = new DataContent(await http.GetByteArrayAsync($"{Examples}/audio.wav"), "audio/wav");
await DecideAsync("Voice report", "A tenant submitted this voice report in a property maintenance app.", recording,
    new ChoiceDecisionQuestion("team",
    [
        new("plumbing", "Water leaks, blocked drains, taps, toilets, or water supply problems"),
        new("electrical", "Power supply, lights, sockets, or electrical wiring problems"),
        new("heating", "Heating, radiators, or temperature control problems"),
        new("other", "Another type of problem, multiple unrelated problems, or a report that is too unclear to route"),
    ], "Which maintenance team should handle the problem described by the tenant?"));

async Task DecideAsync(string title, string state, DataContent media, DecisionQuestion question)
{
    var stopwatch = Stopwatch.StartNew();
    try
    {
        DecisionResponse response = await client.GetDecisionAsync(state, [question], contents: [media]);
        var answer = (ChoiceDecisionAnswer)response.GetAnswer(question.Id);
        Console.WriteLine($"{title} ({media.MediaType}, {stopwatch.ElapsedMilliseconds} ms, {response.ModelId}): {answer.SelectedCandidateId}");
        Console.WriteLine($"  {string.Join(", ", answer.Probabilities.Select(p => $"{p.Id}={p.Value:0.000}"))}");
    }
    catch (DecisionClientException ex)
    {
        Console.WriteLine($"{title} ({media.MediaType}): the model couldn't answer. {ex.Message}");
    }
}
