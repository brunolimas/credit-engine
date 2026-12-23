# Credit Engine — policy replay & shadow evaluation

Architecture sandbox for **synthetic scenarios only**. Demonstrates explainable, deterministic policy execution and safe comparison of a candidate policy against an immutable baseline. No actual lending, credit advice, personal data, employer code, financial integration or production claims. All thresholds and units are fictional.

The interesting problem is not building another CRUD API: **how can a team introduce a policy revision without changing historical decisions?**

## Architecture

```mermaid
flowchart LR
    HTTP[HTTP adapter / .NET] --> App[Simulation application service]
    App --> Port[Policy catalog port]
    Port -. implemented by .-> Catalog[Immutable version catalog]
    App --> Domain[Pure domain rules]
    Domain --> Explain[Ordered trace + replay key]
    App --> Shadow[Baseline / candidate comparison]
```

- **Domain:** pure functions, decimal arithmetic, explicit validations and stable reason codes. Every rule is evaluated, even after a failure.
- **Application:** coordinates historical-policy lookups and shadow evaluation through a port.
- **API:** HTTP validation mapping, sanitized correlation ID and structured logs containing policy/outcome/reason codes, not scenario payloads.
- **Shadow mode:** runs both versions against the same fictional scenario, preserving baseline behavior and returning the divergence.
- **Replay:** SHA-256 over a versioned canonical representation of scenario and policy parameters. Equivalent decimal representations produce the same key independent of culture. This is a deterministic comparison key, **not** persisted idempotency, proof of authenticity or protection for personal data.

## Run

Requires .NET 10 LTS SDK. No external NuGet packages required.

```sh
dotnet run --project src/CreditEngine.Api --urls http://localhost:5080
```

```sh
curl -s http://localhost:5080/health
curl -s http://localhost:5080/simulations/shadow \
  -H 'Content-Type: application/json' -H 'X-Correlation-ID: demo-01' \
  -d '{"capacityUnits":1000,"committedUnits":401,"requestedUnits":1200,"cycles":12}'
```

The example returns a baseline `SIMULATED_PASS`, candidate `SIMULATED_FAIL` and `outcomeChanged: true`. The `CAPACITY_LIMIT` trace explains the change: the same scenario has 501 committed/allocated units against the candidate limit of 500 and the baseline limit of 600. Each outcome includes the ordered rules with observed/limit values; a pass also includes an illustrative zero-interest allocation with any cent remainder in the final cycle.

Call `POST /simulations/baseline-v1` or `POST /simulations/candidate-v2` to replay either version independently. Invalid input returns HTTP 400; unrecognized policy returns 404. Domain failures return 200 with `SIMULATED_FAIL` because an evaluated simulation is not a transport failure.

### Executable specifications

```sh
dotnet run --project tests/CreditEngine.Specs -c Release
```

Nine specifications cover divergences, exact boundaries, decimal remainder reconciliation, complete rule trace, canonical replay, non-mutation, validation, unknown versions, and a 600-scenario policy comparison grid. No test-framework dependencies. CI compiles, runs the specifications and exercises the HTTP endpoint and correlation header.

### Container alternative

```sh
docker build -t credit-engine-demo .
docker run --rm -p 8080:8080 credit-engine-demo
```

## ADR-001 — Versioned policy artifacts, pure execution

**Decision:** immutable named versions; evaluate candidate separately, with no implicit fallback. Derive a stable key from explicit policy version, parameters and input. Keep policy catalog behind an interface.

**Alternatives:** one mutable rules table is easy to administer but historical results can shift; a generic DSL would add interpretation, governance and versioning complexity unjustified here.

**Trade-off:** retaining versions helps replay but requires artifact retention and version-specific regression tests. A hash signals equivalent inputs/parameters but is not a durable audit ledger, and code changes can still alter execution unless the evaluator itself is versioned and retained.

**Beyond the sandbox:** authenticated access, authorized policy approvals, privacy-safe audit storage, evaluator artifact versioning, production-grade observability, independent review, and rollout controls would be separate engineering work. Real lending also requires applicable legal, fairness, risk and compliance governance. This demo implements none and must not be repurposed for actual lending.
