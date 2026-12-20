namespace Combat.Application.Ports;

/// <summary>Application port for the Player operation <c>ResolvePlayerId</c>.</summary>
public interface IPlayerIdentityClient
{
    /// <summary>The Player id of the Gateway user (<c>X-User-Id</c>); null when Player does not know it.</summary>
    /// <exception cref="Exceptions.ExternalServiceUnavailableException">The Player service cannot be reached.</exception>
    Task<Guid?> ResolvePlayerIdAsync(string externalUserId, CancellationToken cancellationToken);
}
