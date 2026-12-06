using System.Net;
using System.Net.Http.Json;
using Celd.Api.Application;
using Celd.Api.Domain;
using Celd.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit.Abstractions;

namespace Celd.Tests.Integration;

/// <summary>
/// SRS v1.2 rules approved 2026-12-06 (Day 7 R1/R2), through the real HTTP pipeline on PostgreSQL.
/// These replace the Day 7 FINDING tests, which recorded the old, unlimited behaviour.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class ReservationRulesTests(PostgresFixture postgres, ITestOutputHelper output) : IntegrationTestBase(postgres)
{
    // ---------------- R1 / BR-RES-009 ----------------

    [Fact] // IT-POL-01 — R1 mitigated: one student can no longer hold every item
    public async Task Student_cannot_hold_more_than_two_active_reservations()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var student2 = await SignedInAsync(TestUsers.Student2);

        await ReserveOkAsync(student1, await ItemIdAsync("CAM-001"));
        await ReserveOkAsync(student1, await ItemIdAsync("CAM-002"));
        var third = await student1.PostAsync("/api/reservations", new { equipmentItemId = await ItemIdAsync("AUD-001") });

        Assert.Equal("reservation_limit_reached", await AssertProblemAsync(third, HttpStatusCode.Conflict, "Conflict"));
        var left = (await student2.Http.GetFromJsonAsync<PagedResult<EquipmentSummaryDto>>("/api/equipment?available=true"))!;
        output.WriteLine($"student1 holds 2 items; still available to student2: {left.TotalCount}");
        Assert.Equal(5, left.TotalCount);
    }

    [Fact] // IT-POL-02 — the cap holds under concurrency, enforced by a row lock in the same transaction
    public async Task Parallel_requests_from_one_student_cannot_exceed_the_cap()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var items = (await student1.Http.GetFromJsonAsync<PagedResult<EquipmentSummaryDto>>("/api/equipment?pageSize=100"))!.Items;

        var responses = await Task.WhenAll(items.Select(i => student1.PostAsync("/api/reservations", new { equipmentItemId = i.Id })));

        output.WriteLine(string.Join(", ", responses.Select(r => (int)r.StatusCode)));
        Assert.Equal(2, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));

        var studentId = await UserIdAsync(TestUsers.Student1);
        await using var db = NewDb();
        Assert.Equal(2, await db.Reservations.CountAsync(r => r.StudentId == studentId && r.Status == ReservationStatus.Reserved));
    }

    // ---------------- R2 / BR-RES-011 ----------------

    [Fact] // IT-POL-03 — R2 cycling mitigated: re-reserving a just-cancelled item waits 10 minutes
    public async Task Reserve_cancel_cycling_on_the_same_item_is_stopped_for_ten_minutes()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var itemId = await ItemIdAsync("PRJ-001");

        var r = await ReserveOkAsync(student1, itemId);
        Assert.Equal(HttpStatusCode.OK, (await student1.PostAsync($"/api/reservations/{r.Id}/cancel")).StatusCode);

        var again = await student1.PostAsync("/api/reservations", new { equipmentItemId = itemId });
        Assert.Equal("cooldown_active", await AssertProblemAsync(again, HttpStatusCode.Conflict, "Conflict"));

        // Ten minutes later (the cancellation is moved 11 minutes into the past).
        await using (var db = NewDb())
        {
            await db.HistoryEvents.Where(h => h.ReservationId == r.Id && h.EventType == "Cancelled")
                .ExecuteUpdateAsync(s => s.SetProperty(h => h.OccurredAtUtc, DateTime.UtcNow.AddMinutes(-11)));
        }

        await ReserveOkAsync(student1, itemId);
    }

    // ---------------- R2 / BR-RES-010 ----------------

    [Fact] // IT-POL-04 — R2 abandonment mitigated: an unclaimed reservation expires and frees the item
    public async Task Reservation_not_picked_up_in_48_hours_expires_and_the_item_is_free_again()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var student2 = await SignedInAsync(TestUsers.Student2);
        var itemId = await ItemIdAsync("PRJ-001");
        var abandoned = await ReserveOkAsync(student1, itemId);
        var fresh = await ReserveOkAsync(student1, await ItemIdAsync("CAM-001"));
        Assert.NotNull(abandoned.PickupByUtc);

        await BackdateAsync(abandoned.Id, TimeSpan.FromHours(49));
        await BackdateAsync(fresh.Id, TimeSpan.FromHours(47));
        Assert.Equal(1, await RunExpiryAsync());

        var after = (await student1.Http.GetFromJsonAsync<ReservationDto>($"/api/reservations/{abandoned.Id}"))!;
        Assert.Equal("Expired", after.Status);
        Assert.False(after.IsActive);
        Assert.Null(after.PickupByUtc);
        Assert.Equal("Reserved", (await student1.Http.GetFromJsonAsync<ReservationDto>($"/api/reservations/{fresh.Id}"))!.Status);

        var history = (await student1.Http.GetFromJsonAsync<List<HistoryEventDto>>($"/api/reservations/{abandoned.Id}/history"))!;
        Assert.Equal(new[] { "Created", "Expired" }, history.Select(h => h.EventType));
        Assert.Equal("System", history[1].ActorName);
        Assert.Null(history[1].ActorId);

        await ReserveOkAsync(student2, itemId);
        var staff = await SignedInAsync(TestUsers.Staff);
        var expiredQueue = (await staff.Http.GetFromJsonAsync<List<ReservationDto>>("/api/staff/reservations?status=Expired"))!;
        Assert.Equal(abandoned.Id, Assert.Single(expiredQueue).Id);
    }

    [Fact] // IT-POL-05 — the background job does it on its own, with no request involved
    public async Task Expiry_worker_expires_overdue_reservations_automatically()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var r = await ReserveOkAsync(student1, await ItemIdAsync("PRJ-001"));
        await BackdateAsync(r.Id, TimeSpan.FromHours(49));

        await Factory.DisposeAsync();
        Factory = new CeldApiFactory(ConnectionString, new Dictionary<string, string?> { ["Reservations:ExpirySweepSeconds"] = "1" });
        _ = Factory.Server; // the worker runs at startup and then every second

        ReservationStatus status = ReservationStatus.Reserved;
        for (var i = 0; i < 50 && status == ReservationStatus.Reserved; i++)
        {
            await Task.Delay(200);
            await using var db = NewDb();
            status = await db.Reservations.Where(x => x.Id == r.Id).Select(x => x.Status).SingleAsync();
        }

        Assert.Equal(ReservationStatus.Expired, status);
    }

    [Fact] // IT-POL-06 — the new rule's history write is atomic too (BR-RES-004), and it has a migration
    public async Task Expired_history_event_has_no_human_actor_in_the_database()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var r = await ReserveOkAsync(student1, await ItemIdAsync("PRJ-001"));
        await BackdateAsync(r.Id, TimeSpan.FromHours(49));
        await RunExpiryAsync();

        await using var db = NewDb();
        var expired = await db.HistoryEvents.SingleAsync(h => h.ReservationId == r.Id && h.EventType == "Expired");
        Assert.Null(expired.ActorId);
        Assert.Equal(ReservationStatus.Expired, expired.ResultingStatus);
        Assert.Contains("20261206", string.Join(",", await db.Database.GetAppliedMigrationsAsync()));
    }

    private async Task BackdateAsync(Guid reservationId, TimeSpan age)
    {
        await using var db = NewDb();
        await db.Reservations.Where(x => x.Id == reservationId)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.CreatedAtUtc, DateTime.UtcNow - age));
    }

    private async Task<int> RunExpiryAsync()
    {
        await using var scope = Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<ReservationService>().ExpireOverdueAsync(CancellationToken.None);
    }
}
