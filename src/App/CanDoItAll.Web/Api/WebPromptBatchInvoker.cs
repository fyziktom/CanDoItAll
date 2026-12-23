using System.Text;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Api;

internal sealed partial class WebPromptExperimentInvoker {
    private IRemoteChatBatchPort Remote => batch ?? throw new PromptExperimentBlockedException();

    private static bool IsFreeLocalDecision(ProviderProfile profile, DecisionTarget target) {
        if (target.Protocol != DecisionProtocol.Ollama || !DecisionModelPolicy.IsLocal(profile, target)) {
            return false;
        }
        var tariff = ProviderExecutionPricing.Freeze(profile.Id, target.Model, profile.ModelPrices,
            profile.PricingSourceRevision ?? "unversioned-runtime-profile");
        return ProviderExecutionPricing.Evaluate(tariff, null, null, null, null, true).Kind == ProviderPriceEvidenceKind.ExplicitFree;
    }

    public async Task<decimal?> EstimateCeilingAsync(PromptBatchContext context, bool remote, IReadOnlyList<string> inputs,
        CancellationToken token) {
        await RequireAsync(token);
        if (await owners.RequireAsync(true, token) != context.Owner) {
            throw new UnauthorizedAccessException();
        }
        var route = context.Candidate.Target;
        var profile = await ProfileAsync(route, token);
        if (!remote && route.Method == PromptExperimentMethod.Ollama &&
            IsFreeLocalDecision(profile, new(route.ProviderId, route.Model, DecisionProtocol.Ollama))) {
            return 0;
        }
        if (route.Method != PromptExperimentMethod.Chat || !RemoteBatchPolicy.Supports(profile, route.Model)) {
            return null;
        }
        try {
            var window = inputs.Max(text => RemoteBatchPolicy.MaximumInputTokens(route.Model, text, context.Candidate.Instruction));
            return remote
                ? RemoteBatchPolicy.MaximumCostUsd(profile, route.Model, window, context.MaxOutputTokens)
                : RemoteBatchPolicy.MaximumSynchronousCostUsd(profile, route.Model, window, context.MaxOutputTokens);
        } catch (ArgumentException) {
            return null;
        }
    }

    private const int MaximumInspections = 4;

    private sealed record CheckedRow(PromptExperimentInput Input, string Text, PromptAuthorization Permission);

    private static void ValidateRows(IReadOnlyList<PromptExperimentInput> rows, PromptTestSuiteOwner owner) {
        if (rows.Count is < 1 or > PromptExperimentDetectors.MaximumBatchSize ||
            rows.Any(item => item.OperationId == Guid.Empty || item.Owner != owner) ||
            rows.DistinctBy(item => item.OperationId).Count() != rows.Count) {
            throw new PromptExperimentBlockedException();
        }
    }

    private async IAsyncEnumerable<IReadOnlyList<CheckedRow>> CheckedRowsAsync(
        IReadOnlyList<PromptExperimentInput> rows, RowAccess access,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken token) {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        var pending = new List<Task<CheckedRow>>();
        var next = 0;
        try {
            while (next < rows.Count || pending.Count > 0) {
                var ready = new List<CheckedRow>();
                while (next < rows.Count && pending.Count < MaximumInspections) {
                    token.ThrowIfCancellationRequested();
                    var check = InspectAsync(rows[next++], stop.Token);
                    if (check.IsCompletedSuccessfully) {
                        ready.Add(await check);
                    } else {
                        pending.Add(check);
                    }
                }
                if (ready.Count == 0) {
                    await Task.WhenAny(pending);
                }
                foreach (var done in pending.Where(task => task.IsCompleted).ToArray()) {
                    pending.Remove(done);
                    ready.Add(await done);
                }
                yield return ready;
            }
        } finally {
            if (pending.Count > 0) {
                await stop.CancelAsync();
                try {
                    await Task.WhenAll(pending);
                } catch (OperationCanceledException) when (stop.IsCancellationRequested) {
                    // Remaining inspections belong to a batch the caller abandoned.
                }
            }
        }

        async Task<CheckedRow> InspectAsync(PromptExperimentInput input, CancellationToken ct) {
            var text = input.Input;
            if (input.Attachment is { MediaType: "text/plain" } file) {
                text += "\n\n" + new UTF8Encoding(false, true).GetString(file.Data);
            }
            if (input.Attachment is { MediaType: not "text/plain" } || text.Length > input.Candidate.Target.MaximumTextLength) {
                throw new PromptExperimentBlockedException();
            }
            return new(input, text, await InspectRowAsync(input, text, access, ct));
        }
    }

    public async Task<IReadOnlyList<PromptBatchOutcome>> EvaluateLocalAsync(IReadOnlyList<PromptExperimentInput> inputs, CancellationToken token) {
        var principal = await RequireAsync(token);
        var owner = await owners.RequireAsync(true, token);
        var rows = inputs.ToArray();
        ValidateRows(rows, owner);
        if (rows.Any(input => !PromptExperimentDetectors.Targets.Contains(input.Candidate.Target))) {
            throw new PromptExperimentBlockedException();
        }

        async ValueTask CheckOwnerAsync(CancellationToken ct) {
            if ((await RequireAsync(ct)).Stamp != principal.Stamp || await owners.RequireAsync(true, ct) != owner) {
                throw new UnauthorizedAccessException();
            }
        }

        var outcomes = new List<PromptBatchOutcome>(rows.Length);
        var access = new RowAccess(principal, CheckOwnerAsync);
        await foreach (var ready in CheckedRowsAsync(rows, access, token)) {
            await CheckOwnerAsync(token);
            var eligible = new List<CheckedRow>();
            foreach (var row in ready) {
                if (!row.Permission.Inspection.Allowed) {
                    outcomes.Add(new(row.Input.OperationId, PromptAttemptState.Blocked));
                    continue;
                }
                try {
                    await RequireCurrentAsync(row.Permission, token);
                    eligible.Add(row);
                } catch (PromptExperimentBlockedException) {
                    outcomes.Add(new(row.Input.OperationId, PromptAttemptState.Blocked));
                }
            }
            if (eligible.Count == 0) {
                continue;
            }
            var responses = await PromptExperimentDetectors.EvaluateBatchAsync(
                eligible.Select(row => (row.Input.Candidate, row.Text)).ToArray(), token);
            foreach (var group in eligible.Select((row, index) => (row, index)).Chunk(MaximumInspections)) {
                outcomes.AddRange(await Task.WhenAll(group.Select(pair => ReleaseRowAsync(pair.row.Input.OperationId,
                    responses[pair.index], pair.row.Permission, access, token))));
            }
        }
        return outcomes;
    }

    private async Task<(RemoteBatchContext Authority, RowAccess Access)> AuthorizeAsync(PromptBatchContext context, CancellationToken token) {
        var route = context.Candidate.Target;
        if (!route.SupportsOpenAiBatch || route.Method != PromptExperimentMethod.Chat) {
            throw new PromptExperimentBlockedException();
        }
        var principal = await RequireAsync(token);
        async ValueTask RevalidateAsync(CancellationToken ct) {
            if (await owners.RequireAsync(true, ct) != context.Owner || (await RequireAsync(ct)).Stamp != principal.Stamp) {
                throw new UnauthorizedAccessException();
            }
            await ProfileAsync(route, ct);
        }
        await RevalidateAsync(token);
        return (new(context.RunId, route.ProviderId, route.Model, true, RevalidateAsync) { MaxOutputTokens = context.MaxOutputTokens },
            new(principal, RevalidateAsync));
    }

    public async Task<PromptRemotePreparation> PrepareAsync(PromptBatchContext context, IReadOnlyList<PromptExperimentInput> inputs,
        CancellationToken token) {
        var rows = inputs.ToArray();
        ValidateRows(rows, context.Owner);
        if (rows.Any(row => row.Candidate != context.Candidate || row.Attachment is not null ||
            row.MaxOutputTokens != context.MaxOutputTokens)) {
            throw new PromptExperimentBlockedException();
        }
        var (authority, access) = await AuthorizeAsync(context, token);
        var permissions = new List<PromptAuthorization>(rows.Length);
        await foreach (var ready in CheckedRowsAsync(rows, access, token)) {
            foreach (var row in ready) {
                if (!row.Permission.Inspection.Allowed) {
                    throw new PromptExperimentBlockedException();
                }
                permissions.Add(row.Permission);
            }
        }
        var payload = rows.Select(row => new RemoteBatchInput(row.OperationId, row.Input, row.Candidate.Instruction)).ToArray();
        var guarded = authority with { RevalidateAsync = CheckQueuedTransferAsync };
        return new(UploadAsync, SubmitAsync);

        async ValueTask CheckQueuedTransferAsync(CancellationToken ct) {
            try {
                await CheckTransferAsync(ct);
            } catch (PromptExperimentBlockedException) {
                throw new RemoteBatchException(RemoteBatchFailure.BindingChanged);
            }
        }

        async ValueTask CheckTransferAsync(CancellationToken ct) {
            await authority.RevalidateAsync(ct);
            foreach (var permission in permissions) {
                await RequireCurrentAsync(permission, ct);
            }
        }

        async Task<PromptRemoteHandle> UploadAsync(CancellationToken ct) {
            await CheckTransferAsync(ct);
            var file = await SendAsync(() => Remote.UploadAsync(guarded, payload, ct));
            return new(file.InputFileId, file.Binding);
        }

        async Task<PromptRemoteProgress> SubmitAsync(PromptRemoteHandle file, CancellationToken ct) {
            await CheckTransferAsync(ct);
            return Progress(await SendAsync(() => Remote.SubmitAsync(guarded, new(file.FileId, file.Binding), ct)));
        }
    }

    private static async Task<T> SendAsync<T>(Func<Task<T>> send) {
        try {
            return await send();
        } catch (RemoteBatchException error) when (error.Kind is RemoteBatchFailure.Rejected or RemoteBatchFailure.InvalidRequest
            or RemoteBatchFailure.CredentialUnavailable or RemoteBatchFailure.BindingChanged or RemoteBatchFailure.Unsupported) {
            throw new PromptBatchRejectedException();
        }
    }

    public async Task<PromptRemoteProgress> RefreshAsync(PromptBatchContext context, PromptRemoteHandle job, bool cancel, CancellationToken token) {
        var (authorization, _) = await AuthorizeAsync(context, token);
        return Progress(cancel
            ? await Remote.CancelAsync(authorization, Job(job), token)
            : await Remote.PollAsync(authorization, Job(job), token));
    }

    public async Task<IReadOnlyList<PromptBatchOutcome>> ResultsAsync(PromptBatchContext context, PromptRemoteProgress progress,
        IReadOnlyList<Guid> ids, CancellationToken token) {
        var (authority, access) = await AuthorizeAsync(context, token);
        var permission = await firewall.BeginOutputAsync(PromptChannel.Experiment, token);
        using var hold = ReserveOutput(permission);
        var result = await Remote.ResultsAsync(authority, Status(progress), ids, token);
        if (result.Count != ids.Count || !ids.Order().SequenceEqual(result.Select(item => item.Id).Order()) ||
            ids.Distinct().Count() != ids.Count) {
            throw new InvalidDataException("Remote batch item identifiers do not match the submitted set.");
        }
        var outcomes = new List<PromptBatchOutcome>(ids.Count);
        foreach (var group in result.Chunk(MaximumInspections)) {
            outcomes.AddRange(await Task.WhenAll(group.Select(item => {
                var response = new PromptExperimentResponse(item.Text ?? string.Empty, InputTokens: item.Usage?.InputTokens,
                    OutputTokens: item.Usage?.OutputTokens, CostUsd: item.CostUsd, ProviderRequestId: item.RequestId);
                if (item.Error is null && item.Text is not null) {
                    return ReleaseRowAsync(item.Id, response, permission, access, token);
                }
                var state = item.Error switch {
                    RemoteBatchError.Missing or RemoteBatchError.InvalidResponse => PromptAttemptState.Uncertain,
                    RemoteBatchError.Cancelled => PromptAttemptState.Cancelled,
                    _ => PromptAttemptState.Failed
                };
                return Task.FromResult(new PromptBatchOutcome(item.Id, state, response with { Text = string.Empty }));
            })));
        }
        return outcomes;
    }

    private async Task<PromptBatchOutcome> ReleaseRowAsync(Guid operation, PromptExperimentResponse response,
        PromptAuthorization permission, RowAccess access, CancellationToken token) {
        try {
            return new(operation, PromptAttemptState.Completed, await ReleaseOutputAsync(operation, response, permission, access, token)) {
                Permission = permission
            };
        } catch (PromptExperimentBlockedException denied) {
            return new(operation, PromptAttemptState.Blocked, denied.Billing);
        }
    }

    public async Task CleanupAsync(PromptBatchContext context, PromptRemoteProgress progress, CancellationToken token) {
        var (auth, _) = await AuthorizeAsync(context, token);
        if (progress.Handle.JobId is null) {
            await Remote.DiscardAsync(auth, new(progress.Handle.FileId, progress.Handle.Binding), token);
            return;
        }
        await Remote.CleanupAsync(auth, Status(progress), token);
    }

    private static RemoteBatchJob Job(PromptRemoteHandle handle) =>
        new(handle.JobId ?? throw new InvalidDataException(), new(handle.FileId, handle.Binding));

    private static RemoteBatchStatus Status(PromptRemoteProgress progress) =>
        new(Job(progress.Handle), progress.Phase switch {
            PromptRemotePhase.Completed => RemoteBatchState.Completed,
            PromptRemotePhase.Failed => RemoteBatchState.Failed,
            PromptRemotePhase.Cancelled => RemoteBatchState.Cancelled,
            PromptRemotePhase.Expired => RemoteBatchState.Expired,
            _ => throw new InvalidDataException("The job is not terminal.")
        }, progress.Completed, progress.Failed, progress.Handle.OutputFileId, progress.Handle.ErrorFileId);

    private static PromptRemoteProgress Progress(RemoteBatchStatus status) => new(status.State switch {
        RemoteBatchState.Validating => PromptRemotePhase.Submitted,
        RemoteBatchState.InProgress or RemoteBatchState.Finalizing => PromptRemotePhase.Running,
        RemoteBatchState.Cancelling => PromptRemotePhase.Cancelling,
        RemoteBatchState.Completed => PromptRemotePhase.Completed,
        RemoteBatchState.Failed => PromptRemotePhase.Failed,
        RemoteBatchState.Cancelled => PromptRemotePhase.Cancelled,
        RemoteBatchState.Expired => PromptRemotePhase.Expired,
        _ => throw new InvalidDataException()
    }, new(status.Job.Upload.InputFileId, status.Job.Upload.Binding, status.Job.BatchId, status.OutputFileId, status.ErrorFileId),
        status.Completed, status.Failed);
}
