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

    public async Task<IReadOnlyList<PromptBatchOutcome>> EvaluateLocalAsync(IReadOnlyList<PromptExperimentInput> inputs, CancellationToken token) {
        var principal = await RequireAsync(token);
        var owner = await owners.RequireAsync(true, token);
        var eligible = new List<(PromptExperimentCandidate Candidate, string Text)>();
        var ids = new List<Guid>();
        var outcomes = new List<PromptBatchOutcome>();
        var inspect = await firewall.AppliesAsync(PromptChannel.Experiment, token);
        foreach (var input in inputs) {
            token.ThrowIfCancellationRequested();
            if (owner != input.Owner || !PromptExperimentDetectors.Targets.Contains(input.Candidate.Target)) {
                throw new UnauthorizedAccessException();
            }
            var text = input.Input;
            if (input.Attachment is { MediaType: "text/plain" } file) {
                text += "\n\n" + new UTF8Encoding(false, true).GetString(file.Data);
            }
            if (input.Attachment is { MediaType: not "text/plain" } ||
                inspect && !(await firewall.InspectAsync(new(PromptChannel.Experiment, text, HasAttachments: input.Attachment is not null), token)).Allowed) {
                outcomes.Add(new(input.OperationId, PromptAttemptState.Blocked));
                continue;
            }
            eligible.Add((input.Candidate, text));
            ids.Add(input.OperationId);
        }
        if (eligible.Count == 0) {
            return outcomes;
        }
        if ((await RequireAsync(token)).Stamp != principal.Stamp || await owners.RequireAsync(true, token) != owner) {
            throw new UnauthorizedAccessException();
        }
        var responses = await PromptExperimentDetectors.EvaluateBatchAsync(eligible, token);
        for (var i = 0; i < ids.Count; i++) {
            outcomes.Add(new(ids[i], PromptAttemptState.Completed, responses[i]));
        }
        return outcomes;
    }

    private async Task<RemoteBatchContext> AuthorizeAsync(PromptBatchContext context, CancellationToken token) {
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
        return new(context.RunId, route.ProviderId, route.Model, true, RevalidateAsync) { MaxOutputTokens = context.MaxOutputTokens };
    }

    public async Task RecheckAsync(PromptBatchContext context, IReadOnlyList<PromptExperimentInput> inputs, CancellationToken token) {
        await AuthorizeAsync(context, token);
        var inspect = await firewall.AppliesAsync(PromptChannel.Experiment, token);
        foreach (var input in inputs) {
            if (context.Owner != input.Owner || context.Candidate != input.Candidate || input.Attachment is not null) {
                throw new PromptExperimentBlockedException();
            }
            var instruction = context.Candidate.Instruction;
            var text = string.IsNullOrWhiteSpace(instruction) ? input.Input : instruction + "\n\n" + input.Input;
            if (inspect && !(await firewall.InspectAsync(new(PromptChannel.Experiment, text), token)).Allowed) {
                throw new PromptExperimentBlockedException();
            }
        }
    }

    public async Task<PromptRemoteHandle> UploadAsync(PromptBatchContext context, IReadOnlyList<PromptExperimentInput> inputs, CancellationToken token) {
        await RecheckAsync(context, inputs, token);
        var rows = inputs.Select(input => new RemoteBatchInput(input.OperationId, input.Input, input.Candidate.Instruction)).ToArray();
        var upload = await SendAsync(async () => await Remote.UploadAsync(await AuthorizeAsync(context, token), rows, token));
        return new(upload.InputFileId, upload.Binding);
    }

    public async Task<PromptRemoteProgress> SubmitAsync(PromptBatchContext context, PromptRemoteHandle upload, CancellationToken token) =>
        Progress(await SendAsync(async () => await Remote.SubmitAsync(await AuthorizeAsync(context, token),
            new(upload.FileId, upload.Binding), token)));

    private static async Task<T> SendAsync<T>(Func<Task<T>> send) {
        try {
            return await send();
        } catch (RemoteBatchException error) when (error.Kind is RemoteBatchFailure.Rejected or RemoteBatchFailure.InvalidRequest
            or RemoteBatchFailure.CredentialUnavailable or RemoteBatchFailure.BindingChanged or RemoteBatchFailure.Unsupported) {
            throw new PromptBatchRejectedException();
        }
    }

    public async Task<PromptRemoteProgress> RefreshAsync(PromptBatchContext context, PromptRemoteHandle job, bool cancel, CancellationToken token) {
        var authorization = await AuthorizeAsync(context, token);
        return Progress(cancel
            ? await Remote.CancelAsync(authorization, Job(job), token)
            : await Remote.PollAsync(authorization, Job(job), token));
    }

    public async Task<IReadOnlyList<PromptBatchOutcome>> ResultsAsync(PromptBatchContext context, PromptRemoteProgress progress,
        IReadOnlyList<Guid> ids, CancellationToken token) {
        var result = await Remote.ResultsAsync(await AuthorizeAsync(context, token), Status(progress), ids, token);
        return result.Select(item => new PromptBatchOutcome(item.Id, item.Error switch {
            null when item.Text is not null => PromptAttemptState.Completed,
            RemoteBatchError.Missing or RemoteBatchError.InvalidResponse => PromptAttemptState.Uncertain,
            RemoteBatchError.Cancelled => PromptAttemptState.Cancelled,
            _ => PromptAttemptState.Failed
        }, new(item.Text ?? string.Empty, InputTokens: item.Usage?.InputTokens, OutputTokens: item.Usage?.OutputTokens,
            CostUsd: item.CostUsd, ProviderRequestId: item.RequestId))).ToArray();
    }

    public async Task CleanupAsync(PromptBatchContext context, PromptRemoteProgress progress, CancellationToken token) {
        var auth = await AuthorizeAsync(context, token);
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
