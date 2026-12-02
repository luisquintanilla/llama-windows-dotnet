# Vendored decision abstractions

These files come from unmerged dotnet/extensions pull requests. The files under `Abstractions` and `Typed` are copied
unchanged, in the upstream `Microsoft.Extensions.AI` namespace, so they can be deleted once the packages ship.

| Folder | Source | Branch | Commit |
| --- | --- | --- | --- |
| `Abstractions` | [dotnet/extensions#7795](https://github.com/dotnet/extensions/pull/7795), `src/Libraries/Microsoft.Extensions.AI.Abstractions/Decisions` | `luisquintanilla-decision-foundation-api` | `77484f3867` |
| `Typed` | [dotnet/extensions#7796](https://github.com/dotnet/extensions/pull/7796), `src/Libraries/Microsoft.Extensions.AI/Decisions` | `luisquintanilla-decision-interoperability-layer` | `4e9820de2c` |

`Typed` omits the public `Bind` extension and `DecisionAnswerSet` (`DecisionAnswerSet.cs`, `DecisionBindingExtensions.cs`),
which were approved for removal from #7796 after `4e9820de2c`. To read partial answers, pattern-match the results of
`DecisionResponse.GetAnswer` instead.

`Shims.cs` replaces the internal dotnet/extensions helpers they use (`DiagnosticIds` and `Throw`).
`LlamaDecisionClient` follows the pattern of `OpenAIDecisionClient` from
[dotnet/extensions#7957](https://github.com/dotnet/extensions/pull/7957) (`3bbb83549b`), which lets service errors
propagate unchanged.

To drop the vendored code, delete this folder and reference the `Microsoft.Extensions.AI` package version that
includes the decision APIs.
