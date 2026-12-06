using Celd.Api.Data;
using Celd.Api.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace Celd.Api.Application;

/// <summary>
/// SRS v1.2 business rules approved on 2026-12-06 (Day 7 risks R1 and R2, docs/day7-risk-register.md §3).
/// Bound from the "Reservations" configuration section.
/// </summary>
public sealed class ReservationPolicyOptions
{
    /// <summary>BR-RES-009 (R1): at most this many active (Reserved + CheckedOut) reservations per student.</summary>
    public int MaxActivePerStudent { get; set; } = 2;

    /// <summary>BR-RES-010 (R2): a Reserved reservation not picked up within this many hours expires.</summary>
    public int PickupWindowHours { get; set; } = 48;

    /// <summary>BR-RES-011 (R2): after cancelling, the same student must wait this long to reserve the same item again.</summary>
    public int CancelCooldownMinutes { get; set; } = 10;

    /// <summary>How often the background job looks for expired reservations.</summary>
    public int ExpirySweepSeconds { get; set; } = 300;
}

/// <summary>
/// The Day 7 reservation rules, kept out of CentralApplicationService (ADR-005). ReservationService calls
/// <see cref="CheckNewReservationAsync"/> inside the transaction that holds the student's lock, so the
/// counts it reads cannot change before the insert commits.
/// </summary>
public sealed class ReservationPolicy(CeldDbContext db, IOptions<ReservationPolicyOptions> options)
{
    public ReservationPolicyOptions Options => options.Value;

    public TimeSpan PickupWindow => TimeSpan.FromHours(Options.PickupWindowHours);

    /// <summary>When a Reserved reservation created at <paramref name="createdAtUtc"/> expires.</summary>
    public DateTime PickupDeadline(DateTime createdAtUtc) => createdAtUtc + PickupWindow;

    public async Task<OperationError?> CheckNewReservationAsync(Guid studentId, Guid itemId, DateTime nowUtc, CancellationToken ct)
    {
        // BR-RES-011: no reserve/cancel cycling on the same item.
        var cooldown = TimeSpan.FromMinutes(Options.CancelCooldownMinutes);
        if (cooldown > TimeSpan.Zero)
        {
            var cutoff = nowUtc - cooldown;
            var lastCancel = await db.HistoryEvents
                .Where(h => h.EventType == "Cancelled" && h.OccurredAtUtc > cutoff
                    && db.Reservations.Any(r => r.Id == h.ReservationId && r.StudentId == studentId && r.EquipmentItemId == itemId))
                .OrderByDescending(h => h.OccurredAtUtc)
                .Select(h => (DateTime?)h.OccurredAtUtc)
                .FirstOrDefaultAsync(ct);

            if (lastCancel is { } cancelledAt)
            {
                var wait = Math.Max(1, (int)Math.Ceiling((cancelledAt + cooldown - nowUtc).TotalMinutes));
                return OperationError.Conflict(
                    "cooldown_active",
                    $"You cancelled this item recently. You can reserve it again in {wait} minute{(wait == 1 ? "" : "s")}.");
            }
        }

        // BR-RES-009: no monopolizing equipment.
        var active = await db.Reservations.CountAsync(
            r => r.StudentId == studentId && (r.Status == ReservationStatus.Reserved || r.Status == ReservationStatus.CheckedOut), ct);
        if (active >= Options.MaxActivePerStudent)
        {
            return OperationError.Conflict(
                "reservation_limit_reached",
                $"You already have {active} active reservation{(active == 1 ? "" : "s")}, the most allowed at once. " +
                "Cancel one or return an item before reserving another.");
        }

        return null;
    }
}
