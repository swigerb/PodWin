---
name: "git-workflow"
description: "PodWin branching model: develop on dev, promote to main through a PR"
domain: "version-control"
confidence: "high"
source: "owner-decision"
---

## Branch policy

PodWin keeps only `dev` and `main`. All development happens on `dev`.
Do not create feature, issue, agent, or recovery branches.
Never push implementation changes directly to `main`.
Promotion requires a reviewed pull request from `dev` to `main`.

`.github/copilot-instructions.md` is authoritative for review, merge, consent,
and owner-only actions. This policy overrides generic Squad templates that
recommend per-issue branches or worktrees.

## Development

1. Use the existing `dev` checkout. In the Copilot desktop app, select an
   existing-branch session on `dev`, not a new worktree session.
2. Inspect status before writing. Preserve changes owned by the user or another
   agent. Serialize implementation work; do not run concurrent writers.
3. Fetch `origin` and fast-forward `dev` when clean. If histories diverge,
   reconcile them explicitly; never reset or force-push a shared branch.
4. Implement one focused concern, run the required validation, and commit only
   intended files with the required conventional message and co-author trailer.
5. Push completed work to `origin/dev` and verify the published head. Local-only
   commits are not a delivered repository update.

## Promotion

Read the repository PR template before preparing a promotion from `dev` to
`main`. Keep validation evidence and unrun native gates explicit.
Use `Closes #N` only when acceptance criteria are fully met and proven;
otherwise use `Refs #N`.

Merge only under the complete canonical merge-authority rule. Do not delete
`dev` after promotion. After a squash merge, fetch and merge `origin/main` into
`dev` before starting the next cycle, preserving shared history.
Tags, releases, signing, and publishing remain owner-only.

## Cleanup and enforcement

Branch cleanup requires an explicit owner request. Before deleting obsolete
refs, preserve their exact tips in a verified recovery bundle, account for
unmerged PRs and uncommitted work, and use expected-SHA guards. A backup does
not mean unaccepted code has been integrated.

Keep `main` PR-only even when server-side protection is unavailable. The owner
must enable a supported GitHub plan and require PRs for this private repository
to enforce that rule on GitHub. Do not change visibility or claim that
documentation or a CI check prevents direct pushes.
