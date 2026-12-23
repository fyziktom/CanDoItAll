using System.Net;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.Json;
using CanDoItAll.AgentFramework.Llm.Abstractions;
using CanDoItAll.AgentFramework.Models;

namespace CanDoItAll.AgentFramework.Llm.Client;

public sealed record DecisionClientRequest(DecisionTarget Target, string Input, IReadOnlyList<DecisionQuestion> Questions,
    string? Instructions = null, bool AllowExternal = false);

public readonly record struct DecisionClientAuthority(Guid DataSetId, Guid CredentialId, Guid AccountId, Guid SessionId,
    Guid PayerId, Guid AuthorizationStamp, long ProfileRevision, long PolicyRevision);

public enum DecisionClientFailure {
    InProgress, AlreadyCompleted, IdempotencyConflict, ReconciliationRequired, Withheld, Rejected, Capacity
}

public sealed class DecisionClientException(DecisionClientFailure failure, HttpStatusCode? statusCode = null)
    : Exception($"Decision request failed ({failure}).") {
    public DecisionClientFailure Failure { get; } = failure;
    public HttpStatusCode? StatusCode { get; } = statusCode;
}

public sealed class DecisionHttpClient {
    private const int MaximumInputCharacters = 32768;
    private const int MaximumBodyBytes = 1024 * 1024;
    private const string KeyHeader = "Idempotency-Key";
    private readonly HttpClient http;
    private readonly Uri endpoint;
    private readonly Func<DecisionTarget, CancellationToken, ValueTask<DecisionClientAuthority>> resolve;
    private readonly Lock gate = new();
    private readonly Dictionary<Key, Flight> active = [];
    private readonly int maximumFlights;
    private readonly int maximumWaiters;
    private readonly TimeProvider clock;
    private readonly TimeSpan timeout;

    public DecisionHttpClient(HttpClient http,
        Func<DecisionTarget, CancellationToken, ValueTask<DecisionClientAuthority>> resolve,
        int maximumFlights = 32, int maximumWaiters = 64, TimeSpan? timeout = null, TimeProvider? clock = null) {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentNullException.ThrowIfNull(resolve);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumFlights);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximumWaiters);
        this.timeout = timeout ?? TimeSpan.FromMinutes(2);
        if (this.timeout <= TimeSpan.Zero || this.timeout > TimeSpan.FromMinutes(30)) {
            throw new ArgumentOutOfRangeException(nameof(timeout));
        }
        var origin = http.BaseAddress ?? throw new ArgumentException("A dedicated API base address is required.", nameof(http));
        endpoint = new(origin, "api/decisions");
        this.http = http;
        this.resolve = resolve;
        this.maximumFlights = maximumFlights;
        this.maximumWaiters = maximumWaiters;
        this.clock = clock ?? TimeProvider.System;
    }

    public async Task<DecisionResult> InvokeAsync(DecisionClientRequest request, bool shareInFlight = false,
        Guid? idempotencyKey = null, CancellationToken cancellationToken = default) {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (idempotencyKey == Guid.Empty || request.Target is null || request.Target.ProviderProfileId == Guid.Empty ||
            !DecisionModelPolicy.ValidModel(request.Target.Model) || !Enum.IsDefined(request.Target.Protocol) ||
            string.IsNullOrWhiteSpace(request.Input) || request.Input.Length > MaximumInputCharacters ||
            request.Instructions?.Length > DecisionQuestionPolicy.MaximumText) {
            throw new ArgumentException("Invalid decision target, input or operation key.");
        }
        DecisionQuestionPolicy.Validate(request.Questions);
        var body = JsonSerializer.Serialize(request, JsonSerializerOptions.Web);
        if (Encoding.UTF8.GetByteCount(body) > MaximumBodyBytes) {
            throw new ArgumentException("Decision payload exceeds the client limit.", nameof(request));
        }
        var snapshot = JsonSerializer.Deserialize<DecisionClientRequest>(body, JsonSerializerOptions.Web)!;
        DecisionQuestionPolicy.Validate(snapshot.Questions);
        var authority = await resolve(snapshot.Target, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (authority.DataSetId == Guid.Empty || authority.CredentialId == Guid.Empty || authority.AccountId == Guid.Empty ||
            authority.SessionId == Guid.Empty || authority.PayerId == Guid.Empty || authority.AuthorizationStamp == Guid.Empty ||
            authority.ProfileRevision < 0 || authority.PolicyRevision < 0) {
            throw new UnauthorizedAccessException("A current decision identity is required.");
        }
        var key = new Key(authority, idempotencyKey, body);
        byte[] response;
        if (shareInFlight) {
            response = await JoinAsync(key, snapshot.Target, cancellationToken).ConfigureAwait(false);
        } else {
            using var deadline = new CancellationTokenSource(timeout, clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(deadline.Token, cancellationToken);
            response = await SendAsync(key, snapshot.Target, null, linked.Token).ConfigureAwait(false);
        }
        DecisionResult? result;
        try {
            result = JsonSerializer.Deserialize<DecisionResult>(response, JsonSerializerOptions.Web);
        } catch (Exception error) when (error is JsonException or ArgumentException) {
            throw new DecisionInvocationException(DecisionFailureKind.InvalidResponse, DecisionDelivery.ResponseReceived);
        }
        if (result is null || result.OperationId == Guid.Empty || result.Target != snapshot.Target ||
            result.Answers is null || result.Answers.Count != snapshot.Questions.Count ||
            !result.Answers.Zip(snapshot.Questions, ValidAnswer).All(valid => valid)) {
            throw new DecisionInvocationException(DecisionFailureKind.InvalidResponse, DecisionDelivery.ResponseReceived);
        }
        await RequireCurrentAsync(snapshot.Target, authority, cancellationToken).ConfigureAwait(false);
        return result;
    }

    private async Task<byte[]> JoinAsync(Key key, DecisionTarget target, CancellationToken token) {
        Flight flight;
        lock (gate) {
            if (!active.TryGetValue(key, out flight!)) {
                if (active.Count >= maximumFlights) {
                    throw new DecisionClientException(DecisionClientFailure.Capacity);
                }
                flight = new(owner => TransferAsync(key, target, owner));
                active.Add(key, flight);
            }
            if (flight.Waiters >= maximumWaiters) {
                throw new DecisionClientException(DecisionClientFailure.Capacity);
            }
            flight.Waiters++;
        }
        try {
            var response = await flight.Work.Value.WaitAsync(timeout, clock, token).ConfigureAwait(false);
            response.Failure?.Throw();
            return response.Payload!;
        } finally {
            lock (gate) {
                flight.Waiters--;
            }
        }
    }

    private async Task<Transfer> TransferAsync(Key key, DecisionTarget target, Flight owner) {
        try {
            using var deadline = new CancellationTokenSource(timeout, clock);
            return new(await SendAsync(key, target, owner, deadline.Token).ConfigureAwait(false), null);
        } catch (Exception failure) {
            // A transfer can outlive every waiter. Keep failures observed without retrying the request.
            return new(null, ExceptionDispatchInfo.Capture(failure));
        } finally {
            lock (gate) {
                if (active.TryGetValue(key, out var current) && current == owner) {
                    active.Remove(key);
                }
            }
        }
    }

    private async Task<byte[]> SendAsync(Key key, DecisionTarget target, Flight? owner, CancellationToken token) {
        using var message = new HttpRequestMessage(HttpMethod.Post, endpoint) {
            Content = new StringContent(key.Body, Encoding.UTF8, "application/json")
        };
        if (http.DefaultRequestHeaders.Contains(KeyHeader)) {
            throw new InvalidOperationException("Supply an operation key per request, never as a default HTTP header.");
        }
        if (key.IdempotencyKey is { } id) {
            message.Headers.Add(KeyHeader, id.ToString("D"));
        }
        await RequireCurrentAsync(target, key.Authority, token).ConfigureAwait(false);
        if (owner is not null) {
            lock (gate) {
                if (owner.Waiters == 0) {
                    throw new OperationCanceledException("No callers remain before dispatch.");
                }
            }
        }
        try {
            using var response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            await response.Content.LoadIntoBufferAsync(MaximumBodyBytes, token).ConfigureAwait(false);
            var payload = await response.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false);
            if (response.StatusCode != HttpStatusCode.OK) {
                throw new DecisionClientException(Classify(response.StatusCode, payload), response.StatusCode);
            }
            return payload;
        } catch (Exception error) when (error is HttpRequestException or IOException ||
            error is OperationCanceledException && !token.IsCancellationRequested) {
            throw new DecisionClientException(DecisionClientFailure.ReconciliationRequired);
        }
    }

    private async ValueTask RequireCurrentAsync(DecisionTarget target, DecisionClientAuthority expected, CancellationToken token) {
        token.ThrowIfCancellationRequested();
        if (await resolve(target, token).ConfigureAwait(false) != expected) {
            throw new UnauthorizedAccessException("Decision authority or policy changed.");
        }
        token.ThrowIfCancellationRequested();
    }

    private static DecisionClientFailure Classify(HttpStatusCode status, byte[] body) {
        var unknown = (int)status is < 400 or >= 500 || status is HttpStatusCode.Conflict or HttpStatusCode.RequestTimeout
            ? DecisionClientFailure.ReconciliationRequired : DecisionClientFailure.Rejected;
        try {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("errors", out var errors) ||
                errors.ValueKind != JsonValueKind.Array || errors.GetArrayLength() == 0 ||
                errors[0].ValueKind != JsonValueKind.Object || !errors[0].TryGetProperty("code", out var code) ||
                code.ValueKind != JsonValueKind.String) {
                return unknown;
            }
            return code.GetString() switch {
                "decisions.in-progress" => DecisionClientFailure.InProgress,
                "decisions.already-completed" => DecisionClientFailure.AlreadyCompleted,
                "decisions.idempotency-conflict" => DecisionClientFailure.IdempotencyConflict,
                "decisions.reconciliation-required" => DecisionClientFailure.ReconciliationRequired,
                "decisions.result-withheld" => DecisionClientFailure.Withheld,
                _ => unknown
            };
        } catch (JsonException) {
            return unknown;
        }
    }

    private static bool ValidAnswer(DecisionAnswer answer, DecisionQuestion question) =>
        answer is not null && answer.Id == question.Id && answer.Kind == question.Kind &&
        (answer.Kind switch {
            DecisionQuestionKind.Predicate => answer is { Probability: >= 0 and <= 1, Choice: null, Score: null },
            DecisionQuestionKind.Choice => answer is { Probability: null, Score: null } &&
                question.Options!.Any(option => option.Id == answer.Choice),
            DecisionQuestionKind.Score => answer is { Probability: null, Choice: null, Score: >= 0 } &&
                answer.Score <= question.Options!.Count - 1,
            _ => false
        });

    private readonly record struct Key(DecisionClientAuthority Authority, Guid? IdempotencyKey, string Body);
    private sealed record Transfer(byte[]? Payload, ExceptionDispatchInfo? Failure);
    private sealed class Flight {
        public Flight(Func<Flight, Task<Transfer>> start) => Work = new(() => start(this));

        public int Waiters { get; set; }
        public Lazy<Task<Transfer>> Work { get; }
    }
}
