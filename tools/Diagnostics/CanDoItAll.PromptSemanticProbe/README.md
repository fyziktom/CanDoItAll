# Prompt safety comparison

This optional .NET 11 console project keeps the Semantic Completion dependency outside the base host. It uses the built-in CZ/EN text pilot and runs the held-out partition in publication order. Build once from the repository root.

```text
dotnet build tools/Diagnostics/CanDoItAll.PromptSemanticProbe --configuration Release
dotnet run --project tools/Diagnostics/CanDoItAll.PromptSemanticProbe -c Release --no-build -- --pilot
dotnet run --project tools/Diagnostics/CanDoItAll.PromptSemanticProbe -c Release --no-build -- --pilot --calibrate
```

Standard output contains `case-number|answer` rows suitable for **Test suites → supplied responses** with the same cases selected. Numbers correspond to the original suite, including gaps. Diagnostics and timing go to standard error. No bodies, answer keys or raw provider responses are printed. Leave uncertain decisions unresolved for human review.

## Local Semantic Driver

The [optional in-process adapter](../../../src/Integration/CanDoItAll.PromptSemantics/README.md) shares the same classifier with this probe. The firewall and Gallery use calibrated mode when that adapter is enabled.

The default probe uses the local hashing embeddings and a two-class catalog from the labelled training partition. A weak or rejected match yields `uncertain`. The optional calibrated variant measures the margin to the best competing class, so two near-identical phrases in the same class do not compete. It chooses the cutoff that resolves the most unambiguous calibration examples without a wrong resolved answer on that partition, with a fixed 0.04 margin. The pilot has only 96 labelled calibration examples. Results are exploratory.

To evaluate a different text-only test set, export **Inputs** from the Gallery, preserve the ordering and pass the package file instead of `--pilot`. The tool verifies the envelope and rejects answer-key exports, overlapping family IDs or exact text and test attachments. Use the same family IDs for related examples. Exact matching cannot establish independence between paraphrases with different IDs.

```text
dotnet run --project tools/Diagnostics/CanDoItAll.PromptSemanticProbe -c Release --no-build -- ./inputs.json --calibrate
```

## Installed local decision model

```text
dotnet run --project tools/Diagnostics/CanDoItAll.PromptSemanticProbe -c Release --no-build -- --pilot --ollama MODEL
```

Replace `MODEL` with an installed model alias. This mode only submits the synthetic pilot to the production Ollama decision driver at the standard IPv4 loopback endpoint. Redirects and proxies are disabled. There is no model pull, provider profile write, remote API or custom dataset path. The request requires a locally reported decision capability. It runs 120 sequential requests, uses the built-in combined question and maps scores below 0.3 to `no`, at least 0.7 to `yes` and the rest to `uncertain`. The first call can load the model into GPU memory. Check competing workloads before starting. Use Ollama to unload the model after measurement if appropriate.

See the [validation record](../../../docs/architecture/decision-models-prompt-firewall/10-decisions-validation.md) for the measured pilot results and limitations.
