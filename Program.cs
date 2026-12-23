using CreditEngine.Core;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSingleton<IPolicyCatalog, ImmutablePolicyCatalog>();
builder.Services.AddSingleton<SimulationService>();
var app = builder.Build();

// Correlation is transport metadata only; it cannot affect deterministic domain output.
app.Use(async (context, next) =>
{
    var supplied = context.Request.Headers["X-Correlation-ID"];
    var candidate = supplied.Count == 1 ? supplied[0] : null;
    var correlation = candidate is { Length: > 0 and <= 64 } &&
                      candidate.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
        ? candidate : Guid.NewGuid().ToString("N");
    context.Response.Headers["X-Correlation-ID"] = correlation;
    using var scope = app.Logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlation });
    await next(context);
});

app.MapGet("/health", () => Results.Ok(new { status = "ok", purpose = "synthetic architecture demo" }));
app.MapPost("/simulations/{policyVersion}", Evaluate);
app.MapPost("/simulations/shadow", Compare);
app.Run();

static IResult Evaluate(string policyVersion, Scenario scenario, SimulationService service,
    ILogger<Program> logger)
{
    try
    {
        var decision = service.Evaluate(scenario, policyVersion);
        LogDecision(logger, decision);
        return Results.Ok(decision);
    }
    catch (ScenarioValidationException exception) { return Validation(exception); }
    catch (KeyNotFoundException) { return Results.NotFound(new { code = "POLICY_NOT_FOUND" }); }
}

static IResult Compare(Scenario scenario, SimulationService service, ILogger<Program> logger)
{
    try
    {
        var comparison = service.Compare(scenario);
        LogDecision(logger, comparison.Baseline);
        LogDecision(logger, comparison.Candidate);
        logger.LogInformation("Shadow divergence: {OutcomeChanged}", comparison.OutcomeChanged);
        return Results.Ok(comparison);
    }
    catch (ScenarioValidationException exception) { return Validation(exception); }
}

static IResult Validation(ScenarioValidationException exception) =>
    Results.ValidationProblem(exception.Errors.ToDictionary(pair => pair.Key, pair => new[] { pair.Value }));

static void LogDecision(ILogger logger, Decision decision) =>
    logger.LogInformation("Synthetic decision {PolicyVersion} {Outcome}; failed rules: {ReasonCodes}",
        decision.PolicyVersion, decision.Outcome,
        string.Join(",", decision.Rules.Where(rule => !rule.Passed).Select(rule => rule.Code)));
