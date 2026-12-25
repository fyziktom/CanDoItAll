using System.Net.NetworkInformation;
using CanDoItAll.AgentFramework.Core;

namespace CanDoItAll.Modules.AgentFramework;

internal sealed class InferenceNetwork : IDisposable {
    public bool OfflineRequired { get; }
    private readonly Lock sync = new();
    private long generation;
    public bool Offline { get; private set; }
    public long Generation => Interlocked.Read(ref generation);
    public event Action? Changed;

    public InferenceNetwork(bool offline) {
        OfflineRequired = offline;
        Offline = OfflineRequired || NoDefaultRoute();
        if (!OfflineRequired && AgentProviderHostCapabilities.SupportsNetworkMetadata) {
            NetworkChange.NetworkAddressChanged += ChangedAddress;
            NetworkChange.NetworkAvailabilityChanged += ChangedAvailability;
        }
    }

    private static bool NoDefaultRoute() {
        if (!AgentProviderHostCapabilities.SupportsNetworkMetadata) {
            return false;
        }
        try {
            foreach (var adapter in NetworkInterface.GetAllNetworkInterfaces()) {
                if (adapter.OperationalStatus == OperationalStatus.Up &&
                    adapter.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                    adapter.GetIPProperties().GatewayAddresses.Count != 0) {
                    return false;
                }
            }
            return true;
        } catch (Exception failure) when (failure is NetworkInformationException or PlatformNotSupportedException) {
            return false;
        }
    }

    private void ChangedAddress(object? sender, EventArgs args) => Refresh();
    private void ChangedAvailability(object? sender, NetworkAvailabilityEventArgs args) => Refresh();

    private void Refresh() {
        lock (sync) {
            Offline = NoDefaultRoute();
            Interlocked.Increment(ref generation);
        }
        Changed?.Invoke();
    }

    public void Dispose() {
        if (!OfflineRequired && AgentProviderHostCapabilities.SupportsNetworkMetadata) {
            NetworkChange.NetworkAddressChanged -= ChangedAddress;
            NetworkChange.NetworkAvailabilityChanged -= ChangedAvailability;
        }
    }
}
