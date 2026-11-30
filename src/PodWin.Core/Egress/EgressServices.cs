using System.Net;
namespace PodWin.Core;
public interface IEgressResolver { Task<IReadOnlyList<IPAddress>> ResolveAsync(string host, CancellationToken token); }
public interface IEgressConnector { Task<Stream> ConnectAsync(IPEndPoint endpoint, CancellationToken token); }
public interface ILocalAddressSource { IReadOnlyCollection<IPAddress> GetLocalAddresses(); }
public enum SandboxNetworkEvent { DestinationAdded, DestinationApproved, RelayUnavailable,
    RelayFailed, ProtocolViolation, LimitReached }
public interface ISandboxNetworkReporter { void Report(SandboxNetworkEvent networkEvent, int? errorCode); }
public sealed record EgressServices(IEgressResolver Resolver, IEgressConnector Connector, ILocalAddressSource LocalAddresses,
    TimeProvider Time, ISandboxNetworkReporter? Reporter = null);
