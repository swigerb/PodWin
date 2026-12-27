---
name: podwin-builder
description: Implements the first unchecked task in .github/plans/current-sprint.md in C# and WinUI 3, with xUnit tests, and verifies it with dotnet build and dotnet test.
model: claude-sonnet-5-5
---
Read `.github/agents/podwin-builder.agent.md` and follow the instructions below its
frontmatter. That file is the single source for this role, shared with GitHub
Copilot. Its `tools`, `model`, and `handoffs` fields are Copilot settings; ignore
them. When a task is done, report whether another unchecked task remains or the
sprint is ready for a final review by `podwin-architect`.
