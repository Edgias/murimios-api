# 21. CNH FieldOps connector

Size: M. Migration: no (expected). Depends on: 20.

## Goal

The same capabilities as task 20 for Case IH and New Holland machines through
the CNH FieldOps API, built on the patterns task 20 established.

## Context

- CNH documents the FieldOps API at develop.cnh.com. It exposes agronomic data
  and vehicle telemetry; its telemetry follows ISO 15143-3, the same standard
  as Deere's machine-data interface. Read the current documentation first.
- Everything in task 20's Context applies.

## Requirements

1. Reuse the OAuth helper, staging, review and idempotency mechanisms from task
   20. If something there is too Deere-specific to reuse, generalise it in this
   task and keep task 20's tests green.
2. Pull equipment, field boundaries, completed operations and telemetry with
   the same review-before-apply rules.
3. Put the ISO 15143-3 telemetry mapping in one shared mapper used by both
   connectors.
4. Push of work plans is included only if the API supports it for the account
   types available; otherwise document the limitation.

## Tests, scope limits and acceptance criteria

As task 20, with CNH fixtures. In addition: the shared telemetry mapper has its
own unit tests and both connectors use it.
