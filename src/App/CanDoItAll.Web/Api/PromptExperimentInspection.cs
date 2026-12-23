using System.Text;
using System.Text.Json;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;

namespace CanDoItAll.Web.Api;

internal static class PromptExperimentInspection {
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    internal static string Text(PromptExperimentInput input) {
        var text = input.Input;
        if (input.Attachment is { MediaType: "text/plain" } file) {
            try {
                text += "\n\n" + StrictUtf8.GetString(file.Data);
            } catch (DecoderFallbackException) {
                throw new PromptExperimentBlockedException();
            }
        }
        return text.Length <= input.Candidate.Target.MaximumTextLength ? text : throw new PromptExperimentBlockedException();
    }

    internal static PromptInput Project(PromptExperimentInput input, string text,
        Func<CancellationToken, ValueTask> verify, PromptCredential? credential) {
        var instruction = input.Candidate.Instruction;
        var content = string.IsNullOrWhiteSpace(instruction) ? text : instruction + "\n\n" + text;
        return new(PromptChannel.Experiment, content, HasAttachments: input.Attachment is { MediaType: not "text/plain" }) {
            OperationId = input.OperationId,
            IsBackground = true,
            RevalidateAsync = verify,
            Credential = credential
        };
    }

    internal static async Task<PromptExperimentResponse> ReleaseAsync(IPromptFirewall firewall, Guid operationId, PromptExperimentResponse response,
        PromptAuthorization permission, Func<CancellationToken, ValueTask> verify, PromptCredential? credential, CancellationToken token) {
        try {
            await verify(token);
            await permission.RequireCurrentAsync(token);
            if (permission.OutputMode == PromptOutputMode.None) {
                return response;
            }
            var numeric = response.Probability.HasValue || response.RiskScore.HasValue;
            var text = numeric ? JsonSerializer.Serialize(new { response.Text, response.Probability, response.RiskScore }) : response.Text;
            var release = await firewall.AuthorizeOutputAsync(new(PromptChannel.Experiment, text) {
                OperationId = operationId, ParentInspectionId = permission.InspectionId, IsBackground = true,
                RevalidateAsync = verify, Credential = credential
            }, numeric ? PromptOutputKind.Decision : PromptOutputKind.Text, permission.Revision, token);
            if (!release.Inspection.Allowed) {
                throw new PromptExperimentBlockedException(response);
            }
            await verify(token);
            await release.RequireCurrentAsync(token);
            return response;
        } catch (Exception error) when (error is PromptPolicyUnavailableException or UnauthorizedAccessException
            or OperationCanceledException or PromptExperimentBlockedException { Billing: null }) {
            throw new PromptExperimentBlockedException(response);
        }
    }
}
