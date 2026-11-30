using UniHome.Application.AdminAudit.Abstractions;
using UniHome.Domain.AdminAudit;

namespace UniHome.IntegrationTests.TestSupport;

public sealed class InMemoryAdminAuditRepository : IAdminAuditRepository
{
    private readonly object _gate = new();
    private readonly List<AdminAuditEntry> _entries = [];

    public IReadOnlyList<AdminAuditEntry> Items
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    public Task AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
    {
        lock (_gate)
        {
            _entries.Add(entry);
        }

        return Task.CompletedTask;
    }
}
