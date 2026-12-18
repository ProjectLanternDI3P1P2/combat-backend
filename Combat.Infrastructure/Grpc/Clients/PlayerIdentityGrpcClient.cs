extern alias PlayerContracts;

using Combat.Application.Exceptions;
using Combat.Application.Ports;
using Combat.Infrastructure.Grpc.Configuration;
using Grpc.Core;
using Microsoft.Extensions.Options;
using PlayerContracts::Player.Contracts.V1;

namespace Combat.Infrastructure.Grpc.Clients;

/// <summary>Resolves the Player id of a Gateway user through Player's identity service (internal gRPC).</summary>
public sealed class PlayerIdentityGrpcClient(
    PlayerIdentityService.PlayerIdentityServiceClient client,
    IOptions<PlayerGrpcClientOptions> options
) : IPlayerIdentityClient
{
    public async Task<Guid?> ResolvePlayerIdAsync(
        string externalUserId,
        CancellationToken cancellationToken
    )
    {
        try
        {
            ResolvePlayerIdReply reply = await client.ResolvePlayerIdAsync(
                new ResolvePlayerIdRequest { ExternalUserId = externalUserId },
                new CallOptions(
                    deadline: DateTime.UtcNow.AddSeconds(options.Value.TimeoutSeconds),
                    cancellationToken: cancellationToken
                )
            );
            return Guid.TryParse(reply.PlayerId, out Guid playerId) ? playerId : null;
        }
        catch (RpcException exception) when (exception.StatusCode == StatusCode.NotFound)
        {
            return null;
        }
        catch (RpcException exception)
            when (exception.StatusCode
                    is StatusCode.Unavailable
                        or StatusCode.DeadlineExceeded
                        or StatusCode.Internal
                        or StatusCode.Unknown
            )
        {
            throw new ExternalServiceUnavailableException("Player", exception);
        }
    }
}
