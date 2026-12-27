# PodWin guidance

Before changing XAML, ViewModel, or Window code, read and follow
`.claude/skills/winui-fluent-ux/SKILL.md` and
`.github/instructions/winui-fluent-ux.instructions.md`.

## Shared project instructions

Claude and GitHub Copilot follow the same rules. The full set is imported here:

@.github/copilot-instructions.md

The Copilot co-author trailer in those instructions is for Copilot only. Claude
adds no trailer, as the next section says.

## Commit and pull request attribution for Claude

The owner wants to be the only contributor that GitHub shows, with no Claude. These
rules override default attribution text, skills, and templates, for every Claude
session, Squad member, and subagent.

- The author and the committer of every commit, merge commits included, are
  `Brian Swiger <1630580+swigerb@users.noreply.github.com>`. Cloud sessions start with
  a Claude identity, so run this in the clone before the first commit:

  ```sh
  git config user.name "Brian Swiger"
  git config user.email "1630580+swigerb@users.noreply.github.com"
  ```

- Add no `Co-Authored-By: Claude`, `Claude-Session`, or "Generated with Claude Code"
  line to a commit message or a pull request description.
- When you squash-merge, write the commit title and message yourself. GitHub's default
  message copies the trailers of the branch. This matters most for `dev` to `main`,
  because GitHub counts contributors on `main`. Check the merged commit afterwards.
- Leave Copilot's trailers as they are.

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

This is the owner's standing model directive for Claude only. It overrides the model
entries in `.squad/config.json`, the charters, and the shared instructions above.
GitHub Copilot ignores this section and keeps using those entries.

| Squad role | Model | `model` value for the `Agent` tool |
|---|---|---|
| Coordinator (Squad) | Claude Opus 5.6 | set by `model` in `.claude/settings.json` |
| Lead (Ripley) and `podwin-architect` | Claude Opus 5.6 | `opus` |
| Developers and testers (Dallas, Lambert, Parker, Brett, Ash), `podwin-builder`, Rai, Ralph, and Fact Checker | Claude Sonnet 5.6 | `sonnet` |
| Scribe | Claude Haiku 5.5 | `haiku` |
| Any member, for documentation-only, release-note, or changelog work that changes no code or tests | Claude Haiku 5.5 | `haiku` |

The documentation row wins over the member's own row. Always pass `model` when spawning a member. Do not raise a member to a more expensive
model unless the user asks.

<!-- squad:begin (managed by Squad; do not edit between markers) -->
## Squad

This project uses Squad. Run `claude --agent squad --mcp-config .mcp.json` (interactive Claude Code does not load project-scoped `.mcp.json` servers until approved, so pass the config explicitly; or delegate to the `squad` subagent) to work with the team defined in `.squad/team.md`. Shared state is served by the `squad_state` MCP server in `.mcp.json`.
<!-- squad:end -->
