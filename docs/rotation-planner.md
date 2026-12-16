# Multi-season rotation planner

Task 11. A grower defines rotation rules, plans a crop sequence for a farm's fields
over two or more seasons, and the system checks the sequence against the rules and
the fields' history. It is a constraint checker, not an optimiser: it never
proposes a rotation.

## Rules

Routes under `/api/v1/crop-planning/rotation-rules`:

| Route | Permission | Purpose |
| --- | --- | --- |
| `GET /rotation-rules?includeHistory=` | `planning.read` | Active rules, or every version. |
| `POST /rotation-rules` | `planning.approve` | Create version 1 of a rule. |
| `POST /rotation-rules/{ruleId}/versions` | `planning.approve` | Supersede the active version with a new one. |
| `POST /rotation-rules/{ruleId}/retire` | `planning.approve` | Retire the active version. |

Rules are tenant-wide. Every version keeps the stable `ruleId`; a partial unique
index allows one active version per rule. Versions are never deleted, so a
violation's `ruleId` and `ruleVersion` always point at the rule text that was used.

| Kind | Value | Needs | Meaning |
| --- | --- | --- | --- |
| Minimum return interval | 1 | `seasons` 2 to 20 | The subject may return to a field only `seasons` seasons later. Exactly `seasons` apart passes. |
| Forbidden succession | 2 | following subject | The following subject may not be grown in the season straight after the subject. |
| Maximum consecutive seasons | 3 | `seasons` 1 to 20 | The subject may be grown at most `seasons` seasons in a row. |
| Required break | 4 | optional following subject | The season after the subject must be fallow, or grow the following subject (for example a cover crop family). |

A subject is a crop (`subjectType` 1, matched by name, ignoring case) or a crop
family (`subjectType` 2). Severity 1 is a warning, 2 is blocking.

### Crop families

Crop family is reference data on the tenant's crop catalogue: a reference catalogue
with key `crops` whose items carry `{"family": "brassica"}` in their attributes.
A crop matches a family when its name equals an effective item's code or name.
Family names are normalised to lower case with underscores (`Cole crops` becomes
`cole_crops`). Creating an item in a `crops` catalogue now rejects an invalid
family. A crop with no catalogued family never matches a family rule.

## Rotation plans

| Route | Permission | Purpose |
| --- | --- | --- |
| `GET /farms/{farmId}/rotation-plans` | `planning.read` | List a farm's plans. |
| `POST /farms/{farmId}/rotation-plans` | `planning.write` | Create a draft with entries. |
| `GET /rotation-plans/{planId}` | `planning.read` | Plan with entries. |
| `PUT /rotation-plans/{planId}/draft` | `planning.write` | Replace a draft's name and entries. |
| `POST /rotation-plans/{planId}/revisions` | `planning.write` | Copy a plan into a new draft revision. |
| `GET /rotation-plans/{planId}/evaluation` | `planning.read` | Check the plan against active rules. |
| `POST /rotation-plans/{planId}/approve` | `planning.approve` | Approve; refused with 409 `rotation_rules_blocking` while blocking violations exist. |

An entry is one field and one season of the plan's farm, with a crop or no crop
(planned fallow). A plan names each field and season once and covers at least two
seasons. Revisions share a planning group like `CropPlan`; approving a revision
supersedes the group's earlier approved revision. Only one draft per group at a time.

## Evaluation

`RotationRuleEvaluator` in `src/Domain/RotationPlan` is pure and unit tested.
For each field it builds a timeline over every season of the farm, ordered by
start date. Seasons are counted by position, so a farm with two seasons a year
counts both.

- History is the crops of approved crop plans and recorded crop zones.
- A planned entry replaces history for its field and season.
- A season with neither is unrecorded: it holds no crop, so it breaks a run of
  consecutive seasons and a direct succession, and a required break after the
  last known season cannot be judged yet.
- Only violations that involve at least one planned season are reported. Past
  breaches in history alone cannot be changed and do not block anything.

Each violation names the rule and version, severity, field, the seasons and crops
involved and a message.

## Crop plan submission

`POST /crop-planning/plans/{planId}/submit` evaluates the plan's allocations as
planned crops for its season against the same rules and history (for the plan's
fields, the planned crops replace that season's history, including an earlier
approved revision). The submit response gains a
`rotation` object with the evaluation; blocking violations return 409
`rotation_rules_blocking` with the evaluation and the plan stays a draft. The
existing `GET /fields/{fieldId}/rotation` history route is unchanged.

## Storage

Migration `20261216192606_AddRotationPlanner` adds `planning.rotation_rules`,
`planning.rotation_plans` and `planning.rotation_plan_entries` with forced
row-level security, check constraints on rule shape, and no `DELETE` for the
runtime role on rules and plans. Draft entries are replaced by delete and insert.
