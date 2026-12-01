using System.Text.Json;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Infrastructure.Persistence;
using CanDoItAll.Modules.AgentFramework;
using CanDoItAll.Modules.CrmHr;
using CanDoItAll.Modules.Projects;
using CanDoItAll.Modules.Resources;
using CanDoItAll.Modules.SchedulerPlanner;
using CanDoItAll.Modules.TestLab;
using CanDoItAll.Modules.Workbench;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.Tests.Integration;

public sealed partial class OwnerLifetimeHistoryMigrationTests {
    private const string LegacyJson = "{ \"legacy\": { \"unknown\": 7 }, \"notes\": \"Original text  \" }";
    private const string Fingerprint = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static ProjectCreationReservationRecord Reservation(Guid projectId) => new() {
        Id = Guid.NewGuid(), DatabaseProfileId = Guid.NewGuid(), ProjectId = projectId, LifetimeId = Guid.NewGuid(),
        RequesterId = Guid.NewGuid(), State = ProjectCreationReservationState.Reserved, CreatedAtUtc = SavedAt
    };

    private static RetainedEvidenceImport ImportChain() => new(Guid.NewGuid(), Guid.NewGuid(), new(Guid.NewGuid(), Guid.NewGuid()));

    private static ProjectCrossModuleMutationRecord Cleanup(bool completed = true) {
        var projectId = Guid.NewGuid();
        return new() {
            ProjectId = projectId, ScopeNodeKey = "retained-root", MutationKind = ProjectCrossModuleMutationKind.MoveDescendants,
            Status = completed ? ProjectCrossModuleMutationStatus.Completed : ProjectCrossModuleMutationStatus.WorkbenchCommitted,
            PayloadJson = JsonSerializer.Serialize(new MoveDescendantsMutationPayload(projectId, Guid.NewGuid(), "saved-root", ["saved-node"], ["saved-root"])),
            ErrorMessage = "Preserved cleanup outcome", AttemptCount = 3,
            CompletedAtUtc = completed ? SavedAt : null, CreatedAtUtc = SavedAt, UpdatedAtUtc = SavedAt
        };
    }

    private static ProjectProcessAssetContributionRecord Asset(bool materialized = false, bool committed = false, bool imported = false) => new() {
        IntentId = Guid.NewGuid(), DatabaseProfileId = Guid.NewGuid(), ProjectId = Guid.NewGuid(), ProjectLifetimeId = Guid.NewGuid(),
        SourceExecutionRunId = Guid.NewGuid(), NativeObjectId = Guid.NewGuid(), StorageIntentId = Guid.NewGuid(),
        PlanJson = LegacyJson, PlanFingerprint = Fingerprint, PreparedAtUtc = SavedAt,
        MaterializedRequestJson = materialized ? LegacyJson : string.Empty,
        MaterializedFingerprint = materialized ? Fingerprint : string.Empty,
        NodeJson = committed ? LegacyJson : string.Empty, ReceiptJson = committed ? LegacyJson : string.Empty,
        ImportedHistory = imported ? ImportChain() : null
    };

    private static ProjectWorkAssignmentHistoryRecord WorkHistory(bool bound) {
        var original = new ProjectWorkAssignmentRecord {
            Id = Guid.NewGuid(), ProjectId = Guid.NewGuid(), ProjectLifetimeId = bound ? Guid.NewGuid() : null,
            PartyId = Guid.NewGuid(), PartyOrganizationAffiliationId = Guid.NewGuid(), NodeKey = "saved-native-task",
            PhaseName = "Preserved phase", OpportunityId = Guid.NewGuid(), AllocationPercent = 12.123456789m,
            StartsAtUtc = SavedAt, EndsAtUtc = SavedAt.AddDays(7), IsPrimary = true,
            Source = "Original selected-project source", Notes = "Original assignment\nwith trailing spaces  "
        };
        var captured = ProjectWorkAssignmentHistoryRecord.Capture(original, Guid.NewGuid());
        return new(captured with { PayloadJson = " \n" + captured.PayloadJson + "\n ", ImportedHistory = ImportChain() });
    }

    private static Task InsertLegacyProjectAsync(AppDbContext database, Project project) => database.Database.ExecuteSqlInterpolatedAsync($"""
        INSERT INTO "Projects_Projects" ("Id", "LifetimeId", "LegacyAgentAccessBindingEligible", "Name", "Slug",
            "Description", "Objective", "Status", "CurrentPhase", "TargetDateUtc", "CreatedAtUtc", "UpdatedAtUtc")
        VALUES ({project.Id}, {project.LifetimeId}, FALSE, {project.Name}, {project.Slug}, {project.Description},
            {project.Objective}, {(int)project.Status}, {project.CurrentPhase}, {project.TargetDateUtc}, {project.CreatedAtUtc}, {project.UpdatedAtUtc});
        """);

    private static async Task InsertLegacyReferencesAsync(AppDbContext database, Guid? projectId) {
        var notes = "Original reference\nwith trailing spaces  ";
        if (projectId is not null) {
            await database.Database.ExecuteSqlInterpolatedAsync($"""
                INSERT INTO "Resources_ProjectResources" ("Id", "ProjectId", "OwnerPartyId", "MaintainerPartyId", "ResourceKind", "Name", "Description",
                    "ConnectorPluginKey", "ConfigSchemaVersion", "LocationOrIdentifier", "ConfigJson", "LinkedSecretIdsJson", "ValidationStatus", "Sensitivity",
                    "SupportsPreview", "SupportsIndexing", "CreatedAtUtc", "UpdatedAtUtc", "Revision")
                VALUES ({Guid.NewGuid()}, {projectId}, NULL, NULL, NULL, 'Saved resource', {notes}, 'saved-connector', 'v1', 'saved-reference',
                    {LegacyJson}, '[]', {0}, {0}, TRUE, FALSE, {SavedAt}, {SavedAt}, {Guid.NewGuid()});
                INSERT INTO "Workbench_WorkAssignments" ("Id", "ProjectId", "PartyId", "PartyOrganizationAffiliationId", "NodeKey", "PhaseName", "OpportunityId",
                    "AllocationPercent", "StartsAtUtc", "EndsAtUtc", "IsPrimary", "Source", "Notes")
                VALUES ({Guid.NewGuid()}, {projectId}, {Guid.NewGuid()}, NULL, 'saved-task', 'Original phase', NULL, {12.123456789m},
                    {SavedAt}, {SavedAt.AddDays(3)}, TRUE, 'Original Work source', {notes});
                INSERT INTO "CrmHr_ProjectPartyAssignments" ("Id", "ProjectId", "PartyId", "PartyOrganizationAffiliationId", "AssignmentKind", "NodeKey", "PhaseName", "OpportunityId",
                    "AllocationPercent", "StartsAtUtc", "EndsAtUtc", "IsPrimary", "Source", "Notes")
                VALUES ({Guid.NewGuid()}, {projectId}, {Guid.NewGuid()}, NULL, {nameof(ProjectPartyAssignmentKind.Manager)}, 'saved-task', 'Original phase', NULL,
                    {23.123456789m}, {SavedAt}, {SavedAt.AddDays(4)}, TRUE, 'Original CRM source', {notes});
                """);
        }
        await database.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "TestLab_TestPlans" ("Id", "ProjectId", "ResponsiblePartyId", "Title", "Phase", "CoverageGoal", "PlaywrightSpecPath", "CreatedAtUtc", "UpdatedAtUtc")
            VALUES ({Guid.NewGuid()}, {projectId}, NULL, 'Saved plan', 'Original phase', {notes}, 'saved.spec.cs', {SavedAt}, {SavedAt});
            INSERT INTO "CrmHr_StaffingRequests" ("Id", "ProjectId", "RequestedByPartyId", "DeliveryUnitPartyId", "Title", "NeededRole", "NeededSkillsJson",
                "StartDateUtc", "EndDateUtc", "AllocationPercent", "Status", "Notes")
            VALUES ({Guid.NewGuid()}, {projectId}, NULL, NULL, 'Saved staffing', 'Original role', '[]', {SavedAt}, {SavedAt.AddDays(5)}, {34.125m},
                {nameof(StaffingRequestStatus.Draft)}, {notes});
            """);
    }

}
