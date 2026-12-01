using UniHome.Application.AdminAudit.Abstractions;
using UniHome.Domain.AdminAudit;

namespace UniHome.UnitTests.TestSupport;

internal sealed class FakeAdminAuditRepository : IAdminAuditRepository
{
    public List<AdminAuditEntry> Items { get; } = [];

    public Exception? FailWith { get; set; }

    public Task AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
    {
        if (FailWith is not null)
        {
            // Igual que el adaptador real: una falla nunca se propaga.
            return Task.CompletedTask;
        }

        Items.Add(entry);
        return Task.CompletedTask;
    }
}
