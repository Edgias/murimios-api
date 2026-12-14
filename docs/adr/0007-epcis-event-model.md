# 0007. Traceability: EPCIS 2.0 event model and CBV mapping

- Status: Proposed (as built)
- Date: 2026-12-14
- Related tasks: [23](../tasks/23-us-fsma-204-pack.md) builds US FSMA 204
  records on this log.

## Context

Buyers, regulators and certification schemes ask "where did this lot come from
and where did it go". The engineering plan chose the GS1 EPCIS 2.0 event model
as the shared traceability log, so MurimiOS can exchange events with partners
using a published standard instead of a private format. Formal GS1 conformance
testing is outside the codebase (status D015).

## Decision

- **Internal log shaped like EPCIS.** `traceability.events` holds one
  `TraceEvent` per business event, with an EPCIS-aligned type (`Object`,
  `Aggregation`, `Transformation`, `Transaction`), a business step, a
  disposition, `OccurredAt` and `RecordedAt`, a location and the source record
  that produced it. `TraceEventObject` rows link the event to harvest lots,
  stock lots, deliveries and other objects with a role (input, output,
  subject). `TraceLink` rows hold the lineage graph edges (input applied,
  transformed into, aggregated into, delivered as, converted to feed).
- **Append-only.** A trigger on `traceability.events` rejects updates and
  deletes. Corrections are new events.
- **Internal vocabulary, mapped to CBV on the way out.** Handlers write
  MurimiOS business steps and dispositions such as `harvesting` or
  `feed-available`. `EpcisInterop` maps them to CBV 2.0 terms (for example
  `harvesting` to `commissioning`, `crop-to-feed` to `creating_class_instance`)
  and units to UN/ECE codes (`kg` to `KGM`). The mapping is published at
  `GET /epcis/cbv/mappings`.
- **Export.** `GET /epcis/events` renders internal events as EPCIS 2.0.1
  JSON-LD with the GS1 context, merged with captured partner events.
  Identifiers are `urn:uuid:` values; MurimiOS-specific fields use the
  `https://murimios.io/epcis/` namespace. Transformations and aggregations
  both export as `TransformationEvent`.
- **Capture.** `POST /epcis/capture` accepts a partner's EPCIS 2.0 document of
  up to 5,000 events, validates event types, actions, CBV business steps and
  dispositions, and stores the document (`EpcisExchange`, with a SHA-256) and
  each event (`EpcisCapturedEvent`). A repeated document hash or event id is
  refused. Captured events are kept apart from internal events and are not
  turned into internal lots.

## Consequences

- Lineage, mass balance and recall impact queries run over one internal graph,
  while partners see standard EPCIS.
- Every new traceable operation must emit a trace event with a business step
  that has a CBV mapping. An unmapped step exports with no valid CBV term.
- Exporting aggregations as `TransformationEvent` loses the parent/child
  semantics of `AggregationEvent`; revisit if a partner needs true aggregation
  events.
- No GS1 identifiers (SGTIN, SGLN) are minted yet; `urn:uuid:` is valid EPCIS
  but less useful to partners than GS1 keys.

## Evidence in code

- `src/Domain/TraceEvent/TraceEvent.cs`, `src/Domain/TraceEvent/TraceEventObject.cs`, `src/Domain/TraceEvent/TraceLink.cs`, `src/Domain/TraceEvent/TraceEventType.cs`, `src/Domain/TraceEvent/TraceRelationshipType.cs`
- `Infrastructure/Platform/Migrations/20260829111115_AddCropTraceabilityCore.cs` - traceability tables, RLS and the `trace_events_immutable` trigger.
- `src/Application/Common/Traceability/EpcisInterop.cs` - EPCIS 2.0.1 and CBV 2.0.0 versions, vocabularies, `InternalEvent` export and capture validation.
- `src/Application/Epcis/Mappings/MappingsHandler.cs` - the published CBV mapping.
- `src/Application/Epcis/Capture/CaptureHandler.cs`, `src/Application/Epcis/QueryEvents/QueryEventsHandler.cs`
- `src/Domain/EpcisExchange/EpcisExchange.cs`, `src/Domain/EpcisExchange/EpcisCapturedEvent.cs`
- `src/Application/Traceability/GetLineage/GetLineageHandler.cs`, `src/Application/Traceability/GetMassBalance/`, `src/Application/Traceability/GetRecallImpact/`
- `tests/API.FunctionalTests/EpcisInteropIntegrationTests.cs`, `tests/Infrastructure.IntegrationTests/EpcisInteropTests.cs`
