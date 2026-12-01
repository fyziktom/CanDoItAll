using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace CanDoItAll.Migrations.PostgreSql.Migrations
{
    public partial class InitialPostgreSqlBaseline : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AgentFramework_HistoryLocators",
                columns: table => new
                {
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    EvidenceId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScopeKind = table.Column<int>(type: "integer", nullable: false),
                    ScopeKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceVersion = table.Column<long>(type: "bigint", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_HistoryLocators", x => new { x.PartitionId, x.EvidenceId });
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_ProjectAccessRevocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastFailureCode = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletionNamespaceId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_ProjectAccessRevocations", x => x.Id);
                    table.CheckConstraint("CK_AF_ProjectAccessRevocations_Completion", "(\"CompletionNamespaceId\" IS NULL AND \"CompletionId\" IS NULL) OR (\"CompletionNamespaceId\" IS NOT NULL AND \"CompletionId\" IS NOT NULL AND \"CompletionNamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"CompletionId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"DatabaseProfileId\" IS NOT NULL AND \"ProjectLifetimeId\" IS NOT NULL)");
                    table.CheckConstraint("CK_AF_ProjectAccessRevocations_Lifetime", "(\"DatabaseProfileId\" IS NULL AND \"ProjectLifetimeId\" IS NULL) OR (\"DatabaseProfileId\" IS NOT NULL AND \"ProjectLifetimeId\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowArtifacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Name = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ContentType = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StoragePath = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowArtifacts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowDefinitions",
                columns: table => new
                {
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Name = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    PreferredBackend = table.Column<int>(type: "integer", nullable: false),
                    DefinitionJson = table.Column<string>(type: "TEXT", nullable: false),
                    InstructionSnapshotSchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExternalKey = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    ExternalNamespace = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    SourceHash = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    TemplateKey = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    TemplatePackKey = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text"),
                    TemplatePackVersion = table.Column<string>(type: "text", nullable: false, defaultValueSql: "''::text")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowDefinitions", x => x.VersionId);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Message = table.Column<string>(type: "TEXT", nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowExecutorInvocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScopeKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    InvocationKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ExecutorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ExecutorContractVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CausationRequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    CausationRequestVersion = table.Column<long>(type: "bigint", nullable: false),
                    CausationOperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    LogicalGeneration = table.Column<long>(type: "bigint", nullable: false),
                    InputHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    ConcurrencyVersion = table.Column<long>(type: "bigint", nullable: false),
                    LeaseOwnerId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LeaseEpoch = table.Column<long>(type: "bigint", nullable: false),
                    LeaseAcquiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProtectedStoredResult = table.Column<string>(type: "TEXT", nullable: false),
                    StoredResultHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    SafeMessage = table.Column<string>(type: "character varying(1024)", maxLength: 1024, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowExecutorInvocations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowExternalRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    EventName = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    RequestJson = table.Column<string>(type: "TEXT", nullable: false),
                    ResponseJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RespondedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowExternalRequests", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowCheckpoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Backend = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    TrustBoundary = table.Column<int>(type: "integer", nullable: false),
                    ResumeAvailability = table.Column<int>(type: "integer", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    ExternalRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    BackendCheckpointId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    PayloadReference = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    ResumeUnavailableReason = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ResumedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowCheckpoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowLaunchIdempotency",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CallerKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    SelectionKind = table.Column<int>(type: "integer", nullable: false),
                    RequestedVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Mode = table.Column<int>(type: "integer", nullable: false),
                    OriginKind = table.Column<int>(type: "integer", nullable: false),
                    OriginScopeKey = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CanonicalInputHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    ClaimToken = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservedRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletionJson = table.Column<string>(type: "TEXT", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReplayCount = table.Column<int>(type: "integer", nullable: false),
                    LastReplayedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowLaunchIdempotency", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowRuns",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Backend = table.Column<int>(type: "integer", nullable: false),
                    BackendRunId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TerminalAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OriginJson = table.Column<string>(type: "TEXT", nullable: false),
                    OriginKind = table.Column<int>(type: "integer", nullable: true),
                    OriginProcessRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    OriginProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReportingActivityAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OriginProcessAssignmentId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowRuns", x => x.RunId);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowSettings",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SettingsJson = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowStructureOutputs",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurrencePath = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Slot = table.Column<int>(type: "integer", nullable: false),
                    PlanJson = table.Column<string>(type: "TEXT", nullable: false),
                    ReceiptJson = table.Column<string>(type: "TEXT", nullable: false),
                    NextInspectionAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AssetDispatchStarted = table.Column<bool>(type: "boolean", nullable: false),
                    StoragePlacementIntentId = table.Column<Guid>(type: "uuid", nullable: true),
                    IsComplete = table.Column<bool>(type: "boolean", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowStructureOutputs", x => new { x.RunId, x.OccurrencePath, x.Slot });
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowUsageObservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ExecutorId = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: true),
                    ComponentId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProducerKind = table.Column<int>(type: "integer", nullable: false),
                    InvocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderName = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    ProviderNameKey = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    ProviderKind = table.Column<int>(type: "integer", nullable: true),
                    TransportKind = table.Column<int>(type: "integer", nullable: true),
                    Model = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    ModelKey = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    SourcePhase = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    UsageStatus = table.Column<int>(type: "integer", nullable: false),
                    PricingStatus = table.Column<int>(type: "integer", nullable: false),
                    PricingProvenance = table.Column<int>(type: "integer", nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    CachedInputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    ReasoningTokens = table.Column<int>(type: "integer", nullable: false),
                    TotalTokens = table.Column<int>(type: "integer", nullable: false),
                    ToolCallCount = table.Column<int>(type: "integer", nullable: false),
                    CostUsd = table.Column<decimal>(type: "numeric(28,12)", precision: 28, scale: 12, nullable: true),
                    PricingProfileHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PricingVersion = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ProviderRequestId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ProviderResponseId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    OriginJson = table.Column<string>(type: "TEXT", nullable: false),
                    OriginKind = table.Column<int>(type: "integer", nullable: true),
                    OriginProcessRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    OriginProcessAssignmentId = table.Column<Guid>(type: "uuid", nullable: true),
                    HistoryEvidenceJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "null")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowUsageObservations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Collaboration_InboxItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    ItemKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Title = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    PreviewText = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    Route = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    IsUnread = table.Column<bool>(type: "boolean", nullable: false),
                    UnreadCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Collaboration_InboxItems", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Collaboration_Messages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AuthorKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AuthorKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    AuthorName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Body = table.Column<string>(type: "TEXT", nullable: false),
                    RaisesEscalation = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Collaboration_Messages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Collaboration_Participants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ThreadId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParticipantKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ParticipantKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    RoleLabel = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    AddedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Collaboration_Participants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Collaboration_Threads",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Subject = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    ContextKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ContextId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContextLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ContextRoute = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    PrimaryItemKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LastActivityAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Collaboration_Threads", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AccountProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RelationshipStage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CommercialNotes = table.Column<string>(type: "TEXT", nullable: false),
                    ConstraintNotes = table.Column<string>(type: "TEXT", nullable: false),
                    TimingRiskNotes = table.Column<string>(type: "TEXT", nullable: false),
                    LastChangedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AccountProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AccountStakeholders",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RelatedPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AccountStakeholders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AiAgentProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultModel = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ExecutionMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OwnerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    CapabilityJson = table.Column<string>(type: "TEXT", nullable: false),
                    ValidationStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    LastReviewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    ExtendedDataJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AiAgentProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AiResourceBindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TechnicalAgentId = table.Column<Guid>(type: "uuid", nullable: true),
                    BindingStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    BindingReason = table.Column<string>(type: "TEXT", nullable: false),
                    LastError = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectedExecutionMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ProjectedProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectedDefaultModel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectedCapabilityCount = table.Column<int>(type: "integer", nullable: false),
                    ProjectedRoleTitle = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectedInstructions = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectedTemplateKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectedTagsJson = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectedCapabilitiesJson = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectionUpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProjectedDisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, defaultValueSql: "''::character varying"),
                    ProjectedLifecycleStatus = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    ProjectedSummary = table.Column<string>(type: "TEXT", nullable: false, defaultValueSql: "''::text"),
                    ProjectionAvailability = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValueSql: "'Unknown'::character varying"),
                    SourceCatalogRevision = table.Column<long>(type: "bigint", nullable: true),
                    SourceDatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceScopeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, defaultValueSql: "''::character varying"),
                    SourceScopeKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AiResourceBindings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AiTechnicalProjectionCursors",
                columns: table => new
                {
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceScopeKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    SourceScopeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    CatalogRevision = table.Column<long>(type: "bigint", nullable: false),
                    ProjectionSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AiTechnicalProjectionCursors", x => new { x.DatabaseProfileId, x.SourceScopeKind, x.SourceScopeKey });
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AuditEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    EntityType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    EntityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Summary = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    DetailJson = table.Column<string>(type: "TEXT", nullable: false),
                    Actor = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    IsSensitive = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AuditEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_CapacityBlocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    BlockKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    StartDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EndDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Percentage = table.Column<decimal>(type: "numeric", nullable: false),
                    RelatedProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_CapacityBlocks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_ConfidentialNotes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    NoteText = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_ConfidentialNotes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_InteractionParties",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InteractionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_InteractionParties", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_Interactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InteractionType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Subject = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    NextActionText = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    NextActionOwnerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    NextActionDueUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RelatedOpportunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    RelatedProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_Interactions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_LookupOptions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CatalogKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Key = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    IsSystemDefault = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_LookupOptions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_OnboardingTasks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TaskKind = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OwnerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    DueDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    RelatedProjectId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_OnboardingTasks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_Opportunities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Stage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RelationshipStage = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    AccountPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    DeliveryUnitPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    LinkedProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    CurrencyCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: true),
                    ProbabilityPercent = table.Column<int>(type: "integer", nullable: false),
                    ExpectedCloseDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OpportunitySource = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LostReason = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    ExtendedDataJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_Opportunities", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_OpportunityParties",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_OpportunityParties", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_OpportunityStageHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uuid", nullable: false),
                    Stage = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ChangedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    RecognizedAmount = table.Column<decimal>(type: "numeric", nullable: true),
                    RecognizedCurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_OpportunityStageHistory", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_Parties",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LifecycleStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    LegalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PreferredName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ExternalCode = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    TagsJson = table.Column<string>(type: "TEXT", nullable: false),
                    Region = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CountryCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    NormalizedDisplayName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, computedColumnSql: "regexp_replace(lower(trim(\"DisplayName\")), '[^[:alnum:]]', '', 'g')", stored: true),
                    NormalizedLegalName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, computedColumnSql: "regexp_replace(lower(trim(\"LegalName\")), '[^[:alnum:]]', '', 'g')", stored: true),
                    NormalizedPreferredName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, computedColumnSql: "regexp_replace(lower(trim(\"PreferredName\")), '[^[:alnum:]]', '', 'g')", stored: true),
                    NormalizedExternalCode = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false, computedColumnSql: "lower(trim(\"ExternalCode\"))", stored: true),
                    IsSensitive = table.Column<bool>(type: "boolean", nullable: false),
                    ExtendedDataJson = table.Column<string>(type: "TEXT", nullable: false),
                    LastChangedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_Parties", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_PartyAddresses",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    AddressType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Line1 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Line2 = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    City = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Region = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    PostalCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CountryCode = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_PartyAddresses", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_PartyContactPoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContactType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Label = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Value = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    NormalizedValue = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    IsPublic = table.Column<bool>(type: "boolean", nullable: false),
                    TagsJson = table.Column<string>(type: "TEXT", nullable: false, defaultValue: "[]"),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_PartyContactPoints", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_PartyRelationships",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourcePartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RelationshipKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    StartDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_PartyRelationships", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_PartyRoles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    RoleKind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Title = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    ValidFromUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ValidToUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_PartyRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_PartySkills",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    SkillId = table.Column<Guid>(type: "uuid", nullable: false),
                    Proficiency = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    YearsExperience = table.Column<int>(type: "integer", nullable: false),
                    CertificationStatus = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    LastValidatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_PartySkills", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_ProjectPartyAssignmentMoveReceipts",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeSetFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    SourceProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    TargetProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_ProjectPartyAssignmentMoveReceipts", x => x.OperationId);
                    table.CheckConstraint("CK_CrmHr_ProjectPartyAssignmentMoveReceipts_Lifetimes", "(\"DatabaseProfileId\" IS NULL AND \"SourceProjectLifetimeId\" IS NULL AND \"TargetProjectLifetimeId\" IS NULL)\nOR (\"DatabaseProfileId\" IS NOT NULL AND \"SourceProjectLifetimeId\" IS NOT NULL AND \"TargetProjectLifetimeId\" IS NOT NULL\n    AND \"DatabaseProfileId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"SourceProjectLifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"TargetProjectLifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"SourceProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"TargetProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid)");
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_RecruitmentApplications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetUnitPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecruiterPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    HiringManagerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    DesiredRole = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Source = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Stage = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AvailableFromUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Decision = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_RecruitmentApplications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_RecruitmentInterviews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ApplicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScheduledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    InterviewType = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    InterviewerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Feedback = table.Column<string>(type: "TEXT", nullable: false),
                    Recommendation = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_RecruitmentInterviews", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_Skills",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Category = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_Skills", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_StaffingRequests",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    RequestedByPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    DeliveryUnitPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    NeededRole = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    NeededSkillsJson = table.Column<string>(type: "TEXT", nullable: false),
                    StartDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    AllocationPercent = table.Column<decimal>(type: "numeric", nullable: false),
                    Status = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_StaffingRequests", x => x.Id);
                    table.CheckConstraint("CK_CrmHr_StaffingRequests_ProjectLifetime", "\"ProjectLifetimeId\" IS NULL OR (\n    \"ProjectLifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"ProjectId\" IS NOT NULL\n    AND \"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid)");
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_WorkforceProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkforceKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    EmployeeCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    JobTitle = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Discipline = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Seniority = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    HomeUnitPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    ManagerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    StartDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndDateUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Location = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    TimeZone = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    InternalCostRate = table.Column<decimal>(type: "numeric", nullable: true),
                    ExternalBillingRate = table.Column<decimal>(type: "numeric", nullable: true),
                    RateUnit = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false, defaultValue: "Hour"),
                    RateCurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false, defaultValue: "USD"),
                    CapacityHoursPerWeek = table.Column<decimal>(type: "numeric", nullable: false),
                    Status = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ExtendedDataJson = table.Column<string>(type: "TEXT", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_WorkforceProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Infrastructure_BackgroundJobRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    JobType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    MetadataJson = table.Column<string>(type: "TEXT", nullable: false),
                    ErrorSummary = table.Column<string>(type: "TEXT", nullable: true),
                    CorrelationId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Infrastructure_BackgroundJobRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Infrastructure_DatasetLifecycle",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaintenanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    GuardProtocol = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Infrastructure_DatasetLifecycle", x => x.Id);
                    table.CheckConstraint("CK_DatasetLifecycle_Maintenance", "\"MaintenanceId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_DatasetLifecycle_Namespace", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_DatasetLifecycle_Singleton", "\"Id\" = 1");
                    table.CheckConstraint("CK_DatasetLifecycle_State", "\"State\" IN (1, 2)");
                    table.CheckConstraint("CK_DatasetLifecycle_Versions", "\"SchemaVersion\" > 0 AND \"GuardProtocol\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "Infrastructure_FiniteOperationEpochs",
                columns: table => new
                {
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Epoch = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    OpenedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AdmissionClosesAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    MutationDeadlineMilliseconds = table.Column<int>(type: "integer", nullable: false),
                    ReplayRetentionSeconds = table.Column<long>(type: "bigint", nullable: false),
                    PoolId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Infrastructure_FiniteOperationEpochs", x => new { x.NamespaceId, x.PoolId, x.Epoch });
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationEpoch_Deadline", "\"MutationDeadlineMilliseconds\" > 0 AND \"ReplayRetentionSeconds\" > 0 AND \"AdmissionClosesAtUtc\" > \"OpenedAtUtc\"");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationEpoch_Namespace", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationEpoch_Number", "\"Epoch\" > 0");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationEpoch_Pool", "\"PoolId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationEpoch_State", "(\"State\" = 1 AND \"ClosedAtUtc\" IS NULL) OR (\"State\" = 2 AND \"ClosedAtUtc\" IS NOT NULL AND \"ClosedAtUtc\" >= \"OpenedAtUtc\")");
                });

            migrationBuilder.CreateTable(
                name: "Infrastructure_FiniteOperationState",
                columns: table => new
                {
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    CurrentEpoch = table.Column<long>(type: "bigint", nullable: false),
                    RetiredThroughEpoch = table.Column<long>(type: "bigint", nullable: false),
                    PoolId = table.Column<Guid>(type: "uuid", nullable: false),
                    RetentionProtocolVersion = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Infrastructure_FiniteOperationState", x => new { x.NamespaceId, x.PoolId });
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationState_Epoch", "\"CurrentEpoch\" > 0 AND \"RetiredThroughEpoch\" >= 0 AND \"RetiredThroughEpoch\" < \"CurrentEpoch\"");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationState_Namespace", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationState_Pool", "\"PoolId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Infrastructure_FiniteOperationState_Protocol", "\"RetentionProtocolVersion\" > 0");
                });

            migrationBuilder.CreateTable(
                name: "Infrastructure_SearchDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceType = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Category = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    Body = table.Column<string>(type: "TEXT", nullable: false),
                    Route = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Infrastructure_SearchDocuments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_Definitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AvatarImageUrl = table.Column<string>(type: "text", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CurrentRevision = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_Definitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_Transcripts",
                columns: table => new
                {
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProviderKind = table.Column<int>(type: "integer", nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TranscriptRevision = table.Column<long>(type: "bigint", nullable: false),
                    EntryCount = table.Column<int>(type: "integer", nullable: false),
                    ActiveTurnId = table.Column<Guid>(type: "uuid", nullable: true),
                    PendingUserEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    TurnAdmittedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TurnAdmittedRevision = table.Column<long>(type: "bigint", nullable: true),
                    CompensationProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompensationProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CompensationProviderKind = table.Column<int>(type: "integer", nullable: true),
                    CompensationModel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CompensationAccelerationStrategyId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    CompensationAccelerationProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CompensationAccelerationModel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CompensationAccelerationPayloadJson = table.Column<string>(type: "text", nullable: true),
                    AccelerationStrategyId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    AccelerationProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AccelerationModel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    AccelerationPayloadJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_Transcripts", x => x.ConversationId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_EventInbox",
                columns: table => new
                {
                    InboxRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderInstanceId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ReceivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ForgetAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_EventInbox", x => x.InboxRecordId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_EventOutbox",
                columns: table => new
                {
                    OutboxRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderInstanceId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    PayloadKind = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    RecordJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_EventOutbox", x => x.OutboxRecordId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_FeedbackLedger",
                columns: table => new
                {
                    FeedbackRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderInstanceId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ForgetAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_FeedbackLedger", x => x.FeedbackRecordId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_OperationLedger",
                columns: table => new
                {
                    RecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderInstanceId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    CapabilityId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ForgetAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_OperationLedger", x => x.RecordId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_ProviderProfiles",
                columns: table => new
                {
                    InstanceId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    DriverKind = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    HealthState = table.Column<int>(type: "integer", nullable: false),
                    WorkspaceScope = table.Column<int>(type: "integer", nullable: false),
                    SelectionTagsJson = table.Column<string>(type: "TEXT", nullable: false),
                    FallbackBehavior = table.Column<int>(type: "integer", nullable: false),
                    ManifestJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_ProviderProfiles", x => x.InstanceId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_SourceRequests",
                columns: table => new
                {
                    JobId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderInstanceId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RecordJson = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_SourceRequests", x => x.JobId);
                });

            migrationBuilder.CreateTable(
                name: "Memory_WorkerLeases",
                columns: table => new
                {
                    Phase = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OwnerId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: false),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Memory_WorkerLeases", x => x.Phase);
                });

            migrationBuilder.CreateTable(
                name: "Plugins_CapabilityGrants",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PluginId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    Capability = table.Column<int>(type: "integer", nullable: false),
                    RecipeId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ScopeKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ScopeKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    State = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    RiskKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Reason = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plugins_CapabilityGrants", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plugins_Connections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PluginId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ConnectionKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    DisplayName = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    SettingsJson = table.Column<string>(type: "TEXT", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    HealthStatus = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    UpdatedBy = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plugins_Connections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plugins_Installations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PluginId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    PackageId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    DisplayNameSnapshot = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Version = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Vendor = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ManifestSnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    InstalledBy = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    InstalledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plugins_Installations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plugins_Logs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PluginId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    PackageId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    WorkflowExecutorId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    StreamKind = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    OperationKind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Severity = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    Status = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Message = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: false),
                    DetailsJson = table.Column<string>(type: "TEXT", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plugins_Logs", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plugins_OAuthConnections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PluginId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ConnectionKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ProviderKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    TokenVaultKey = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    AccountDisplay = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: false),
                    GrantedScopesJson = table.Column<string>(type: "TEXT", nullable: false),
                    AccessTokenExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RefreshTokenExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastErrorCode = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    LastErrorDescription = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plugins_OAuthConnections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Plugins_OAuthSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StateHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PluginId = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    ProviderKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    CodeVerifierVaultKey = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    RedirectUri = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ReturnPath = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    RequestedScopesJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Status = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ErrorDescription = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Plugins_OAuthSessions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "process_artifact_ledger_events",
                columns: table => new
                {
                    LedgerEventId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    SlotId = table.Column<Guid>(type: "uuid", nullable: false),
                    ArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_artifact_ledger_events", x => x.LedgerEventId);
                });

            migrationBuilder.CreateTable(
                name: "process_authoring_heads",
                columns: table => new
                {
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Lifecycle = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PublishedId = table.Column<Guid>(type: "uuid", nullable: true),
                    Name = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Summary = table.Column<string>(type: "character varying(8000)", maxLength: 8000, nullable: false),
                    Criticality = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OperatingMode = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ContentJson = table.Column<string>(type: "text", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_authoring_heads", x => new { x.DatabaseProfileId, x.ProjectId, x.ProjectLifetimeId, x.DefinitionKey });
                    table.CheckConstraint("CK_process_authoring_heads_revision", "\"Revision\" > 0");
                    table.CheckConstraint("CK_process_authoring_heads_scope", "(\"ProjectId\" = '00000000-0000-0000-0000-000000000000'::uuid) = (\"ProjectLifetimeId\" = '00000000-0000-0000-0000-000000000000'::uuid)");
                });

            migrationBuilder.CreateTable(
                name: "process_authoring_publications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    ContentHash = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    ContentJson = table.Column<string>(type: "text", nullable: false),
                    PublishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_authoring_publications", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "process_authoring_receipts",
                columns: table => new
                {
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    CallerId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RequestFingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    ReceiptJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_authoring_receipts", x => new { x.DatabaseProfileId, x.CallerId, x.OperationId });
                });

            migrationBuilder.CreateTable(
                name: "process_cancellation_recovery_seed",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    LastRootRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Completed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_cancellation_recovery_seed", x => x.Id);
                    table.CheckConstraint("CK_process_cancellation_recovery_seed", "\"Id\" = 1 AND \"Revision\" >= 0\nAND (\"LastRootRunId\" IS NULL OR (\"LastRootRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"Revision\" > 0))\nAND (NOT \"Completed\" OR \"Revision\" > 0)");
                });

            migrationBuilder.CreateTable(
                name: "process_instance_plans",
                columns: table => new
                {
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentPlanId = table.Column<Guid>(type: "uuid", nullable: true),
                    ParentStepId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PlanSchemaVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    DefinitionContentHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExecutionState = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MigrationReason = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PlanHashAlgorithmVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_instance_plans", x => x.PlanId);
                });

            migrationBuilder.CreateTable(
                name: "process_outbox_messages",
                columns: table => new
                {
                    MessageId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    SubscriberKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AvailableAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LockId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    DeliveredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastErrorClass = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_outbox_messages", x => x.MessageId);
                });

            migrationBuilder.CreateTable(
                name: "process_prepared_launches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CallerIntentId = table.Column<Guid>(type: "uuid", nullable: true),
                    AdmissionSequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestFingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    PreparationFingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    PreparedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Execute = table.Column<bool>(type: "boolean", nullable: true),
                    State = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ContinuationOwner = table.Column<Guid>(type: "uuid", nullable: true),
                    ContinuationGeneration = table.Column<long>(type: "bigint", nullable: false),
                    ContinuationLeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LinkDeliveryState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DeliveredLinkId = table.Column<Guid>(type: "uuid", nullable: true),
                    LinkConflictReason = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    PublicFailure = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    AcceptedSourceHeaderFingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: true),
                    AcceptedSourceHeaderJson = table.Column<string>(type: "text", nullable: true),
                    AcceptedSourceVersion = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_prepared_launches", x => x.Id);
                    table.CheckConstraint("CK_process_prepared_launch_source", "(\"AcceptedSourceVersion\" = 0 AND \"AcceptedSourceHeaderJson\" IS NULL AND \"AcceptedSourceHeaderFingerprint\" IS NULL)\nOR (\"AcceptedSourceVersion\" = 1 AND \"AcceptedAtUtc\" IS NOT NULL\n    AND \"AcceptedSourceHeaderJson\" IS NOT NULL AND octet_length(\"AcceptedSourceHeaderJson\") BETWEEN 2 AND 1048576\n    AND \"AcceptedSourceHeaderFingerprint\" IS NOT NULL AND \"AcceptedSourceHeaderFingerprint\" ~ '^sha256:[0-9a-f]{64}$')");
                });

            migrationBuilder.CreateTable(
                name: "process_projection_dead_letters",
                columns: table => new
                {
                    DeadLetterId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectorName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ShardKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    GlobalSequence = table.Column<long>(type: "bigint", nullable: false),
                    ErrorClass = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    DiagnosticReference = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    RetryPolicy = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DeadLetteredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_projection_dead_letters", x => x.DeadLetterId);
                });

            migrationBuilder.CreateTable(
                name: "process_projection_history",
                columns: table => new
                {
                    ProjectorName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ProjectionKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    GlobalSequence = table.Column<long>(type: "bigint", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EventType = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SchemaVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Sensitivity = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_projection_history", x => new { x.ProjectorName, x.ProjectionKey, x.GlobalSequence });
                });

            migrationBuilder.CreateTable(
                name: "process_projection_snapshots",
                columns: table => new
                {
                    ProjectorName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ProjectionKey = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    SchemaVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_projection_snapshots", x => new { x.ProjectorName, x.ProjectionKey });
                });

            migrationBuilder.CreateTable(
                name: "process_projector_offsets",
                columns: table => new
                {
                    ProjectorName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ShardKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    GlobalSequence = table.Column<long>(type: "bigint", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_projector_offsets", x => new { x.ProjectorName, x.ShardKey });
                });

            migrationBuilder.CreateTable(
                name: "process_run_record_participants",
                columns: table => new
                {
                    ParticipantId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_run_record_participants", x => new { x.ParticipantId, x.RunId });
                });

            migrationBuilder.CreateTable(
                name: "process_run_records",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefinitionVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Disposition = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LifecycleState = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Completeness = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DurationMilliseconds = table.Column<long>(type: "bigint", nullable: true),
                    TotalStepCount = table.Column<int>(type: "integer", nullable: false),
                    ExecutableStepCount = table.Column<int>(type: "integer", nullable: false),
                    CompletedStepCount = table.Column<int>(type: "integer", nullable: false),
                    FailedStepCount = table.Column<int>(type: "integer", nullable: false),
                    CancelledStepCount = table.Column<int>(type: "integer", nullable: false),
                    RepetitionCount = table.Column<int>(type: "integer", nullable: false),
                    ExecutionCount = table.Column<int>(type: "integer", nullable: false),
                    ReworkCount = table.Column<int>(type: "integer", nullable: false),
                    IncidentCount = table.Column<int>(type: "integer", nullable: false),
                    EscalationCount = table.Column<int>(type: "integer", nullable: false),
                    InputTokenCount = table.Column<long>(type: "bigint", nullable: false),
                    CachedInputTokenCount = table.Column<long>(type: "bigint", nullable: false),
                    OutputTokenCount = table.Column<long>(type: "bigint", nullable: false),
                    ReasoningTokenCount = table.Column<long>(type: "bigint", nullable: false),
                    TotalTokenCount = table.Column<long>(type: "bigint", nullable: false),
                    EstimatedCost = table.Column<decimal>(type: "numeric(20,6)", precision: 20, scale: 6, nullable: false),
                    ActualCost = table.Column<decimal>(type: "numeric(20,6)", precision: 20, scale: 6, nullable: false),
                    ToolCallCount = table.Column<int>(type: "integer", nullable: false),
                    ArtifactCount = table.Column<int>(type: "integer", nullable: false),
                    SubprocessCount = table.Column<int>(type: "integer", nullable: false),
                    FactsJson = table.Column<string>(type: "jsonb", nullable: true),
                    ParticipantIdsJson = table.Column<string>(type: "jsonb", nullable: false),
                    AvailableEvidenceSources = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    MissingEvidenceSources = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CompletenessWarningsJson = table.Column<string>(type: "jsonb", nullable: false),
                    FactsStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    FactsLeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    FactsLeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FactsAttemptCount = table.Column<int>(type: "integer", nullable: false),
                    FactsNextAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FactsLastErrorClass = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    FactsLastErrorDiagnosticReference = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    NarrativeJson = table.Column<string>(type: "jsonb", nullable: true),
                    NarrativeStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NarrativeLeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    NarrativeLeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NarrativeAttemptCount = table.Column<int>(type: "integer", nullable: false),
                    NarrativeNextAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NarrativeLastErrorClass = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    NarrativeLastErrorDiagnosticReference = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    SourceGlobalSequence = table.Column<long>(type: "bigint", nullable: false),
                    SourceRootSequence = table.Column<long>(type: "bigint", nullable: false),
                    SchemaVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_run_records", x => x.RunId);
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_events",
                columns: table => new
                {
                    GlobalSequence = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    RootSequence = table.Column<long>(type: "bigint", nullable: false),
                    EventId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    CausationId = table.Column<Guid>(type: "uuid", nullable: true),
                    ActorKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ActorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    SchemaVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Sensitivity = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    EventType = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_events", x => x.GlobalSequence);
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_idempotency_keys",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    CommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecisionBudgetReceiptJson = table.Column<string>(type: "text", nullable: true),
                    DecisionReceiptJson = table.Column<string>(type: "text", nullable: true),
                    DecisionRunScopeReceiptJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_idempotency_keys", x => new { x.RunId, x.CommandId });
                    table.CheckConstraint("CK_process_idempotency_scope_receipt", "\"DecisionRunScopeReceiptJson\" IS NULL OR octet_length(\"DecisionRunScopeReceiptJson\") BETWEEN 1 AND 8192");
                    table.CheckConstraint("CK_process_runtime_idempotency_keys_decision", "\"DecisionReceiptJson\" IS NULL OR octet_length(\"DecisionReceiptJson\") BETWEEN 1 AND 16384");
                    table.CheckConstraint("CK_process_runtime_idempotency_keys_decision_budget", "\"DecisionBudgetReceiptJson\" IS NULL OR octet_length(\"DecisionBudgetReceiptJson\") BETWEEN 1 AND 8192");
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_states",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false),
                    BlockedRecoveryActionsJson = table.Column<string>(type: "text", nullable: false),
                    LaunchAdmissionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectAdmissionDatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectAdmissionLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectAdmissionProjectId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_states", x => x.RunId);
                    table.CheckConstraint("CK_process_runtime_states_project_admission", "(\"ProjectAdmissionDatabaseProfileId\" IS NULL AND \"ProjectAdmissionProjectId\" IS NULL AND \"ProjectAdmissionLifetimeId\" IS NULL)\nOR (\"ProjectAdmissionDatabaseProfileId\" IS NOT NULL AND \"ProjectAdmissionProjectId\" IS NOT NULL AND \"ProjectAdmissionLifetimeId\" IS NOT NULL\n    AND \"ProjectAdmissionDatabaseProfileId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"ProjectAdmissionProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"ProjectAdmissionLifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid)");
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_step_assignments",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RoleKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RoleResourceKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RoleDisplayName = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    ExecutorKind = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    ExecutorId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    ExecutorDisplayName = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: true),
                    WorkflowVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    WorkflowOutputMapping = table.Column<int>(type: "integer", nullable: true),
                    Prompt = table.Column<string>(type: "text", nullable: false),
                    ReadinessHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    AssignmentReason = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    ProducedArtifactSlotIds = table.Column<string>(type: "text", nullable: false),
                    RequiredArtifactSlotIds = table.Column<string>(type: "text", nullable: false),
                    AllowedOperations = table.Column<string>(type: "text", nullable: false),
                    OperationTargetScope = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    LaunchVariablesJson = table.Column<string>(type: "text", nullable: false),
                    CapabilityScopeJson = table.Column<string>(type: "text", nullable: false),
                    BranchGateSourceStepKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    BranchGateRequiredOutcomeKey = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    DecisionDataPolicyJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_step_assignments", x => new { x.RunId, x.StepInstanceId });
                    table.CheckConstraint("CK_process_runtime_step_assignments_decision_policy", "\"DecisionDataPolicyJson\" IS NULL OR octet_length(\"DecisionDataPolicyJson\") BETWEEN 1 AND 32768");
                });

            migrationBuilder.CreateTable(
                name: "Projects_DefinitionReceipts",
                columns: table => new
                {
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Epoch = table.Column<long>(type: "bigint", nullable: false),
                    CallerKind = table.Column<int>(type: "integer", nullable: false),
                    CallerKey = table.Column<byte[]>(type: "bytea", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    NormalizationVersion = table.Column<int>(type: "integer", nullable: false),
                    ResultVersion = table.Column<int>(type: "integer", nullable: false),
                    CommandKind = table.Column<int>(type: "integer", nullable: false),
                    SemanticDigest = table.Column<byte[]>(type: "bytea", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedRevision = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedPayload = table.Column<byte[]>(type: "bytea", nullable: false),
                    CreationFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_DefinitionReceipts", x => new { x.NamespaceId, x.Epoch, x.CallerKind, x.CallerKey, x.OperationId });
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Address", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"OperationId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"Epoch\" > 0");
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Caller", "\"CallerKind\" IN (1, 2, 3, 4) AND octet_length(\"CallerKey\") = 32");
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Creation", "(\"CommandKind\" = 1 AND \"CreationFingerprint\" IS NOT NULL AND \"CreationFingerprint\" ~ '^[0-9a-f]{64}$') OR (\"CommandKind\" <> 1 AND \"CreationFingerprint\" IS NULL)");
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Digest", "octet_length(\"SemanticDigest\") = 32");
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Interpretation", "\"SchemaVersion\" > 0 AND \"NormalizationVersion\" > 0 AND \"ResultVersion\" > 0 AND \"CommandKind\" IN (1, 2, 3)");
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Payload", "octet_length(\"AcceptedPayload\") BETWEEN 1 AND 2097152");
                    table.CheckConstraint("CK_Projects_DefinitionReceipt_Target", "\"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"LifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"AcceptedRevision\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                });

            migrationBuilder.CreateTable(
                name: "Projects_DeletionCompletions",
                columns: table => new
                {
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    CompletionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    OriginKind = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReleaseState = table.Column<int>(type: "integer", nullable: false),
                    ReleasedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ReferencePayload = table.Column<byte[]>(type: "bytea", nullable: false),
                    RecoveryPayload = table.Column<byte[]>(type: "bytea", nullable: false),
                    RecoveryDigest = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_DeletionCompletions", x => new { x.NamespaceId, x.CompletionId });
                    table.CheckConstraint("CK_Projects_DeletionCompletion_Address", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"CompletionId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Projects_DeletionCompletion_Interpretation", "\"SchemaVersion\" = 1 AND \"OriginKind\" IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_Projects_DeletionCompletion_Recovery", "octet_length(\"RecoveryPayload\") BETWEEN 1 AND 65536 AND octet_length(\"RecoveryDigest\") = 32");
                    table.CheckConstraint("CK_Projects_DeletionCompletion_References", "octet_length(\"ReferencePayload\") BETWEEN 1 AND 16384");
                    table.CheckConstraint("CK_Projects_DeletionCompletion_Release", "isfinite(\"CreatedAtUtc\") AND ((\"ReleaseState\" = 1 AND \"ReleasedAtUtc\" IS NULL) OR (\"ReleaseState\" = 2 AND \"ReleasedAtUtc\" IS NOT NULL AND isfinite(\"ReleasedAtUtc\")))");
                    table.CheckConstraint("CK_Projects_DeletionCompletion_Target", "\"DatabaseProfileId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"LifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                });

            migrationBuilder.CreateTable(
                name: "Projects_LifecycleReceipts",
                columns: table => new
                {
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Epoch = table.Column<long>(type: "bigint", nullable: false),
                    CallerKind = table.Column<int>(type: "integer", nullable: false),
                    CallerKey = table.Column<byte[]>(type: "bytea", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    NormalizationVersion = table.Column<int>(type: "integer", nullable: false),
                    ResultVersion = table.Column<int>(type: "integer", nullable: false),
                    CommandKind = table.Column<int>(type: "integer", nullable: false),
                    SemanticDigest = table.Column<byte[]>(type: "bytea", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedPayload = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_LifecycleReceipts", x => new { x.NamespaceId, x.Epoch, x.CallerKind, x.CallerKey, x.OperationId });
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Address", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"OperationId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"DatabaseProfileId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"Epoch\" > 0");
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Caller", "\"CallerKind\" IN (1, 2, 3, 4) AND octet_length(\"CallerKey\") = 32");
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Digest", "octet_length(\"SemanticDigest\") = 32");
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Interpretation", "\"SchemaVersion\" > 0 AND \"NormalizationVersion\" > 0 AND \"ResultVersion\" > 0 AND \"CommandKind\" IN (1, 2, 3, 4)");
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Payload", "octet_length(\"AcceptedPayload\") BETWEEN 1 AND 16384");
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Target", "\"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"LifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Projects_LifecycleReceipt_Time", "isfinite(\"AcceptedAtUtc\")");
                });

            migrationBuilder.CreateTable(
                name: "Projects_ProjectCreationReservations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequesterId = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ParentLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    State = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConsumedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CancelledAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ImportedHistory = table.Column<string>(type: "TEXT", nullable: true),
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_ProjectCreationReservations", x => x.Id);
                    table.CheckConstraint("CK_Projects_CreationReservation_Namespace", "\"NamespaceId\" IS NULL OR \"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_Projects_CreationReservation_Parent", "(\"ParentProjectId\" IS NULL AND \"ParentLifetimeId\" IS NULL) OR (\"ParentProjectId\" IS NOT NULL AND \"ParentLifetimeId\" IS NOT NULL)");
                });

            migrationBuilder.CreateTable(
                name: "Projects_ProjectHierarchyLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ParentProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChildProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_ProjectHierarchyLinks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Projects_ProjectOptionSelections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Category = table.Column<int>(type: "integer", nullable: false),
                    OptionName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_ProjectOptionSelections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Projects_ProjectPhases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Goal = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    OrderIndex = table.Column<int>(type: "integer", nullable: false),
                    StartDateUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    EndDateUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_ProjectPhases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Projects_ProjectRetirements",
                columns: table => new
                {
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    RetiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ImportedHistory = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_ProjectRetirements", x => x.LifetimeId);
                });

            migrationBuilder.CreateTable(
                name: "Projects_Projects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Slug = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    Objective = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CurrentPhase = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TargetDateUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LegacyAgentAccessBindingEligible = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    ExternalKey = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ExternalNamespace = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects_Projects", x => x.Id);
                    table.CheckConstraint("CK_Projects_ExternalIdentity", "(\"ExternalNamespace\" IS NULL AND \"ExternalKey\" IS NULL) OR\n(\"ExternalNamespace\" IS NOT NULL AND \"ExternalKey\" IS NOT NULL AND\n \"ExternalNamespace\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9._-]{0,98}[a-z0-9])?$' AND\n \"ExternalKey\" COLLATE \"C\" ~ '^[a-z0-9]([a-z0-9._-]{0,98}[a-z0-9])?$')");
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptArtifacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    CollectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Phase = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CurrentDraftText = table.Column<string>(type: "TEXT", nullable: false),
                    SearchText = table.Column<string>(type: "TEXT", nullable: false),
                    CurrentVersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Provenance = table.Column<int>(type: "integer", nullable: false),
                    SourceKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SourceCatalog = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SourceGroupKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    SourceGroupName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    SourceItemKind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    SourceOrderIndex = table.Column<int>(type: "integer", nullable: true),
                    SourceFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    RecommendedTemperature = table.Column<double>(type: "double precision", nullable: true),
                    RecommendedMaxOutputTokens = table.Column<int>(type: "integer", nullable: true),
                    RecommendedTopP = table.Column<double>(type: "double precision", nullable: true),
                    IsArchived = table.Column<bool>(type: "boolean", nullable: false),
                    IsFavorite = table.Column<bool>(type: "boolean", nullable: false),
                    ArchivedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptArtifacts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptCollections",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptCollections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptTags",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    NameKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptTags", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Partitions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    SecurityPartition = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Partitions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Resources_ProjectResources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    MaintainerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResourceKind = table.Column<int>(type: "integer", nullable: true),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    ConnectorPluginKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ConfigSchemaVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    LocationOrIdentifier = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    ConfigJson = table.Column<string>(type: "TEXT", nullable: false),
                    LinkedSecretIdsJson = table.Column<string>(type: "TEXT", nullable: false),
                    ValidationStatus = table.Column<int>(type: "integer", nullable: false),
                    Sensitivity = table.Column<int>(type: "integer", nullable: false),
                    SupportsPreview = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsIndexing = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Resources_ProjectResources", x => x.Id);
                    table.CheckConstraint("CK_Resources_ProjectResources_Revision", "\"Revision\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                });

            migrationBuilder.CreateTable(
                name: "Security_SecretRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    EncryptedPayload = table.Column<string>(type: "TEXT", nullable: false),
                    Scope = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    MetadataJson = table.Column<string>(type: "TEXT", nullable: false),
                    RotationNote = table.Column<string>(type: "text", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Security_SecretRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Security_SecretReferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SecretRecordId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContextType = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    ContextId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Purpose = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Security_SecretReferences", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SchedulerPlanner_FireAdmissions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    SnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    SnapshotFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PreparedWorkflowRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    AcceptedWorkflowRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Generation = table.Column<long>(type: "bigint", nullable: false),
                    LeaseOwner = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NextObservationAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OutcomeJson = table.Column<string>(type: "TEXT", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulerPlanner_FireAdmissions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SchedulerPlanner_Plans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    TargetKind = table.Column<int>(type: "integer", nullable: false),
                    TargetId = table.Column<Guid>(type: "uuid", nullable: false),
                    TargetVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    TargetNameSnapshot = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    CronExpression = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CronDescription = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    TimeZoneId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    MisfirePolicy = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    StartAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    InputJson = table.Column<string>(type: "TEXT", nullable: false),
                    AutomationTriggerId = table.Column<Guid>(type: "uuid", nullable: false),
                    AutomationTriggerKey = table.Column<string>(type: "character varying(180)", maxLength: 180, nullable: false),
                    NextPlannedFireAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastFiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    StructureAuthorityJson = table.Column<string>(type: "TEXT", nullable: true),
                    DefinitionRevision = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "'00000000-0000-0000-0000-000000000000'::uuid")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulerPlanner_Plans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Storage_Catalog",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProviderKind = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    IsSystemDefault = table.Column<bool>(type: "boolean", nullable: false),
                    IsReadOnly = table.Column<bool>(type: "boolean", nullable: false),
                    DisplayOrder = table.Column<int>(type: "integer", nullable: false),
                    ConnectionMode = table.Column<int>(type: "integer", nullable: false),
                    EndpointOrRoot = table.Column<string>(type: "character varying(1200)", maxLength: 1200, nullable: false),
                    ConfigJson = table.Column<string>(type: "TEXT", nullable: false),
                    CapabilityMask = table.Column<int>(type: "integer", nullable: false),
                    HealthStatus = table.Column<int>(type: "integer", nullable: false),
                    LastTestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastHealthMessage = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CredentialSecretId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RootBindingFormatVersion = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    RootHostBindingId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, defaultValueSql: "''::character varying"),
                    RootLastValidatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RootPathState = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    RootPathSyntax = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    RootPlatformFamily = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Storage_Catalog", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Storage_PlacementIntents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    StorageId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    RequestFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PlanJson = table.Column<string>(type: "TEXT", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    DeletionRequested = table.Column<bool>(type: "boolean", nullable: false),
                    WriteAcknowledged = table.Column<bool>(type: "boolean", nullable: false),
                    ExternalDispatchConfirmedStopped = table.Column<bool>(type: "boolean", nullable: false),
                    ReceiptJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Storage_PlacementIntents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Storage_RoutingRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    ScopeKind = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    UsagePurpose = table.Column<int>(type: "integer", nullable: false),
                    ContentKind = table.Column<int>(type: "integer", nullable: false),
                    MimePattern = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MinimumContentLength = table.Column<long>(type: "bigint", nullable: true),
                    MaximumContentLength = table.Column<long>(type: "bigint", nullable: true),
                    EditIntent = table.Column<bool>(type: "boolean", nullable: false),
                    PreviewRequired = table.Column<bool>(type: "boolean", nullable: false),
                    PublishIntent = table.Column<bool>(type: "boolean", nullable: false),
                    RequiredCapabilities = table.Column<int>(type: "integer", nullable: false),
                    PreferredStorageId = table.Column<Guid>(type: "uuid", nullable: false),
                    AlternativeStorageIdsJson = table.Column<string>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Storage_RoutingRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TestLab_TestCases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TestPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StoryOrFeature = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestLab_TestCases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TestLab_TestEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TestPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    EvidenceLabel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ArtifactPath = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    EvidenceKind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestLab_TestEvidence", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TestLab_TestPlans",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    ResponsiblePartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Phase = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CoverageGoal = table.Column<string>(type: "TEXT", nullable: false),
                    PlaywrightSpecPath = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefinitionRevision = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "'00000000-0000-0000-0000-000000000000'::uuid")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestLab_TestPlans", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TestLab_TestRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TestPlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExecutedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Runner = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Result = table.Column<int>(type: "integer", nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TestLab_TestRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProcessAssetContributions",
                columns: table => new
                {
                    IntentId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceExecutionRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    NativeObjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    StorageIntentId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanJson = table.Column<string>(type: "TEXT", nullable: false),
                    PlanFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    MaterializedRequestJson = table.Column<string>(type: "TEXT", nullable: false),
                    MaterializedFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NodeJson = table.Column<string>(type: "TEXT", nullable: false),
                    ReceiptJson = table.Column<string>(type: "TEXT", nullable: false),
                    PreparedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ImportedHistory = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProcessAssetContributions", x => x.IntentId);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectCrossModuleMutations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScopeNodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    MutationKind = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ApprovalState = table.Column<int>(type: "integer", nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletionId = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletionNamespaceId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectCrossModuleMutations", x => x.Id);
                    table.CheckConstraint("CK_Workbench_ProjectMutation_CompletionBinding", "(\"CompletionNamespaceId\" IS NULL AND \"CompletionId\" IS NULL) OR (\"CompletionNamespaceId\" IS NOT NULL AND \"CompletionId\" IS NOT NULL AND \"CompletionNamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"CompletionId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"MutationKind\" = 4)");
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectObjectLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceNodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    TargetNodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    LinkKind = table.Column<int>(type: "integer", nullable: false),
                    IsSystemManaged = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectObjectLinks", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectObjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ObjectType = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Subtitle = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Status = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    ObjectSubtype = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ProgressMode = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    ProgressPercent = table.Column<int>(type: "integer", nullable: false),
                    MarkersJson = table.Column<string>(type: "TEXT", nullable: false),
                    Priority = table.Column<int>(type: "integer", nullable: false),
                    MetadataJson = table.Column<string>(type: "TEXT", nullable: false),
                    ParentNodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    PositionX = table.Column<double>(type: "double precision", nullable: false),
                    PositionY = table.Column<double>(type: "double precision", nullable: false),
                    StartUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DurationSeconds = table.Column<int>(type: "integer", nullable: true),
                    IsSystemManaged = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectObjects", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectProjectionLayouts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    PositionX = table.Column<double>(type: "double precision", nullable: false),
                    PositionY = table.Column<double>(type: "double precision", nullable: false),
                    IsHidden = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectProjectionLayouts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectStructureLeases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScopeKind = table.Column<int>(type: "integer", nullable: false),
                    ScopeKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    LeaseToken = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    AgentId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    AgentName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MachineName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RepositoryRoot = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    BranchName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Reason = table.Column<string>(type: "TEXT", nullable: false),
                    AcquiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RenewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ReleasedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectStructureLeases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectStructureOperationAnalytics",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OperationName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: true),
                    ScopeKind = table.Column<int>(type: "integer", nullable: true),
                    ScopeKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    AgentId = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    AgentName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    MachineName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RepositoryRoot = table.Column<string>(type: "character varying(600)", maxLength: 600, nullable: false),
                    BranchName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    DurationMs = table.Column<long>(type: "bigint", nullable: false),
                    WarningCount = table.Column<int>(type: "integer", nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: true),
                    RequestSummaryJson = table.Column<string>(type: "TEXT", nullable: false),
                    ResponseSummaryJson = table.Column<string>(type: "TEXT", nullable: false),
                    WarningsJson = table.Column<string>(type: "TEXT", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectStructureOperationAnalytics", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_TaskPlanReceipts",
                columns: table => new
                {
                    NamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Epoch = table.Column<long>(type: "bigint", nullable: false),
                    CallerKind = table.Column<int>(type: "integer", nullable: false),
                    CallerKey = table.Column<byte[]>(type: "bytea", nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    SchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    NormalizationVersion = table.Column<int>(type: "integer", nullable: false),
                    ResultVersion = table.Column<int>(type: "integer", nullable: false),
                    SemanticDigest = table.Column<byte[]>(type: "bytea", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    LifetimeId = table.Column<Guid>(type: "uuid", nullable: false),
                    OriginalDefinitionRevision = table.Column<Guid>(type: "uuid", nullable: false),
                    DecisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecisionGeneration = table.Column<long>(type: "bigint", nullable: false),
                    SourceKind = table.Column<int>(type: "integer", nullable: false),
                    SourceVersion = table.Column<int>(type: "integer", nullable: false),
                    SourceFingerprint = table.Column<byte[]>(type: "bytea", nullable: false),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    AcceptedPayload = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_TaskPlanReceipts", x => new { x.NamespaceId, x.Epoch, x.CallerKind, x.CallerKey, x.OperationId });
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Address", "\"NamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"OperationId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"Epoch\" > 0");
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Caller", "\"CallerKind\" IN (1, 2) AND octet_length(\"CallerKey\") = 32");
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Decision", "\"DecisionId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"DecisionGeneration\" > 0");
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Digest", "octet_length(\"SemanticDigest\") = 32 AND octet_length(\"SourceFingerprint\") = 32");
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Interpretation", "\"SchemaVersion\" > 0 AND \"NormalizationVersion\" > 0 AND \"ResultVersion\" > 0 AND \"SourceVersion\" > 0 AND \"SourceKind\" = \"CallerKind\" AND (\"CallerKind\" = 1 OR (\"SchemaVersion\" = 2 AND \"NormalizationVersion\" = 1 AND \"ResultVersion\" = 2 AND \"SourceVersion\" = 2))");
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Payload", "octet_length(\"AcceptedPayload\") BETWEEN 1 AND 2097152");
                    table.CheckConstraint("CK_Workbench_TaskPlanReceipt_Target", "\"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"LifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"OriginalDefinitionRevision\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ViewStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    SurfaceKind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    StateJson = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ViewStates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_WorkAssignmentHistory",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    ImportedHistory = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_WorkAssignmentHistory", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_WorkflowAdmissions",
                columns: table => new
                {
                    IntentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeId = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    NativeNodeId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    AdmissionJson = table.Column<string>(type: "TEXT", nullable: false),
                    Delivery = table.Column<int>(type: "integer", nullable: false),
                    StatusJson = table.Column<string>(type: "TEXT", nullable: false),
                    DeliveryFinished = table.Column<bool>(type: "boolean", nullable: false),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ObservedRunUpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ImportedHistory = table.Column<string>(type: "TEXT", nullable: true),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_WorkflowAdmissions", x => x.IntentId);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_WorkflowContributionReceipts",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    OccurrencePath = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Slot = table.Column<int>(type: "integer", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    NativeObjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanJson = table.Column<string>(type: "TEXT", nullable: false),
                    RequestJson = table.Column<string>(type: "TEXT", nullable: false),
                    StoragePlacementIntentId = table.Column<Guid>(type: "uuid", nullable: true),
                    PreparedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NodeJson = table.Column<string>(type: "TEXT", nullable: false),
                    ReceiptJson = table.Column<string>(type: "TEXT", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    ImportedHistory = table.Column<string>(type: "TEXT", nullable: true),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_WorkflowContributionReceipts", x => new { x.RunId, x.OccurrencePath, x.Slot });
                });

            migrationBuilder.CreateTable(
                name: "Workspace_ConnectorCommands",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectorPluginKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CommandKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    PayloadJson = table.Column<string>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    ApprovalState = table.Column<int>(type: "integer", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    LastAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    NextAttemptAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", nullable: false),
                    ResultJson = table.Column<string>(type: "TEXT", nullable: false),
                    LeaseToken = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RequestedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_ConnectorCommands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_ProviderProfiles",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProviderKind = table.Column<int>(type: "integer", nullable: true),
                    ConnectorPluginKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ConfigSchemaVersion = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    BaseUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    ApiKeySecretId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultModel = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TimeoutSeconds = table.Column<int>(type: "integer", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsStreaming = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsToolCalling = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsStructuredOutput = table.Column<bool>(type: "boolean", nullable: false),
                    SupportsVision = table.Column<bool>(type: "boolean", nullable: false),
                    LastHealthCheckAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastHealthStatus = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    ExtraSettingsJson = table.Column<string>(type: "TEXT", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_ProviderProfiles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_RemoteTemplatePublications",
                columns: table => new
                {
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedUtcTicks = table.Column<long>(type: "bigint", nullable: false),
                    ApiAvailable = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                    SharedTemplate = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_RemoteTemplatePublications", x => new { x.Kind, x.DefinitionId, x.CreatedUtcTicks });
                });

            migrationBuilder.CreateTable(
                name: "Workspace_Settings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    DefaultProviderProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    DefaultPromptOutputFormat = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false),
                    CurrencyCode = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false, defaultValue: "USD"),
                    CurrencyCultureName = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: false, defaultValue: "en-US"),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                    IsCurrent = table.Column<bool>(type: "boolean", nullable: false),
                    DecisionDataPolicyJson = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_Settings", x => x.Id);
                    table.CheckConstraint("CK_Workspace_Settings_DecisionDataPolicyJson", "\"DecisionDataPolicyJson\" IS NULL OR octet_length(\"DecisionDataPolicyJson\") BETWEEN 1 AND 1024");
                });

            migrationBuilder.CreateTable(
                name: "Workspace_SharedProviderServiceIdentity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PublicId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_SharedProviderServiceIdentity", x => x.Id);
                    table.CheckConstraint("CK_Workspace_SharedProviderServiceIdentity_Singleton", "\"Id\" = '7d5f45ad-9b13-4f1a-9284-260e2e07c92c'");
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowDefinitionHeads",
                columns: table => new
                {
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExternalNamespace = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ExternalKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowDefinitionHeads", x => x.WorkflowId);
                    table.ForeignKey(
                        name: "FK_AgentFramework_WorkflowDefinitionHeads_AgentFramework_Workf~",
                        column: x => x.VersionId,
                        principalTable: "AgentFramework_WorkflowDefinitions",
                        principalColumn: "VersionId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowExternalRequestBoundaries",
                columns: table => new
                {
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestVersion = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    ResponseContractJson = table.Column<string>(type: "TEXT", nullable: false),
                    ContinuationJson = table.Column<string>(type: "TEXT", nullable: false),
                    RequestPayloadHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AuthorizationPolicyJson = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowExternalRequestBoundaries", x => x.RequestId);
                    table.ForeignKey(
                        name: "FK_AF_WfRequestBoundaries_Requests",
                        column: x => x.RequestId,
                        principalTable: "AgentFramework_WorkflowExternalRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowBackendCheckpointSessions",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkflowVersionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Backend = table.Column<int>(type: "integer", nullable: false),
                    Format = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    FormatVersion = table.Column<int>(type: "integer", nullable: false),
                    CompilerContractVersion = table.Column<int>(type: "integer", nullable: false),
                    TopologyFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    NextCommitOrdinal = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowBackendCheckpointSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AF_WfCheckpointSessions_Runs",
                        column: x => x.RunId,
                        principalTable: "AgentFramework_WorkflowRuns",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowExternalResponseOperations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpectedRequestVersion = table.Column<long>(type: "bigint", nullable: false),
                    IdempotencyKeyHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResponsePayloadHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ActorScopeFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProtectedResponsePayload = table.Column<string>(type: "TEXT", nullable: false),
                    ActorKind = table.Column<int>(type: "integer", nullable: false),
                    ActorSubjectId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    Attempt = table.Column<int>(type: "integer", nullable: false),
                    OperationVersion = table.Column<long>(type: "bigint", nullable: false),
                    AcceptedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    LeaseOwnerId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    LeaseEpoch = table.Column<long>(type: "bigint", nullable: false),
                    LeaseAcquiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    OutcomeCode = table.Column<int>(type: "integer", nullable: false),
                    SafeMessage = table.Column<string>(type: "TEXT", nullable: false),
                    FinalResultJson = table.Column<string>(type: "TEXT", nullable: true),
                    ReplayCount = table.Column<int>(type: "integer", nullable: false),
                    LastReplayedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowExternalResponseOperations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AF_WfResponseOperations_Requests",
                        column: x => x.RequestId,
                        principalTable: "AgentFramework_WorkflowExternalRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AF_WfResponseOperations_Runs",
                        column: x => x.RunId,
                        principalTable: "AgentFramework_WorkflowRuns",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_PartyOrganizationAffiliations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PersonPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    OrganizationPartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    AffiliationKind = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    JobTitle = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    EmployeeCode = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    OrganizationUnitPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    ManagerPartyId = table.Column<Guid>(type: "uuid", nullable: true),
                    ValidFromUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ValidToUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    LastChangedBy = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_PartyOrganizationAffiliations", x => x.Id);
                    table.CheckConstraint("CK_CrmHr_PartyOrganizationAffiliations_PersonManager", "\"ManagerPartyId\" IS NULL OR \"PersonPartyId\" <> \"ManagerPartyId\"");
                    table.CheckConstraint("CK_CrmHr_PartyOrganizationAffiliations_PersonOrganization", "\"PersonPartyId\" <> \"OrganizationPartyId\"");
                    table.CheckConstraint("CK_CrmHr_PartyOrganizationAffiliations_PersonUnit", "\"OrganizationUnitPartyId\" IS NULL OR \"PersonPartyId\" <> \"OrganizationUnitPartyId\"");
                    table.CheckConstraint("CK_CrmHr_PartyOrganizationAffiliations_ValidDates", "\"ValidToUtc\" IS NULL OR \"ValidFromUtc\" IS NULL OR \"ValidToUtc\" >= \"ValidFromUtc\"");
                    table.ForeignKey(
                        name: "FK_CrmHr_PartyOrganizationAffiliations_CrmHr_Parties_ManagerPa~",
                        column: x => x.ManagerPartyId,
                        principalTable: "CrmHr_Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmHr_PartyOrganizationAffiliations_CrmHr_Parties_Organizat~",
                        column: x => x.OrganizationPartyId,
                        principalTable: "CrmHr_Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmHr_PartyOrganizationAffiliations_CrmHr_Parties_Organiza~1",
                        column: x => x.OrganizationUnitPartyId,
                        principalTable: "CrmHr_Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_CrmHr_PartyOrganizationAffiliations_CrmHr_Parties_PersonPar~",
                        column: x => x.PersonPartyId,
                        principalTable: "CrmHr_Parties",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_DefinitionRevisions",
                columns: table => new
                {
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<int>(type: "integer", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Summary = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    AvatarImageUrl = table.Column<string>(type: "text", nullable: false),
                    SystemPrompt = table.Column<string>(type: "character varying(400000)", maxLength: 400000, nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKind = table.Column<int>(type: "integer", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Temperature = table.Column<double>(type: "double precision", nullable: true),
                    ThinkingEffort = table.Column<int>(type: "integer", nullable: true),
                    ModelParameterConfigurationJson = table.Column<string>(type: "text", nullable: false),
                    TimeoutTicks = table.Column<long>(type: "bigint", nullable: true),
                    HasResponseFormat = table.Column<bool>(type: "boolean", nullable: false),
                    ResponseRequireJson = table.Column<bool>(type: "boolean", nullable: false),
                    ResponseSchemaJson = table.Column<string>(type: "text", nullable: false),
                    ResponseSchemaName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ResponseSchemaDescription = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    SettingsFingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_DefinitionRevisions", x => new { x.DefinitionId, x.Revision });
                    table.ForeignKey(
                        name: "FK_LlmChats_DefinitionRevisions_LlmChats_Definitions_Definitio~",
                        column: x => x.DefinitionId,
                        principalTable: "LlmChats_Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_DefinitionTags",
                columns: table => new
                {
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Tag = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_DefinitionTags", x => new { x.DefinitionId, x.Tag });
                    table.ForeignKey(
                        name: "FK_LlmChats_DefinitionTags_LlmChats_Definitions_DefinitionId",
                        column: x => x.DefinitionId,
                        principalTable: "LlmChats_Definitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_Messages",
                columns: table => new
                {
                    EntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    TurnId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(400000)", maxLength: 400000, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: true),
                    CachedInputTokens = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_Messages", x => x.EntryId);
                    table.ForeignKey(
                        name: "FK_LlmChats_Messages_LlmChats_Transcripts_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "LlmChats_Transcripts",
                        principalColumn: "ConversationId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_accepted_assignment_sources",
                columns: table => new
                {
                    AdmissionId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    InputFingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: true),
                    InputJson = table.Column<string>(type: "text", nullable: true),
                    InputVersion = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_accepted_assignment_sources", x => new { x.AdmissionId, x.StepInstanceId });
                    table.CheckConstraint("CK_process_accepted_assignment_source", "\"StepInstanceId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND octet_length(\"PayloadJson\") BETWEEN 2 AND 1048576\nAND \"Fingerprint\" ~ '^sha256:[0-9a-f]{64}$'");
                    table.CheckConstraint("CK_process_accepted_execution_input", "(\"InputVersion\" = 0 AND \"InputJson\" IS NULL AND \"InputFingerprint\" IS NULL)\nOR (\"InputVersion\" IN (1, 2) AND \"InputJson\" IS NOT NULL\n    AND octet_length(\"InputJson\") BETWEEN 2 AND 4194304\n    AND \"InputFingerprint\" IS NOT NULL AND \"InputFingerprint\" ~ '^sha256:[0-9a-f]{64}$')");
                    table.ForeignKey(
                        name: "FK_process_accepted_assignment_sources_process_prepared_launch~",
                        column: x => x.AdmissionId,
                        principalTable: "process_prepared_launches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_cancellation_recovery",
                columns: table => new
                {
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Origin = table.Column<int>(type: "integer", nullable: false),
                    BarrierCommandId = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    DueAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseGeneration = table.Column<long>(type: "bigint", nullable: false),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProgressRevision = table.Column<long>(type: "bigint", nullable: false),
                    Cycle = table.Column<int>(type: "integer", nullable: false),
                    PositionJson = table.Column<string>(type: "text", nullable: false),
                    IntentJson = table.Column<string>(type: "text", nullable: true),
                    Pending = table.Column<int>(type: "integer", nullable: false),
                    Completed = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_cancellation_recovery", x => x.RootRunId);
                    table.CheckConstraint("CK_process_cancellation_recovery_identity", "\"RootRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND ((\"Origin\" = 0 AND \"BarrierCommandId\" IS NOT NULL AND \"BarrierCommandId\" <> '00000000-0000-0000-0000-000000000000'::uuid)\n    OR (\"Origin\" = 1 AND \"BarrierCommandId\" IS NULL))");
                    table.CheckConstraint("CK_process_cancellation_recovery_lease", "\"LeaseGeneration\" >= 0 AND \"ProgressRevision\" >= 0 AND \"Cycle\" >= 0\nAND ((\"LeaseToken\" IS NULL AND \"LeaseExpiresAtUtc\" IS NULL)\n    OR (\"LeaseToken\" IS NOT NULL AND \"LeaseToken\" <> '00000000-0000-0000-0000-000000000000'::uuid\n        AND \"LeaseGeneration\" > 0 AND \"LeaseExpiresAtUtc\" IS NOT NULL AND \"DueAtUtc\" = \"LeaseExpiresAtUtc\" AND NOT \"Completed\"))");
                    table.CheckConstraint("CK_process_cancellation_recovery_payload", "octet_length(\"PositionJson\") BETWEEN 2 AND 1024\nAND (\"IntentJson\" IS NULL OR octet_length(\"IntentJson\") BETWEEN 2 AND 8192)\nAND \"Pending\" BETWEEN 0 AND 12\nAND (NOT \"Completed\" OR (\"IntentJson\" IS NULL AND \"Pending\" = 0))");
                    table.ForeignKey(
                        name: "FK_process_cancellation_recovery_process_runtime_states_RootRu~",
                        column: x => x.RootRunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_refresh_delivery",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    AdmissionCommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProtocolVersion = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    DueAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false, defaultValueSql: "clock_timestamp()"),
                    LeaseToken = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseGeneration = table.Column<long>(type: "bigint", nullable: false),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProgressRevision = table.Column<long>(type: "bigint", nullable: false),
                    WakeRevision = table.Column<long>(type: "bigint", nullable: false),
                    Disposition = table.Column<int>(type: "integer", nullable: false),
                    Reason = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_refresh_delivery", x => new { x.RunId, x.AdmissionCommandId });
                    table.CheckConstraint("CK_process_refresh_delivery_identity", "\"ProtocolVersion\" = 1 AND \"RunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"RootRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"AdmissionCommandId\" <> '00000000-0000-0000-0000-000000000000'::uuid");
                    table.CheckConstraint("CK_process_refresh_delivery_lease", "\"LeaseGeneration\" >= 0 AND \"ProgressRevision\" >= 0 AND \"WakeRevision\" >= 0\nAND ((\"LeaseToken\" IS NULL AND \"LeaseExpiresAtUtc\" IS NULL)\n    OR (\"LeaseToken\" IS NOT NULL AND \"LeaseToken\" <> '00000000-0000-0000-0000-000000000000'::uuid\n        AND \"LeaseGeneration\" > 0 AND \"LeaseExpiresAtUtc\" IS NOT NULL\n        AND \"DueAtUtc\" = \"LeaseExpiresAtUtc\" AND \"Disposition\" = 0))");
                    table.CheckConstraint("CK_process_refresh_delivery_outcome", "(\"Disposition\" = 0 AND \"Reason\" BETWEEN 0 AND 4)\nOR (\"Disposition\" = 1 AND \"Reason\" = 5)\nOR (\"Disposition\" = 2 AND \"Reason\" BETWEEN 6 AND 9)\nOR (\"Disposition\" = 3 AND \"Reason\" BETWEEN 10 AND 12)");
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_delivery_process_runtime_idempoten~",
                        columns: x => new { x.RunId, x.AdmissionCommandId },
                        principalTable: "process_runtime_idempotency_keys",
                        principalColumns: new[] { "RunId", "CommandId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_delivery_process_runtime_states_Ro~",
                        column: x => x.RootRunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_dispatch_claims",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ClaimToken = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RenewedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResultIdempotencyKey = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_dispatch_claims", x => new { x.RunId, x.ClaimToken });
                    table.ForeignKey(
                        name: "FK_process_dispatch_claims_process_runtime_states_RunId",
                        column: x => x.RunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_available_artifact_slots",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    SlotId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_available_artifact_slots", x => new { x.RunId, x.SlotId });
                    table.ForeignKey(
                        name: "FK_process_runtime_available_artifact_slots_process_runtime_st~",
                        column: x => x.RunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_input_artifacts",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConsumerStepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequiredSlotId = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectionHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Availability = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ProducerStepInstanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ArtifactId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContentHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_input_artifacts", x => new { x.RunId, x.ConsumerStepInstanceId, x.RequiredSlotId, x.ConnectionHash });
                    table.ForeignKey(
                        name: "FK_process_runtime_input_artifacts_process_runtime_states_RunId",
                        column: x => x.RunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_runtime_steps",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepDefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    IsExecutable = table.Column<bool>(type: "boolean", nullable: false),
                    AttemptNumber = table.Column<int>(type: "integer", nullable: false),
                    DependencyStepIds = table.Column<string>(type: "text", nullable: false),
                    RequiredArtifactSlotIds = table.Column<string>(type: "text", nullable: false),
                    ProducedArtifactSlotIds = table.Column<string>(type: "text", nullable: false),
                    RequiredRuntimeToolNamesJson = table.Column<string>(type: "text", nullable: false),
                    ArtifactDescriptorsJson = table.Column<string>(type: "text", nullable: false),
                    SubprocessArtifactMappingsJson = table.Column<string>(type: "text", nullable: false),
                    ActiveClaimToken = table.Column<Guid>(type: "uuid", nullable: true),
                    CompletedResultKey = table.Column<Guid>(type: "uuid", nullable: true),
                    RequiredHostCapabilitiesJson = table.Column<string>(type: "text", nullable: false, defaultValue: "[]")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_runtime_steps", x => new { x.RunId, x.StepInstanceId });
                    table.ForeignKey(
                        name: "FK_process_runtime_steps_process_runtime_states_RunId",
                        column: x => x.RunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_strategy_result_receipts",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    StrategyId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    IdempotencyKey = table.Column<Guid>(type: "uuid", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    AppliedStepStatus = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ResultHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    UserSafeSummary = table.Column<string>(type: "text", nullable: true),
                    AppliedSequence = table.Column<long>(type: "bigint", nullable: false),
                    DiagnosticsJson = table.Column<string>(type: "text", nullable: false),
                    ProducedArtifactsJson = table.Column<string>(type: "text", nullable: false),
                    RecoveryDecisionJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_strategy_result_receipts", x => new { x.RunId, x.StepInstanceId, x.StrategyId, x.IdempotencyKey });
                    table.ForeignKey(
                        name: "FK_process_strategy_result_receipts_process_runtime_states_Run~",
                        column: x => x.RunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_budgets",
                columns: table => new
                {
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    MaximumWorkTicks = table.Column<long>(type: "bigint", nullable: false),
                    MaximumReplans = table.Column<int>(type: "integer", nullable: false),
                    MaximumBasisAgeTicks = table.Column<long>(type: "bigint", nullable: false),
                    ConsumedWorkTicks = table.Column<long>(type: "bigint", nullable: false),
                    ReservedWorkTicks = table.Column<long>(type: "bigint", nullable: false),
                    ConsumedReplans = table.Column<long>(type: "bigint", nullable: false),
                    ReservedReplans = table.Column<long>(type: "bigint", nullable: false),
                    AllocationCount = table.Column<int>(type: "integer", nullable: false),
                    OverrunDetected = table.Column<bool>(type: "boolean", nullable: false),
                    AdmissionCommandId = table.Column<Guid>(type: "uuid", nullable: true),
                    ParentBudgetId = table.Column<Guid>(type: "uuid", nullable: true),
                    RunAdmissionJson = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_budgets", x => x.BudgetId);
                    table.CheckConstraint("CK_process_decision_budgets_balance", "\"MaximumWorkTicks\" > 0 AND \"MaximumReplans\" >= 0 AND \"MaximumBasisAgeTicks\" > 0\nAND \"ConsumedWorkTicks\" >= 0 AND \"ReservedWorkTicks\" >= 0 AND \"ConsumedReplans\" >= 0 AND \"ReservedReplans\" >= 0\nAND \"AllocationCount\" BETWEEN 0 AND 256 AND \"Revision\" >= \"AllocationCount\" + 1\nAND (\"AllocationCount\" > 0 OR (\"ConsumedWorkTicks\" = 0 AND \"ReservedWorkTicks\" = 0 AND \"ConsumedReplans\" = 0 AND \"ReservedReplans\" = 0 AND NOT \"OverrunDetected\"))\nAND (\"OverrunDetected\" OR (\"ReservedWorkTicks\" <= \"MaximumWorkTicks\" AND \"ConsumedWorkTicks\" <= \"MaximumWorkTicks\" - \"ReservedWorkTicks\"\nAND \"ReservedReplans\" <= \"MaximumReplans\" AND \"ConsumedReplans\" <= \"MaximumReplans\" - \"ReservedReplans\"))");
                    table.CheckConstraint("CK_process_decision_budgets_owner", "\"BudgetId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"RootRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"RunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND ((\"StepInstanceId\" IS NULL AND \"RunId\" = \"RootRunId\" AND \"ParentBudgetId\" IS NULL\n    AND \"AdmissionCommandId\" IS NOT NULL AND \"RunAdmissionJson\" IS NOT NULL\n    AND octet_length(\"RunAdmissionJson\") BETWEEN 1 AND 32768)\nOR (\"StepInstanceId\" IS NOT NULL AND \"StepInstanceId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"AdmissionCommandId\" IS NULL AND \"RunAdmissionJson\" IS NULL\n    AND (\"ParentBudgetId\" IS NULL OR \"ParentBudgetId\" <> \"BudgetId\")))");
                    table.ForeignKey(
                        name: "FK_process_decision_budgets_admission",
                        columns: x => new { x.RunId, x.AdmissionCommandId },
                        principalTable: "process_runtime_idempotency_keys",
                        principalColumns: new[] { "RunId", "CommandId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_budgets_parent",
                        column: x => x.ParentBudgetId,
                        principalTable: "process_decision_budgets",
                        principalColumn: "BudgetId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_budgets_process_runtime_states_RunId",
                        column: x => x.RunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_budgets_process_runtime_step_assignments_R~",
                        columns: x => new { x.RunId, x.StepInstanceId },
                        principalTable: "process_runtime_step_assignments",
                        principalColumns: new[] { "RunId", "StepInstanceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_material_scopes",
                columns: table => new
                {
                    ScopeId = table.Column<Guid>(type: "uuid", nullable: false),
                    DatabaseProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceNamespaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContractId = table.Column<Guid>(type: "uuid", nullable: false),
                    ContractVersion = table.Column<int>(type: "integer", nullable: false),
                    Executor = table.Column<int>(type: "integer", nullable: true),
                    MaterialProtocol = table.Column<int>(type: "integer", nullable: false, defaultValue: 1)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_material_scopes", x => x.ScopeId);
                    table.CheckConstraint("CK_process_decision_material_scopes_identity", "\"ScopeId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"DatabaseProfileId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"WorkspaceNamespaceId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"RootRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"OwnerRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND (\"StepInstanceId\" IS NULL OR \"StepInstanceId\" <> '00000000-0000-0000-0000-000000000000'::uuid)\nAND \"ContractId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"ContractVersion\" > 0\nAND ((\"MaterialProtocol\" = 1 AND \"Executor\" IS NOT NULL AND \"Executor\" BETWEEN 0 AND 1)\n    OR (\"MaterialProtocol\" = 2 AND \"Executor\" IS NULL))");
                    table.ForeignKey(
                        name: "FK_process_decision_material_scopes_process_runtime_states_Own~",
                        column: x => x.OwnerRunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_material_scopes_process_runtime_step_assig~",
                        columns: x => new { x.OwnerRunId, x.StepInstanceId },
                        principalTable: "process_runtime_step_assignments",
                        principalColumns: new[] { "RunId", "StepInstanceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_AccountConnectionProjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    AccountConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_AccountConnectionProjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CrmHr_AccountConnectionProjects_CrmHr_AccountStakeholders_A~",
                        column: x => x.AccountConnectionId,
                        principalTable: "CrmHr_AccountStakeholders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CrmHr_AccountConnectionProjects_Projects_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects_Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptCompatibilityWarningPreferences",
                columns: table => new
                {
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    Consumer = table.Column<int>(type: "integer", nullable: false),
                    IssueCode = table.Column<int>(type: "integer", nullable: false),
                    IsSuppressed = table.Column<bool>(type: "boolean", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptCompatibilityWarningPreferences", x => new { x.PromptArtifactId, x.Consumer, x.IssueCode });
                    table.ForeignKey(
                        name: "FK_Prompts_PromptCompatibilityWarningPreferences_Prompts_Promp~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptSupportedConsumers",
                columns: table => new
                {
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    Consumer = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptSupportedConsumers", x => new { x.PromptArtifactId, x.Consumer });
                    table.ForeignKey(
                        name: "FK_Prompts_PromptSupportedConsumers_Prompts_PromptArtifacts_Pr~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptSupportedProviderModels",
                columns: table => new
                {
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKey = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ModelKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Provider = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    IsPreferred = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptSupportedProviderModels", x => new { x.PromptArtifactId, x.ProviderKey, x.ModelKey });
                    table.ForeignKey(
                        name: "FK_Prompts_PromptSupportedProviderModels_Prompts_PromptArtifac~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptTemplateTokens",
                columns: table => new
                {
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    NameKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptTemplateTokens", x => new { x.PromptArtifactId, x.NameKey });
                    table.ForeignKey(
                        name: "FK_Prompts_PromptTemplateTokens_Prompts_PromptArtifacts_Prompt~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptUsageRecords",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromptVersionNumber = table.Column<int>(type: "integer", nullable: true),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: true),
                    Phase = table.Column<string>(type: "text", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    RepositoryName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BranchName = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    CommitSha = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    CommitUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    UsageNote = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptUsageRecords", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Prompts_PromptUsageRecords_Prompts_PromptArtifacts_PromptAr~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptVersions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    VersionNumber = table.Column<int>(type: "integer", nullable: false),
                    Content = table.Column<string>(type: "TEXT", nullable: false),
                    CreationReason = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OutputFormat = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    SourceBlueprintId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    TitleSnapshot = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SummarySnapshot = table.Column<string>(type: "TEXT", nullable: false),
                    KindSnapshot = table.Column<int>(type: "integer", nullable: false),
                    RecommendedTemperatureSnapshot = table.Column<double>(type: "double precision", nullable: true),
                    RecommendedMaxOutputTokensSnapshot = table.Column<int>(type: "integer", nullable: true),
                    RecommendedTopPSnapshot = table.Column<double>(type: "double precision", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptVersions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Prompts_PromptVersions_Prompts_PromptArtifacts_PromptArtifa~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Prompts_PromptArtifactTags",
                columns: table => new
                {
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: false),
                    PromptTagId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Prompts_PromptArtifactTags", x => new { x.PromptArtifactId, x.PromptTagId });
                    table.ForeignKey(
                        name: "FK_Prompts_PromptArtifactTags_Prompts_PromptArtifacts_PromptAr~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Prompts_PromptArtifactTags_Prompts_PromptTags_PromptTagId",
                        column: x => x.PromptTagId,
                        principalTable: "Prompts_PromptTags",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_HostLeases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_HostLeases", x => x.Id);
                    table.UniqueConstraint("AK_ProviderHistory_HostLeases_Id_PartitionId", x => new { x.Id, x.PartitionId });
                    table.ForeignKey(
                        name: "FK_ProviderHistory_HostLeases_ProviderHistory_Partitions_Parti~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Checkpoints",
                columns: table => new
                {
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceKind = table.Column<int>(type: "integer", nullable: false),
                    Coverage = table.Column<int>(type: "integer", nullable: false),
                    Cursor = table.Column<string>(type: "character varying(4096)", maxLength: 4096, nullable: true),
                    IndexedThroughUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    LeaseOwner = table.Column<Guid>(type: "uuid", nullable: true),
                    LeaseUntilUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Checkpoints", x => new { x.PartitionId, x.SourceKind });
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Checkpoints_ProviderHistory_Partitions_Part~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Mutation = table.Column<string>(type: "jsonb", nullable: false),
                    Attempts = table.Column<int>(type: "integer", nullable: false),
                    RetryAfterUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FailureCode = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Outbox", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Outbox_ProviderHistory_Partitions_Partition~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Policies",
                columns: table => new
                {
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    CaptureMode = table.Column<int>(type: "integer", nullable: false),
                    MetadataRetentionDays = table.Column<int>(type: "integer", nullable: false),
                    DetailRetentionDays = table.Column<int>(type: "integer", nullable: false),
                    MaximumTextBytes = table.Column<int>(type: "integer", nullable: false),
                    DetailQuotaBytes = table.Column<long>(type: "bigint", nullable: false),
                    BatchSize = table.Column<int>(type: "integer", nullable: false),
                    UsedDetailBytes = table.Column<long>(type: "bigint", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Policies", x => x.PartitionId);
                    table.CheckConstraint("CK_ProviderHistory_Quota", "\"UsedDetailBytes\" >= 0 AND \"DetailQuotaBytes\" > 0 AND \"MetadataRetentionDays\" BETWEEN 1 AND 3650 AND \"DetailRetentionDays\" BETWEEN 1 AND \"MetadataRetentionDays\" AND \"MaximumTextBytes\" BETWEEN 1 AND 131072 AND \"BatchSize\" BETWEEN 1 AND 1000");
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Policies_ProviderHistory_Partitions_Partiti~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_PolicyAudit",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ChangedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Policy = table.Column<string>(type: "jsonb", nullable: false),
                    AppliedShorterRetention = table.Column<bool>(type: "boolean", nullable: false),
                    Caller = table.Column<string>(type: "jsonb", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_PolicyAudit", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProviderHistory_PolicyAudit_ProviderHistory_Partitions_Part~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Sources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    OwnerId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    EvidenceId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    IsDeleted = table.Column<bool>(type: "boolean", nullable: false),
                    MutationHash = table.Column<string>(type: "text", nullable: true),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Sources", x => x.Id);
                    table.UniqueConstraint("AK_ProviderHistory_Sources_Id_PartitionId", x => new { x.Id, x.PartitionId });
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Sources_ProviderHistory_Partitions_Partitio~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_StorageIdentity",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_StorageIdentity", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProviderHistory_StorageIdentity_ProviderHistory_Partitions_~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_SharedProviderSources",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    BaseUri = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: false),
                    ApiTokenSecretId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    AllowInsecurePrivateNetwork = table.Column<bool>(type: "boolean", nullable: false),
                    Status = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RemoteInstanceId = table.Column<Guid>(type: "uuid", nullable: true),
                    LastCatalogETag = table.Column<string>(type: "character varying(73)", maxLength: 73, nullable: true),
                    LastSyncAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastStatusCode = table.Column<int>(type: "integer", nullable: true),
                    LastStatusMessage = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_SharedProviderSources", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workspace_SharedProviderSources_Security_SecretRecords_ApiT~",
                        column: x => x.ApiTokenSecretId,
                        principalTable: "Security_SecretRecords",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SchedulerPlanner_Runs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PlanId = table.Column<Guid>(type: "uuid", nullable: false),
                    DedupeKey = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    AutomationEnvelopeId = table.Column<Guid>(type: "uuid", nullable: false),
                    CorrelationId = table.Column<Guid>(type: "uuid", nullable: true),
                    FiredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    AttemptCount = table.Column<int>(type: "integer", nullable: false),
                    TargetRunId = table.Column<Guid>(type: "uuid", nullable: true),
                    TargetRunKind = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", nullable: false),
                    ErrorMessage = table.Column<string>(type: "TEXT", nullable: false),
                    Route = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    RetryCategory = table.Column<int>(type: "integer", nullable: false),
                    DispatchedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SchedulerPlanner_Runs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SchedulerPlanner_Runs_SchedulerPlanner_Plans_PlanId",
                        column: x => x.PlanId,
                        principalTable: "SchedulerPlanner_Plans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectNodeBindings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectObjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    Route = table.Column<string>(type: "TEXT", nullable: false),
                    ExternalArtifactKind = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    ExternalArtifactId = table.Column<Guid>(type: "uuid", nullable: true),
                    MediaRelativePath = table.Column<string>(type: "character varying(800)", maxLength: 800, nullable: false),
                    MediaContentType = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    MediaOriginalFileName = table.Column<string>(type: "character varying(260)", maxLength: 260, nullable: false),
                    StorageObjectReferenceJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectNodeBindings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workbench_ProjectNodeBindings_Workbench_ProjectObjects_Proj~",
                        column: x => x.ProjectObjectId,
                        principalTable: "Workbench_ProjectObjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectNodeLifecycleEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectObjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    TransitionMode = table.Column<int>(type: "integer", nullable: false),
                    SourceFamily = table.Column<int>(type: "integer", nullable: false),
                    TargetFamily = table.Column<int>(type: "integer", nullable: false),
                    SourceObjectType = table.Column<int>(type: "integer", nullable: false),
                    SourceObjectSubtype = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    TargetObjectType = table.Column<int>(type: "integer", nullable: false),
                    TargetObjectSubtype = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    SourceSnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    TargetSnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectNodeLifecycleEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workbench_ProjectNodeLifecycleEvents_Workbench_ProjectObjec~",
                        column: x => x.ProjectObjectId,
                        principalTable: "Workbench_ProjectObjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_ProjectNodeReferences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectObjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReferenceKind = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    ReferenceId = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    OrderIndex = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_ProjectNodeReferences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workbench_ProjectNodeReferences_Workbench_ProjectObjects_Pr~",
                        column: x => x.ProjectObjectId,
                        principalTable: "Workbench_ProjectObjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_ConnectorCommandAudits",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConnectorCommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    EventKind = table.Column<int>(type: "integer", nullable: false),
                    Actor = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    Message = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: false),
                    DetailsJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_ConnectorCommandAudits", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workspace_ConnectorCommandAudits_Workspace_ConnectorCommand~",
                        column: x => x.ConnectorCommandId,
                        principalTable: "Workspace_ConnectorCommands",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_ProviderSharePublications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    PublicId = table.Column<Guid>(type: "uuid", nullable: false),
                    IsPublished = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_ProviderSharePublications", x => x.Id);
                    table.UniqueConstraint("AK_Workspace_ProviderSharePublications_PublicId", x => x.PublicId);
                    table.UniqueConstraint("AK_Workspace_ProviderSharePublications_PublicId_ProviderProfil~", x => new { x.PublicId, x.ProviderProfileId });
                    table.CheckConstraint("CK_Workspace_ProviderSharePublications_PublicIdentity", "\"PublicId\" <> \"ProviderProfileId\"");
                    table.ForeignKey(
                        name: "FK_Workspace_ProviderSharePublications_Workspace_ProviderProfi~",
                        column: x => x.ProviderProfileId,
                        principalTable: "Workspace_ProviderProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowBackendCheckpointPayloads",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    SessionId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: false),
                    ParentCheckpointId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CommitOrdinal = table.Column<long>(type: "bigint", nullable: false),
                    ProtectedPayload = table.Column<string>(type: "TEXT", nullable: false),
                    PayloadHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    ExternalRequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    BackendRequestId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    BackendRequestPortId = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowBackendCheckpointPayloads", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WfBackendCheckpointPayloads_Parent",
                        column: x => x.ParentCheckpointId,
                        principalTable: "AgentFramework_WorkflowBackendCheckpointPayloads",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WfBackendCheckpointPayloads_Sessions",
                        column: x => x.SessionId,
                        principalTable: "AgentFramework_WorkflowBackendCheckpointSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CrmHr_ProjectPartyAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    AssignmentKind = table.Column<string>(type: "character varying(48)", maxLength: 48, nullable: false),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    PhaseName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    AllocationPercent = table.Column<decimal>(type: "numeric", nullable: true),
                    StartsAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndsAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    Source = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    PartyOrganizationAffiliationId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CrmHr_ProjectPartyAssignments", x => x.Id);
                    table.CheckConstraint("CK_CrmHr_ProjectPartyAssignments_ParticipationRole", "\"AssignmentKind\" <> 'WorkItemAssignee'");
                    table.CheckConstraint("CK_CrmHr_ProjectPartyAssignments_ProjectLifetime", "\"ProjectLifetimeId\" IS NULL OR (\n    \"ProjectLifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.ForeignKey(
                        name: "FK_CrmHr_ProjectPartyAssignments_CrmHr_PartyOrganizationAffili~",
                        column: x => x.PartyOrganizationAffiliationId,
                        principalTable: "CrmHr_PartyOrganizationAffiliations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Workbench_WorkAssignments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartyOrganizationAffiliationId = table.Column<Guid>(type: "uuid", nullable: true),
                    NodeKey = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    PhaseName = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false),
                    OpportunityId = table.Column<Guid>(type: "uuid", nullable: true),
                    AllocationPercent = table.Column<decimal>(type: "numeric", nullable: true),
                    StartsAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    EndsAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    IsPrimary = table.Column<bool>(type: "boolean", nullable: false),
                    Source = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    Notes = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectLifetimeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workbench_WorkAssignments", x => x.Id);
                    table.CheckConstraint("CK_Workbench_WorkAssignments_ProjectLifetime", "\"ProjectLifetimeId\" IS NULL OR (\n    \"ProjectLifetimeId\" <> '00000000-0000-0000-0000-000000000000'::uuid\n    AND \"ProjectId\" <> '00000000-0000-0000-0000-000000000000'::uuid)");
                    table.ForeignKey(
                        name: "FK_Workbench_WorkAssignments_CrmHr_PartyOrganizationAffiliatio~",
                        column: x => x.PartyOrganizationAffiliationId,
                        principalTable: "CrmHr_PartyOrganizationAffiliations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_Conversations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionRevision = table.Column<int>(type: "integer", nullable: false),
                    Title = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Origin = table.Column<int>(type: "integer", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_Conversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LlmChats_Conversations_LlmChats_DefinitionRevisions_Definit~",
                        columns: x => new { x.DefinitionId, x.DefinitionRevision },
                        principalTable: "LlmChats_DefinitionRevisions",
                        principalColumns: new[] { "DefinitionId", "Revision" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LlmChats_Conversations_LlmChats_Transcripts_Id",
                        column: x => x.Id,
                        principalTable: "LlmChats_Transcripts",
                        principalColumn: "ConversationId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_DefinitionCreateReceipts",
                columns: table => new
                {
                    Producer = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Actor = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    HistoryNamespace = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    IntentId = table.Column<Guid>(type: "uuid", nullable: false),
                    SemanticVersion = table.Column<int>(type: "integer", nullable: false),
                    SemanticFingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    DefinitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DefinitionRevision = table.Column<int>(type: "integer", nullable: false),
                    OriginalConcurrencyToken = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_DefinitionCreateReceipts", x => new { x.Producer, x.Actor, x.HistoryNamespace, x.IntentId });
                    table.ForeignKey(
                        name: "FK_LlmChats_CreateReceipt_OriginalRevision",
                        columns: x => new { x.DefinitionId, x.DefinitionRevision },
                        principalTable: "LlmChats_DefinitionRevisions",
                        principalColumns: new[] { "DefinitionId", "Revision" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_budget_allocations",
                columns: table => new
                {
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    AllocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    GrantedWorkTicks = table.Column<long>(type: "bigint", nullable: false),
                    GrantedReplans = table.Column<int>(type: "integer", nullable: false),
                    OwnerWorkRevision = table.Column<long>(type: "bigint", nullable: true),
                    ConsumedWorkTicks = table.Column<long>(type: "bigint", nullable: true),
                    ConsumedReplans = table.Column<int>(type: "integer", nullable: true),
                    FundingAllocationId = table.Column<Guid>(type: "uuid", nullable: true),
                    FundingBudgetId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_budget_allocations", x => new { x.BudgetId, x.AllocationId });
                    table.CheckConstraint("CK_process_decision_budget_allocations_amounts", "\"GrantedWorkTicks\" >= 0 AND \"GrantedReplans\" >= 0 AND (\"GrantedWorkTicks\" > 0 OR \"GrantedReplans\" > 0)\nAND ((\"OwnerWorkRevision\" IS NULL AND \"ConsumedWorkTicks\" IS NULL AND \"ConsumedReplans\" IS NULL)\nOR (\"OwnerWorkRevision\" IS NOT NULL AND \"OwnerWorkRevision\" > 0 AND \"ConsumedWorkTicks\" IS NOT NULL AND \"ConsumedWorkTicks\" >= 0\nAND \"ConsumedReplans\" IS NOT NULL AND \"ConsumedReplans\" >= 0))");
                    table.CheckConstraint("CK_process_decision_budget_allocations_funding", "(\"FundingBudgetId\" IS NULL AND \"FundingAllocationId\" IS NULL)\nOR (\"FundingBudgetId\" IS NOT NULL AND \"FundingAllocationId\" IS NOT NULL AND \"FundingBudgetId\" <> \"BudgetId\")");
                    table.ForeignKey(
                        name: "FK_process_decision_allocations_parent_funding",
                        columns: x => new { x.FundingBudgetId, x.FundingAllocationId },
                        principalTable: "process_decision_budget_allocations",
                        principalColumns: new[] { "BudgetId", "AllocationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_budget_allocations_process_decision_budget~",
                        column: x => x.BudgetId,
                        principalTable: "process_decision_budgets",
                        principalColumn: "BudgetId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_materials",
                columns: table => new
                {
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    ScopeId = table.Column<Guid>(type: "uuid", nullable: false),
                    Generation = table.Column<int>(type: "integer", nullable: false),
                    CapturedAtUtcTicks = table.Column<long>(type: "bigint", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false),
                    PayloadUtf8Bytes = table.Column<int>(type: "integer", nullable: false),
                    Fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_materials", x => x.MaterialId);
                    table.CheckConstraint("CK_process_decision_materials_content", "\"MaterialId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"Generation\" BETWEEN 1 AND 32\nAND \"CapturedAtUtcTicks\" BETWEEN 1 AND 3155378975999999999\nAND \"PayloadUtf8Bytes\" BETWEEN 2 AND 1048576\nAND octet_length(\"PayloadJson\") = \"PayloadUtf8Bytes\"\nAND \"Fingerprint\" ~ '^[0-9A-F]{64}$'");
                    table.ForeignKey(
                        name: "FK_process_decision_materials_process_decision_material_scopes~",
                        column: x => x.ScopeId,
                        principalTable: "process_decision_material_scopes",
                        principalColumn: "ScopeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AgentFramework_WorkflowComponents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: true),
                    Model = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false),
                    Modality = table.Column<int>(type: "integer", nullable: false),
                    PromptArtifactId = table.Column<Guid>(type: "uuid", nullable: true),
                    PromptVersionId = table.Column<Guid>(type: "uuid", nullable: true),
                    PromptGalleryBindingSchemaVersion = table.Column<int>(type: "integer", nullable: false),
                    ComponentJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    Revision = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentFramework_WorkflowComponents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AgentFramework_WorkflowComponents_Prompts_PromptArtifacts_P~",
                        column: x => x.PromptArtifactId,
                        principalTable: "Prompts_PromptArtifacts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AgentFramework_WorkflowComponents_Prompts_PromptVersions_Pr~",
                        column: x => x.PromptVersionId,
                        principalTable: "Prompts_PromptVersions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_SharedProviderImports",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RemotePublicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    RemoteDisplayName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    RemoteRevision = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    RemotePurpose = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RemoteTransport = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RemoteDefaultModelId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    RemoteCatalogSnapshotJson = table.Column<string>(type: "TEXT", nullable: false),
                    SelectionState = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    AvailabilityState = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    LastSeenAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastSyncAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_SharedProviderImports", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Workspace_SharedProviderImports_Workspace_ProviderProfiles_~",
                        column: x => x.ProviderProfileId,
                        principalTable: "Workspace_ProviderProfiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_Workspace_SharedProviderImports_Workspace_SharedProviderSou~",
                        column: x => x.SourceId,
                        principalTable: "Workspace_SharedProviderSources",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Workspace_SharedProviderInvocations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    PublicationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    AuthenticatedSubject = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    AccessContextReference = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    TraceId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    Operation = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PublicModelId = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: false),
                    UpstreamModelId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DurationMilliseconds = table.Column<long>(type: "bigint", nullable: true),
                    Outcome = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    FailureCategory = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    InputTokenCount = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokenCount = table.Column<long>(type: "bigint", nullable: true),
                    ImageCount = table.Column<int>(type: "integer", nullable: true),
                    UsageCompleteness = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Price = table.Column<decimal>(type: "numeric", nullable: true),
                    PricingCompleteness = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    DeleteAfterUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false),
                    CacheWriteTokenCount = table.Column<long>(type: "bigint", nullable: true),
                    CachedInputTokenCount = table.Column<long>(type: "bigint", nullable: true),
                    PriceEvidence = table.Column<string>(type: "jsonb", nullable: true),
                    PricingSnapshot = table.Column<string>(type: "jsonb", nullable: true),
                    ReasoningTokenCount = table.Column<long>(type: "bigint", nullable: true),
                    CallerIdentity = table.Column<string>(type: "jsonb", nullable: true),
                    FinalizationRecovered = table.Column<bool>(type: "boolean", nullable: false, defaultValueSql: "false"),
                    HistoryVersion = table.Column<long>(type: "bigint", nullable: false, defaultValue: 1L),
                    ProviderKindSnapshot = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ProviderNameSnapshot = table.Column<string>(type: "character varying(240)", maxLength: 240, nullable: false, defaultValue: ""),
                    AccessContextReferenceType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Workspace_SharedProviderInvocations", x => x.Id);
                    table.CheckConstraint("CK_Workspace_SharedProviderInvocations_Completion", "(\"Outcome\" = 'InProgress' AND \"CompletedAtUtc\" IS NULL AND \"DurationMilliseconds\" IS NULL) OR (\"Outcome\" <> 'InProgress' AND \"CompletedAtUtc\" IS NOT NULL AND \"DurationMilliseconds\" IS NOT NULL)");
                    table.CheckConstraint("CK_Workspace_SharedProviderInvocations_Usage", "(\"InputTokenCount\" IS NULL OR \"InputTokenCount\" >= 0) AND (\"OutputTokenCount\" IS NULL OR \"OutputTokenCount\" >= 0) AND (\"ImageCount\" IS NULL OR \"ImageCount\" BETWEEN 1 AND 16) AND ((\"UsageCompleteness\" = 'Unavailable' AND \"InputTokenCount\" IS NULL AND \"OutputTokenCount\" IS NULL AND \"ImageCount\" IS NULL AND \"Operation\" IN ('ChatCompletions', 'Responses', 'ImageGenerations')) OR (\"Operation\" IN ('ChatCompletions', 'Responses') AND \"ImageCount\" IS NULL AND ((\"UsageCompleteness\" = 'Partial' AND ((\"InputTokenCount\" IS NOT NULL AND \"OutputTokenCount\" IS NULL) OR (\"InputTokenCount\" IS NULL AND \"OutputTokenCount\" IS NOT NULL))) OR (\"UsageCompleteness\" = 'Complete' AND \"InputTokenCount\" IS NOT NULL AND \"OutputTokenCount\" IS NOT NULL))) OR (\"Operation\" = 'ImageGenerations' AND \"UsageCompleteness\" = 'Complete' AND \"InputTokenCount\" IS NULL AND \"OutputTokenCount\" IS NULL AND \"ImageCount\" IS NOT NULL))");
                    table.ForeignKey(
                        name: "FK_Workspace_SharedProviderInvocations_Workspace_ProviderShare~",
                        columns: x => new { x.PublicationId, x.ProviderProfileId },
                        principalTable: "Workspace_ProviderSharePublications",
                        principalColumns: new[] { "PublicId", "ProviderProfileId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_Operations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ConversationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    RequestFingerprint = table.Column<string>(type: "character(64)", fixedLength: true, maxLength: 64, nullable: false),
                    ExpectedTranscriptRevision = table.Column<long>(type: "bigint", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    CancellationRequestedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TurnAdmittedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProviderDispatchStartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProviderDispatchReturnedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    TranscriptCompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ResultingTranscriptRevision = table.Column<long>(type: "bigint", nullable: true),
                    AssistantEntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    FailureCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ConcurrencyToken = table.Column<long>(type: "bigint", nullable: false),
                    CancellationGeneration = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    ClaimedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    DispatchPhase = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    ExecutionEpoch = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    ExecutionOwnerId = table.Column<Guid>(type: "uuid", nullable: true),
                    HeartbeatAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LeaseExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    LastEventSequence = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    AttributionScopeKey = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false, defaultValueSql: "''::character varying"),
                    AttributionScopeKind = table.Column<int>(type: "integer", nullable: true),
                    HistoryCaller = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_Operations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LlmChats_Operations_LlmChats_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "LlmChats_Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_run_scopes",
                columns: table => new
                {
                    ScopeId = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Phase = table.Column<int>(type: "integer", nullable: false),
                    CurrentMaterialId = table.Column<Guid>(type: "uuid", nullable: true),
                    TotalMemberships = table.Column<int>(type: "integer", nullable: false),
                    CurrentMemberships = table.Column<int>(type: "integer", nullable: false),
                    CaptureAllocationId = table.Column<Guid>(type: "uuid", nullable: true),
                    CaptureMaterialId = table.Column<Guid>(type: "uuid", nullable: true),
                    CaptureKind = table.Column<int>(type: "integer", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_run_scopes", x => x.ScopeId);
                    table.CheckConstraint("CK_process_decision_run_scopes_state", "\"Revision\" >= 1 + \"TotalMemberships\" AND \"Phase\" BETWEEN 0 AND 5\nAND \"TotalMemberships\" BETWEEN 0 AND 256\nAND \"CurrentMemberships\" BETWEEN 0 AND \"TotalMemberships\"\nAND (\"CurrentMaterialId\" IS NOT NULL OR (\"TotalMemberships\" = 0 AND \"Phase\" NOT IN (2, 4)))\nAND (\"Phase\" <> 0 OR \"CurrentMaterialId\" IS NULL)\nAND ((\"Phase\" = 1 AND \"CaptureAllocationId\" IS NOT NULL AND \"CaptureMaterialId\" IS NOT NULL\n    AND \"CaptureKind\" IS NOT NULL AND \"CaptureKind\" BETWEEN 0 AND 2\n    AND ((\"CurrentMaterialId\" IS NULL) = (\"CaptureKind\" = 0)))\n    OR (\"Phase\" <> 1 AND \"CaptureAllocationId\" IS NULL AND \"CaptureMaterialId\" IS NULL AND \"CaptureKind\" IS NULL))");
                    table.ForeignKey(
                        name: "FK_process_run_scope_capture_allocation",
                        columns: x => new { x.BudgetId, x.CaptureAllocationId },
                        principalTable: "process_decision_budget_allocations",
                        principalColumns: new[] { "BudgetId", "AllocationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_run_scope_current_material",
                        column: x => x.CurrentMaterialId,
                        principalTable: "process_decision_materials",
                        principalColumn: "MaterialId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_run_scope_material_scope",
                        column: x => x.ScopeId,
                        principalTable: "process_decision_material_scopes",
                        principalColumn: "ScopeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_run_scope_root_budget",
                        column: x => x.BudgetId,
                        principalTable: "process_decision_budgets",
                        principalColumn: "BudgetId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_InvocationRecords",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Ordinal = table.Column<int>(type: "integer", nullable: false),
                    ProviderProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProviderKind = table.Column<int>(type: "integer", nullable: false),
                    ProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Model = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    RequestedThinkingEffort = table.Column<int>(type: "integer", nullable: true),
                    EffectiveThinkingEffort = table.Column<int>(type: "integer", nullable: true),
                    InputTokens = table.Column<int>(type: "integer", nullable: false),
                    OutputTokens = table.Column<int>(type: "integer", nullable: false),
                    CachedInputTokens = table.Column<int>(type: "integer", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    FailureCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CorrelationId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    DeliveryMode = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "1"),
                    FinishReason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, defaultValueSql: "''::character varying"),
                    CalculatedCostUsd = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: true),
                    PricingProfileHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValueSql: "''::character varying"),
                    PricingStatus = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    PricingVersion = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false, defaultValueSql: "''::character varying"),
                    ProviderCostUsd = table.Column<decimal>(type: "numeric(18,8)", precision: 18, scale: 8, nullable: true),
                    UsageStatus = table.Column<int>(type: "integer", nullable: false, defaultValueSql: "0"),
                    HistoryAttemptsJson = table.Column<string>(type: "jsonb", nullable: false, defaultValue: "[]")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_InvocationRecords", x => new { x.OperationId, x.Ordinal });
                    table.ForeignKey(
                        name: "FK_LlmChats_InvocationRecords_LlmChats_Operations_OperationId",
                        column: x => x.OperationId,
                        principalTable: "LlmChats_Operations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LlmChats_OperationEvents",
                columns: table => new
                {
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<long>(type: "bigint", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: true),
                    AttemptOrdinal = table.Column<int>(type: "integer", nullable: true),
                    InvocationOutcome = table.Column<int>(type: "integer", nullable: true),
                    DeliveryMode = table.Column<int>(type: "integer", nullable: true),
                    Text = table.Column<string>(type: "character varying(8192)", maxLength: 8192, nullable: false),
                    Model = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    FailureCode = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    InputTokens = table.Column<int>(type: "integer", nullable: true),
                    OutputTokens = table.Column<int>(type: "integer", nullable: true),
                    CachedInputTokens = table.Column<int>(type: "integer", nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    FinishReason = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false, defaultValueSql: "''::character varying")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LlmChats_OperationEvents", x => new { x.OperationId, x.Sequence });
                    table.ForeignKey(
                        name: "FK_LlmChats_OperationEvents_LlmChats_Operations_OperationId",
                        column: x => x.OperationId,
                        principalTable: "LlmChats_Operations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_heads",
                columns: table => new
                {
                    DecisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CurrentGeneration = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    SharedRunScopeId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_heads", x => x.DecisionId);
                    table.CheckConstraint("CK_process_decision_heads_version", "\"CurrentGeneration\" BETWEEN 1 AND 32 AND \"Revision\" >= 2 * \"CurrentGeneration\" - 1");
                    table.ForeignKey(
                        name: "FK_process_decision_heads_process_decision_budgets_BudgetId",
                        column: x => x.BudgetId,
                        principalTable: "process_decision_budgets",
                        principalColumn: "BudgetId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_heads_process_decision_run_scopes_SharedRu~",
                        column: x => x.SharedRunScopeId,
                        principalTable: "process_decision_run_scopes",
                        principalColumn: "ScopeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_heads_process_runtime_step_assignments_Run~",
                        columns: x => new { x.RunId, x.StepInstanceId },
                        principalTable: "process_runtime_step_assignments",
                        principalColumns: new[] { "RunId", "StepInstanceId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_generations",
                columns: table => new
                {
                    DecisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Generation = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Phase = table.Column<int>(type: "integer", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    CaptureAllocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ChildCount = table.Column<int>(type: "integer", nullable: false),
                    UnclosedChildCount = table.Column<int>(type: "integer", nullable: false),
                    CanonicalMaterialId = table.Column<Guid>(type: "uuid", nullable: true),
                    RefreshCommandId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_generations", x => new { x.DecisionId, x.Generation });
                    table.CheckConstraint("CK_process_decision_generations_material", "\"CanonicalMaterialId\" IS NULL OR \"CanonicalMaterialId\" = \"MaterialId\"");
                    table.CheckConstraint("CK_process_decision_generations_refresh", "\"RefreshCommandId\" IS NULL OR (\"RefreshCommandId\" <> '00000000-0000-0000-0000-000000000000'::uuid AND \"Phase\" >= 2)");
                    table.CheckConstraint("CK_process_decision_generations_state", "\"Generation\" BETWEEN 1 AND 32 AND \"Revision\" >= 2 * \"Generation\" - 1\nAND \"Phase\" BETWEEN 0 AND 5 AND \"ChildCount\" BETWEEN 0 AND 64\nAND \"UnclosedChildCount\" BETWEEN 0 AND \"ChildCount\" AND \"Revision\" >= 1 + 2 * \"ChildCount\" - \"UnclosedChildCount\"\nAND (\"Phase\" < 3 OR \"UnclosedChildCount\" = 0)\nAND (\"Phase\" <> 5 OR \"Generation\" < 32)");
                    table.ForeignKey(
                        name: "FK_process_decision_generations_process_decision_budget_alloca~",
                        columns: x => new { x.BudgetId, x.CaptureAllocationId },
                        principalTable: "process_decision_budget_allocations",
                        principalColumns: new[] { "BudgetId", "AllocationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_generations_process_decision_heads_Decisio~",
                        column: x => x.DecisionId,
                        principalTable: "process_decision_heads",
                        principalColumn: "DecisionId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_generations_process_decision_materials_Can~",
                        column: x => x.CanonicalMaterialId,
                        principalTable: "process_decision_materials",
                        principalColumn: "MaterialId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_children",
                columns: table => new
                {
                    DecisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Generation = table.Column<int>(type: "integer", nullable: false),
                    ChildId = table.Column<Guid>(type: "uuid", nullable: false),
                    Owner = table.Column<int>(type: "integer", nullable: false),
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    AllocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerRevision = table.Column<long>(type: "bigint", nullable: true),
                    Outcome = table.Column<int>(type: "integer", nullable: true),
                    AcceptedReceiptId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_children", x => new { x.DecisionId, x.Generation, x.ChildId });
                    table.CheckConstraint("CK_process_decision_children_closure", "\"Owner\" BETWEEN 0 AND 1\nAND ((\"OwnerRevision\" IS NULL AND \"Outcome\" IS NULL AND \"AcceptedReceiptId\" IS NULL)\nOR (\"OwnerRevision\" IS NOT NULL AND \"OwnerRevision\" > 0 AND \"Outcome\" IS NOT NULL\nAND ((\"Outcome\" = 0 AND \"AcceptedReceiptId\" IS NOT NULL) OR (\"Outcome\" = 1 AND \"AcceptedReceiptId\" IS NULL))))");
                    table.ForeignKey(
                        name: "FK_process_decision_children_process_decision_budget_allocatio~",
                        columns: x => new { x.BudgetId, x.AllocationId },
                        principalTable: "process_decision_budget_allocations",
                        principalColumns: new[] { "BudgetId", "AllocationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_children_process_decision_generations_Deci~",
                        columns: x => new { x.DecisionId, x.Generation },
                        principalTable: "process_decision_generations",
                        principalColumns: new[] { "DecisionId", "Generation" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_refresh_captures",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationCommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    RootRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    AdmissionCommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    BudgetId = table.Column<Guid>(type: "uuid", nullable: false),
                    AllocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    DecisionGeneration = table.Column<int>(type: "integer", nullable: false),
                    OriginalBudgetRevision = table.Column<long>(type: "bigint", nullable: false),
                    GrantedWorkTicks = table.Column<long>(type: "bigint", nullable: false),
                    ScopeId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialGeneration = table.Column<int>(type: "integer", nullable: false),
                    InputFingerprint = table.Column<string>(type: "character varying(71)", maxLength: 71, nullable: false),
                    ProtocolVersion = table.Column<int>(type: "integer", nullable: false),
                    Revision = table.Column<long>(type: "bigint", nullable: false),
                    Phase = table.Column<int>(type: "integer", nullable: false),
                    InvocationId = table.Column<Guid>(type: "uuid", nullable: true),
                    Outcome = table.Column<int>(type: "integer", nullable: true),
                    ConsumedWorkTicks = table.Column<long>(type: "bigint", nullable: true),
                    MaterialFingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    CapturedAtUtcTicks = table.Column<long>(type: "bigint", nullable: true),
                    Disposition = table.Column<int>(type: "integer", nullable: true),
                    SettlementCommandId = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_refresh_captures", x => new { x.RunId, x.ReservationCommandId });
                    table.CheckConstraint("CK_process_refresh_capture_identity", "\"ProtocolVersion\" = 1 AND \"RunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"RootRunId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"ReservationCommandId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"AdmissionCommandId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"AdmissionCommandId\" <> \"ReservationCommandId\"\nAND \"MaterialId\" <> '00000000-0000-0000-0000-000000000000'::uuid\nAND \"MaterialGeneration\" BETWEEN 2 AND 32\nAND \"OriginalBudgetRevision\" > 0 AND \"GrantedWorkTicks\" BETWEEN 1 AND 100000000\nAND \"InputFingerprint\" ~ '^sha256:[0-9a-f]{64}$'");
                    table.CheckConstraint("CK_process_refresh_capture_outcome", "((\"Outcome\" IS NULL AND \"ConsumedWorkTicks\" IS NULL)\n    OR (\"Outcome\" IS NOT NULL AND \"Outcome\" BETWEEN 1 AND 7 AND \"ConsumedWorkTicks\" IS NOT NULL AND \"ConsumedWorkTicks\" >= 0))\nAND (\"Outcome\" IS NULL OR \"Outcome\" <> 7 OR \"ConsumedWorkTicks\" = 0)\nAND ((\"Outcome\" IS NOT NULL AND \"Outcome\" = 1 AND \"ConsumedWorkTicks\" <= \"GrantedWorkTicks\"\n        AND \"MaterialFingerprint\" IS NOT NULL AND \"MaterialFingerprint\" ~ '^[0-9A-F]{64}$'\n        AND \"CapturedAtUtcTicks\" IS NOT NULL AND \"CapturedAtUtcTicks\" BETWEEN 1 AND 3155378975999999999)\n    OR ((\"Outcome\" IS NULL OR \"Outcome\" <> 1) AND \"MaterialFingerprint\" IS NULL AND \"CapturedAtUtcTicks\" IS NULL))");
                    table.CheckConstraint("CK_process_refresh_capture_phase", "(\"InvocationId\" IS NULL OR \"InvocationId\" <> '00000000-0000-0000-0000-000000000000'::uuid)\nAND ((\"Phase\" = 1 AND \"Revision\" = 1 AND \"InvocationId\" IS NULL AND \"Outcome\" IS NULL)\n    OR (\"Phase\" = 2 AND \"Revision\" = 2 AND \"InvocationId\" IS NOT NULL AND \"Outcome\" IS NULL)\n    OR (\"Phase\" IN (3, 4) AND \"Outcome\" IS NOT NULL\n        AND ((\"InvocationId\" IS NULL AND \"Outcome\" = 7 AND \"Revision\" = \"Phase\" - 1)\n            OR (\"InvocationId\" IS NOT NULL AND \"Outcome\" BETWEEN 1 AND 6 AND \"Revision\" = \"Phase\"))))\nAND ((\"Phase\" = 4 AND \"Disposition\" IS NOT NULL AND \"Disposition\" IN (1, 2) AND \"SettlementCommandId\" IS NOT NULL\n        AND \"SettlementCommandId\" <> '00000000-0000-0000-0000-000000000000'::uuid)\n    OR (\"Phase\" <> 4 AND \"Disposition\" IS NULL AND \"SettlementCommandId\" IS NULL))\nAND (\"Disposition\" IS NULL OR \"Disposition\" <> 1 OR \"Outcome\" = 1)");
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_decision_budget_a~",
                        columns: x => new { x.BudgetId, x.AllocationId },
                        principalTable: "process_decision_budget_allocations",
                        principalColumns: new[] { "BudgetId", "AllocationId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_decision_generati~",
                        columns: x => new { x.DecisionId, x.DecisionGeneration },
                        principalTable: "process_decision_generations",
                        principalColumns: new[] { "DecisionId", "Generation" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_decision_material~",
                        column: x => x.ScopeId,
                        principalTable: "process_decision_material_scopes",
                        principalColumn: "ScopeId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_runtime_idempoten~",
                        columns: x => new { x.RunId, x.AdmissionCommandId },
                        principalTable: "process_runtime_idempotency_keys",
                        principalColumns: new[] { "RunId", "CommandId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_runtime_idempote~1",
                        columns: x => new { x.RunId, x.ReservationCommandId },
                        principalTable: "process_runtime_idempotency_keys",
                        principalColumns: new[] { "RunId", "CommandId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_runtime_idempote~2",
                        columns: x => new { x.RunId, x.SettlementCommandId },
                        principalTable: "process_runtime_idempotency_keys",
                        principalColumns: new[] { "RunId", "CommandId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_captures_process_runtime_states_Ro~",
                        column: x => x.RootRunId,
                        principalTable: "process_runtime_states",
                        principalColumn: "RunId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_run_scope_members",
                columns: table => new
                {
                    DecisionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Generation = table.Column<int>(type: "integer", nullable: false),
                    ScopeId = table.Column<Guid>(type: "uuid", nullable: false),
                    MaterialId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    StepInstanceId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_run_scope_members", x => new { x.DecisionId, x.Generation });
                    table.ForeignKey(
                        name: "FK_process_run_scope_member_assignment",
                        columns: x => new { x.RunId, x.StepInstanceId },
                        principalTable: "process_runtime_step_assignments",
                        principalColumns: new[] { "RunId", "StepInstanceId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_run_scope_member_decision",
                        columns: x => new { x.DecisionId, x.Generation },
                        principalTable: "process_decision_generations",
                        principalColumns: new[] { "DecisionId", "Generation" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_run_scope_member_material",
                        column: x => x.MaterialId,
                        principalTable: "process_decision_materials",
                        principalColumn: "MaterialId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_process_run_scope_member_scope",
                        column: x => x.ScopeId,
                        principalTable: "process_decision_run_scopes",
                        principalColumn: "ScopeId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "process_decision_refresh_capture_payloads",
                columns: table => new
                {
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReservationCommandId = table.Column<Guid>(type: "uuid", nullable: false),
                    PayloadJson = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_process_decision_refresh_capture_payloads", x => new { x.RunId, x.ReservationCommandId });
                    table.CheckConstraint("CK_process_refresh_capture_payload", "octet_length(\"PayloadJson\") BETWEEN 2 AND 1048576");
                    table.ForeignKey(
                        name: "FK_process_decision_refresh_capture_payloads_process_decision_~",
                        columns: x => new { x.RunId, x.ReservationCommandId },
                        principalTable: "process_decision_refresh_captures",
                        principalColumns: new[] { "RunId", "ReservationCommandId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Details",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: false),
                    EntryId = table.Column<Guid>(type: "uuid", nullable: true),
                    InputRevision = table.Column<long>(type: "bigint", nullable: false),
                    Part = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false),
                    ProtectedText = table.Column<string>(type: "text", nullable: false),
                    StoredBytes = table.Column<int>(type: "integer", nullable: false),
                    CapturedBytes = table.Column<int>(type: "integer", nullable: false),
                    OriginalBytes = table.Column<long>(type: "bigint", nullable: false),
                    Flags = table.Column<int>(type: "integer", nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Details", x => x.Id);
                    table.UniqueConstraint("AK_ProviderHistory_Details_Id_PartitionId", x => new { x.Id, x.PartitionId });
                    table.CheckConstraint("CK_ProviderHistory_DetailPart", "(\"Part\" = 0 AND \"EntryId\" IS NULL) OR (\"Part\" = 1 AND \"EntryId\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Details_ProviderHistory_Partitions_Partitio~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Entries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    RequestId = table.Column<Guid>(type: "uuid", nullable: true),
                    AttemptId = table.Column<Guid>(type: "uuid", nullable: true),
                    CaptureHostId = table.Column<Guid>(type: "uuid", nullable: true),
                    Granularity = table.Column<int>(type: "integer", nullable: false),
                    SortAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    TimeBasis = table.Column<int>(type: "integer", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    FinishedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    ProviderId = table.Column<Guid>(type: "uuid", nullable: true),
                    ProviderName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    ProviderKind = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RequestedModel = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    ResolvedModel = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Operation = table.Column<int>(type: "integer", nullable: false),
                    Workload = table.Column<int>(type: "integer", nullable: false),
                    Outcome = table.Column<int>(type: "integer", nullable: false),
                    AuthenticationKind = table.Column<int>(type: "integer", nullable: false),
                    CredentialId = table.Column<Guid>(type: "uuid", nullable: true),
                    Issuer = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    Subject = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                    CallerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    CorrelationId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    UsageState = table.Column<int>(type: "integer", nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: true),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: true),
                    CachedInputTokens = table.Column<long>(type: "bigint", nullable: true),
                    CacheWriteTokens = table.Column<long>(type: "bigint", nullable: true),
                    ReasoningTokens = table.Column<long>(type: "bigint", nullable: true),
                    ImageCount = table.Column<int>(type: "integer", nullable: true),
                    PriceState = table.Column<int>(type: "integer", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: true),
                    PriceHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    PriceVersion = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    MetadataAuthority = table.Column<int>(type: "integer", nullable: false),
                    RetentionAuthority = table.Column<int>(type: "integer", nullable: false),
                    DetailState = table.Column<int>(type: "integer", nullable: false),
                    InputDetailId = table.Column<Guid>(type: "uuid", nullable: true),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    RemoteSourceId = table.Column<Guid>(type: "uuid", nullable: true),
                    RemoteRequestId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    IsVisible = table.Column<bool>(type: "boolean", nullable: false),
                    Version = table.Column<long>(type: "bigint", nullable: false),
                    ConcurrencyToken = table.Column<Guid>(type: "uuid", nullable: false),
                    PriceSourceRevision = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    ExternalReferenceType = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ExternalReferenceValue = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Entries", x => x.Id);
                    table.UniqueConstraint("AK_ProviderHistory_Entries_Id_PartitionId", x => new { x.Id, x.PartitionId });
                    table.CheckConstraint("CK_ProviderHistory_Granularity", "(\"Granularity\" = 0 AND \"AttemptId\" IS NOT NULL AND \"StartedAtUtc\" IS NOT NULL) OR \"Granularity\" = 1");
                    table.CheckConstraint("CK_ProviderHistory_Tokens", "(\"InputTokens\" IS NULL OR \"InputTokens\" >= 0) AND (\"OutputTokens\" IS NULL OR \"OutputTokens\" >= 0) AND (\"Amount\" IS NULL OR \"Amount\" >= 0)");
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Entries_ProviderHistory_Details_InputDetail~",
                        columns: x => new { x.InputDetailId, x.PartitionId },
                        principalTable: "ProviderHistory_Details",
                        principalColumns: new[] { "Id", "PartitionId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Entries_ProviderHistory_HostLeases_CaptureH~",
                        columns: x => new { x.CaptureHostId, x.PartitionId },
                        principalTable: "ProviderHistory_HostLeases",
                        principalColumns: new[] { "Id", "PartitionId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Entries_ProviderHistory_Partitions_Partitio~",
                        column: x => x.PartitionId,
                        principalTable: "ProviderHistory_Partitions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProviderHistory_Owners",
                columns: table => new
                {
                    SourceId = table.Column<Guid>(type: "uuid", nullable: false),
                    EntryId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartitionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Role = table.Column<int>(type: "integer", nullable: false),
                    State = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProviderHistory_Owners", x => new { x.SourceId, x.EntryId });
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Owners_ProviderHistory_Entries_EntryId_Part~",
                        columns: x => new { x.EntryId, x.PartitionId },
                        principalTable: "ProviderHistory_Entries",
                        principalColumns: new[] { "Id", "PartitionId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProviderHistory_Owners_ProviderHistory_Sources_SourceId_Par~",
                        columns: x => new { x.SourceId, x.PartitionId },
                        principalTable: "ProviderHistory_Sources",
                        principalColumns: new[] { "Id", "PartitionId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "process_cancellation_recovery_seed",
                columns: new[] { "Id", "Completed", "LastRootRunId", "Revision" },
                values: new object[] { 1, false, null, 0L });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_HistoryLocators_PartitionId_ProjectId_IsDele~",
                table: "AgentFramework_HistoryLocators",
                columns: new[] { "PartitionId", "ProjectId", "IsDeleted" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_ProjectAccessRevocations_Status",
                table: "AgentFramework_ProjectAccessRevocations",
                columns: new[] { "Status", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_ProjectAccessRevocations_Unfinished",
                table: "AgentFramework_ProjectAccessRevocations",
                column: "Id",
                filter: "\"Status\" <> 4");

            migrationBuilder.CreateIndex(
                name: "UX_AF_ProjectAccessRevocations_Project",
                table: "AgentFramework_ProjectAccessRevocations",
                column: "ProjectId",
                unique: true,
                filter: "\"ProjectLifetimeId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "UX_AF_ProjectAccessRevocations_ProjectLifetime",
                table: "AgentFramework_ProjectAccessRevocations",
                columns: new[] { "ProjectId", "ProjectLifetimeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowArtifacts_RunId_CreatedAtUtc",
                table: "AgentFramework_WorkflowArtifacts",
                columns: new[] { "RunId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_WfBackendCheckpoints_Parent",
                table: "AgentFramework_WorkflowBackendCheckpointPayloads",
                column: "ParentCheckpointId");

            migrationBuilder.CreateIndex(
                name: "UX_AF_WfBackendCheckpoints_ExternalRequest",
                table: "AgentFramework_WorkflowBackendCheckpointPayloads",
                column: "ExternalRequestId",
                unique: true,
                filter: "\"ExternalRequestId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_AF_WfBackendCheckpoints_NativeRequest",
                table: "AgentFramework_WorkflowBackendCheckpointPayloads",
                columns: new[] { "SessionId", "BackendRequestId", "BackendRequestPortId" },
                unique: true,
                filter: "\"BackendRequestId\" IS NOT NULL AND \"BackendRequestPortId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "UX_AF_WfBackendCheckpoints_SessionOrdinal",
                table: "AgentFramework_WorkflowBackendCheckpointPayloads",
                columns: new[] { "SessionId", "CommitOrdinal" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AF_WfCheckpointSessions_WorkflowVersion",
                table: "AgentFramework_WorkflowBackendCheckpointSessions",
                columns: new[] { "WorkflowId", "WorkflowVersionId" });

            migrationBuilder.CreateIndex(
                name: "UX_AF_WfCheckpointSessions_Run",
                table: "AgentFramework_WorkflowBackendCheckpointSessions",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowComponents_Name",
                table: "AgentFramework_WorkflowComponents",
                column: "Name");

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowComponents_PromptVersionId",
                table: "AgentFramework_WorkflowComponents",
                column: "PromptVersionId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowComponents_ProviderProfileId",
                table: "AgentFramework_WorkflowComponents",
                column: "ProviderProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowComponents_PromptBinding",
                table: "AgentFramework_WorkflowComponents",
                columns: new[] { "PromptArtifactId", "PromptVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowComponents_PromptGalleryBindingSchema_Id",
                table: "AgentFramework_WorkflowComponents",
                columns: new[] { "PromptGalleryBindingSchemaVersion", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowDefinitionHeads_VersionId",
                table: "AgentFramework_WorkflowDefinitionHeads",
                column: "VersionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowDefinitionHeads_ExternalIdentity",
                table: "AgentFramework_WorkflowDefinitionHeads",
                columns: new[] { "ExternalNamespace", "ExternalKey" },
                unique: true,
                filter: "\"ExternalNamespace\" <> ''");

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowDefinitions_WorkflowId",
                table: "AgentFramework_WorkflowDefinitions",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowDefinitions_WorkflowId_UpdatedAtUtc",
                table: "AgentFramework_WorkflowDefinitions",
                columns: new[] { "WorkflowId", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowDefinitions_InstructionSnapshotSchema_Id",
                table: "AgentFramework_WorkflowDefinitions",
                columns: new[] { "InstructionSnapshotSchemaVersion", "VersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowDefinitions_WorkflowId_Revision",
                table: "AgentFramework_WorkflowDefinitions",
                columns: new[] { "WorkflowId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowEvents_RunId_CreatedAtUtc",
                table: "AgentFramework_WorkflowEvents",
                columns: new[] { "RunId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_WorkflowExecutorInvocations_Causation",
                table: "AgentFramework_WorkflowExecutorInvocations",
                columns: new[] { "RunId", "CausationRequestId", "CausationOperationId" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_WorkflowExecutorInvocations_Lease",
                table: "AgentFramework_WorkflowExecutorInvocations",
                columns: new[] { "State", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_AF_WorkflowExecutorInvocations_IdempotencyKey",
                table: "AgentFramework_WorkflowExecutorInvocations",
                column: "IdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AF_WorkflowExecutorInvocations_Key",
                table: "AgentFramework_WorkflowExecutorInvocations",
                column: "InvocationKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AF_WorkflowExecutorInvocations_Scope",
                table: "AgentFramework_WorkflowExecutorInvocations",
                column: "ScopeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowExternalRequests_RunId_RespondedAtUtc",
                table: "AgentFramework_WorkflowExternalRequests",
                columns: new[] { "RunId", "RespondedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowRequests_ProcessRecovery",
                table: "AgentFramework_WorkflowExternalRequests",
                columns: new[] { "RunId", "Id" },
                filter: "\"RespondedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AF_WfResponseOperations_Recovery",
                table: "AgentFramework_WorkflowExternalResponseOperations",
                columns: new[] { "State", "LeaseExpiresAtUtc", "AcceptedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_WfResponseOperations_Run",
                table: "AgentFramework_WorkflowExternalResponseOperations",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "UX_AF_WfResponseOperations_Fingerprint",
                table: "AgentFramework_WorkflowExternalResponseOperations",
                columns: new[] { "RequestId", "IdempotencyKeyHash", "ActorScopeFingerprint" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AF_WfResponseOperations_Request",
                table: "AgentFramework_WorkflowExternalResponseOperations",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowCheckpoints_ExternalRequestId",
                table: "AgentFramework_WorkflowCheckpoints",
                column: "ExternalRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowCheckpoints_RunId_CreatedAtUtc",
                table: "AgentFramework_WorkflowCheckpoints",
                columns: new[] { "RunId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowCheckpoints_RunId_Kind",
                table: "AgentFramework_WorkflowCheckpoints",
                columns: new[] { "RunId", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_AF_WorkflowLaunchIdempotency_Lease",
                table: "AgentFramework_WorkflowLaunchIdempotency",
                columns: new[] { "State", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_AF_WorkflowLaunchIdempotency_ApiKey",
                table: "AgentFramework_WorkflowLaunchIdempotency",
                column: "CallerKey",
                unique: true,
                filter: "\"OriginKind\" = 0");

            migrationBuilder.CreateIndex(
                name: "UX_AF_WorkflowLaunchIdempotency_Run",
                table: "AgentFramework_WorkflowLaunchIdempotency",
                column: "ReservedRunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "UX_AF_WorkflowLaunchIdempotency_Scope",
                table: "AgentFramework_WorkflowLaunchIdempotency",
                columns: new[] { "CallerKey", "WorkflowId", "SelectionKind", "RequestedVersionId", "Mode", "OriginKind", "OriginScopeKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowRuns_State_UpdatedAtUtc_RunId",
                table: "AgentFramework_WorkflowRuns",
                columns: new[] { "State", "UpdatedAtUtc", "RunId" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowRuns_UpdatedAtUtc",
                table: "AgentFramework_WorkflowRuns",
                column: "UpdatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowRuns_WorkflowId",
                table: "AgentFramework_WorkflowRuns",
                column: "WorkflowId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowRuns_ProcessAssignment",
                table: "AgentFramework_WorkflowRuns",
                columns: new[] { "OriginProcessRunId", "OriginProcessAssignmentId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowRuns_ProcessRecovery",
                table: "AgentFramework_WorkflowRuns",
                columns: new[] { "OriginProcessRunId", "RunId" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkflowRuns_ProjectReportingActivity",
                table: "AgentFramework_WorkflowRuns",
                columns: new[] { "OriginProjectId", "OriginKind", "ReportingActivityAtUtc", "RunId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowStructureOutputs_IsComplete_NextInsp~",
                table: "AgentFramework_WorkflowStructureOutputs",
                columns: new[] { "IsComplete", "NextInspectionAtUtc", "RunId", "OccurrencePath", "Slot" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowStructureOutputs_RunId_ProjectId",
                table: "AgentFramework_WorkflowStructureOutputs",
                columns: new[] { "RunId", "ProjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowUsageObservations_NodeId_ExecutorId",
                table: "AgentFramework_WorkflowUsageObservations",
                columns: new[] { "NodeId", "ExecutorId" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowUsageObservations_OriginProcessRunId~",
                table: "AgentFramework_WorkflowUsageObservations",
                columns: new[] { "OriginProcessRunId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowUsageObservations_ProviderNameKey_Mo~",
                table: "AgentFramework_WorkflowUsageObservations",
                columns: new[] { "ProviderNameKey", "ModelKey" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowUsageObservations_RunId_RecordedAtUtc",
                table: "AgentFramework_WorkflowUsageObservations",
                columns: new[] { "RunId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentFramework_WorkflowUsageObservations_WorkflowId_Recorde~",
                table: "AgentFramework_WorkflowUsageObservations",
                columns: new[] { "WorkflowId", "RecordedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_InboxItems_ItemKind_IsUnread",
                table: "Collaboration_InboxItems",
                columns: new[] { "ItemKind", "IsUnread" });

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_InboxItems_ThreadId",
                table: "Collaboration_InboxItems",
                column: "ThreadId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_InboxItems_UpdatedAtUtc",
                table: "Collaboration_InboxItems",
                column: "UpdatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_Messages_ThreadId_CreatedAtUtc",
                table: "Collaboration_Messages",
                columns: new[] { "ThreadId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_Participants_ThreadId_ParticipantKey",
                table: "Collaboration_Participants",
                columns: new[] { "ThreadId", "ParticipantKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_Threads_ContextKind_ContextId",
                table: "Collaboration_Threads",
                columns: new[] { "ContextKind", "ContextId" });

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_Threads_LastActivityAtUtc",
                table: "Collaboration_Threads",
                column: "LastActivityAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Collaboration_Threads_ProjectId",
                table: "Collaboration_Threads",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AccountConnectionProjects_AccountConnectionId_Project~",
                table: "CrmHr_AccountConnectionProjects",
                columns: new[] { "AccountConnectionId", "ProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AccountConnectionProjects_ProjectId_AccountConnection~",
                table: "CrmHr_AccountConnectionProjects",
                columns: new[] { "ProjectId", "AccountConnectionId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AccountProfiles_AccountPartyId",
                table: "CrmHr_AccountProfiles",
                column: "AccountPartyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AccountStakeholders_AccountPartyId_RelatedPartyId_Role",
                table: "CrmHr_AccountStakeholders",
                columns: new[] { "AccountPartyId", "RelatedPartyId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AccountStakeholders_RelatedPartyId",
                table: "CrmHr_AccountStakeholders",
                column: "RelatedPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AiAgentProfiles_PartyId",
                table: "CrmHr_AiAgentProfiles",
                column: "PartyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AiAgentProfiles_ProviderProfileId",
                table: "CrmHr_AiAgentProfiles",
                column: "ProviderProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AiResourceBindings_PartyId",
                table: "CrmHr_AiResourceBindings",
                column: "PartyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AiResourceBindings_SourceDatabaseProfileId_SourceScop~",
                table: "CrmHr_AiResourceBindings",
                columns: new[] { "SourceDatabaseProfileId", "SourceScopeKind", "SourceScopeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AiResourceBindings_TechnicalAgentId",
                table: "CrmHr_AiResourceBindings",
                column: "TechnicalAgentId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_AuditEntries_EntityType_EntityId_CreatedAtUtc_Id",
                table: "CrmHr_AuditEntries",
                columns: new[] { "EntityType", "EntityId", "CreatedAtUtc", "Id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_CapacityBlocks_PartyId_StartDateUtc_EndDateUtc",
                table: "CrmHr_CapacityBlocks",
                columns: new[] { "PartyId", "StartDateUtc", "EndDateUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ConfidentialNotes_PartyId",
                table: "CrmHr_ConfidentialNotes",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_InteractionParties_InteractionId_PartyId_Role",
                table: "CrmHr_InteractionParties",
                columns: new[] { "InteractionId", "PartyId", "Role" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_InteractionParties_PartyId_Role_InteractionId",
                table: "CrmHr_InteractionParties",
                columns: new[] { "PartyId", "Role", "InteractionId" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Interactions_RelatedOpportunityId",
                table: "CrmHr_Interactions",
                column: "RelatedOpportunityId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Interactions_RelatedProjectId",
                table: "CrmHr_Interactions",
                column: "RelatedProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_LookupOptions_CatalogKind_Key",
                table: "CrmHr_LookupOptions",
                columns: new[] { "CatalogKind", "Key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_OnboardingTasks_PartyId_TaskKind_Status",
                table: "CrmHr_OnboardingTasks",
                columns: new[] { "PartyId", "TaskKind", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Opportunities_AccountPartyId_Stage",
                table: "CrmHr_Opportunities",
                columns: new[] { "AccountPartyId", "Stage" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Opportunities_AccountPartyId_UpdatedAtUtc_Id",
                table: "CrmHr_Opportunities",
                columns: new[] { "AccountPartyId", "UpdatedAtUtc", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Opportunities_LinkedProjectId",
                table: "CrmHr_Opportunities",
                column: "LinkedProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Opportunities_OwnerPartyId",
                table: "CrmHr_Opportunities",
                column: "OwnerPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Opportunities_Stage",
                table: "CrmHr_Opportunities",
                column: "Stage");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_OpportunityParties_OpportunityId_PartyId_Role",
                table: "CrmHr_OpportunityParties",
                columns: new[] { "OpportunityId", "PartyId", "Role" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_OpportunityStageHistory_OpportunityId_ChangedAtUtc",
                table: "CrmHr_OpportunityStageHistory",
                columns: new[] { "OpportunityId", "ChangedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_DisplayName_Id",
                table: "CrmHr_Parties",
                columns: new[] { "DisplayName", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_ExternalCode",
                table: "CrmHr_Parties",
                column: "ExternalCode");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_NormalizedDisplayName",
                table: "CrmHr_Parties",
                column: "NormalizedDisplayName");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_NormalizedExternalCode",
                table: "CrmHr_Parties",
                column: "NormalizedExternalCode");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_NormalizedLegalName",
                table: "CrmHr_Parties",
                column: "NormalizedLegalName");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_NormalizedPreferredName",
                table: "CrmHr_Parties",
                column: "NormalizedPreferredName");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Parties_PartyType_LifecycleStatus",
                table: "CrmHr_Parties",
                columns: new[] { "PartyType", "LifecycleStatus" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyAddresses_PartyId_IsPrimary",
                table: "CrmHr_PartyAddresses",
                columns: new[] { "PartyId", "IsPrimary" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyContactPoints_NormalizedValue",
                table: "CrmHr_PartyContactPoints",
                column: "NormalizedValue");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyContactPoints_PartyId_IsPrimary",
                table: "CrmHr_PartyContactPoints",
                columns: new[] { "PartyId", "IsPrimary" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyOrganizationAffiliations_ManagerPartyId",
                table: "CrmHr_PartyOrganizationAffiliations",
                column: "ManagerPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyOrganizationAffiliations_OrganizationPartyId",
                table: "CrmHr_PartyOrganizationAffiliations",
                column: "OrganizationPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyOrganizationAffiliations_OrganizationUnitPartyId",
                table: "CrmHr_PartyOrganizationAffiliations",
                column: "OrganizationUnitPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyOrganizationAffiliations_PersonPartyId_ValidFrom~",
                table: "CrmHr_PartyOrganizationAffiliations",
                columns: new[] { "PersonPartyId", "ValidFromUtc", "ValidToUtc" });

            migrationBuilder.CreateIndex(
                name: "UX_CrmHr_Affiliations_BusinessKey",
                table: "CrmHr_PartyOrganizationAffiliations",
                columns: new[] { "PersonPartyId", "OrganizationPartyId", "AffiliationKind", "ValidFromUtc", "ValidToUtc" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "UX_CrmHr_Affiliations_PrimaryPerson",
                table: "CrmHr_PartyOrganizationAffiliations",
                column: "PersonPartyId",
                unique: true,
                filter: "\"IsPrimary\" = TRUE");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyRelationships_SourcePartyId_TargetPartyId_Relati~",
                table: "CrmHr_PartyRelationships",
                columns: new[] { "SourcePartyId", "TargetPartyId", "RelationshipKind" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyRelationships_TargetPartyId",
                table: "CrmHr_PartyRelationships",
                column: "TargetPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartyRoles_PartyId_RoleKind",
                table: "CrmHr_PartyRoles",
                columns: new[] { "PartyId", "RoleKind" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_PartySkills_PartyId_SkillId",
                table: "CrmHr_PartySkills",
                columns: new[] { "PartyId", "SkillId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignmentMoveReceipts_SourceProjectId_Ta~",
                table: "CrmHr_ProjectPartyAssignmentMoveReceipts",
                columns: new[] { "SourceProjectId", "TargetProjectId", "CompletedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignments_OpportunityId",
                table: "CrmHr_ProjectPartyAssignments",
                column: "OpportunityId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignments_PartyId",
                table: "CrmHr_ProjectPartyAssignments",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignments_PartyOrganizationAffiliationId",
                table: "CrmHr_ProjectPartyAssignments",
                column: "PartyOrganizationAffiliationId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignments_ProjectId",
                table: "CrmHr_ProjectPartyAssignments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignments_ProjectId_AssignmentKind_Node~",
                table: "CrmHr_ProjectPartyAssignments",
                columns: new[] { "ProjectId", "AssignmentKind", "NodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_ProjectPartyAssignments_ProjectId_PartyId_AssignmentK~",
                table: "CrmHr_ProjectPartyAssignments",
                columns: new[] { "ProjectId", "PartyId", "AssignmentKind", "NodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_RecruitmentApplications_PartyId_Stage",
                table: "CrmHr_RecruitmentApplications",
                columns: new[] { "PartyId", "Stage" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_RecruitmentInterviews_ApplicationId_ScheduledAtUtc",
                table: "CrmHr_RecruitmentInterviews",
                columns: new[] { "ApplicationId", "ScheduledAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_Skills_Name",
                table: "CrmHr_Skills",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_StaffingRequests_DeliveryUnitPartyId",
                table: "CrmHr_StaffingRequests",
                column: "DeliveryUnitPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_StaffingRequests_ProjectId",
                table: "CrmHr_StaffingRequests",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_WorkforceProfiles_HomeUnitPartyId",
                table: "CrmHr_WorkforceProfiles",
                column: "HomeUnitPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_WorkforceProfiles_ManagerPartyId",
                table: "CrmHr_WorkforceProfiles",
                column: "ManagerPartyId");

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_WorkforceProfiles_PartyId",
                table: "CrmHr_WorkforceProfiles",
                column: "PartyId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CrmHr_WorkforceProfiles_Status",
                table: "CrmHr_WorkforceProfiles",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_Infrastructure_FiniteOperationEpochs_NamespaceId_PoolId",
                table: "Infrastructure_FiniteOperationEpochs",
                columns: new[] { "NamespaceId", "PoolId" },
                unique: true,
                filter: "\"State\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Infrastructure_SearchDocuments_SourceType_SourceKey",
                table: "Infrastructure_SearchDocuments",
                columns: new[] { "SourceType", "SourceKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Conversations_DefinitionId_DefinitionRevision",
                table: "LlmChats_Conversations",
                columns: new[] { "DefinitionId", "DefinitionRevision" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Conversations_DefinitionId_UpdatedAtUtc",
                table: "LlmChats_Conversations",
                columns: new[] { "DefinitionId", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Conversations_Status_UpdatedAtUtc",
                table: "LlmChats_Conversations",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_DefinitionCreateReceipts_DefinitionId_DefinitionRe~",
                table: "LlmChats_DefinitionCreateReceipts",
                columns: new[] { "DefinitionId", "DefinitionRevision" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_DefinitionRevisions_ProviderProfileId",
                table: "LlmChats_DefinitionRevisions",
                column: "ProviderProfileId");

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Definitions_Status_Name",
                table: "LlmChats_Definitions",
                columns: new[] { "Status", "Name" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_DefinitionTags_Tag",
                table: "LlmChats_DefinitionTags",
                column: "Tag");

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_InvocationRecords_CompletedAtUtc",
                table: "LlmChats_InvocationRecords",
                column: "CompletedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_InvocationRecords_ProviderProfileId_StartedAtUtc",
                table: "LlmChats_InvocationRecords",
                columns: new[] { "ProviderProfileId", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Messages_ConversationId_Sequence",
                table: "LlmChats_Messages",
                columns: new[] { "ConversationId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Messages_ConversationId_TurnId_Role",
                table: "LlmChats_Messages",
                columns: new[] { "ConversationId", "TurnId", "Role" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_OperationEvents_OccurredAtUtc",
                table: "LlmChats_OperationEvents",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Operations_AttributionScopeKind_AttributionScopeKe~",
                table: "LlmChats_Operations",
                columns: new[] { "AttributionScopeKind", "AttributionScopeKey", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Operations_ConversationId_StartedAtUtc",
                table: "LlmChats_Operations",
                columns: new[] { "ConversationId", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Operations_Status_CompletedAtUtc",
                table: "LlmChats_Operations",
                columns: new[] { "Status", "CompletedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Operations_Status_LeaseExpiresAtUtc_StartedAtUtc",
                table: "LlmChats_Operations",
                columns: new[] { "Status", "LeaseExpiresAtUtc", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_LlmChats_Operations_Status_StartedAtUtc",
                table: "LlmChats_Operations",
                columns: new[] { "Status", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_EventInbox_DedupeKey",
                table: "Memory_EventInbox",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Memory_EventInbox_ProviderInstanceId_Status_UpdatedAtUtc",
                table: "Memory_EventInbox",
                columns: new[] { "ProviderInstanceId", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_EventInbox_Status_ExpiresAtUtc_ForgetAtUtc",
                table: "Memory_EventInbox",
                columns: new[] { "Status", "ExpiresAtUtc", "ForgetAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_EventOutbox_ProviderInstanceId_Status_UpdatedAtUtc",
                table: "Memory_EventOutbox",
                columns: new[] { "ProviderInstanceId", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_FeedbackLedger_ProviderInstanceId_Status_UpdatedAtUtc",
                table: "Memory_FeedbackLedger",
                columns: new[] { "ProviderInstanceId", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_FeedbackLedger_Status_ExpiresAtUtc_ForgetAtUtc",
                table: "Memory_FeedbackLedger",
                columns: new[] { "Status", "ExpiresAtUtc", "ForgetAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_OperationLedger_OperationId",
                table: "Memory_OperationLedger",
                column: "OperationId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Memory_OperationLedger_ProviderInstanceId_Status_UpdatedAtU~",
                table: "Memory_OperationLedger",
                columns: new[] { "ProviderInstanceId", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_OperationLedger_Status_ExpiresAtUtc_ForgetAtUtc",
                table: "Memory_OperationLedger",
                columns: new[] { "Status", "ExpiresAtUtc", "ForgetAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_ProviderProfiles_DriverKind_IsEnabled",
                table: "Memory_ProviderProfiles",
                columns: new[] { "DriverKind", "IsEnabled" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_SourceRequests_ProviderInstanceId_Status_UpdatedAtUtc",
                table: "Memory_SourceRequests",
                columns: new[] { "ProviderInstanceId", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Memory_WorkerLeases_LeaseExpiresAtUtc",
                table: "Memory_WorkerLeases",
                column: "LeaseExpiresAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_CapabilityGrants_PluginId_Capability_RecipeId_Scope~",
                table: "Plugins_CapabilityGrants",
                columns: new[] { "PluginId", "Capability", "RecipeId", "ScopeKind", "ScopeKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_CapabilityGrants_PluginId_State_UpdatedAtUtc",
                table: "Plugins_CapabilityGrants",
                columns: new[] { "PluginId", "State", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_Connections_PluginId_ConnectionKey",
                table: "Plugins_Connections",
                columns: new[] { "PluginId", "ConnectionKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_Connections_PluginId_ConnectionKey_DisplayName",
                table: "Plugins_Connections",
                columns: new[] { "PluginId", "ConnectionKey", "DisplayName" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_Installations_IsEnabled_UpdatedAtUtc",
                table: "Plugins_Installations",
                columns: new[] { "IsEnabled", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_Installations_PluginId",
                table: "Plugins_Installations",
                column: "PluginId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_Logs_PackageId_CreatedAtUtc",
                table: "Plugins_Logs",
                columns: new[] { "PackageId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_Logs_StreamKind_PluginId_CreatedAtUtc",
                table: "Plugins_Logs",
                columns: new[] { "StreamKind", "PluginId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_OAuthConnections_ConnectionId",
                table: "Plugins_OAuthConnections",
                column: "ConnectionId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_OAuthConnections_PluginId_ConnectionKey",
                table: "Plugins_OAuthConnections",
                columns: new[] { "PluginId", "ConnectionKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_OAuthSessions_PluginId_ConnectionId_Status",
                table: "Plugins_OAuthSessions",
                columns: new[] { "PluginId", "ConnectionId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Plugins_OAuthSessions_StateHash",
                table: "Plugins_OAuthSessions",
                column: "StateHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_artifact_ledger_events_EventId",
                table: "process_artifact_ledger_events",
                column: "EventId");

            migrationBuilder.CreateIndex(
                name: "IX_process_artifact_ledger_events_SlotId_LedgerEventId",
                table: "process_artifact_ledger_events",
                columns: new[] { "SlotId", "LedgerEventId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_authoring_heads_DatabaseProfileId_ProjectId_Project~",
                table: "process_authoring_heads",
                columns: new[] { "DatabaseProfileId", "ProjectId", "ProjectLifetimeId", "Lifecycle" });

            migrationBuilder.CreateIndex(
                name: "IX_process_authoring_publications_DatabaseProfileId_ProjectId_~",
                table: "process_authoring_publications",
                columns: new[] { "DatabaseProfileId", "ProjectId", "ProjectLifetimeId", "DefinitionKey", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_cancellation_recovery_due",
                table: "process_cancellation_recovery",
                columns: new[] { "Origin", "DueAtUtc", "RootRunId" },
                filter: "NOT \"Completed\"");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_budget_allocations_FundingBudgetId_Funding~",
                table: "process_decision_budget_allocations",
                columns: new[] { "FundingBudgetId", "FundingAllocationId" },
                unique: true,
                filter: "\"FundingBudgetId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_budgets_ParentBudgetId",
                table: "process_decision_budgets",
                column: "ParentBudgetId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_budgets_RootRunId",
                table: "process_decision_budgets",
                column: "RootRunId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_budgets_RunId",
                table: "process_decision_budgets",
                column: "RunId",
                unique: true,
                filter: "\"StepInstanceId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_budgets_RunId_AdmissionCommandId",
                table: "process_decision_budgets",
                columns: new[] { "RunId", "AdmissionCommandId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_budgets_RunId_StepInstanceId",
                table: "process_decision_budgets",
                columns: new[] { "RunId", "StepInstanceId" },
                unique: true,
                filter: "\"StepInstanceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_generations_BudgetId_CaptureAllocationId",
                table: "process_decision_generations",
                columns: new[] { "BudgetId", "CaptureAllocationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_generations_CanonicalMaterialId",
                table: "process_decision_generations",
                column: "CanonicalMaterialId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_heads_BudgetId",
                table: "process_decision_heads",
                column: "BudgetId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_heads_RootRunId_DecisionId",
                table: "process_decision_heads",
                columns: new[] { "RootRunId", "DecisionId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_heads_RunId_StepInstanceId",
                table: "process_decision_heads",
                columns: new[] { "RunId", "StepInstanceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_heads_SharedRunScopeId",
                table: "process_decision_heads",
                column: "SharedRunScopeId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_children_BudgetId_AllocationId",
                table: "process_decision_children",
                columns: new[] { "BudgetId", "AllocationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_children_DecisionId_ChildId",
                table: "process_decision_children",
                columns: new[] { "DecisionId", "ChildId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_material_scopes_OwnerRunId",
                table: "process_decision_material_scopes",
                column: "OwnerRunId",
                unique: true,
                filter: "\"StepInstanceId\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_material_scopes_OwnerRunId_StepInstanceId",
                table: "process_decision_material_scopes",
                columns: new[] { "OwnerRunId", "StepInstanceId" },
                unique: true,
                filter: "\"StepInstanceId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_material_scopes_RootRunId",
                table: "process_decision_material_scopes",
                column: "RootRunId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_materials_ScopeId_Generation",
                table: "process_decision_materials",
                columns: new[] { "ScopeId", "Generation" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_captures_BudgetId_AllocationId",
                table: "process_decision_refresh_captures",
                columns: new[] { "BudgetId", "AllocationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_captures_DecisionId_DecisionGenera~",
                table: "process_decision_refresh_captures",
                columns: new[] { "DecisionId", "DecisionGeneration" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_captures_RootRunId",
                table: "process_decision_refresh_captures",
                column: "RootRunId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_captures_RunId_AdmissionCommandId",
                table: "process_decision_refresh_captures",
                columns: new[] { "RunId", "AdmissionCommandId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_captures_RunId_SettlementCommandId",
                table: "process_decision_refresh_captures",
                columns: new[] { "RunId", "SettlementCommandId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_captures_ScopeId",
                table: "process_decision_refresh_captures",
                column: "ScopeId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_refresh_delivery_RootRunId",
                table: "process_decision_refresh_delivery",
                column: "RootRunId");

            migrationBuilder.CreateIndex(
                name: "IX_process_refresh_delivery_due",
                table: "process_decision_refresh_delivery",
                columns: new[] { "DueAtUtc", "RunId", "AdmissionCommandId" },
                filter: "\"Disposition\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_run_scope_members_MaterialId",
                table: "process_decision_run_scope_members",
                column: "MaterialId");

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_run_scope_members_RunId_StepInstanceId",
                table: "process_decision_run_scope_members",
                columns: new[] { "RunId", "StepInstanceId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_run_scope_members_ScopeId_MaterialId",
                table: "process_decision_run_scope_members",
                columns: new[] { "ScopeId", "MaterialId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_run_scopes_BudgetId",
                table: "process_decision_run_scopes",
                column: "BudgetId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_run_scopes_BudgetId_CaptureAllocationId",
                table: "process_decision_run_scopes",
                columns: new[] { "BudgetId", "CaptureAllocationId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_decision_run_scopes_CurrentMaterialId",
                table: "process_decision_run_scopes",
                column: "CurrentMaterialId");

            migrationBuilder.CreateIndex(
                name: "IX_process_dispatch_claims_RunId_Status_ExpiresAtUtc",
                table: "process_dispatch_claims",
                columns: new[] { "RunId", "Status", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_process_dispatch_claims_StepInstanceId_ClaimToken",
                table: "process_dispatch_claims",
                columns: new[] { "StepInstanceId", "ClaimToken" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_instance_plans_CreatedAtUtc",
                table: "process_instance_plans",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_process_instance_plans_DefinitionId_DefinitionVersionId",
                table: "process_instance_plans",
                columns: new[] { "DefinitionId", "DefinitionVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_instance_plans_RootPlanId",
                table: "process_instance_plans",
                column: "RootPlanId");

            migrationBuilder.CreateIndex(
                name: "IX_process_outbox_messages_EventId_SubscriberKind",
                table: "process_outbox_messages",
                columns: new[] { "EventId", "SubscriberKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_outbox_messages_Status_AvailableAtUtc_LockedAtUtc",
                table: "process_outbox_messages",
                columns: new[] { "Status", "AvailableAtUtc", "LockedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_process_prepared_launches_AdmissionSequence",
                table: "process_prepared_launches",
                column: "AdmissionSequence",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_prepared_launches_CallerIntentId",
                table: "process_prepared_launches",
                column: "CallerIntentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_prepared_launches_LinkDeliveryState_AdmissionSequen~",
                table: "process_prepared_launches",
                columns: new[] { "LinkDeliveryState", "AdmissionSequence" });

            migrationBuilder.CreateIndex(
                name: "IX_process_prepared_launches_RunId",
                table: "process_prepared_launches",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_prepared_launches_State_ContinuationLeaseExpiresAtU~",
                table: "process_prepared_launches",
                columns: new[] { "State", "ContinuationLeaseExpiresAtUtc", "AdmissionSequence" });

            migrationBuilder.CreateIndex(
                name: "IX_process_projection_dead_letters_ProjectorName_ShardKey_Glob~",
                table: "process_projection_dead_letters",
                columns: new[] { "ProjectorName", "ShardKey", "GlobalSequence" });

            migrationBuilder.CreateIndex(
                name: "IX_process_projection_history_ProjectorName_RootRunId_Occurred~",
                table: "process_projection_history",
                columns: new[] { "ProjectorName", "RootRunId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_process_projection_history_ProjectorName_RunId_GlobalSequen~",
                table: "process_projection_history",
                columns: new[] { "ProjectorName", "RunId", "GlobalSequence" });

            migrationBuilder.CreateIndex(
                name: "IX_process_projection_snapshots_UpdatedAtUtc",
                table: "process_projection_snapshots",
                column: "UpdatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_process_projector_offsets_GlobalSequence",
                table: "process_projector_offsets",
                column: "GlobalSequence");

            migrationBuilder.CreateIndex(
                name: "IX_process_run_record_participants_RunId",
                table: "process_run_record_participants",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_DefinitionId",
                table: "process_run_records",
                column: "DefinitionId");

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_EndedAtUtc_RunId",
                table: "process_run_records",
                columns: new[] { "EndedAtUtc", "RunId" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_DefinitionId_EndedAtUtc_~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "DefinitionId", "EndedAtUtc", "RunId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_Disposition_EndedAtUtc_R~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "Disposition", "EndedAtUtc", "RunId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_EndedAtUtc_RunId",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "EndedAtUtc", "RunId" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_FactsStatus_FactsNextAtt~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "FactsStatus", "FactsNextAttemptAtUtc", "FactsLeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_NarrativeStatus_Narrativ~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "NarrativeStatus", "NarrativeNextAttemptAtUtc", "NarrativeLeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_ParentRunId_EndedAtUtc_R~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "ParentRunId", "EndedAtUtc", "RunId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_ProjectId_EndedAtUtc_Run~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "ProjectId", "EndedAtUtc", "RunId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_LifecycleState_RootRunId_EndedAtUtc_Run~",
                table: "process_run_records",
                columns: new[] { "LifecycleState", "RootRunId", "EndedAtUtc", "RunId" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_ProjectId",
                table: "process_run_records",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_process_run_records_RootRunId",
                table: "process_run_records",
                column: "RootRunId");

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_events_EventId",
                table: "process_runtime_events",
                column: "EventId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_events_RootRunId_RootSequence",
                table: "process_runtime_events",
                columns: new[] { "RootRunId", "RootSequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_events_RunId_OccurredAtUtc",
                table: "process_runtime_events",
                columns: new[] { "RunId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_input_artifacts_RunId_ConsumerStepInstanceI~",
                table: "process_runtime_input_artifacts",
                columns: new[] { "RunId", "ConsumerStepInstanceId", "Availability" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_input_artifacts_RunId_ProducerStepInstanceId",
                table: "process_runtime_input_artifacts",
                columns: new[] { "RunId", "ProducerStepInstanceId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_input_artifacts_RunId_RequiredSlotId",
                table: "process_runtime_input_artifacts",
                columns: new[] { "RunId", "RequiredSlotId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_states_RootRunId_RunId",
                table: "process_runtime_states",
                columns: new[] { "RootRunId", "RunId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_states_Status",
                table: "process_runtime_states",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_states_stopped_root",
                table: "process_runtime_states",
                column: "RunId",
                filter: "\"RootRunId\" = \"RunId\" AND \"Status\" IN ('CancelRequested', 'Cancelled')");

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_states_UpdatedAtUtc_RunId",
                table: "process_runtime_states",
                columns: new[] { "UpdatedAtUtc", "RunId" },
                descending: new bool[0]);

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_step_assignments_ExecutorKind_ExecutorId",
                table: "process_runtime_step_assignments",
                columns: new[] { "ExecutorKind", "ExecutorId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_step_assignments_PlanId",
                table: "process_runtime_step_assignments",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_step_assignments_RunId_StepKey",
                table: "process_runtime_step_assignments",
                columns: new[] { "RunId", "StepKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_step_assignments_WorkflowId_WorkflowVersion~",
                table: "process_runtime_step_assignments",
                columns: new[] { "WorkflowId", "WorkflowVersionId" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_steps_RunId_ActiveClaimToken",
                table: "process_runtime_steps",
                columns: new[] { "RunId", "ActiveClaimToken" });

            migrationBuilder.CreateIndex(
                name: "IX_process_runtime_steps_RunId_Status",
                table: "process_runtime_steps",
                columns: new[] { "RunId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_process_strategy_result_receipts_RunId_AppliedSequence",
                table: "process_strategy_result_receipts",
                columns: new[] { "RunId", "AppliedSequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_process_strategy_result_receipts_StepInstanceId_StrategyId_~",
                table: "process_strategy_result_receipts",
                columns: new[] { "StepInstanceId", "StrategyId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_DeletionCompletions_Awaiting",
                table: "Projects_DeletionCompletions",
                column: "CompletionId",
                filter: "\"ReleaseState\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_DeletionCompletions_NamespaceId_ProjectId_Lifetime~",
                table: "Projects_DeletionCompletions",
                columns: new[] { "NamespaceId", "ProjectId", "LifetimeId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_DeletionCompletions_NamespaceId_ReleaseState_Creat~",
                table: "Projects_DeletionCompletions",
                columns: new[] { "NamespaceId", "ReleaseState", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectCreationReservations_LifetimeId",
                table: "Projects_ProjectCreationReservations",
                column: "LifetimeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectCreationReservations_ParentProjectId_State",
                table: "Projects_ProjectCreationReservations",
                columns: new[] { "ParentProjectId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectCreationReservations_ProjectId",
                table: "Projects_ProjectCreationReservations",
                column: "ProjectId",
                unique: true,
                filter: "\"State\" = 1 AND \"ImportedHistory\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectHierarchyLinks_ChildProjectId",
                table: "Projects_ProjectHierarchyLinks",
                column: "ChildProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectHierarchyLinks_ParentProjectId",
                table: "Projects_ProjectHierarchyLinks",
                column: "ParentProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectHierarchyLinks_ParentProjectId_ChildProject~",
                table: "Projects_ProjectHierarchyLinks",
                columns: new[] { "ParentProjectId", "ChildProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectOptionSelections_ProjectId_Category",
                table: "Projects_ProjectOptionSelections",
                columns: new[] { "ProjectId", "Category" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectPhases_ProjectId_OrderIndex",
                table: "Projects_ProjectPhases",
                columns: new[] { "ProjectId", "OrderIndex" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_ProjectRetirements_ProjectId_RetiredAtUtc",
                table: "Projects_ProjectRetirements",
                columns: new[] { "ProjectId", "RetiredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_Projects_Name_Id",
                table: "Projects_Projects",
                columns: new[] { "Name", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Projects_Projects_UpdatedAtUtc_Id",
                table: "Projects_Projects",
                columns: new[] { "UpdatedAtUtc", "Id" },
                descending: new[] { true, false });

            migrationBuilder.CreateIndex(
                name: "UX_Projects_ExternalIdentity",
                table: "Projects_Projects",
                columns: new[] { "ExternalNamespace", "ExternalKey" },
                unique: true,
                filter: "\"ExternalNamespace\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptArtifacts_IsArchived_IsFavorite_UpdatedAtUtc_~",
                table: "Prompts_PromptArtifacts",
                columns: new[] { "IsArchived", "IsFavorite", "UpdatedAtUtc", "Title", "Id" },
                descending: new[] { false, true, true, false, false });

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptArtifacts_IsArchived_Status_Kind_UpdatedAtUtc",
                table: "Prompts_PromptArtifacts",
                columns: new[] { "IsArchived", "Status", "Kind", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptArtifacts_Provenance_SourceKey",
                table: "Prompts_PromptArtifacts",
                columns: new[] { "Provenance", "SourceKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptArtifactTags_PromptTagId",
                table: "Prompts_PromptArtifactTags",
                column: "PromptTagId");

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptSupportedProviderModels_PromptArtifactId",
                table: "Prompts_PromptSupportedProviderModels",
                column: "PromptArtifactId",
                unique: true,
                filter: "\"IsPreferred\"");

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptSupportedProviderModels_ProviderKey_ModelKey_~",
                table: "Prompts_PromptSupportedProviderModels",
                columns: new[] { "ProviderKey", "ModelKey", "PromptArtifactId" });

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptTags_Name",
                table: "Prompts_PromptTags",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptTags_NameKey",
                table: "Prompts_PromptTags",
                column: "NameKey");

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptUsageRecords_PromptArtifactId",
                table: "Prompts_PromptUsageRecords",
                column: "PromptArtifactId");

            migrationBuilder.CreateIndex(
                name: "IX_Prompts_PromptVersions_PromptArtifactId_VersionNumber",
                table: "Prompts_PromptVersions",
                columns: new[] { "PromptArtifactId", "VersionNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Details_EntryId_PartitionId",
                table: "ProviderHistory_Details",
                columns: new[] { "EntryId", "PartitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Details_PartitionId_EntryId_Part",
                table: "ProviderHistory_Details",
                columns: new[] { "PartitionId", "EntryId", "Part" },
                unique: true,
                filter: "\"Part\" = 1");

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Details_PartitionId_ExpiresAtUtc_Id",
                table: "ProviderHistory_Details",
                columns: new[] { "PartitionId", "ExpiresAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Details_PartitionId_RequestId_InputRevision~",
                table: "ProviderHistory_Details",
                columns: new[] { "PartitionId", "RequestId", "InputRevision", "Part" },
                unique: true,
                filter: "\"Part\" = 0");

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_CaptureHostId_PartitionId",
                table: "ProviderHistory_Entries",
                columns: new[] { "CaptureHostId", "PartitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_InputDetailId_PartitionId",
                table: "ProviderHistory_Entries",
                columns: new[] { "InputDetailId", "PartitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_PartitionId_AttemptId",
                table: "ProviderHistory_Entries",
                columns: new[] { "PartitionId", "AttemptId" },
                unique: true,
                filter: "\"AttemptId\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_PartitionId_CredentialId_SortAtUtc_~",
                table: "ProviderHistory_Entries",
                columns: new[] { "PartitionId", "CredentialId", "SortAtUtc", "Id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_PartitionId_ExternalReferenceValue_~",
                table: "ProviderHistory_Entries",
                columns: new[] { "PartitionId", "ExternalReferenceValue", "ExternalReferenceType", "SortAtUtc", "Id" },
                descending: new[] { false, false, false, true, true },
                filter: "\"ExternalReferenceValue\" IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_PartitionId_Outcome_ExpiresAtUtc",
                table: "ProviderHistory_Entries",
                columns: new[] { "PartitionId", "Outcome", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_PartitionId_ProviderId_SortAtUtc_Id",
                table: "ProviderHistory_Entries",
                columns: new[] { "PartitionId", "ProviderId", "SortAtUtc", "Id" },
                descending: new[] { false, false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Entries_PartitionId_SortAtUtc_Id",
                table: "ProviderHistory_Entries",
                columns: new[] { "PartitionId", "SortAtUtc", "Id" },
                descending: new[] { false, true, true });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_HostLeases_PartitionId_ExpiresAtUtc",
                table: "ProviderHistory_HostLeases",
                columns: new[] { "PartitionId", "ExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Outbox_PartitionId_RetryAfterUtc_CreatedAtU~",
                table: "ProviderHistory_Outbox",
                columns: new[] { "PartitionId", "RetryAfterUtc", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Owners_EntryId_PartitionId",
                table: "ProviderHistory_Owners",
                columns: new[] { "EntryId", "PartitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Owners_SourceId_PartitionId",
                table: "ProviderHistory_Owners",
                columns: new[] { "SourceId", "PartitionId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_PolicyAudit_PartitionId_Version",
                table: "ProviderHistory_PolicyAudit",
                columns: new[] { "PartitionId", "Version" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_Sources_PartitionId_Kind_OwnerId_EvidenceId",
                table: "ProviderHistory_Sources",
                columns: new[] { "PartitionId", "Kind", "OwnerId", "EvidenceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProviderHistory_StorageIdentity_PartitionId",
                table: "ProviderHistory_StorageIdentity",
                column: "PartitionId");

            migrationBuilder.CreateIndex(
                name: "IX_Resources_ProjectResources_ProjectId_ProjectLifetimeId_Conn~",
                table: "Resources_ProjectResources",
                columns: new[] { "ProjectId", "ProjectLifetimeId", "ConnectorPluginKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Security_SecretReferences_ContextType_ContextId",
                table: "Security_SecretReferences",
                columns: new[] { "ContextType", "ContextId" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_FireAdmissions_DedupeKey",
                table: "SchedulerPlanner_FireAdmissions",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_FireAdmissions_PlanId",
                table: "SchedulerPlanner_FireAdmissions",
                column: "PlanId");

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_FireAdmissions_PreparedWorkflowRunId",
                table: "SchedulerPlanner_FireAdmissions",
                column: "PreparedWorkflowRunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_FireAdmissions_State_NextObservationAtUtc_~",
                table: "SchedulerPlanner_FireAdmissions",
                columns: new[] { "State", "NextObservationAtUtc", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_Plans_AutomationTriggerId",
                table: "SchedulerPlanner_Plans",
                column: "AutomationTriggerId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_Plans_NextPlannedFireAtUtc",
                table: "SchedulerPlanner_Plans",
                column: "NextPlannedFireAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_Plans_TargetKind_TargetId_IsEnabled",
                table: "SchedulerPlanner_Plans",
                columns: new[] { "TargetKind", "TargetId", "IsEnabled" });

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_Runs_DedupeKey",
                table: "SchedulerPlanner_Runs",
                column: "DedupeKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SchedulerPlanner_Runs_PlanId_FiredAtUtc",
                table: "SchedulerPlanner_Runs",
                columns: new[] { "PlanId", "FiredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Storage_Catalog_Name",
                table: "Storage_Catalog",
                column: "Name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Storage_Catalog_ProviderKind_IsEnabled",
                table: "Storage_Catalog",
                columns: new[] { "ProviderKind", "IsEnabled" });

            migrationBuilder.CreateIndex(
                name: "IX_Storage_PlacementIntents_ProjectId_State_Id",
                table: "Storage_PlacementIntents",
                columns: new[] { "ProjectId", "State", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Storage_PlacementIntents_StorageId_State_Id",
                table: "Storage_PlacementIntents",
                columns: new[] { "StorageId", "State", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Storage_RoutingRules_ScopeKind_ProjectId_NodeKey_Priority_P~",
                table: "Storage_RoutingRules",
                columns: new[] { "ScopeKind", "ProjectId", "NodeKey", "Priority", "PreferredStorageId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProcessAssetContributions_DatabaseProfileId_Proje~",
                table: "Workbench_ProcessAssetContributions",
                columns: new[] { "DatabaseProfileId", "ProjectId", "ProjectLifetimeId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProcessAssetContributions_NativeObjectId",
                table: "Workbench_ProcessAssetContributions",
                column: "NativeObjectId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProcessAssetContributions_SourceExecutionRunId",
                table: "Workbench_ProcessAssetContributions",
                column: "SourceExecutionRunId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProcessAssetContributions_StorageIntentId",
                table: "Workbench_ProcessAssetContributions",
                column: "StorageIntentId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectCrossModuleMutations_ProjectId_ApprovalSta~",
                table: "Workbench_ProjectCrossModuleMutations",
                columns: new[] { "ProjectId", "ApprovalState", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectCrossModuleMutations_ProjectId_ScopeNodeKe~",
                table: "Workbench_ProjectCrossModuleMutations",
                columns: new[] { "ProjectId", "ScopeNodeKey", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectCrossModuleMutations_ProjectId_Status_Upda~",
                table: "Workbench_ProjectCrossModuleMutations",
                columns: new[] { "ProjectId", "Status", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectCrossModuleMutations_UnfinishedDeletion",
                table: "Workbench_ProjectCrossModuleMutations",
                column: "Id",
                filter: "\"MutationKind\" = 4 AND \"Status\" <> 2");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectDeletion_Subject",
                table: "Workbench_ProjectCrossModuleMutations",
                columns: new[] { "ProjectId", "Id" },
                filter: "\"MutationKind\" = 4");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectNodeBindings_ProjectObjectId",
                table: "Workbench_ProjectNodeBindings",
                column: "ProjectObjectId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectNodeLifecycleEvents_ProjectId_NodeKey_Occu~",
                table: "Workbench_ProjectNodeLifecycleEvents",
                columns: new[] { "ProjectId", "NodeKey", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectNodeLifecycleEvents_ProjectObjectId",
                table: "Workbench_ProjectNodeLifecycleEvents",
                column: "ProjectObjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectNodeReferences_ProjectObjectId_ReferenceK~1",
                table: "Workbench_ProjectNodeReferences",
                columns: new[] { "ProjectObjectId", "ReferenceKind", "ReferenceId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectNodeReferences_ProjectObjectId_ReferenceKi~",
                table: "Workbench_ProjectNodeReferences",
                columns: new[] { "ProjectObjectId", "ReferenceKind", "OrderIndex" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectObjectLinks_ProjectId_LinkKind_IsSystemMan~",
                table: "Workbench_ProjectObjectLinks",
                columns: new[] { "ProjectId", "LinkKind", "IsSystemManaged" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectObjectLinks_ProjectId_SourceNodeKey_Target~",
                table: "Workbench_ProjectObjectLinks",
                columns: new[] { "ProjectId", "SourceNodeKey", "TargetNodeKey", "LinkKind", "IsSystemManaged" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectObjects_ProjectId_NodeKey",
                table: "Workbench_ProjectObjects",
                columns: new[] { "ProjectId", "NodeKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectObjects_ProjectId_ObjectType_ObjectSubtype~",
                table: "Workbench_ProjectObjects",
                columns: new[] { "ProjectId", "ObjectType", "ObjectSubtype", "IsSystemManaged" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectObjects_ProjectId_ParentNodeKey_ObjectType~",
                table: "Workbench_ProjectObjects",
                columns: new[] { "ProjectId", "ParentNodeKey", "ObjectType", "IsSystemManaged" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectProjectionLayouts_ProjectId_NodeKey",
                table: "Workbench_ProjectProjectionLayouts",
                columns: new[] { "ProjectId", "NodeKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectStructureLeases_LeaseToken",
                table: "Workbench_ProjectStructureLeases",
                column: "LeaseToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectStructureLeases_ScopeKind_ScopeKey",
                table: "Workbench_ProjectStructureLeases",
                columns: new[] { "ScopeKind", "ScopeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectStructureOperationAnalytics_OccurredAtUtc",
                table: "Workbench_ProjectStructureOperationAnalytics",
                column: "OccurredAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ProjectStructureOperationAnalytics_ProjectId_Oper~",
                table: "Workbench_ProjectStructureOperationAnalytics",
                columns: new[] { "ProjectId", "OperationName" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_ViewStates_ProjectId_SurfaceKind",
                table: "Workbench_ViewStates",
                columns: new[] { "ProjectId", "SurfaceKind" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignmentHistory_AssignmentId",
                table: "Workbench_WorkAssignmentHistory",
                column: "AssignmentId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignmentHistory_ProjectId_NodeKey",
                table: "Workbench_WorkAssignmentHistory",
                columns: new[] { "ProjectId", "NodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignments_OpportunityId",
                table: "Workbench_WorkAssignments",
                column: "OpportunityId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignments_PartyId",
                table: "Workbench_WorkAssignments",
                column: "PartyId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignments_PartyOrganizationAffiliationId",
                table: "Workbench_WorkAssignments",
                column: "PartyOrganizationAffiliationId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignments_ProjectId",
                table: "Workbench_WorkAssignments",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignments_ProjectId_NodeKey",
                table: "Workbench_WorkAssignments",
                columns: new[] { "ProjectId", "NodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkAssignments_ProjectId_PartyId_NodeKey",
                table: "Workbench_WorkAssignments",
                columns: new[] { "ProjectId", "PartyId", "NodeKey" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkflowAdmissions_DeliveryFinished_NextAttemptAt~",
                table: "Workbench_WorkflowAdmissions",
                columns: new[] { "DeliveryFinished", "NextAttemptAtUtc", "IntentId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkflowAdmissions_ProjectId_NodeId_Sequence",
                table: "Workbench_WorkflowAdmissions",
                columns: new[] { "ProjectId", "NodeId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkflowAdmissions_RunId",
                table: "Workbench_WorkflowAdmissions",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workbench_WorkflowContributionReceipts_ProjectId_NativeObje~",
                table: "Workbench_WorkflowContributionReceipts",
                columns: new[] { "ProjectId", "NativeObjectId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_ConnectorCommandAudits_ConnectorCommandId_Created~",
                table: "Workspace_ConnectorCommandAudits",
                columns: new[] { "ConnectorCommandId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_ConnectorCommands_ProjectId_ConnectorPluginKey_Co~",
                table: "Workspace_ConnectorCommands",
                columns: new[] { "ProjectId", "ConnectorPluginKey", "CommandKey", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_ConnectorCommands_ProjectId_CreatedAtUtc",
                table: "Workspace_ConnectorCommands",
                columns: new[] { "ProjectId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_ConnectorCommands_Status_ApprovalState_NextAttemp~",
                table: "Workspace_ConnectorCommands",
                columns: new[] { "Status", "ApprovalState", "NextAttemptAtUtc", "LeaseExpiresAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_ProviderSharePublications_IsPublished_UpdatedAtUtc",
                table: "Workspace_ProviderSharePublications",
                columns: new[] { "IsPublished", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_ProviderSharePublications_ProviderProfileId",
                table: "Workspace_ProviderSharePublications",
                column: "ProviderProfileId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_Settings_IsCurrent",
                table: "Workspace_Settings",
                column: "IsCurrent",
                unique: true,
                filter: "\"IsCurrent\"");

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderImports_ProviderProfileId",
                table: "Workspace_SharedProviderImports",
                column: "ProviderProfileId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderImports_SelectionState_Availability~",
                table: "Workspace_SharedProviderImports",
                columns: new[] { "SelectionState", "AvailabilityState", "UpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderImports_SourceId_RemotePublicationId",
                table: "Workspace_SharedProviderImports",
                columns: new[] { "SourceId", "RemotePublicationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderInvocations_DeleteAfterUtc_Complete~",
                table: "Workspace_SharedProviderInvocations",
                columns: new[] { "DeleteAfterUtc", "CompletedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderInvocations_PublicationId_ProviderP~",
                table: "Workspace_SharedProviderInvocations",
                columns: new[] { "PublicationId", "ProviderProfileId" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderInvocations_PublicationId_StartedAt~",
                table: "Workspace_SharedProviderInvocations",
                columns: new[] { "PublicationId", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderInvocations_RequestId",
                table: "Workspace_SharedProviderInvocations",
                column: "RequestId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderServiceIdentity_PublicId",
                table: "Workspace_SharedProviderServiceIdentity",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderSources_ApiTokenSecretId",
                table: "Workspace_SharedProviderSources",
                column: "ApiTokenSecretId");

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderSources_BaseUri",
                table: "Workspace_SharedProviderSources",
                column: "BaseUri");

            migrationBuilder.CreateIndex(
                name: "IX_Workspace_SharedProviderSources_IsEnabled_Status_UpdatedAtU~",
                table: "Workspace_SharedProviderSources",
                columns: new[] { "IsEnabled", "Status", "UpdatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_ProviderHistory_Details_ProviderHistory_Entries_EntryId_Par~",
                table: "ProviderHistory_Details",
                columns: new[] { "EntryId", "PartitionId" },
                principalTable: "ProviderHistory_Entries",
                principalColumns: new[] { "Id", "PartitionId" },
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.Sql("""
                CREATE EXTENSION IF NOT EXISTS pg_trgm;

                CREATE INDEX IF NOT EXISTS "IX_Workspace_ConnectorCommands_PendingClaimOrder"
                ON "Workspace_ConnectorCommands" ((COALESCE("NextAttemptAtUtc", "CreatedAtUtc")), "CreatedAtUtc")
                INCLUDE ("Id", "ProjectId", "ConnectorPluginKey", "CommandKey", "LeaseExpiresAtUtc")
                WHERE "Status" = 0 AND "ApprovalState" <> 1;

                CREATE INDEX IF NOT EXISTS "IX_Prompts_PromptArtifacts_SearchText_Trgm"
                ON "Prompts_PromptArtifacts" USING GIN ("SearchText" gin_trgm_ops);

                CREATE INDEX IF NOT EXISTS "IX_Prompts_PromptTags_NameKey_Trgm"
                ON "Prompts_PromptTags" USING GIN ("NameKey" gin_trgm_ops);

                ALTER TABLE "LlmChats_DefinitionCreateReceipts"
                    ALTER CONSTRAINT "FK_LlmChats_CreateReceipt_OriginalRevision" DEFERRABLE INITIALLY DEFERRED;

                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperationEpochs_NamespaceId_not_null" TO "Projects_OperationEpochs_NamespaceId_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperationEpochs_Epoch_not_null" TO "Projects_OperationEpochs_Epoch_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperationEpochs_State_not_null" TO "Projects_OperationEpochs_State_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperationEpochs_OpenedAtUtc_not_null" TO "Projects_OperationEpochs_OpenedAtUtc_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperationEpo_AdmissionClosesAtUtc_not_null" TO "Projects_OperationEpochs_AdmissionClosesAtUtc_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperat_MutationDeadlineMillisecon_not_null" TO "Projects_OperationEpochs_MutationDeadlineMilliseconds_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationEpochs" RENAME CONSTRAINT "Infrastructure_FiniteOperationE_ReplayRetentionSeconds_not_null" TO "Projects_OperationEpochs_ReplayRetentionSeconds_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationState" RENAME CONSTRAINT "Infrastructure_FiniteOperationState_NamespaceId_not_null" TO "Projects_OperationState_NamespaceId_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationState" RENAME CONSTRAINT "Infrastructure_FiniteOperationState_CurrentEpoch_not_null" TO "Projects_OperationState_CurrentEpoch_not_null";
                ALTER TABLE "Infrastructure_FiniteOperationState" RENAME CONSTRAINT "Infrastructure_FiniteOperationStat_RetiredThroughEpoch_not_null" TO "Projects_OperationState_RetiredThroughEpoch_not_null";
                """);
        }

        protected override void Down(MigrationBuilder migrationBuilder) {
            throw new NotSupportedException("Restore the matching pre-beta backup to roll back the PostgreSQL baseline.");
        }
    }
}
