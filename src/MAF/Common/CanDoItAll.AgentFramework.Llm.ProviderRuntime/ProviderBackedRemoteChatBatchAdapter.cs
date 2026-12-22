using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.AgentFramework.Providers;
using ActionKind = CanDoItAll.AgentFramework.Providers.ProviderRemoteBatchAction;
using Failure = CanDoItAll.AgentFramework.Llm.Abstractions.RemoteBatchFailure;

namespace CanDoItAll.AgentFramework.Llm.ProviderRuntime;

public sealed class ProviderBackedRemoteChatBatchAdapter(IProviderRuntimeProfileSource source,
    IProviderRuntimeDescriptorStore descriptors, IProviderRuntimePool pool) : IRemoteChatBatchPort {
    public async Task<RemoteBatchUpload> UploadAsync(RemoteBatchContext context, IReadOnlyList<RemoteBatchInput> inputs,
        CancellationToken token) {
        if (inputs is not { Count: > 0 and <= RemoteBatchPolicy.MaximumItems } ||
            inputs.Any(item => item is null || item.Id == Guid.Empty) || inputs.DistinctBy(item => item.Id).Count() != inputs.Count) {
            throw new RemoteBatchException(Failure.InvalidRequest);
        }
        var items = inputs.Select(item => new ProviderRemoteBatchInput(item.Id, item.Text, item.Instruction)).ToArray();
        var (_, reply) = await SendAsync(context, ActionKind.Upload, token, items: items).ConfigureAwait(false);
        return new(reply.InputFileId ?? throw new RemoteBatchException(Failure.Uncertain),
            reply.Binding ?? throw new RemoteBatchException(Failure.Uncertain));
    }

    public async Task<RemoteBatchStatus> SubmitAsync(RemoteBatchContext context, RemoteBatchUpload upload, CancellationToken token) {
        var (profile, reply) = await SendAsync(context, ActionKind.Submit, token, upload).ConfigureAwait(false);
        try {
            return OpenAiBatchDecoder.Status(reply.Content, profile.Transport, context.OperationId, upload, null);
        } catch (RemoteBatchException) {
            throw new RemoteBatchException(Failure.Uncertain);
        }
    }

    public Task<RemoteBatchStatus> PollAsync(RemoteBatchContext context, RemoteBatchJob job, CancellationToken token) =>
        StatusAsync(context, job, ActionKind.Poll, token);

    public async Task<RemoteBatchStatus> CancelAsync(RemoteBatchContext context, RemoteBatchJob job, CancellationToken token) {
        var current = await PollAsync(context, job, token).ConfigureAwait(false);
        if (current.IsTerminal || current.State == RemoteBatchState.Cancelling) {
            return current;
        }
        return await StatusAsync(context, job, ActionKind.Cancel, token).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<RemoteBatchOutput>> ResultsAsync(RemoteBatchContext context, RemoteBatchStatus status,
        IReadOnlyList<Guid> expectedIds, CancellationToken token) {
        if (expectedIds is not { Count: > 0 and <= RemoteBatchPolicy.MaximumItems } || expectedIds.Contains(Guid.Empty) ||
            expectedIds.Distinct().Count() != expectedIds.Count) {
            throw new RemoteBatchException(Failure.InvalidRequest);
        }
        var ids = expectedIds.ToArray();
        var results = new OpenAiBatchDecoder(ids, context.Model, context.MaxOutputTokens);
        var current = await ConfirmTerminalAsync(context, status, token).ConfigureAwait(false);
        foreach (var file in ResultFiles(current)) {
            var (profile, reply) = await SendAsync(context, ActionKind.ReadFile, token, current.Job.Upload, fileId: file).ConfigureAwait(false);
            results.AddFile(profile, reply.Content);
        }
        return results.Finish(current.State);
    }

    public async Task CleanupAsync(RemoteBatchContext context, RemoteBatchStatus status, CancellationToken token) {
        var current = await ConfirmTerminalAsync(context, status, token).ConfigureAwait(false);
        foreach (var file in ResultFiles(current).Append(current.Job.Upload.InputFileId)) {
            await SendAsync(context, ActionKind.DeleteFile, token, current.Job.Upload, fileId: file).ConfigureAwait(false);
        }
    }

    public async Task DiscardAsync(RemoteBatchContext context, RemoteBatchUpload upload, CancellationToken token) {
        await SendAsync(context, ActionKind.DeleteFile, token, upload, fileId: upload.InputFileId).ConfigureAwait(false);
    }

    private static IEnumerable<string> ResultFiles(RemoteBatchStatus status) {
        if (status.OutputFileId is { } success) {
            yield return success;
        }
        if (status.ErrorFileId is { } errors) {
            yield return errors;
        }
    }

    private async Task<RemoteBatchStatus> ConfirmTerminalAsync(RemoteBatchContext context, RemoteBatchStatus status, CancellationToken token) {
        if (!status.IsTerminal) {
            throw new RemoteBatchException(Failure.InvalidRequest);
        }
        var current = await PollAsync(context, status.Job, token).ConfigureAwait(false);
        if (current.State != status.State || current.OutputFileId != status.OutputFileId || current.ErrorFileId != status.ErrorFileId) {
            throw new RemoteBatchException(Failure.BindingChanged);
        }
        return current;
    }

    private async Task<RemoteBatchStatus> StatusAsync(RemoteBatchContext context, RemoteBatchJob job, ActionKind action, CancellationToken token) {
        var (profile, reply) = await SendAsync(context, action, token, job.Upload, job.BatchId).ConfigureAwait(false);
        return OpenAiBatchDecoder.Status(reply.Content, profile.Transport, context.OperationId, job.Upload, job.BatchId);
    }

    private async Task<(ProviderProfile, ProviderRemoteBatchReply)> SendAsync(RemoteBatchContext context, ActionKind action,
        CancellationToken token, RemoteBatchUpload? upload = null, string? batchId = null, string? fileId = null,
        IReadOnlyList<ProviderRemoteBatchInput>? items = null) {
        if (!context.AllowExternal || context.RevalidateAsync is null) {
            throw new UnauthorizedAccessException();
        }
        if (context.OperationId == Guid.Empty || context.ProviderId == Guid.Empty ||
            context.MaxOutputTokens is < RemoteBatchPolicy.MinimumOutputTokens or > RemoteBatchPolicy.MaximumOutputTokens ||
            action != ActionKind.Upload && upload is null) {
            throw new RemoteBatchException(Failure.InvalidRequest);
        }
        token.ThrowIfCancellationRequested();
        var sending = false;
        try {
            var profile = await ProfileAsync(context, token).ConfigureAwait(false);
            var payload = new ProviderRemoteBatchRequest(profile, context.Model, context.OperationId,
                context.MaxOutputTokens, action, upload?.InputFileId, upload?.Binding, batchId, fileId, items);
            descriptors.Upsert(profile, secretReferenceIdentity: profile.ApiKeyEnvironmentVariable);
            var handle = await pool.GetRequiredAsync(profile.Id, token).ConfigureAwait(false);
            var query = new ProviderDispatchQuery(profile, AgentProviderCapabilityKind.RemoteBatch,
                AgentProviderOperationKind.RemoteBatch, context.Model);
            var request = new ProviderRuntimeDispatchRequest<ProviderRemoteBatchRequest>(query, payload, Guid.CreateVersion7());
            var reply = await handle.DispatchAsync(request, async (dispatch, ct) => {
                ProviderBackedLlmInvocationAdapter.EnsureProviderKindMatches(dispatch.Descriptor, profile);
                var driver = handle.ProviderFactory.Resolve<IProviderRemoteBatchDriver>(profile.Kind);
                await context.RevalidateAsync(ct).ConfigureAwait(false);
                var current = await ProfileAsync(context, ct).ConfigureAwait(false);
                if (current.Transport != profile.Transport || current.BaseUrl != profile.BaseUrl ||
                    current.ApiKeyEnvironmentVariable != profile.ApiKeyEnvironmentVariable ||
                    current.ConfigurationJson != profile.ConfigurationJson || current.PricingSourceRevision != profile.PricingSourceRevision) {
                    throw new RemoteBatchException(Failure.BindingChanged);
                }
                ct.ThrowIfCancellationRequested();
                sending = action is ActionKind.Upload or ActionKind.Submit;
                return await driver.ExecuteBatchAsync(dispatch.Payload, ct).ConfigureAwait(false);
            }, token).ConfigureAwait(false);
            return (profile, reply);
        } catch (RemoteBatchException) {
            throw;
        } catch (UnauthorizedAccessException) {
            throw new UnauthorizedAccessException();
        } catch (OperationCanceledException) when (!sending && token.IsCancellationRequested) {
            throw;
        } catch (ProviderRemoteBatchException failure) {
            throw new RemoteBatchException(failure.Kind switch {
                ProviderRemoteBatchFailure.InvalidRequest => Failure.InvalidRequest,
                ProviderRemoteBatchFailure.MissingCredential => Failure.CredentialUnavailable,
                ProviderRemoteBatchFailure.BindingChanged => Failure.BindingChanged,
                ProviderRemoteBatchFailure.InvalidResponse => Failure.InvalidResponse,
                ProviderRemoteBatchFailure.Rejected => Failure.Rejected,
                ProviderRemoteBatchFailure.Uncertain => Failure.Uncertain,
                _ => Failure.Unavailable
            });
        } catch (ArgumentException) when (action == ActionKind.Upload) {
            throw new RemoteBatchException(Failure.InvalidRequest);
        } catch (Exception) {
            throw new RemoteBatchException(sending ? Failure.Uncertain : Failure.Unavailable);
        }
    }

    private async Task<ProviderProfile> ProfileAsync(RemoteBatchContext context, CancellationToken token) {
        var provider = await source.GetProviderAsync(context.ProviderId, token).ConfigureAwait(false);
        if (provider is null || provider.Id != context.ProviderId || !RemoteBatchPolicy.Supports(provider, context.Model)) {
            throw new RemoteBatchException(Failure.Unsupported);
        }
        return provider;
    }
}
