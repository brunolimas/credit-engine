using System.Collections.ObjectModel;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace CreditEngine.Core;

// Fictional scenario units, NOT real currency, borrower data, or underwriting.
public sealed record Scenario(decimal CapacityUnits, decimal CommittedUnits, decimal RequestedUnits, int Cycles);

public sealed record Policy(string Version, decimal MaxUtilization, decimal MaxRequest, int MaxCycles);

public sealed record RuleTrace(string Code, bool Passed, decimal Actual, decimal Limit);
public sealed record ScheduleIllustration(decimal RegularUnits, decimal LastCycleUnits, decimal TotalUnits, int Cycles);
public sealed record Decision(string PolicyVersion, string ReplayKey, string Outcome,
    IReadOnlyList<RuleTrace> Rules, ScheduleIllustration? Illustration);
public sealed record ShadowComparison(Decision Baseline, Decision Candidate, bool OutcomeChanged);

public sealed class ScenarioValidationException(IReadOnlyDictionary<string, string> errors)
    : Exception("The synthetic scenario is invalid.")
{
    public IReadOnlyDictionary<string, string> Errors { get; } = errors;
}

public interface IPolicyCatalog
{
    Policy Resolve(string version);
}

public sealed class ImmutablePolicyCatalog : IPolicyCatalog
{
    // Historical versions remain available for replay. Replace neither object in place.
    private static readonly IReadOnlyDictionary<string, Policy> Policies =
        new ReadOnlyDictionary<string, Policy>(new Dictionary<string, Policy>(StringComparer.Ordinal) {
            ["baseline-v1"] = new("baseline-v1", 0.60m, 10000m, 24),
            ["candidate-v2"] = new("candidate-v2", 0.50m, 8000m, 18)
        });

    public Policy Resolve(string version) => Policies.TryGetValue(version, out var policy)
        ? policy : throw new KeyNotFoundException("Unknown synthetic policy version.");
}

// Domain policy evaluation is independent of HTTP, clocks, random numbers, storage and logs.
public static class DecisionRules
{
    public static Decision Evaluate(Scenario scenario, Policy policy)
    {
        Validate(scenario);
        // Illustrative no-interest allocation; cent remainder is assigned to final cycle.
        var regular = decimal.Floor(scenario.RequestedUnits / scenario.Cycles * 100m) / 100m;
        var last = scenario.RequestedUnits - regular * (scenario.Cycles - 1);
        var illustration = new ScheduleIllustration(regular, last, scenario.RequestedUnits, scenario.Cycles);
        // Compare exact amounts, not rounded ratios; final cycle is the most restrictive.
        var utilizationAmount = scenario.CommittedUnits + last;
        var utilizationLimit = scenario.CapacityUnits * policy.MaxUtilization;
        IReadOnlyList<RuleTrace> rules = Array.AsReadOnly(new RuleTrace[] {
            new("CYCLE_LIMIT", scenario.Cycles <= policy.MaxCycles, scenario.Cycles, policy.MaxCycles),
            new("REQUEST_LIMIT", scenario.RequestedUnits <= policy.MaxRequest, scenario.RequestedUnits, policy.MaxRequest),
            new("CAPACITY_LIMIT", utilizationAmount <= utilizationLimit, utilizationAmount, utilizationLimit)
        });
        var accepted = rules.All(rule => rule.Passed);
        return new Decision(policy.Version, Fingerprint(scenario, policy),
            accepted ? "SIMULATED_PASS" : "SIMULATED_FAIL", rules, accepted ? illustration : null);
    }

    private static void Validate(Scenario input)
    {
        var errors = new Dictionary<string, string>();
        ValidateUnits("capacityUnits", input.CapacityUnits, 0.01m, 1_000_000m, errors);
        ValidateUnits("committedUnits", input.CommittedUnits, 0m, 1_000_000m, errors);
        ValidateUnits("requestedUnits", input.RequestedUnits, 0.01m, 1_000_000m, errors);
        if (input.Cycles is < 1 or > 120) errors["cycles"] = "Expected 1–120 synthetic cycles.";
        if (errors.Count > 0) throw new ScenarioValidationException(new ReadOnlyDictionary<string, string>(errors));
    }

    private static void ValidateUnits(string field, decimal value, decimal min, decimal max,
        Dictionary<string, string> errors)
    {
        if (value < min || value > max || decimal.Round(value, 2) != value)
            errors[field] = $"Expected {min.ToString(CultureInfo.InvariantCulture)}–{max.ToString(CultureInfo.InvariantCulture)} fictional units with at most two decimal places.";
    }

    private static string Fingerprint(Scenario scenario, Policy policy)
    {
        // Explicit schema and invariant decimal representation; never depend on JSON serializer ordering.
        var canonical = FormattableString.Invariant(
            $"synthetic-decision-v1|{policy.Version}|{policy.MaxUtilization:G29}|{policy.MaxRequest:G29}|{policy.MaxCycles}|{scenario.CapacityUnits:G29}|{scenario.CommittedUnits:G29}|{scenario.RequestedUnits:G29}|{scenario.Cycles}");
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(canonical))).ToLowerInvariant();
    }
}

// Application orchestration depends on a policy port, not any persistence implementation.
public sealed class SimulationService(IPolicyCatalog policies)
{
    public Decision Evaluate(Scenario scenario, string version) =>
        DecisionRules.Evaluate(scenario, policies.Resolve(version));

    public ShadowComparison Compare(Scenario scenario)
    {
        var baseline = Evaluate(scenario, "baseline-v1");
        var candidate = Evaluate(scenario, "candidate-v2");
        return new(baseline, candidate, baseline.Outcome != candidate.Outcome);
    }
}
