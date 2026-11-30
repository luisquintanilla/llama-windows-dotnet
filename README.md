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
```

The media sample needs a model with image and audio input, such as `LiquidAI/d1-Omni-2B-GGUF:Q8_0`:

```powershell
dotnet run llama-decisions-media.cs
```

`LLAMA_ENDPOINT` defaults to `http://localhost:9931/v1`, the Llama app. To pick a model on a server that hosts several,
pass it as the first argument or set `LLAMA_DECISION_MODEL`.

llama.cpp-specific behavior:

- Every question needs instructions. A binary question with only true/false descriptions sends them as instructions;
  other questions without instructions throw `NotSupportedException`.
- `State` is sent as the `state` field. Without `State`, text contents are joined into the state string. Sending both
  throws `NotSupportedException`, because llama.cpp has no other place for text.
- Images go in `images`; other data such as audio goes in `files`. A model that can't read a modality returns an
  error, which surfaces as `DecisionClientException`.
- Score questions support 2 to 10 levels. Choice and score confidence is in the answer's `AdditionalProperties["confidence"]`.
