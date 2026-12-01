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
Untyped decision from LiquidAI/d1-3B-GGUF:Q4_K_M in 1243 ms (186 input tokens)
  team:     technical (accounts=0.014, technical=0.938, other=0.048)
  priority: 2.97 of 3 (none=0.003, week=0.003, day=0.011, hour=0.983)
  contact:  0.975

Typed decision in 1276 ms: TicketDecision { Team = Technical, Priority = 2.943852452164559, Contact = 0.9620277355526469 }
  team distribution: Accounts=0.010, Technical=0.944, Other=0.046
```

`llama-decisions-media.cs` on d1-Omni:

```text
Return photo (image/png, 3857 ms, LiquidAI/d1-Omni-2B-GGUF:Q8_0): damaged
  damaged=0.973, good_condition=0.019, cannot_assess=0.008
Voice report (audio/wav, 2811 ms, LiquidAI/d1-Omni-2B-GGUF:Q8_0): plumbing
  plumbing=0.920, electrical=0.013, heating=0.008, other=0.059
```

The same sample on d1-3B, which reads images but not audio. Its image requests took about 35 seconds each on this
machine, compared with about 4 seconds on d1-Omni:

```text
Return photo (image/png, 32704 ms, LiquidAI/d1-3B-GGUF:Q4_K_M): damaged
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
  team: technical (technical=0.883, other=0.117)

Text contents and state together (no place for the text)
  NotSupportedException: llama.cpp has no input for text contents when State is set. Put the text in State, or send the text contents without State.

Image without state (sent with a null state)
  bag: 0.988

Score question with 11 levels (llama.cpp supports 2 to 10)
  NotSupportedException: Score question 'rating' has 11 levels, but llama.cpp supports 2 to 10.
```

`llama-decisions-jevsharp.cs` on d1-3B:

```text
JevSharp decision from LiquidAI/d1-3B-GGUF:Q4_K_M in 1190 ms
  team:     technical (confidence 0.907; accounts=0.014, technical=0.938, other=0.048)
  priority: 2.97 of 3 (confidence 0.975; 0=0.003, 1=0.003, 2=0.011, 3=0.983)
  contact:  0.975

Typed decision through IDecisionClient + JevSharp in 1149 ms: TicketDecision { Team = Technical, Priority = 2.943852452164559, Contact = 0.9620277355526469 }
  team distribution: Accounts=0.010, Technical=0.944, Other=0.046
```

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
  error, which surfaces as `DecisionClientException`.
- Score questions support 2 to 10 levels. Choice and score confidence is in the answer's `AdditionalProperties["confidence"]`.
