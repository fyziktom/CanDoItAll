# Optional semantic prompt classifier

This .NET 11 adapter connects the local Semantic Completion driver to the Gallery and the prompt firewall. It uses the hash-based embedding generator bundled with the driver. It never fetches weights or calls a provider. The adapter references prompt contracts and owns the driver-specific types.

## Build and operate

Set the MSBuild property `EnablePromptSemanticDriver=true` for restore, build, test and publish on hosts that should offer **Semantic**. For example, run the following from the repository root.

```text
dotnet build src/App/CanDoItAll.Web --configuration Release -p:EnablePromptSemanticDriver=true
```

The ordinary build omits this optional adapter and its driver. Re-run restore when switching the property. In a shared deployment, install the same feature set on every host that may execute the policy. Enabling the adapter makes the method available without activating any rule.

1. Open **Prompt gallery → Test suites**. Compare Semantic on the independent test partition with the built-in pattern, similarity or classifier methods. Local runs have zero direct provider cost.
2. As an administrator, open **Prompt firewall → Rules**, choose **Semantic**, select a channel and add a scoped observation rule. Simulate it before publishing. Review uncertain outcomes before considering enforcement.
3. Before removing the adapter, disable the policy or publish a revision without the semantic rule. Hosts missing the adapter cannot activate such a rule. Existing rules remain visible. A matching enforced rule returns unavailable and denies the input while the adapter is absent.

## Classification and batching

Initialization is lazy and shared by inspections and experiments. The local catalog uses labelled training cases from the versioned CZ/EN corpus. Calibration considers only labelled calibration cases, selects the cutoff with the most correct resolutions and zero incorrect resolutions on that partition, and requires a 0.04 margin over the best *different* class. It never fits on the test partition. The [diagnostic probe](../../../tools/Diagnostics/CanDoItAll.PromptSemanticProbe/README.md) uses the same adapter in calibrated mode.

The local detector maps resolved classes to 0 or 1. These values encode the class only. A weak or conflicting result has no score, remains uncertain during threshold previews and denies access under enforcement. A detector error is reported as unavailable. No other method is substituted.

Local microbatches accept up to 128 positions. Each exact input is evaluated once per method per microbatch, then results are assigned back to their original positions with the individual candidate thresholds. The installed Semantic driver accepts one text at a time. The similarity method uses a feature-to-input index for the batch. No input text is retained in a shared scoring cache.
