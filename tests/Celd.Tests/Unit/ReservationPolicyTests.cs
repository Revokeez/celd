using Celd.Api.Application;
using Celd.Api.Domain;
using Celd.Tests.Support;

namespace Celd.Tests.Unit;

/// <summary>
/// SRS v1.2 rules approved 2026-12-06 (Day 7 R1/R2), at the service level with a controlled clock.
/// Each harness call advances the clock by one minute, like a separate request.
/// </summary>
public sealed class ReservationPolicyTests : IDisposable
{
    private readonly ServiceHarness _h = new();

    public void Dispose() => _h.Dispose();

    // ---------------- BR-RES-009: at most 2 active reservations per student (R1) ----------------

    [Fact] // UT-POL-01
    public async Task Third_active_reservation_is_refused_and_other_students_are_unaffected()
    {
        Assert.True((await Reserve(_h.Student1, _h.ItemA)).Succeeded);
        Assert.True((await Reserve(_h.Student1, _h.ItemB)).Succeeded);

        var third = await Reserve(_h.Student1, _h.ItemC);

        Assert.Equal("reservation_limit_reached", third.Error!.Code);
        Assert.Equal(ErrorKind.Conflict, third.Error.Kind);
        Assert.True((await Reserve(_h.Student2, _h.ItemC)).Succeeded);
        Assert.Equal(3, await _h.CountAsync<Reservation>());
    }

    [Fact] // UT-POL-02 — checked-out items count; returning one frees a slot
    public async Task Checked_out_items_count_toward_the_cap_until_returned()
    {
        var a = (await Reserve(_h.Student1, _h.ItemA)).Value!;
        await Reserve(_h.Student1, _h.ItemB);
        await _h.As(_h.Staff, app => app.RecordPickupAsync(a.Id, default));

        Assert.Equal("reservation_limit_reached", (await Reserve(_h.Student1, _h.ItemC)).Error!.Code);

        await _h.As(_h.Staff, app => app.RecordReturnAsync(a.Id, default));
        Assert.True((await Reserve(_h.Student1, _h.ItemC)).Succeeded);
    }

    [Fact] // UT-POL-03 — the cap is configuration, not code
    public async Task Cap_follows_configuration()
    {
        _h.Policy.MaxActivePerStudent = 1;
        await Reserve(_h.Student1, _h.ItemA);
        Assert.Equal("reservation_limit_reached", (await Reserve(_h.Student1, _h.ItemB)).Error!.Code);
    }

    // ---------------- BR-RES-011: 10-minute cooldown after cancelling the same item (R2) ----------------

    [Fact] // UT-POL-04
    public async Task Same_student_waits_ten_minutes_before_reserving_a_cancelled_item_again()
    {
        var r = (await Reserve(_h.Student1, _h.ItemA)).Value!;
        await _h.As(_h.Student1, app => app.CancelAsync(r.Id, default)); // cancelled at minute 2

        var tooSoon = await Reserve(_h.Student1, _h.ItemA);               // minute 3
        Assert.Equal("cooldown_active", tooSoon.Error!.Code);
        Assert.Contains("9 minutes", tooSoon.Error.Message);

        Assert.True((await Reserve(_h.Student1, _h.ItemB)).Succeeded, "Other items are not affected.");

        _h.Clock.Advance(TimeSpan.FromMinutes(8));                        // next call is minute 13: 11 minutes after
        Assert.True((await Reserve(_h.Student1, _h.ItemA)).Succeeded);
    }

    [Fact] // UT-POL-05 — the cooldown is personal: another student may take the item at once
    public async Task Cooldown_does_not_block_other_students()
    {
        var r = (await Reserve(_h.Student1, _h.ItemA)).Value!;
        await _h.As(_h.Student1, app => app.CancelAsync(r.Id, default));

        Assert.True((await Reserve(_h.Student2, _h.ItemA)).Succeeded);
    }

    [Fact] // UT-POL-06 — a completed (returned) loan is not a cancellation
    public async Task Returning_an_item_does_not_start_a_cooldown()
    {
        var r = (await Reserve(_h.Student1, _h.ItemA)).Value!;
        await _h.As(_h.Staff, app => app.RecordPickupAsync(r.Id, default));
        await _h.As(_h.Staff, app => app.RecordReturnAsync(r.Id, default));

        Assert.True((await Reserve(_h.Student1, _h.ItemA)).Succeeded);
    }

    // ---------------- BR-RES-010: Reserved expires after 48 hours without pickup (R2) ----------------

    [Fact] // UT-POL-07
    public async Task Reservation_not_picked_up_within_48_hours_expires_and_frees_the_item()
    {
        var r = (await Reserve(_h.Student1, _h.ItemA)).Value!;
        Assert.Equal(r.CreatedAtUtc.AddHours(48), r.PickupByUtc);

        _h.Clock.Advance(TimeSpan.FromHours(47));
        Assert.Equal(0, await _h.RunExpiryAsync());

        _h.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, await _h.RunExpiryAsync());

        var stored = await _h.LoadAsync(r.Id);
        Assert.Equal(ReservationStatus.Expired, stored.Status);
        var expiredEvent = stored.History.OrderBy(e => e.OccurredAtUtc).Last();
        Assert.Equal("Expired", expiredEvent.EventType);
        Assert.Null(expiredEvent.ActorId); // made by the system, not a person

        Assert.True((await _h.As(null, app => app.GetEquipmentAsync(_h.ItemA.Id, default))).Value!.IsAvailable);
        Assert.True((await Reserve(_h.Student2, _h.ItemA)).Succeeded);
    }

    [Fact] // UT-POL-08 — picked-up items never expire, and Expired is final
    public async Task Checked_out_reservations_do_not_expire_and_expired_ones_cannot_change()
    {
        var picked = (await Reserve(_h.Student1, _h.ItemA)).Value!;
        var left = (await Reserve(_h.Student1, _h.ItemB)).Value!;
        await _h.As(_h.Staff, app => app.RecordPickupAsync(picked.Id, default));

        _h.Clock.Advance(TimeSpan.FromDays(10));
        Assert.Equal(1, await _h.RunExpiryAsync());

        Assert.Equal(ReservationStatus.CheckedOut, (await _h.LoadAsync(picked.Id)).Status);
        Assert.Equal("invalid_transition", (await _h.As(_h.Student1, app => app.CancelAsync(left.Id, default))).Error!.Code);
        Assert.Equal("invalid_transition", (await _h.As(_h.Staff, app => app.RecordPickupAsync(left.Id, default))).Error!.Code);
        Assert.Equal(0, await _h.RunExpiryAsync()); // running again changes nothing
    }

    [Fact] // UT-POL-09 — an expired reservation no longer counts toward the cap
    public async Task Expired_reservations_free_a_slot_under_the_cap()
    {
        await Reserve(_h.Student1, _h.ItemA);
        await Reserve(_h.Student1, _h.ItemB);
        _h.Clock.Advance(TimeSpan.FromHours(49));
        await _h.RunExpiryAsync();

        Assert.True((await Reserve(_h.Student1, _h.ItemC)).Succeeded);
    }

    private Task<OperationResult<ReservationDto>> Reserve(User student, EquipmentItem item) =>
        _h.As(student, app => app.ReserveAsync(item.Id, default));
}
