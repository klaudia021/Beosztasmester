# Solver and validator consistency harness

The shared rule vocabulary is the `type` field in `shared-instance.json`:
`MAX_CONSECUTIVE_NIGHTS` maps to H8, `MIN_REST_HOURS` to H3, and
`FAIR_NIGHT_DISTRIBUTION` to S3. The date on an assignment is the local
calendar date on which the shift starts; an overnight shift remains attached
to that start date. Shift start times are local to the configured planning
time zone (UTC by default); elapsed rest is measured between UTC instants so
spring and autumn DST changes are handled consistently.

1. Keep generated cases as pairs of the exact section 7.1 instance JSON and
   section 7.2 assignment/solution JSON. Use a fixed random seed and include
   targeted edge fixtures for overnight shifts, daylight-saving transitions,
   missing skills, unavailability, and period boundaries.
2. Run the Python solver's independent checker and the C# `RosterValidator`
   against each pair. The C# side already reads the shared-format fixture and
   asserts the expected H3 violation in `RosterValidatorTests`.
3. Normalize results to `(rule type, employee ID, date, shift)` tuples. Compare
   hard-violation tuples exactly and compare each soft-rule penalty and total
   objective using the solver's documented rounding precision.
4. Report missing/extra tuples as test failures with the seed and fixture path.
   Do not compare human-readable text, which is localized independently.
5. Add each disagreement as a minimized permanent fixture before changing
   either checker; run the fixture set in both Python and .NET CI jobs.

Use property-based/random cases for broad coverage, but retain deterministic
fixtures for all boundary cases so local and CI results are reproducible.
