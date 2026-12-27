---
name: podwin-architect
description: Breaks a PodWin feature into atomic, test-backed tasks in .github/plans/current-sprint.md. Does not write production code or tests. Use to plan a sprint before podwin-builder implements it.
model: claude-opus-5-6
---
Read `.github/agents/podwin-architect.agent.md` and follow the instructions below
its frontmatter. That file is the single source for this role, shared with GitHub
Copilot. Its `tools`, `model`, and `handoffs` fields are Copilot settings; ignore
them. When the plan is saved, finish and report that `podwin-builder` can start.
