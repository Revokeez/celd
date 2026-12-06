using System.Reflection;
using Celd.Api.Application;
using Celd.Api.Auth;
using Celd.Api.Data;
using Microsoft.AspNetCore.Mvc;

namespace Celd.Tests.Unit;

/// <summary>
/// ADR-005 guardrails: keep CentralApplicationService a thin entry point (Day 7 risk R5) instead of a god class.
/// These run in the unit tier, so CI fails the moment a change breaks one. Raising a budget is allowed,
/// but only together with an ADR-005 update that says why (the test names the ADR so reviewers see it).
/// </summary>
public sealed class ArchitectureGuardrailTests
{
    /// <summary>One public method per use-case operation. 11 today (UC-001 to UC-005).</summary>
    private const int PublicMethodBudget = 15;

    private const int DependencyBudget = 4;

    private static readonly Type Central = typeof(CentralApplicationService);

    [Fact] // AG-01
    public void Central_service_depends_only_on_the_caller_and_domain_services()
    {
        var dependencies = Central.GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToList();

        Assert.True(dependencies.Count <= DependencyBudget,
            $"CentralApplicationService has {dependencies.Count} dependencies (budget {DependencyBudget}). Split by use case (ADR-005).");
        Assert.All(dependencies, d => Assert.True(
            d == typeof(ICurrentUserAccessor) || (d.Namespace == "Celd.Api.Application" && d.Name.EndsWith("Service")),
            $"{d.Name} is not allowed: the central service may not touch data, HTTP or configuration directly (ADR-005)."));
    }

    [Fact] // AG-02
    public void Central_service_stays_within_its_public_method_budget()
    {
        var methods = Central.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
        Assert.True(methods.Length <= PublicMethodBudget,
            $"CentralApplicationService has {methods.Length} public methods (budget {PublicMethodBudget}). See ADR-005 before raising it.");
    }

    [Fact] // AG-03 — no business state or rules: only the injected dependencies
    public void Central_service_holds_no_state_of_its_own()
    {
        var fields = Central.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        var injected = Central.GetConstructors().Single().GetParameters().Select(p => p.ParameterType).ToHashSet();
        Assert.All(fields, f => Assert.Contains(f.FieldType, injected));
    }

    [Fact] // AG-04 — Profile B single entry point: controllers never bypass the central service
    public void Controllers_do_not_call_domain_services_or_the_database_directly()
    {
        Type[] forbidden = [typeof(EquipmentService), typeof(ReservationService), typeof(HistoryOperations), typeof(CeldDbContext)];
        var controllers = typeof(CentralApplicationService).Assembly.GetTypes()
            .Where(t => typeof(ControllerBase).IsAssignableFrom(t) && !t.IsAbstract);

        Assert.All(controllers, c => Assert.All(
            c.GetConstructors().SelectMany(k => k.GetParameters()),
            p => Assert.DoesNotContain(p.ParameterType, forbidden)));
    }

    [Fact] // AG-05 — no cycles: domain services never call back into the central service
    public void Domain_services_do_not_depend_on_the_central_service()
    {
        foreach (var service in new[] { typeof(EquipmentService), typeof(ReservationService), typeof(HistoryOperations) })
        {
            Assert.DoesNotContain(Central, service.GetConstructors().SelectMany(k => k.GetParameters()).Select(p => p.ParameterType));
        }
    }
}
