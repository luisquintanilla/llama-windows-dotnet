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
implements the experimental Microsoft.Extensions.AI decision abstractions, which are vendored until they ship
(see [`Vendor/README.md`](src/LlamaDecisions/Vendor/README.md)).

Start a decision model, then run a sample:

```powershell
llama serve -hf LiquidAI/d1-3B-GGUF:Q4_K_M --port 9932
$env:LLAMA_ENDPOINT = "http://localhost:9932/v1"
dotnet run llama-decisions.cs             # binary, choice and score questions, untyped and typed
dotnet run llama-decisions-edge-cases.cs  # how unsupported requests are mapped or rejected
dotnet run llama-decisions-jevsharp.cs    # the same questions through the JevSharp NuGet package
```

The tool sample lets a chat model call the decision model as a tool. It uses a tool-capable chat model, by default
`qwen2.5:3b` in [Ollama](https://ollama.com/) (set `CHAT_ENDPOINT` and `CHAT_MODEL` to change it):

```powershell
dotnet run llama-decisions-tool.cs        # DecisionDefinition.AsAIFunction through FunctionInvokingChatClient
```

The media sample needs a model with image and audio input, such as `LiquidAI/d1-Omni-2B-GGUF:Q8_0`:

```powershell
dotnet run llama-decisions-media.cs
```

`LLAMA_ENDPOINT` defaults to `http://localhost:9931/v1`, the Llama app. To pick a model on a server that hosts several,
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

Untyped request with Bind (only the answers the mapping reads must be answered)
  team: technical (technical=0.884, other=0.116; confidence 0.768)
  weather: unanswered (low_confidence)
  contact: 0.975
  bound: Triage { Team = Technical, Contact = 0.9751238601897205 }

Typed request with the same unanswerable question (all-or-nothing)
  DecisionUnansweredException (QuestionIds=Weather): The decision response did not answer required question(s): 'Weather'.
```

llama.cpp answers every question, even one it can't know (the weather question above got "rainy" with confidence
0.507). To show partial answers, the sample wraps the client in a small app-level policy that turns choice answers
below 0.6 confidence into `UnansweredDecisionAnswer`s.

`llama-decisions-jevsharp.cs` on d1-3B:

```text
JevSharp decision from LiquidAI/d1-3B-GGUF:Q4_K_M in 1224 ms
  team:     technical (confidence 0.907; accounts=0.014, technical=0.938, other=0.048)
  priority: 2.97 of 3 (confidence 0.975; 0=0.003, 1=0.003, 2=0.011, 3=0.983)
  contact:  0.975

Typed decision through IDecisionClient + JevSharp in 1140 ms: TicketDecision { Team = Technical, Priority = 2.9426409181632662, Contact = 0.9645056540277546 }
  team distribution: Accounts=0.010, Technical=0.943, Other=0.047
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

### Using JevSharp

[JevSharp](https://github.com/bariskisir/JevSharp) (MIT, [on NuGet](https://www.nuget.org/packages/JevSharp)) is a .NET
SDK for TypeSafe, OpenRouter and Vercel decision endpoints. llama.cpp's `/v1/systemone` speaks the TypeSafe protocol,
so JevSharp works against Llama with `UseCustom(new Uri(".../v1/systemone"), JevProtocol.TypeSafe, model, ...)`.
It gives the same answers as `LlamaDecisionClient` above.

[`llama-decisions-jevsharp.cs`](llama-decisions-jevsharp.cs) calls JevSharp directly, then wraps it in a small
`IDecisionClient` adapter so the same typed `DecisionDefinition` runs over it. JevSharp only sends text and JSON state,
so the adapter rejects images and audio. Use `LlamaDecisionClient` for media.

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
