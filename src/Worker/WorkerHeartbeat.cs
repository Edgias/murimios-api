using Microsoft.Extensions.Options;
using Npgsql;

namespace EdgIQ.MurimiOS.Worker;

/// <summary>
/// Liveness signal for container health checks. The Worker has no HTTP endpoint, so this
/// service touches <see cref="WorkerHeartbeatOptions.FilePath"/> after each successful
/// database round trip. A health check treats a file older than a few intervals as unhealthy.
/// Disabled when no file path is configured (the default outside containers).
/// </summary>
public sealed class WorkerHeartbeatOptions
{
    public const string SectionName = "Heartbeat";

    public string FilePath { get; set; } = string.Empty;
    public int IntervalSeconds { get; set; } = 30;

    public void Validate()
    {
        if (IntervalSeconds is < 5 or > 600)
            throw new InvalidOperationException("Heartbeat:IntervalSeconds must be between 5 and 600.");
    }
}

public sealed class WorkerHeartbeat(
    IOptions<WorkerHeartbeatOptions> options,
    string connectionString,
    ILogger<WorkerHeartbeat> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        WorkerHeartbeatOptions settings = options.Value;
        if (string.IsNullOrWhiteSpace(settings.FilePath)) return;
        string? directory = Path.GetDirectoryName(Path.GetFullPath(settings.FilePath));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(settings.IntervalSeconds));
        do
        {
            try
            {
                await using var connection = new NpgsqlConnection(connectionString);
                await connection.OpenAsync(stoppingToken);
                await using var command = new NpgsqlCommand("SELECT 1", connection);
                await command.ExecuteScalarAsync(stoppingToken);
                await File.WriteAllTextAsync(settings.FilePath, DateTimeOffset.UtcNow.ToString("O"), stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning(exception, "Worker heartbeat could not reach the database; heartbeat file not updated.");
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
