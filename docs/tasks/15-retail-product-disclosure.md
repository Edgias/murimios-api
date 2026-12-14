# 15. Retail disclosure for products

Size: M. Migration: yes. Depends on: 01.

## Goal

A retailer can publish a transparency token for a finished product lot or a
livestock product, and the public resolver shows the origin, quality,
compliance and lineage of every harvest lot or animal group that went into it,
subject to the disclosure policy. Today only a single harvest lot can be
disclosed.

## Context

- `src/Application/PublicEnterprise/IssueTransparencyToken` and
  `ResolveTransparency`; domain `src/Domain/TransparencyToken`,
  `RetailDisclosurePolicy`.
- `ResolveTransparencyHandler` loads a `HarvestLot` by id and walks trace links
  outward from it. `TraceObjectType` has `InputStockLot`, `HarvestLot`,
  `StorageLot`, `Delivery`, `LivestockFeedBatch`.
- Transformations (`src/Application/Traceability/CreateTransformation`) already
  record many-to-one lineage with mass balance.
- Access to the resolver is logged; tokens can be revoked; policies are
  versioned and published.

## Requirements

1. Tokens can target a storage lot or delivery produced by one or more
   transformations, and a livestock product record. Read the livestock
   production and traceability domains to choose the correct existing
   identities; add a new trace object type only if nothing existing fits, and
   explain the choice in the PR.
2. The resolver walks lineage backwards from the product to all contributing
   harvest lots or animal groups, bounded in depth and node count like the
   current graph walk, and returns each origin with the attributes the policy
   allows.
3. Disclosure policy is enforced per attribute and per origin. An origin owned
   by another tenant appears only if an active data grant covers it; otherwise
   it is shown as an undisclosed contributor with its share of mass, never
   silently dropped.
4. Withdrawal status: a livestock product from an animal or group inside a
   medicine withdrawal period at the relevant date cannot be issued a token.
5. Resolver responses for harvest-lot tokens are unchanged.
6. Public resolver hardening stays as is: unauthenticated, access
   logged, no internal ids beyond those already exposed.

## Tests

- Multi-origin product: two harvest lots blended, both shown with proportions.
- Cross-tenant origin with and without a grant.
- Withdrawal block.
- Revoked token and retired policy return the same response as today.
- One database case through the security-definer read path.

## Scope limits

- Backend only. No consumer page design.
- No changes to EPCIS serialisation.

## Acceptance criteria

- Existing `PublicEnterpriseTests` pass unchanged.
- OpenAPI baseline diff limited to the token-issue request shape.
- Gap audit "Retail" row and `status.json` D021 updated; branded pages, legal
  review and edge protection remain listed as open.
