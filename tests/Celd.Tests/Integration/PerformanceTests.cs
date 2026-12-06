using System.Diagnostics;
using System.Net;
using Celd.Api.Domain;
using Celd.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Xunit.Abstractions;

namespace Celd.Tests.Integration;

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
