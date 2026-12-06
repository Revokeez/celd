using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Celd.Api.Application;
using Celd.Api.Domain;
using Celd.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Celd.Tests.Integration;

/// <summary>
/// Executed evidence for the Day 7 risk register (docs/day7-risk-register.md).
///
/// The FINDING tests are characterization tests: they record how the system behaves TODAY under SRS v1.1.1.
/// They pass because the SRS sets no limit. They are evidence for the risk, not approval of it. When the
/// stakeholder approves a mitigation that changes the business rules (for example a per-student cap),
/// the matching test is replaced by one asserting the new rule.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class Day7FindingsTests(PostgresFixture postgres, ITestOutputHelper output) : IntegrationTestBase(postgres)
{
    [Fact] // FINDING R1 — equipment monopolization: no per-student limit exists
    public async Task Finding_R1_one_student_can_hold_every_item_at_once()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var student2 = await SignedInAsync(TestUsers.Student2);
        var items = (await student1.Http.GetFromJsonAsync<PagedResult<EquipmentSummaryDto>>("/api/equipment?pageSize=100"))!.Items;

        foreach (var item in items)
        {
            await ReserveOkAsync(student1, item.Id);
        }

        var availableToOthers = (await student2.Http.GetFromJsonAsync<PagedResult<EquipmentSummaryDto>>("/api/equipment?available=true"))!;
        output.WriteLine($"student1 holds {items.Count} of {items.Count} items; available to student2: {availableToOthers.TotalCount}");
        Assert.Equal(0, availableToOthers.TotalCount);
    }

    [Fact] // FINDING R2 — abandoned reservations and reserve/cancel cycling: no expiry, no cooldown
    public async Task Finding_R2_reserve_cancel_cycles_are_unlimited_and_reservations_never_expire()
    {
        var student1 = await SignedInAsync(TestUsers.Student1);
        var itemId = await ItemIdAsync("PRJ-001");

        for (var i = 0; i < 20; i++)
        {
            var r = await ReserveOkAsync(student1, itemId);
            Assert.Equal(HttpStatusCode.OK, (await student1.PostAsync($"/api/reservations/{r.Id}/cancel")).StatusCode);
        }

        // An abandoned reservation: backdate it 30 days. It still blocks the item; nothing releases it.
        var abandoned = await ReserveOkAsync(student1, itemId);
        await using (var db = NewDb())
        {
            await db.Reservations.Where(r => r.Id == abandoned.Id)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.CreatedAtUtc, DateTime.UtcNow.AddDays(-30)));
        }

        var student2 = await SignedInAsync(TestUsers.Student2);
        var attempt = await student2.PostAsync("/api/reservations", new { equipmentItemId = itemId });
        Assert.Equal("item_unavailable", await AssertProblemAsync(attempt, HttpStatusCode.Conflict, "Conflict"));

        await using var check = NewDb();
        var events = await check.HistoryEvents.CountAsync(h => check.Reservations.Any(r => r.Id == h.ReservationId && r.EquipmentItemId == itemId));
        output.WriteLine($"20 reserve/cancel cycles accepted; {events} history rows for one item; a 30-day-old reservation still blocks it.");
        Assert.Equal(41, events);
    }
}

/// <summary>
/// AC-16 / NFR-PERF-001 regression gate with the specified dataset (at least 50 items and 100 historical
/// reservations, Seed:PerformanceData). Runs in CI on every push. The documented measurement against the
/// production container is scripts/perf.mjs (docs/evidence/perf-*.md); this test stops a regression earlier.
/// </summary>
[Collection(PostgresCollection.Name)]
public sealed class PerformanceTests(PostgresFixture postgres, ITestOutputHelper output) : IntegrationTestBase(postgres)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(2);

    [Fact] // IT-PERF-01 — NFR-PERF-001
    public async Task Catalog_and_staff_queue_respond_within_two_seconds_on_the_performance_dataset()
    {
        await Factory.DisposeAsync();
        Factory = new CeldApiFactory(ConnectionString, new Dictionary<string, string?> { ["Seed:PerformanceData"] = "true" });
        _ = Factory.Server;

        await using (var db = NewDb())
        {
            var items = await db.EquipmentItems.CountAsync();
            var historical = await db.Reservations.CountAsync(r => r.Status == ReservationStatus.Returned || r.Status == ReservationStatus.Cancelled);
            output.WriteLine($"Dataset: {items} items, {historical} historical reservations");
            Assert.True(items >= 50 && historical >= 100, "The specified performance dataset was not seeded.");
        }

        var staff = await SignedInAsync(TestUsers.Staff);
        foreach (var path in new[] { "/api/equipment?pageSize=100", "/api/staff/reservations" })
        {
            Assert.Equal(HttpStatusCode.OK, (await staff.GetAsync(path)).StatusCode); // warm-up, ignored

            var timings = new List<double>();
            for (var i = 0; i < 10; i++)
            {
                var watch = Stopwatch.StartNew();
                var response = await staff.GetAsync(path);
                await response.Content.ReadAsByteArrayAsync();
                timings.Add(watch.Elapsed.TotalMilliseconds);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }

            output.WriteLine($"{path}: slowest {timings.Max():F1} ms, median {timings.Order().ElementAt(5):F1} ms (limit {Limit.TotalMilliseconds} ms)");
            Assert.True(timings.Max() < Limit.TotalMilliseconds, $"{path} took {timings.Max():F0} ms");
        }
    }
}
