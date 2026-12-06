using Microsoft.Extensions.Options;

namespace Celd.Api.Application;

/// <summary>
/// BR-RES-010 (Day 7 R2): every Reservations:ExpirySweepSeconds, closes Reserved reservations whose
/// pickup window has passed. It runs once at startup too, so a server that was down still catches up.
/// A reservation can therefore stay Reserved for up to one sweep interval past its deadline (default 5 minutes).
/// </summary>
public sealed class ReservationExpiryWorker(
    IServiceScopeFactory scopes, IOptions<ReservationPolicyOptions> options, ILogger<ReservationExpiryWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(1, options.Value.ExpirySweepSeconds));
        using var timer = new PeriodicTimer(interval);
        do
        {
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var expired = await scope.ServiceProvider.GetRequiredService<ReservationService>().ExpireOverdueAsync(stoppingToken);
                if (expired > 0)
                {
                    logger.LogInformation("Expired {Count} reservation(s) not picked up within {Hours} hours.", expired, options.Value.PickupWindowHours);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A failed sweep (for example the database is briefly unreachable) is retried next interval.
                logger.LogWarning(ex, "Reservation expiry sweep failed; retrying in {Interval}.", interval);
            }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
