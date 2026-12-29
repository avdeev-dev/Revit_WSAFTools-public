# GWS detached route/cache checks

Run on a development machine, not a Revit workstation:

```sh
dotnet run --project tools/gws-routing-bench/GwsRoutingBench.csproj -c Release
```

The normal test compares all 40 deterministic cases against checked-in
SHA-256 goldens generated from the exact 4.8.43 source. The canonical
signature includes every RoutePlan field, ordered XY points, IEEE-754
values in fixed hexadecimal form, and null-vs-empty error strings. No
additional Git fetch or old source is needed for routine CI.

Optional exact source comparison against the 4.8.43 baseline (requires that
commit in local Git history). Only its namespace is renamed for compiling two
pure planners side by side:

```sh
git show 2b8d534b09221a75f52befc07ef32a1bd0dedeeb:src/Shared/GwsRoutePlanner.cs | sed 's/namespace VKiPT.Utilities.GwsLength$/namespace VKiPT.Utilities.GwsLengthBaseline/' > /tmp/wfas-gws43-baseline.cs
dotnet run --project tools/gws-routing-bench/GwsRoutingBench.csproj -c Release -p:BaselineSource=/tmp/wfas-gws43-baseline.cs
```

The deliberately blocked 1,401-obstacle fixture exercises all 30 endpoint
pairs. It measures actual exact halo expansions and elapsed detached search
time. The optional comparison emits the 40 baseline digests and verifies
the checked-in values, without modifying them. The vertical test counts
simulated exact probe callbacks, not native
Revit Solid calls or timings. No claim is made about whole-model speed,
geometry accuracy, UI responsiveness or live acceptance. Single-pair
searches preserve the old path without allocating an expansion cache.
Vertical evidence retains at most 256 exact records per obstacle and
16,384 across one guarded analysis. An exhausted budget or incomplete
geometry performs the normal uncached probe; existing known records are
still reusable.
