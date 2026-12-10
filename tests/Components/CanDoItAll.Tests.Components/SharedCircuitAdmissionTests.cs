using CanDoItAll.Web.Collaboration;

namespace CanDoItAll.Tests.Components;

public sealed class SharedCircuitAdmissionTests {
    [Fact]
    public async Task A_later_browser_event_cannot_overtake_validation_and_can_complete_the_previous_handler() {
        var firstCheck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var browserReply = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var validations = 0;
        var received = new List<int>();
        var circuit = new SharedCircuitAdmission(() => ++validations == 1 ? firstCheck.Task : Task.FromResult(true));

        var first = circuit.DispatchAsync(() => {
            received.Add(1);
            return browserReply.Task;
        });
        var second = circuit.DispatchAsync(() => {
            received.Add(2);
            browserReply.SetResult();
            return Task.CompletedTask;
        });
        Assert.Equal(1, validations);
        Assert.Empty(received);
        firstCheck.SetResult(true);
        await Task.WhenAll(first, second).WaitAsync(TestContextTimeout);
        Assert.Equal([1, 2], received);
        Assert.Equal(2, validations);
    }

    [Fact]
    public async Task Denial_and_handler_failure_leave_the_next_event_subject_to_its_own_check() {
        var validations = 0;
        var circuit = new SharedCircuitAdmission(() => Task.FromResult(++validations > 1));
        await circuit.DispatchAsync(() => throw new InvalidOperationException("Denied activity ran."));
        var failure = new FormatException();
        var observed = await Assert.ThrowsAsync<FormatException>(() => circuit.DispatchAsync(() => throw failure));
        Assert.Same(failure, observed);
        var dispatched = false;
        await circuit.DispatchAsync(() => {
            dispatched = true;
            return Task.CompletedTask;
        }).WaitAsync(TestContextTimeout);
        Assert.True(dispatched);
        Assert.Equal(3, validations);
    }

    private static readonly TimeSpan TestContextTimeout = TimeSpan.FromSeconds(10);
}
