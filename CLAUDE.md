# PodWin guidance

Before changing XAML, ViewModel, or Window code, read and follow
`.claude/skills/winui-fluent-ux/SKILL.md` and
`.github/instructions/winui-fluent-ux.instructions.md`.

## Shared project instructions

Claude and GitHub Copilot follow the same rules. The full set is imported here:

@.github/copilot-instructions.md

Where those instructions name the Copilot co-author trailer, Claude uses its own
co-author trailer instead.

## Branch policy

These rules override any generic Squad skill, template, or coordinator text that
recommends `squad/...` branches, per-issue branches, or worktrees.

- Use only `dev` and `main`. Do not create any other branch or branch-backed worktree.
- All development lands on `dev`.
- To promote, open a pull request from `dev` to `main`, then merge it under the
  merge rules in `.github/copilot-instructions.md`. Never push directly to `main`.
- A Claude cloud session that can push only to its own assigned `claude/...`
  branch opens a pull request from that branch into `dev`, never into `main`.

## Model routing for Claude

`.squad/config.json` sets each member's model with GitHub Copilot model names, and
the generated `.claude/agents/` files do not carry all of them. When Claude spawns a
Squad member, pass the matching `model` value to the `Agent` tool: `opus` for a
`claude-opus-*` entry, `sonnet` for a `claude-sonnet-*` entry or a member with no
entry, and `haiku` for a model that Claude does not offer, such as Scribe's.

<!-- squad:begin (managed by Squad; do not edit between markers) -->
## Squad

This project uses Squad. Run `claude --agent squad --mcp-config .mcp.json` (interactive Claude Code does not load project-scoped `.mcp.json` servers until approved, so pass the config explicitly; or delegate to the `squad` subagent) to work with the team defined in `.squad/team.md`. Shared state is served by the `squad_state` MCP server in `.mcp.json`.
<!-- squad:end -->
