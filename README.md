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

Llama also runs decision models, such as LiquidAI's d1, that answer questions about an input with probabilities instead
of generating text. The [`decisions`](decisions/README.md) folder calls them from
.NET with `IDecisionClient`, the experimental decision API in Microsoft.Extensions.AI.

Launch d1-3B in the Llama app the same way you launch a chat model, then run:

```powershell
dotnet run decisions/llama-decisions.cs
```

[`decisions/README.md`](decisions/README.md) covers the other samples, including tool calling, routing between chat
models, and images and audio with d1-Omni. For more decision samples, see
[dotnet-decision-samples](https://github.com/luisquintanilla/dotnet-decision-samples).