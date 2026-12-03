---
title: Upgrading to 1.0.0
parent: Operations
nav_order: 10
---

# Upgrading to 1.0.0

1.0.0 is being built. This page lists what is true so far (SPEC FR-435) and grows as each build PR lands.

## Before you upgrade

An instance must have run 0.9.0 at least once before it upgrades to 1.0.0. Version 1.0.0 removes the one-off data backfills from earlier versions. Skipping 0.9.0 can leave old data unfilled.

## Breaking changes in 1.0.0

| What | What to do |
| --- | --- |
| The start-up backfills are removed: the LLM credential last-4 backfill and the pipeline-run backfill for projects from before 0.7.0 | Run 0.9.0 once first. Both Railway environments have already run them. |
