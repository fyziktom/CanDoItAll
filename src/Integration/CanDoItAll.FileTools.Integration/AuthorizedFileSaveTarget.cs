using CanDoItAll.FileTools.FileInteraction;
using CanDoItAll.Infrastructure.Storage;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CanDoItAll.FileTools.Integration;

internal sealed class AuthorizedFileSaveTarget(
    IStorageFileAccessAuthorizationCoordinator coordinator,
    IFileAccessContextProvider contextProvider,
    IStorageDriverRegistry drivers,
    IFileCatalogChangeSink changeSink,
    IOptions<FileAccessHandleOptions> options,
    ILogger<AuthorizedFileSaveTarget> logger) : IFileSaveTarget
{
    private readonly FileAccessHandleOptions _options = ValidateOptions(options.Value);
    private FileReference? _boundFile;
    private Func<CancellationToken, ValueTask>? _authorizeWrite;

    public AuthorizedFileSaveTarget For(FileReference file, Func<CancellationToken, ValueTask>? authorizeWrite = null)
        => new(coordinator, contextProvider, drivers, changeSink, options, logger) { _boundFile = file, _authorizeWrite = authorizeWrite };

    public async ValueTask<FileSaveTargetResult> SaveAsync(
        FileSaveRequest request,
        CancellationToken cancellationToken = default)
    {
        EnsureBoundFile(request.File);
        if (_authorizeWrite is not null) {
            await _authorizeWrite(cancellationToken);
        }
        FileAccessContext context = await contextProvider.GetCurrentAsync(cancellationToken);
        AuthorizedStorageFile authorized = await coordinator.ResolveAsync(
            request.File,
            context,
            FileAccessOperation.Edit,
            cancellationToken);
        bool overwrite = request.ExpectedRevision is null;
        if (overwrite)
        {
            await coordinator.ResolveAsync(
                request.File,
                context,
                FileAccessOperation.Overwrite,
                cancellationToken);
        }

        IStorageDriver driver = drivers.Resolve(authorized.Storage.ProviderKind);
        if (driver is not IStorageRevisionedContentDriver revisioned)
        {
            throw new FileAccessDeniedException(
                FileAccessFailureCode.Unsupported,
                "Revision-aware saving is not supported by this storage provider.");
        }

        async ValueTask AuthorizeCommitAsync(CancellationToken token) {
            try {
                if (_authorizeWrite is not null) {
                    await _authorizeWrite(token);
                }
                var currentContext = await contextProvider.GetCurrentAsync(token);
                await coordinator.ResolveAsync(request.File, currentContext, FileAccessOperation.Edit, token);
                if (overwrite) {
                    await coordinator.ResolveAsync(request.File, currentContext, FileAccessOperation.Overwrite, token);
                }
            } catch (Exception failure) when (failure is FileAccessDeniedException or UnauthorizedAccessException) {
                logger.LogWarning("Authorized file write admission refused. Handle={HandleHash} Actor={ActorHash} FailureType={FailureType}.",
                    FileAccessLogIdentity.Hash(request.File.Value), FileAccessLogIdentity.Hash(context.ActorId.Value), failure.GetType().Name);
                throw;
            }
        }

        byte[] content = await FileSaveContentReader.ReadAllBoundedAsync(request.Content, _options.MaximumContentBytes, cancellationToken);
        await AuthorizeCommitAsync(cancellationToken);
        try
        {
            StorageRevisionedWriteResult result = await revisioned.ReplaceAsync(
                authorized.Storage,
                new StorageRevisionedWriteRequest(
                    authorized.Reference,
                    content,
                    request.ExpectedRevision is { } expected
                        ? new StorageContentRevision(expected.Value)
                        : null,
                    allowOverwrite: overwrite,
                    authorizeCommit: AuthorizeCommitAsync),
                cancellationToken);
            logger.LogInformation(
                "Authorized file content saved. Handle={HandleHash} Actor={ActorHash} Bytes={ByteCount} CorrelationId={CorrelationId}.",
                FileAccessLogIdentity.Hash(request.File.Value),
                FileAccessLogIdentity.Hash(context.ActorId.Value),
                content.LongLength,
                context.CorrelationId.Value);
            changeSink.PublishScopeChanged(authorized.Scope, authorized.Storage.Id);
            return new FileSaveTargetResult(new FileContentRevision(result.PersistedRevision.Value));
        }
        catch (StorageContentConflictException exception)
        {
            throw new FileSaveConflictException(
                request.File,
                exception.ExpectedRevision is { } expected
                    ? new FileContentRevision(expected.Value)
                    : null,
                exception.ActualRevision is { } actual
                    ? new FileContentRevision(actual.Value)
                    : null);
        }
    }

    private void EnsureBoundFile(FileReference file)
    {
        if (_boundFile is null || _boundFile.Value != file)
        {
            throw new FileAccessDeniedException(
                FileAccessFailureCode.InvalidHandle,
                "The save target is not bound to this file access handle.");
        }
    }

    private static FileAccessHandleOptions ValidateOptions(FileAccessHandleOptions options)
    {
        FileAccessHandleOptions.Validate(options);
        return options;
    }
}
