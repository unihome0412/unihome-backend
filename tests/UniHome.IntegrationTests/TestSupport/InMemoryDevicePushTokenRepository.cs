using UniHome.Application.Devices.Abstractions;
using UniHome.Domain.Devices;

namespace UniHome.IntegrationTests.TestSupport;

public sealed class InMemoryDevicePushTokenRepository : IDevicePushTokenRepository
{
    private readonly object _gate = new();
    private readonly Dictionary<string, DevicePushToken> _tokens = new(StringComparer.Ordinal);

    public Task UpsertAsync(DevicePushToken pushToken, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _tokens[pushToken.Token] = pushToken;
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid accountId, string token, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            if (_tokens.TryGetValue(token, out var existing) && existing.AccountId == accountId)
            {
                _tokens.Remove(token);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveAllForAccountAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var token in _tokens.Values.Where(item => item.AccountId == accountId).Select(item => item.Token).ToArray())
            {
                _tokens.Remove(token);
            }
        }

        return Task.CompletedTask;
    }

    public Task RemoveTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            foreach (var token in tokens)
            {
                _tokens.Remove(token);
            }
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DevicePushToken>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<DevicePushToken>>(_tokens.Values
                .Where(item => item.AccountId == accountId)
                .OrderByDescending(item => item.UpdatedAt)
                .ToArray());
        }
    }

    public DevicePushToken? Find(string token)
    {
        lock (_gate)
        {
            return _tokens.GetValueOrDefault(token);
        }
    }
}
