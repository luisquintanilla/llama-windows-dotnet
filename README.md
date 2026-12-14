# Llama on Windows with .NET

A .NET 11 file-based chat app for models running locally in [Llama](https://llama.app/).
It streams responses and gives the model two tools: `GetMachineInfo` and `ListModels`.

With the .NET 11 SDK installed and Llama running with a downloaded model:

```powershell
dotnet run llama-chat.cs
```

See the [blog post](https://devblogs.microsoft.com/dotnet/local-models-dotnet-llama-windows/) for installation,
model selection, and an explanation of the code.

## Decision models

Llama also serves *decision models* (such as LiquidAI's d1 family) that answer structured questions about an input
instead of generating text: yes/no probabilities, a choice among labels, or a score on a scale.
See [Decision models](https://llama.app/docs/decision-models).

[`src/LlamaDecisions`](src/LlamaDecisions) is a small `IDecisionClient` for llama.cpp's `/v1/systemone` endpoint. It
implements the experimental decision abstractions from Microsoft.Extensions.AI 11.1.0.

In the Llama app, launch d1-3B the same way you launch a chat model. Llama serves it on port 9931, the samples'
default. Then run a sample:

```powershell
dotnet run llama-decisions.cs             # binary, choice and score questions, untyped and typed
dotnet run llama-decisions-edge-cases.cs  # how unsupported requests are mapped or rejected
dotnet run llama-decisions-minos.cs       # the same questions through the Minos.NET NuGet packages
```

The tool sample lets a chat model call the decision model as a tool. It uses a tool-capable chat model, by default
`qwen2.5:3b` in [Ollama](https://ollama.com/) (set `CHAT_ENDPOINT` and `CHAT_MODEL` to change it):

```powershell
dotnet run llama-decisions-tool.cs        # DecisionDefinition.AsAIFunction through FunctionInvokingChatClient
```

The routing sample uses the decision model to pick a chat model for each request, with `RoutingChatClient`. It needs
two chat models, by default `qwen2.5:3b` (fast) and `qwen2.5:7b` (strong) in Ollama (set `CHAT_ENDPOINT`,
`FAST_MODEL` and `STRONG_MODEL` to change them):

```powershell
ollama pull qwen2.5:7b
dotnet run llama-decisions-routing.cs     # RoutingChatClient that asks d1 which chat model to use
```

The media sample needs a model with image and audio input, such as `LiquidAI/d1-Omni-2B-GGUF:Q8_0`:

```powershell
dotnet run llama-decisions-media.cs
```

`LLAMA_ENDPOINT` defaults to `http://localhost:9931/v1`, the Llama app. If you start the model from a terminal with
`llama serve` on another port, set `LLAMA_ENDPOINT` to match. To pick a model on a server that hosts several,
pass it as the first argument or set `LLAMA_DECISION_MODEL`.

### Example output

Recorded on a Windows laptop with Llama 0.14.1. Probabilities and latencies vary by hardware and model build.

`llama-decisions.cs` on d1-3B:

```text
Untyped decision from LiquidAI/d1-3B-GGUF:Q4_K_M in 1158 ms (186 input tokens)
  team:     technical (accounts=0.014, technical=0.937, other=0.049)
  priority: 2.97 of 3 (none=0.003, week=0.003, day=0.011, hour=0.983)
  contact:  0.977

Typed decision from LiquidAI/d1-3B-GGUF:Q4_K_M in 1490 ms (346 input tokens): TicketDecision { Team = Technical, Priority = 2.9429500474880093, Impact = 0.7162216218642483, Contact = 0.9620277355526469 }
  team distribution: Accounts=0.010, Technical=0.943, Other=0.047
```

`llama-decisions-media.cs` on d1-Omni:

```text
Return photo (image/png, 4103 ms, LiquidAI/d1-Omni-2B-GGUF:Q8_0): damaged
  damaged=0.973, good_condition=0.019, cannot_assess=0.008
Voice report (audio/wav, 3118 ms, LiquidAI/d1-Omni-2B-GGUF:Q8_0): plumbing
  plumbing=0.920, electrical=0.013, heating=0.008, other=0.059
```

The same sample on d1-3B, which reads images but not audio. Its image requests took about 35 seconds each on this
machine, compared with about 4 seconds on d1-Omni:

```text
Return photo (image/png, 36050 ms, LiquidAI/d1-3B-GGUF:Q4_K_M): damaged
  damaged=0.970, good_condition=0.016, cannot_assess=0.013
Voice report (audio/wav): the model couldn't answer. llama.cpp returned 500 (InternalServerError): Failed to load image or audio file
```

`llama-decisions-edge-cases.cs` on d1-3B:

```text
Binary question with only true/false descriptions (sent as instructions)
  contact: 0.989

Choice question without instructions (llama.cpp requires them)
  NotSupportedException: Question 'team' has no instructions, but llama.cpp requires instructions for every choice question.

Text contents without state (sent as the state string)
  team: technical (technical=0.883, other=0.117; confidence 0.767)

Text contents and state together (no place for the text)
  NotSupportedException: llama.cpp has no input for text contents when State is set. Put the text in State, or send the text contents without State.

Image without state (sent with a null state)
  bag: 0.988

Score question with 11 levels (llama.cpp supports 2 to 10)
  NotSupportedException: Score question 'rating' has 11 levels, but llama.cpp supports 2 to 10.

Unreachable server
  HttpRequestException (StatusCode=none): No connection could be made because the target machine actively refused it. (127.0.0.1:1)

Server error (a route llama.cpp doesn't serve)
  HttpRequestException (StatusCode=NotFound): llama.cpp returned 404 (NotFound): File Not Found

Already-canceled token
  TaskCanceledException: A task was canceled.

Canceled after 50 ms
  TaskCanceledException: The operation was canceled.

Untyped request (pattern matching skips unanswered questions)
  team: technical (technical=0.884, other=0.116; confidence 0.768)
  weather: unanswered (low_confidence)
  contact: 0.975
  read: Triage { Team = Technical, Weather = , Contact = 0.9751238601897205 }

Typed request with the same unanswerable question (every answer required)
  DecisionUnansweredException (QuestionIds=Weather): The decision response did not answer required question(s): 'Weather'.
```

llama.cpp answers every question, even one it can't know (the weather question above got "rainy" with confidence
0.507). To show partial answers, the sample wraps the client in a small app-level policy that turns choice answers
below 0.6 confidence into `UnansweredDecisionAnswer`s. The untyped request reads each answer with pattern matching,
for example `response.GetAnswer("team") is ChoiceDecisionAnswer team ? teamEnum.Parse(team.SelectedCandidateId) : null`,
so an unanswered question becomes `null`. The typed `GetDecisionAsync<TState, TResult>` requires every answer.

`llama-decisions-minos.cs` on d1-3B:

```text
Minos decision from LiquidAI/d1-3B-GGUF:Q4_K_M in 3071 ms
  team:     technical (accounts=0.014, technical=0.938, other=0.048)
  priority: 2.97 of 3 (none=0.003, week=0.003, day=0.011, hour=0.983)
  contact:  0.975

Typed decision through Minos in 1005 ms: TicketDecision { Team = Technical, Priority = 2.943852452164559, Contact = 0.9620277355526469 }
  team distribution: Accounts=0.010, Technical=0.944, Other=0.046
```

`llama-decisions-tool.cs` with qwen2.5:3b in Ollama calling d1-3B (first ticket shown; about 26 seconds for all three):

```text
User: Subject: Export broken. Plan: Enterprise. Body: The export button fails with error 503. Our report is due in one hour. Please contact me.
  tool call triage_ticket: {
  "state": {
    "Body": "The export button fails with error 503. Our report is due in one hour. Please contact me.",
    "Plan": "Enterprise",
    "Subject": "Export broken."
  }
}
  tool result: {
  "Team": "Technical",
  "Priority": 2.926520014421782,
  "Contact": 0.966040519652844
}
Assistant: The ticket should be handled by the Technical team with high priority and contact the customer.
```

Without the system prompt's hint about the `state` argument, qwen2.5:3b sent `Subject`, `Body` and `Plan` at the top
level instead of inside `state`, so every call failed with "missing a value for the required parameter 'state'".

`llama-decisions-routing.cs` with d1-3B routing between qwen2.5:3b and qwen2.5:7b in Ollama (after a warm-up call to
each model):

```text
> What is the capital of Australia?
  route: fast -> qwen2.5:3b, P(reasoning) = 0.020
  decision 465 ms, chat 777 ms, 30 in / 8 out tokens
  reply: The capital of Australia is Canberra.

> Rewrite this to sound friendlier: "Send me the report by 5."
  route: fast -> qwen2.5:3b, P(reasoning) = 0.020
  decision 786 ms, chat 1018 ms, 40 in / 11 out tokens
  reply: Please send me the report by 5 PM.

> Hi there! How's it going?
  route: fast -> qwen2.5:3b, P(reasoning) = 0.018
  decision 456 ms, chat 1462 ms, 31 in / 23 out tokens
  reply: Hello! I'm doing well, thanks for asking. How about you? How's everything going with you?

> A bat and a ball cost $1.10 in total. The bat costs $1.00 more than the ball. How much does the ball cost?
  route: strong -> qwen2.5:7b, P(reasoning) = 0.842
  decision 620 ms, chat 8727 ms, 57 in / 77 out tokens
  reply: The ball costs $0.05. If the ball cost more than $0.05, the bat would not be $1.00 more expensive th...

> Plan a zero-downtime migration that renames a column in a busy PostgreSQL table used by three services.
  route: strong -> qwen2.5:7b, P(reasoning) = 0.943
  decision 575 ms, chat 16781 ms, 45 in / 157 out tokens
  reply: To rename a column in a busy PostgreSQL table with zero downtime, follow these steps: 1. **Add a new...

> Write a C# method that returns the longest palindromic substring of a string, and explain its time complexity.
  route: strong -> qwen2.5:7b, P(reasoning) = 0.883
  decision 576 ms, chat 24012 ms, 47 in / 241 out tokens
  reply: Here's a C# method to find the longest palindromic substring: ```csharp public static string Longest...

> In C#, should I store about 100 user settings in a List or a Dictionary?
  route: strong -> qwen2.5:7b, P(reasoning) = 0.725
  decision 687 ms, chat 6705 ms, 43 in / 60 out tokens
  reply: For 100 user settings, a Dictionary would be more efficient. Dictionaries provide faster access (O(1...

> Convert 72 degrees Fahrenheit to Celsius.
  route: strong (uncertain) -> qwen2.5:7b, P(reasoning) = 0.605
  decision 464 ms, chat 10738 ms, 32 in / 103 out tokens
  reply: To convert 72 degrees Fahrenheit to Celsius, use the formula: \(C = \frac{5}{9} \times (F - 32)\). P...

Routing took 4628 ms of 74849 ms (6.2%), 579 ms per request.
```

The routing decision costs about half a second per request. That's small next to a strong-model answer, but on this
machine it roughly doubles the latency of a short fast-model answer. Requests with a probability between 0.35 and 0.65
go to the strong model, because the decision model always answers, even when it isn't sure. If the decision model is
unreachable, the sample routes every request to the strong model.

### Using Minos.NET

[Minos.NET](https://github.com/MarcelRoozekrans/Minos.NET) is a community .NET library for decision models.
[Minos.NET.SystemOne](https://www.nuget.org/packages/Minos.NET.SystemOne) calls llama.cpp's `/v1/systemone` route, and
[Minos.NET.Extensions.AI.Decisions](https://www.nuget.org/packages/Minos.NET.Extensions.AI.Decisions) (beta) wraps it as
an `IDecisionClient` with `AsUpstreamDecisionClient()`. It gives the same answers as `LlamaDecisionClient` above.

[`llama-decisions-minos.cs`](llama-decisions-minos.cs) runs the same untyped and typed requests over it. Minos also has
its own `IDecisionClient`, `DecisionRequest` and `DecisionResponse` types, so the sample imports `Minos.SystemOne` and
`Minos.Extensions.AI.Decisions` but not `Minos`.

Two differences from `LlamaDecisionClient`:

- When the response has no answer for a question, Minos throws `MinosDecisionException` instead of returning an
  `UnansweredDecisionAnswer`, so pattern matching on unanswered questions, as in `llama-decisions-edge-cases.cs`,
  doesn't apply.
- Minos's `Custom` provider doesn't send images. Use `LlamaDecisionClient` for media.

### llama.cpp-specific behavior


- Every question needs instructions. A binary question with only true/false descriptions sends them as instructions;
  other questions without instructions throw `NotSupportedException`.
- `State` is sent as the `state` field. Without `State`, text contents are joined into the state string. Sending both
  throws `NotSupportedException`, because llama.cpp has no other place for text.
- Images go in `images`; other data such as audio goes in `files`. A model that can't read a modality returns an
  error status.
- Errors propagate unchanged: connection failures, timeouts, cancellation and JSON errors as thrown, and an error
  status as `HttpRequestException` with its `StatusCode` and llama.cpp's message.
- llama.cpp never leaves a question unanswered or refuses, so responses never contain `UnansweredDecisionAnswer`.
- Score questions support 2 to 10 levels. Choice and score confidence is in the answer's `AdditionalProperties["confidence"]`.
