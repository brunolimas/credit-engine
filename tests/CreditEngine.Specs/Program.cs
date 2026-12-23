using System.Globalization;
using CreditEngine.Core;

var service = new SimulationService(new ImmutablePolicyCatalog());
var tests = new (string Name, Action Test)[] {
    ("Shadow scenario flips and reports reason", () => {
        var comparison = service.Compare(new(1000m, 401m, 1200m, 12));
        Check(comparison.OutcomeChanged, "candidate changes outcome");
        Equal("SIMULATED_PASS", comparison.Baseline.Outcome);
        Equal("SIMULATED_FAIL", comparison.Candidate.Outcome);
        Equal("CAPACITY_LIMIT", comparison.Candidate.Rules.Single(x => !x.Passed).Code);
        Check(comparison.Candidate.Illustration is null, "failed decisions have no illustration");
    }),
    ("Exact limit is inclusive, one cent beyond fails", () => {
        Equal("SIMULATED_PASS", service.Evaluate(new(100m, 20m, 40m, 1), "baseline-v1").Outcome);
        Equal("SIMULATED_FAIL", service.Evaluate(new(100m, 20m, 40.01m, 1), "baseline-v1").Outcome);
    }),
    ("Remainder reconciles without fractional cents", () => {
        var schedule = service.Evaluate(new(1000m, 0m, 100m, 3), "baseline-v1").Illustration!;
        Equal(33.33m, schedule.RegularUnits);
        Equal(33.34m, schedule.LastCycleUnits);
        Equal(100m, schedule.RegularUnits * (schedule.Cycles - 1) + schedule.LastCycleUnits);
    }),
    ("Evaluate every rule without short-circuiting", () => {
        var decision = service.Evaluate(new(10m, 1000m, 20000m, 25), "baseline-v1");
        Equal(3, decision.Rules.Count(rule => !rule.Passed));
    }),
    ("Replay is invariant under culture and equivalent decimals", () => {
        var priorCulture = CultureInfo.CurrentCulture;
        try {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("pt-BR");
            var first = service.Evaluate(new(1000.00m, 20m, 100.0m, 3), "baseline-v1");
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var second = service.Evaluate(new(1000m, 20.00m, 100m, 3), "baseline-v1");
            Equal(first.ReplayKey, second.ReplayKey);
            Check(first.Rules.SequenceEqual(second.Rules), "identical rule trace");
            Check(first.ReplayKey != service.Evaluate(new(1000m, 20m, 100m, 3), "candidate-v2").ReplayKey,
                "versions are separated");
            Check(first.ReplayKey != service.Evaluate(new(1001m, 20m, 100m, 3), "baseline-v1").ReplayKey,
                "different inputs are separated");
        } finally { CultureInfo.CurrentCulture = priorCulture; }
    }),
    ("Shadow comparison cannot mutate historical behavior", () => {
        var scenario = new Scenario(1000m, 401m, 1200m, 12);
        var first = service.Evaluate(scenario, "baseline-v1");
        _ = service.Compare(scenario);
        var second = service.Evaluate(scenario, "baseline-v1");
        Equal(first.ReplayKey, second.ReplayKey);
        Equal(first.Outcome, second.Outcome);
        Check(first.Rules.SequenceEqual(second.Rules), "baseline rules preserved");
    }),
    ("Invalid scenarios report all fields", () => {
        try {
            service.Evaluate(new(0m, -1m, 1.001m, 0), "baseline-v1");
        } catch (ScenarioValidationException exception) {
            Equal(4, exception.Errors.Count);
            return;
        }
        throw new Exception("Expected validation exception.");
    }),
    ("Unknown policy does not silently fall back", () => {
        try { service.Evaluate(new(100m, 0m, 1m, 1), "missing"); }
        catch (KeyNotFoundException) { return; }
        throw new Exception("Expected unknown-policy exception.");
    }),
    ("Candidate is never more permissive for this fixed synthetic policy grid", () => {
        for (var cycles = 1; cycles <= 30; cycles++)
        foreach (var committed in new[] { 0m, 100m, 400m, 900m })
        foreach (var requested in new[] { 1m, 100m, 1200m, 9000m, 11000m })
        {
            var result = service.Compare(new(1000m, committed, requested, cycles));
            Check(result.Candidate.Outcome != "SIMULATED_PASS" ||
                result.Baseline.Outcome == "SIMULATED_PASS", "candidate-pass implies baseline-pass");
        }
    })
};

var failures = 0;
foreach (var (name, test) in tests)
{
    try { test(); Console.WriteLine($"PASS {name}"); }
    catch (Exception ex) { failures++; Console.Error.WriteLine($"FAIL {name}: {ex.Message}"); }
}
Console.WriteLine($"{tests.Length - failures}/{tests.Length} specifications passed.");
return failures == 0 ? 0 : 1;

static void Equal<T>(T expected, T actual)
{
    if (!EqualityComparer<T>.Default.Equals(expected, actual))
        throw new Exception($"Expected {expected}, got {actual}.");
}
static void Check(bool condition, string message)
{
    if (!condition) throw new Exception(message);
}
