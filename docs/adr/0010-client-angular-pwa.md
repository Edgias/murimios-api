# 0010. Client: Angular PWA instead of MAUI

- Status: Accepted (owner decision)
- Date: 2026-12-14
- Supersedes: the MAUI and React Native options in the engineering plan.

## Context

The engineering plan's fourth ADR weighed .NET MAUI against React Native for
the field app and leaned towards MAUI. The owner later chose an Angular
progressive web app (PWA) for both desktop and mobile use. The PWA was split
out of this repository in December 2026 and now lives in the separate
`murimios-app` repository.

## Decision

- The only first-party client is an Angular PWA, installable on phones,
  tablets and desktops from the browser.
- Offline work uses the command log in
  [0003](0003-offline-sync-command-log.md): the PWA queues commands and evidence
  in browser storage and pushes them when it has a connection.
- No native mobile app (MAUI, React Native, Swift or Kotlin) is planned.
- The backend contract is the published OpenAPI document; the PWA is a client
  of it like any other.

## Consequences

- One web codebase and one skill set for every device. No app-store review or
  release cycle.
- Browser limits apply: background sync is restricted on iOS, storage can be
  evicted under pressure, and Bluetooth or serial access to devices such as
  RFID readers and scales depends on browser support. Plan features that need
  hardware access around those limits, or revisit this decision for them.
- Sign-in for the PWA comes from [0012](0012-identity-aspnet-core-identity.md).
- References to MAUI in `docs/requirements/` are kept for history and are
  superseded by this record.

## Evidence in code

- `AGENTS.md` - "Mobile means Angular PWA, superseding their MAUI references", and the note that the PWA moved to `murimios-app`.
- `docs/requirements/planning-requests.md` - the owner's choice of Angular PWA instead of MAUI.
- `docs/requirements/agri-platform-engineering-plan.md` - section 17, item 4, the superseded options.
- `src/API/Endpoints/Sync/` and `src/Application/Sync/` - the offline protocol the PWA uses.
- `tests/API.FunctionalTests/Contracts/platform-openapi.json` - the contract the PWA consumes.
