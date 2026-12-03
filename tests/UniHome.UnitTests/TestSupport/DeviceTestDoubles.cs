using UniHome.Application.Devices.Abstractions;
using UniHome.Domain.Devices;

namespace UniHome.UnitTests.TestSupport;

internal sealed class FakeDevicePushTokenRepository : IDevicePushTokenRepository
{
    public Dictionary<string, DevicePushToken> Items { get; } = new(StringComparer.Ordinal);

    public Task UpsertAsync(DevicePushToken pushToken, CancellationToken cancellationToken = default)
    {
        Items[pushToken.Token] = pushToken;
        return Task.CompletedTask;
    }

    public Task RemoveAsync(Guid accountId, string token, CancellationToken cancellationToken = default)
    {
        if (Items.TryGetValue(token, out var existing) && existing.AccountId == accountId)
        {
            Items.Remove(token);
        }

        return Task.CompletedTask;
    }

    public Task RemoveAllForAccountAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        foreach (var token in Items.Values.Where(item => item.AccountId == accountId).Select(item => item.Token).ToArray())
        {
            Items.Remove(token);
        }

        return Task.CompletedTask;
    }

    public Task RemoveTokensAsync(IReadOnlyCollection<string> tokens, CancellationToken cancellationToken = default)
    {
        foreach (var token in tokens)
        {
            Items.Remove(token);
        }

        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<DevicePushToken>> ListByAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<DevicePushToken>>(Items.Values
            .Where(item => item.AccountId == accountId)
            .OrderByDescending(item => item.UpdatedAt)
            .ToArray());
}

internal sealed class CapturingPushNotificationQueue : IPushNotificationQueue
{
    public List<PushNotificationJob> Jobs { get; } = [];

    public bool TryEnqueue(PushNotificationJob job)
    {
        Jobs.Add(job);
        return true;
    }
}

internal sealed class FakePushNotificationSender : IPushNotificationSender
{
    public List<PushMessage> Sent { get; } = [];

    public HashSet<string> UnregisteredTokens { get; } = new(StringComparer.Ordinal);

    public Task<PushSendResult> SendAsync(
        IReadOnlyList<PushMessage> messages,
        CancellationToken cancellationToken = default)
    {
        Sent.AddRange(messages);
        return Task.FromResult(new PushSendResult(messages
            .Select(message => message.Token)
            .Where(UnregisteredTokens.Contains)
            .ToArray()));
    }
}
