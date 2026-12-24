using CanDoItAll.AgentFramework.Llm.SimpleChats.Application;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Common;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Entities;
using CanDoItAll.AgentFramework.Llm.SimpleChats.Ports;
using Microsoft.EntityFrameworkCore;

namespace CanDoItAll.AgentFramework.Llm.SimpleChats.Persistence.Repositories;

internal sealed class EfLlmChatPromptClaimRepository(SimpleChatsDbContext db) : ILlmChatPromptClaimRepository {
    public async Task<LlmChatPromptClaim> ClaimAsync(LlmChatPromptClaim claim, CancellationToken token) {
        await LlmChatWriteAdmission.RequireTargetAsync(claim.ConversationId.Value, token, LlmChatWriteResource.ConversationOperation);
        var inserted = await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "LlmChats_PromptClaims"
                ("OperationId", "ConversationId", "ClaimId", "ExpectedTranscriptRevision", "RequestFingerprint",
                 "AuthorityFingerprint", "CreatedAtUtc", "Status")
            VALUES ({claim.OperationId.Value}, {claim.ConversationId.Value}, {claim.ClaimId},
                {claim.ExpectedTranscriptRevision}, {claim.RequestFingerprint.Value}, {claim.AuthorityFingerprint},
                {claim.CreatedAtUtc}, {(int)LlmChatPromptClaimStatus.Inspecting})
            ON CONFLICT ("OperationId") DO NOTHING
            """, token);
        if (inserted == 1) {
            return claim;
        }
        return await TryGetAsync(claim.OperationId, token)
            ?? throw new InvalidOperationException("The competing prompt claim is missing.");
    }

    public async Task<LlmChatPromptClaim?> TryGetAsync(LlmChatOperationId operationId, CancellationToken token) {
        var row = await db.Set<LlmChatPromptClaimRow>().AsNoTracking()
            .SingleOrDefaultAsync(item => item.OperationId == operationId.Value, token);
        return row is null ? null : new(new(row.OperationId), new(row.ConversationId), row.ClaimId, row.ExpectedTranscriptRevision,
            new(row.RequestFingerprint), row.AuthorityFingerprint, row.CreatedAtUtc, row.Status,
            row.PolicyRevision, row.InspectionId, row.Verdict);
    }

    public async Task<bool> CompleteAsync(LlmChatPromptClaim claim, CancellationToken token) {
        await LlmChatWriteAdmission.RequireTargetAsync(claim.ConversationId.Value, token, LlmChatWriteResource.ConversationOperation);
        return await db.Set<LlmChatPromptClaimRow>()
            .Where(item => item.OperationId == claim.OperationId.Value && item.ConversationId == claim.ConversationId.Value &&
                item.ClaimId == claim.ClaimId && item.RequestFingerprint == claim.RequestFingerprint.Value &&
                item.ExpectedTranscriptRevision == claim.ExpectedTranscriptRevision &&
                item.AuthorityFingerprint == claim.AuthorityFingerprint && item.Status == LlmChatPromptClaimStatus.Inspecting)
            .ExecuteUpdateAsync(update => update
                .SetProperty(item => item.Status, claim.Status)
                .SetProperty(item => item.PolicyRevision, claim.PolicyRevision)
                .SetProperty(item => item.InspectionId, claim.InspectionId)
                .SetProperty(item => item.Verdict, claim.Verdict), token) == 1;
    }
}
