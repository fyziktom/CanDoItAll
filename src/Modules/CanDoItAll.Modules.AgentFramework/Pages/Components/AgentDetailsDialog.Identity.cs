using CanDoItAll.AgentFramework.Editor.UI;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

namespace CanDoItAll.Modules.AgentFramework.Pages.Components;

public sealed record AgentIdentitySnapshot(Guid AgentId, DateTimeOffset Version, Guid Profile, Guid Viewer, string Name,
    string Role, string Summary, IReadOnlyList<string> CommonProjects, bool CanReadStructure) {
    public string? AvatarImageUrl { get; init; }
    public bool? VoiceEnabled { get; init; }
}

public sealed record AgentIdentityAccess(
    Func<Guid, CancellationToken, Task<AgentIdentitySnapshot>> Read,
    Func<AgentIdentitySnapshot, CancellationToken, Task<(bool Committed, string? Message)>> Save);

public partial class AgentDetailsDialog {
    [Parameter] public AgentIdentityAccess? IdentityAccess { get; set; }
    [Inject] public ILogger<AgentDetailsDialog> Logger { get; set; } = default!;

    private AgentIdentitySnapshot? identity;
    private string? identityError;
    private Task? identityMonitor;

    private async Task LoadIdentityAsync(AgentEditorSession owner, AgentIdentityAccess access, long revision) {
        if (owner.Target.AgentId is not { } id || Section != AgentEditorSection.Identity) {
            throw new UnauthorizedAccessException();
        }
        var current = await access.Read(id, owner.CancellationToken);
        if (!IsCurrent(owner) || revision != editorLoadRevision) {
            return;
        }
        if (current.AgentId != id) {
            throw new UnauthorizedAccessException();
        }
        identity = current;
        identityError = null;
        owner.Load(new() { Id = id, Name = current.Name, RoleTitle = current.Role, Summary = current.Summary,
            AvatarImageUrl = current.AvatarImageUrl ?? string.Empty,
            VoiceAccess = new() { CanUseVoiceMode = current.VoiceEnabled == true } });
        loadState = AgentEditorLoadState.Ready;
        identityMonitor = ObserveIdentityAsync(owner, access, current, revision);
    }

    private async Task ObserveIdentityAsync(AgentEditorSession owner, AgentIdentityAccess access,
        AgentIdentitySnapshot opened, long revision) {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(8));
        try {
            while (IsCurrent(owner) && revision == editorLoadRevision && await timer.WaitForNextTickAsync(owner.CancellationToken)) {
                if (isBusy) {
                    continue;
                }
                var current = await access.Read(opened.AgentId, owner.CancellationToken);
                if (!IsCurrent(owner) || revision != editorLoadRevision || identity is null) {
                    return;
                }
                if (current.AgentId != opened.AgentId || current.Viewer != opened.Viewer || current.Profile != opened.Profile ||
                    current.VoiceEnabled.HasValue != opened.VoiceEnabled.HasValue) {
                    throw new UnauthorizedAccessException();
                }
                if (!isBusy) {
                    identity = opened with { CommonProjects = current.CommonProjects, CanReadStructure = current.CanReadStructure };
                    if (current.Version != opened.Version) {
                        identityError = "This agent changed. Copy your changes and reopen the current version.";
                    }
                    StateHasChanged();
                }
            }
        } catch (OperationCanceledException) when (owner.CancellationToken.IsCancellationRequested) {
        } catch (Exception failure) {
            if (IsCurrent(owner) && revision == editorLoadRevision) {
                DenyIdentity(failure);
                StateHasChanged();
            }
        }
    }

    private void DenyIdentity(Exception failure) {
        Logger.LogWarning("Agent editing access unavailable ({Failure}).", failure.GetType().Name);
        identity = null;
        loadState = AgentEditorLoadState.Failed;
        coreLoadError = "Unable to verify your editing access. Reopen the agent.";
    }

    private async Task SaveIdentityAsync(AgentEditorSession owner, AgentIdentityAccess access) {
        if (!IsCurrent(owner) || IsMutationBlocked || identity is not { } current || current.AgentId != owner.Target.AgentId) {
            return;
        }
        isBusy = true;
        try {
            var result = await access.Save(current with {
                Name = owner.Draft.Name, Role = owner.Draft.RoleTitle, Summary = owner.Draft.Summary,
                VoiceEnabled = current.VoiceEnabled.HasValue ? owner.Draft.VoiceAccess.CanUseVoiceMode : null
            }, owner.CancellationToken);
            if (!IsCurrent(owner)) {
                return;
            }
            if (result.Committed) {
                identity = null;
                if (DialogReference is { } dialog) {
                    await dialog.CloseAsync(result.Message ?? string.Empty);
                } else {
                    await Saved.InvokeAsync(new(current.AgentId, false));
                }
            } else {
                identityError = result.Message;
            }
        } catch (OperationCanceledException) when (owner.CancellationToken.IsCancellationRequested) {
        } catch (UnauthorizedAccessException failure) when (IsCurrent(owner)) {
            DenyIdentity(failure);
        } catch (ArgumentException) when (IsCurrent(owner)) {
            identityError = "Check the name, role and summary lengths before saving.";
        } catch (Exception failure) {
            Logger.LogWarning("Saving agent identity failed ({Failure}).", failure.GetType().Name);
            if (IsCurrent(owner)) {
                owner.MarkWriteUnconfirmed();
                identityError = "The save could not be confirmed. Check the current agent before retrying.";
            }
        } finally {
            if (IsCurrent(owner)) {
                isBusy = false;
            }
        }
    }
}
