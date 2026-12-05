namespace Resurgence.Services.Mocks;

/// <summary>No downtime is announced.</summary>
public sealed class MockMaintenanceService : IMaintenanceService
{
    public Task<PlannedMaintenance?> GetAsync() => Task.FromResult<PlannedMaintenance?>(null);
}
