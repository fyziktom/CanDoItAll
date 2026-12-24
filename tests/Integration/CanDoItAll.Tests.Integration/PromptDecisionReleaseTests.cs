using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;
using CanDoItAll.Modules.Prompts;
using CanDoItAll.SharedKernel;
using CanDoItAll.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace CanDoItAll.Tests.Integration.Api;

public sealed class PromptDecisionReleaseTests {
    [Theory]
    [InlineData(PromptEffectStage.ReleaseWithdrawn)]
    [InlineData(PromptEffectStage.WriteInterrupted)]
    public async Task A_failed_release_preserves_one_model_charge_and_records_the_last_delivery_stage(PromptEffectStage expected) {
        var operation = Guid.NewGuid();
        var services = new ServiceCollection();
        services.AddLogging();
        services.ConfigureAgentApiJson();
        services.AddDbContextFactory<PromptsDbContext>(options => options.UseInMemoryDatabase(operation.ToString("N")));
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<PromptEffectAudit>();
        await using var provider = services.BuildServiceProvider();
        await using var db = await provider.GetRequiredService<IDbContextFactory<PromptsDbContext>>().CreateDbContextAsync();
        await using MemoryStream body = expected == PromptEffectStage.WriteInterrupted ? new InterruptedWriteStream() : new MemoryStream();
        var context = new DefaultHttpContext { RequestServices = provider, Response = { Body = body } };
        var permitted = true;
        var checks = 0;
        var authorization = new PromptAuthorization(new(true, PromptVerdict.Clear), token => {
            token.ThrowIfCancellationRequested();
            checks++;
            return permitted ? ValueTask.CompletedTask : ValueTask.FromException(new UnauthorizedAccessException());
        }) { InspectionId = Guid.NewGuid(), Revision = 7 };
        var call = new DecisionRequest(operation, new(Guid.NewGuid(), "private-target", DecisionProtocol.Ollama),
            "sample", [new("route", "Route this item?")]) { RevalidateAsync = authorization.RequireCurrentAsync };
        var port = new DecisionPort();

        var response = await PromptProtectionApi.InvokeAuthorizedAsync(context, port, authorization, call, CancellationToken.None);
        Assert.Equal(2, checks);
        Assert.Equal(0, body.Length);
        var prepared = await db.Set<PromptEffectRecord>().AsNoTracking().ToArrayAsync();
        Assert.Equal(2, prepared.Length);
        Assert.Single(prepared, row => row.Stage == PromptEffectStage.Prepared);
        var approval = Assert.Single(prepared, row => row.Stage == PromptEffectStage.ReleaseAuthorized);
        Assert.Equal(PromptProbeOutcome.Completed, approval.Outcome);
        Assert.Equal(0.004m, approval.EstimatedCost);
        Assert.Equal("USD", approval.Currency);

        if (body is InterruptedWriteStream interrupted) {
            var error = await Assert.ThrowsAsync<IOException>(() => response.ExecuteAsync(context));
            Assert.Same(interrupted.Failure, error);
            Assert.True(body.Length > 0);
        } else {
            permitted = false;
            await response.ExecuteAsync(context);
            Assert.Equal(StatusCodes.Status409Conflict, context.Response.StatusCode);
            var json = Encoding.UTF8.GetString(body.ToArray());
            var failure = JsonSerializer.Deserialize<ApiErrorResponse>(json, JsonSerializerOptions.Web);
            Assert.NotNull(failure);
            Assert.Equal("decisions.result-withheld", Assert.Single(failure.Errors).Code);
            Assert.DoesNotContain(call.Target.Model, json);
            Assert.DoesNotContain(operation.ToString("D"), json);
        }

        Assert.Equal(3, checks);
        Assert.Equal(1, port.Calls);
        var effects = await db.Set<PromptEffectRecord>().AsNoTracking().ToArrayAsync();
        Assert.Equal(3, effects.Length);
        Assert.All(effects, row => {
            Assert.Equal(operation, row.OperationId);
            Assert.Equal(authorization.InspectionId, row.InspectionId);
            Assert.Equal(authorization.Revision, row.Revision);
            Assert.Equal(PromptChannel.Decision, row.Channel);
            Assert.Equal(PromptEffectKind.DecisionTarget, row.Kind);
        });
        var receipt = Assert.Single(effects, row => row.Stage == expected);
        Assert.Null(receipt.Outcome);
        Assert.Null(receipt.EstimatedCost);
        Assert.Null(receipt.Currency);
        Assert.DoesNotContain(effects, row => row.Stage == PromptEffectStage.ResponseWritten);
        Assert.Equal(0.004m, effects.Sum(row => row.EstimatedCost));
    }

    private sealed class DecisionPort : IDecisionInvocationPort {
        public int Calls { get; private set; }

        public async Task<DecisionResult> InvokeAsync(DecisionRequest request, CancellationToken cancellationToken = default) {
            await request.RevalidateAsync!(cancellationToken);
            Calls++;
            var question = request.Questions.Single();
            return new(request.OperationId, request.Target, [new(question.Id, question.Kind, 0.2)], new(7, 2), TimeSpan.Zero) {
                Cost = 0.004m, Currency = "USD"
            };
        }
    }

    private sealed class InterruptedWriteStream : MemoryStream {
        public IOException Failure { get; } = new("The client disconnected after the first response byte.");

        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) {
            if (buffer.IsEmpty) {
                return ValueTask.CompletedTask;
            }
            WriteByte(buffer.Span[0]);
            return ValueTask.FromException(Failure);
        }
    }
}
