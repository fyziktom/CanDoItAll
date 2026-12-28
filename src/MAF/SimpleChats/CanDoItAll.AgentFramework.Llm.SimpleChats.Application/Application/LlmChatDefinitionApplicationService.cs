using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Definitions;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using CanDoItAll.RemoteInstances;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Application;

public sealed class LlmChatDefinitionApplicationService(
    ILlmChatDefinitionRepository repository,
    ILlmChatDefinitionReadStore readStore,
    ILlmChatUnitOfWork unitOfWork,
    ILlmChatProviderResolver providerResolver,
    TimeProvider timeProvider,
    ILlmChatDefinitionCreateReceiptRepository createReceipts,
    IEnumerable<ILlmChatDefinitionCommitObserver>? observers = null,
    ILlmChatSharingReader? sharingReader = null)
    : ILlmChatDefinitionApplicationService, ILlmChatDefinitionCreateReceiptService
{
    public async Task<Result<LlmChatDefinitionDetails>> CreateAsync(
        CreateLlmChatDefinitionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var resolved = await ResolveAsync(command.ProviderProfileId, command.Model, command.Settings,
            command.Decision, command.Voice, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<LlmChatDefinitionDetails>.Failure(resolved.Errors);
        }

        try
        {
            return await unitOfWork.ExecuteAsync(async transactionCancellationToken =>
            {
                var now = timeProvider.GetUtcNow();
                var tags = NormalizeCustomTags(command.Tags);
                var id = LlmChatDefinitionId.New();
                var details = await CreateCoreAsync(command, resolved.Value!, id, now, tags,
                    transactionCancellationToken).ConfigureAwait(false);
                return Result<LlmChatDefinitionDetails>.Success(details);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.InvalidRequest(exception.Message));
        }
    }

    public async Task<Result<LlmChatDefinitionCreateResponse>> CreateOnceAsync(
        CreateLlmChatDefinitionOnceCommand command,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Key);
        CreateLlmChatDefinitionCommand snapshot;
        LlmChatDefinitionCreateFingerprint fingerprint;
        try {
            snapshot = LlmChatDefinitionCreateSemantics.Snapshot(command.Definition);
            fingerprint = LlmChatDefinitionCreateSemantics.Fingerprint(snapshot);
        } catch (ArgumentException exception) {
            return Result<LlmChatDefinitionCreateResponse>.Failure(LlmChatErrors.InvalidRequest(exception.Message));
        }

        LlmChatDefinitionId? attemptedDefinitionId = null;
        try {
            return await unitOfWork.ExecuteAsync(async token => {
                var existing = await createReceipts.TryGetReceiptAsync(command.Key, token).ConfigureAwait(false);
                if (existing is not null) {
                    return Replay(existing, fingerprint);
                }

                var id = LlmChatDefinitionId.New();
                var now = timeProvider.GetUtcNow();
                var createdAt = new DateTimeOffset(now.Ticks - now.Ticks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);
                var receipt = new LlmChatDefinitionCreateReceipt(command.Key, id, new(1), 0, createdAt);
                var claim = new LlmChatDefinitionCreateClaim(receipt, fingerprint);
                if (!await createReceipts.TryClaimAsync(claim, token).ConfigureAwait(false)) {
                    var winner = await createReceipts.TryGetReceiptAsync(command.Key, token).ConfigureAwait(false)
                        ?? throw new InvalidOperationException("A competing definition create committed without its receipt.");
                    return Replay(winner, fingerprint);
                }

                attemptedDefinitionId = id;
                try {
                    var resolved = await ResolveAsync(snapshot.ProviderProfileId, snapshot.Model,
                        snapshot.Settings, snapshot.Decision, snapshot.Voice, token).ConfigureAwait(false);
                    if (resolved.IsFailure) {
                        throw new DefinitionCreateRejectedException(resolved.Errors);
                    }

                    await CreateCoreAsync(snapshot, resolved.Value!, id, receipt.CreatedAtUtc, DefinitionSharingTags.Custom(snapshot.Tags), token)
                        .ConfigureAwait(false);
                } catch (ArgumentException exception) {
                    throw new DefinitionCreateRejectedException([LlmChatErrors.InvalidRequest(exception.Message)]);
                }

                return Result<LlmChatDefinitionCreateResponse>.Success(new(receipt, WasReplay: false));
            }, cancellationToken).ConfigureAwait(false);
        } catch (DefinitionCreateRejectedException exception) {
            return Result<LlmChatDefinitionCreateResponse>.Failure(exception.Errors);
        } finally {
            if (attemptedDefinitionId is { } id) {
                createReceipts.ForgetAttempt(id);
            }
        }
    }

    public async Task<Result<LlmChatDefinitionCreateReceipt?>> FindReceiptAsync(
        LlmChatDefinitionCreateKey key,
        CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(key);
        var claim = await createReceipts.TryGetReceiptAsync(key, cancellationToken).ConfigureAwait(false);
        return Result<LlmChatDefinitionCreateReceipt?>.Success(claim?.Receipt);
    }

    private static Result<LlmChatDefinitionCreateResponse> Replay(
        LlmChatDefinitionCreateClaim claim,
        LlmChatDefinitionCreateFingerprint fingerprint)
        => claim.Fingerprint == fingerprint
            ? Result<LlmChatDefinitionCreateResponse>.Success(new(claim.Receipt, WasReplay: true))
            : Result<LlmChatDefinitionCreateResponse>.Failure(new Error(
                LlmChatErrorCodes.DefinitionCreateIntentConflict,
                "This definition create intent was already committed with a different request."));

    private sealed class DefinitionCreateRejectedException(IReadOnlyList<Error> errors)
        : Exception("The definition create was rejected after reserving its intent.") {
        public IReadOnlyList<Error> Errors { get; } = errors;
    }

    private async Task<LlmChatDefinitionDetails> CreateCoreAsync(
        CreateLlmChatDefinitionCommand command,
        LlmChatResolvedProvider resolved,
        LlmChatDefinitionId id,
        DateTimeOffset now,
        IReadOnlyList<string> tags,
        CancellationToken cancellationToken) {
        var revisionNumber = new LlmChatDefinitionRevisionNumber(1);
        var revision = CreateRevision(id, revisionNumber, command, resolved, now);
        var definition = new LlmChatDefinition(id, revision.Name, revision.Summary, revision.AvatarImageUrl,
            LlmChatDefinitionStatus.Draft, revisionNumber, now, now, 0, command.Voice);
        await repository.CreateAsync(definition, revision, cancellationToken).ConfigureAwait(false);
        await repository.ReplaceTagsAsync(id, tags, cancellationToken).ConfigureAwait(false);
        NotifyAfterCommit(id.Value);
        return new LlmChatDefinitionDetails(definition, revision, tags);
    }

    public async Task<Result<LlmChatDefinitionDetails>> UpdateAsync(
        UpdateLlmChatDefinitionCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var current = await repository.TryGetAsync(command.DefinitionId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionNotFound());
        }

        if (current.Status == LlmChatDefinitionStatus.Archived)
        {
            return Result<LlmChatDefinitionDetails>.Failure(
                LlmChatErrors.DefinitionNotActive("An archived LLM Chat definition is read-only."));
        }

        if (current.ConcurrencyToken != command.ExpectedConcurrencyToken)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionConcurrencyConflict());
        }

        var resolved = await ResolveAsync(command.ProviderProfileId, command.Model, command.Settings,
            command.Decision, command.Voice == current.Voice ? null : command.Voice, cancellationToken).ConfigureAwait(false);
        if (resolved.IsFailure)
        {
            return Result<LlmChatDefinitionDetails>.Failure(resolved.Errors);
        }

        try
        {
            return await unitOfWork.ExecuteAsync(async transactionCancellationToken =>
            {
                var now = timeProvider.GetUtcNow();
                var tags = NormalizeCustomTags(command.Tags);
                var nextRevision = current.CurrentRevision.Next();
                var revision = CreateRevision(command, nextRevision, resolved.Value!, now);
                var updated = new LlmChatDefinition(
                    current.Id,
                    revision.Name,
                    revision.Summary,
                    revision.AvatarImageUrl,
                    current.Status,
                    nextRevision,
                    current.CreatedAtUtc,
                    now,
                    checked(current.ConcurrencyToken + 1),
                    command.Voice ?? current.Voice);
                await repository.ReplaceAsync(
                    updated,
                    command.ExpectedConcurrencyToken,
                    revision,
                    transactionCancellationToken).ConfigureAwait(false);
                await repository.ReplaceTagsAsync(updated.Id, tags, transactionCancellationToken).ConfigureAwait(false);
                NotifyAfterCommit(updated.Id.Value);
                return Result<LlmChatDefinitionDetails>.Success(WithSharing(new(updated, revision, tags),
                    await ReadSharingAsync(updated.Id.Value, transactionCancellationToken)));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (ArgumentException exception)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.InvalidRequest(exception.Message));
        }
        catch (LlmChatPersistenceConcurrencyException exception)
            when (exception.Resource is LlmChatConcurrencyResource.Definition)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionConcurrencyConflict());
        }
    }

    public async Task<Result<LlmChatDefinitionDetails>> ChangeStatusAsync(
        ChangeLlmChatDefinitionStatusCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);
        var current = await repository.TryGetAsync(command.DefinitionId, cancellationToken).ConfigureAwait(false);
        if (current is null)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionNotFound());
        }

        if (current.ConcurrencyToken != command.ExpectedConcurrencyToken)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionConcurrencyConflict());
        }

        if (current.Status == command.Status)
        {
            return await GetAsync(current.Id, cancellationToken).ConfigureAwait(false);
        }

        if (!CanTransition(current.Status, command.Status))
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionNotActive(
                $"The definition cannot transition from {current.Status} to {command.Status}."));
        }

        var revision = await repository.TryGetRevisionAsync(
            current.Id,
            current.CurrentRevision,
            cancellationToken).ConfigureAwait(false);
        if (revision is null)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.StorageCorrupted());
        }

        try
        {
            return await unitOfWork.ExecuteAsync(async transactionCancellationToken =>
            {
                var updated = new LlmChatDefinition(
                    current.Id,
                    current.Name,
                    current.Summary,
                    current.AvatarImageUrl,
                    command.Status,
                    current.CurrentRevision,
                    current.CreatedAtUtc,
                    timeProvider.GetUtcNow(),
                    checked(current.ConcurrencyToken + 1),
                    current.Voice);
                await repository.ReplaceAsync(
                    updated,
                    command.ExpectedConcurrencyToken,
                    appendedRevision: null,
                    cancellationToken: transactionCancellationToken).ConfigureAwait(false);
                var tags = await repository.ListTagsAsync(updated.Id, transactionCancellationToken).ConfigureAwait(false);
                NotifyAfterCommit(updated.Id.Value, lifecycle: true);
                return Result<LlmChatDefinitionDetails>.Success(WithSharing(new(updated, revision, tags),
                    await ReadSharingAsync(updated.Id.Value, transactionCancellationToken)));
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (LlmChatPersistenceConcurrencyException exception)
            when (exception.Resource is LlmChatConcurrencyResource.Definition)
        {
            return Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionConcurrencyConflict());
        }
    }

    public async Task<Result<LlmChatDefinitionDetails>> GetAsync(
        LlmChatDefinitionId definitionId,
        CancellationToken cancellationToken = default)
    {
        var definition = await readStore.TryGetAsync(definitionId, cancellationToken).ConfigureAwait(false);
        return definition is null
            ? Result<LlmChatDefinitionDetails>.Failure(LlmChatErrors.DefinitionNotFound())
            : Result<LlmChatDefinitionDetails>.Success(Map(definition, await ReadSharingAsync(definitionId.Value, cancellationToken)));
    }

    public async Task<Result<LlmChatDefinitionRevision>> GetRevisionAsync(
        LlmChatDefinitionId definitionId,
        LlmChatDefinitionRevisionNumber revision,
        CancellationToken cancellationToken = default) {
        var definition = await repository.TryGetAsync(definitionId, cancellationToken).ConfigureAwait(false);
        if (definition is null) {
            return Result<LlmChatDefinitionRevision>.Failure(LlmChatErrors.DefinitionNotFound());
        }

        var original = await repository.TryGetRevisionAsync(definitionId, revision, cancellationToken).ConfigureAwait(false);
        return original is null || original.DefinitionId != definition.Id || original.Revision != revision ||
            revision.Value > definition.CurrentRevision.Value
            ? Result<LlmChatDefinitionRevision>.Failure(LlmChatErrors.StorageCorrupted())
            : Result<LlmChatDefinitionRevision>.Success(original);
    }

    public async Task<Result<IReadOnlyList<LlmChatDefinitionDetails>>> ListAsync(
        LlmChatDefinitionQuery query,
        CancellationToken cancellationToken = default)
    {
        return Result<IReadOnlyList<LlmChatDefinitionDetails>>.Success((await ReadPageAsync(query, cancellationToken)).Items);
    }

    public async Task<Result<LlmChatPage<LlmChatDefinitionDetails, LlmChatDefinitionCursor>>> ListPageAsync(
        LlmChatDefinitionQuery query,
        CancellationToken cancellationToken = default) =>
        Result<LlmChatPage<LlmChatDefinitionDetails, LlmChatDefinitionCursor>>.Success(await ReadPageAsync(query, cancellationToken));

    private async Task<LlmChatPage<LlmChatDefinitionDetails, LlmChatDefinitionCursor>> ReadPageAsync(
        LlmChatDefinitionQuery query, CancellationToken token) {
        ArgumentNullException.ThrowIfNull(query);
        if (query.OnlyApiAvailable && sharingReader is null) {
            throw new InvalidOperationException("The Simple Chat API catalog requires a sharing reader to check definition availability.");
        }
        var sharing = await ReadSharingAsync(null, token);
        var excluded = query.UnavailableDefinitionIds;
        if (query.OnlyApiAvailable) {
            excluded = excluded is { Count: > 0 } ? excluded.Union(sharing.ApiUnavailable).ToHashSet() : sharing.ApiUnavailable;
        }
        var page = await readStore.ListPageAsync(query.Take, query.Cursor, query.Status, query.SearchText, query.Tags,
            token, excluded, sharing);
        return new([.. page.Items.Select(item => Map(item, sharing))], page.NextCursor);
    }

    private Task<LlmChatSharingSnapshot> ReadSharingAsync(Guid? definitionId, CancellationToken token) =>
        sharingReader?.ReadAsync(definitionId, token) ?? Task.FromResult(LlmChatSharingSnapshot.Default);

    private static IReadOnlyList<string> NormalizeCustomTags(IReadOnlyList<string>? tags) =>
        LlmChatDefinitionValidation.NormalizeTags(DefinitionSharingTags.Custom(tags));

    private static LlmChatDefinitionDetails Map(LlmChatDefinitionReadModel model, LlmChatSharingSnapshot sharing) =>
        WithSharing(new(model.Definition, model.Revision, model.Tags), sharing);

    private static LlmChatDefinitionDetails WithSharing(LlmChatDefinitionDetails details, LlmChatSharingSnapshot sharing) =>
        details with { ApiAvailable = !sharing.ApiUnavailable.Contains(details.Definition.Id.Value),
            SharedTemplate = sharing.Published.Contains(details.Definition.Id.Value) };

    private void NotifyAfterCommit(Guid id, bool lifecycle = false) {
        var subscribers = observers?.ToArray() ?? [];
        if (subscribers.Length == 0) {
            return;
        }
        unitOfWork.RegisterPostCommit(() => {
            List<Exception>? failures = null;
            foreach (var observer in subscribers) {
                try {
                    observer.Committed(id, lifecycle);
                } catch (Exception exception) {
                    (failures ??= []).Add(exception);
                }
            }
            if (failures is not null) {
                throw new AggregateException("Definition commit notifications require reconciliation.", failures);
            }
        });
    }

    private static LlmChatDefinitionRevision CreateRevision(
        LlmChatDefinitionId id,
        LlmChatDefinitionRevisionNumber revision,
        CreateLlmChatDefinitionCommand command,
        LlmChatResolvedProvider provider,
        DateTimeOffset now)
        => new(
            id,
            revision,
            command.Name,
            command.Summary,
            command.AvatarImageUrl,
            command.SystemPrompt,
            provider.ProviderProfileId,
            provider.ProviderKind,
            provider.ProviderName,
            provider.Model,
            command.Settings,
            command.Timeout,
            command.ResponseFormat,
            now,
            command.RevisionReason,
            command.Decision);

    private static LlmChatDefinitionRevision CreateRevision(
        UpdateLlmChatDefinitionCommand command,
        LlmChatDefinitionRevisionNumber revision,
        LlmChatResolvedProvider provider,
        DateTimeOffset now)
        => new(
            command.DefinitionId,
            revision,
            command.Name,
            command.Summary,
            command.AvatarImageUrl,
            command.SystemPrompt,
            provider.ProviderProfileId,
            provider.ProviderKind,
            provider.ProviderName,
            provider.Model,
            command.Settings,
            command.Timeout,
            command.ResponseFormat,
            now,
            command.RevisionReason,
            command.Decision);

    private async Task<Result<LlmChatResolvedProvider>> ResolveAsync(Guid profileId, string model,
        LlmModelSettings settings, LlmChatDecisionPreset? decision, LlmChatVoiceSettings? voice, CancellationToken token) {
        if (voice is { IsEnabled: true, Microphone: { } microphone } &&
            !await providerResolver.SupportsMicrophoneAsync(microphone, token).ConfigureAwait(false)) {
            return Result<LlmChatResolvedProvider>.Failure(LlmChatErrors.InvalidRequest(
                "Choose an available microphone provider and transcription model."));
        }
        return decision is null
            ? await providerResolver.ResolveAsync(profileId, model, settings.ThinkingEffort, token).ConfigureAwait(false)
            : await providerResolver.ResolveDecisionAsync(new(profileId, model, decision.Protocol), token).ConfigureAwait(false);
    }

    private static bool CanTransition(LlmChatDefinitionStatus current, LlmChatDefinitionStatus target)
        => (current, target) switch
        {
            (LlmChatDefinitionStatus.Draft, LlmChatDefinitionStatus.Active or LlmChatDefinitionStatus.Archived) => true,
            (LlmChatDefinitionStatus.Active, LlmChatDefinitionStatus.Suspended or LlmChatDefinitionStatus.Archived) => true,
            (LlmChatDefinitionStatus.Suspended, LlmChatDefinitionStatus.Active or LlmChatDefinitionStatus.Archived) => true,
            _ => false
        };
}
