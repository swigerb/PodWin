# Work Routing

Assign one accountable specialist to each concern. Collaborate only for concrete dependencies.

## Routing Table

| Work Type | Route To | Examples |
|-----------|----------|----------|
| Architecture, scope, code review, triage | Ripley | C# 14/.NET 11, Core/App boundaries, MVVM, DI, cross-cutting contracts |
| WinUI and Windows shell presentation | Dallas | XAML, controls, windowing, navigation, tray, notifications, shell integration |
| Design, accessibility, localization | Lambert | Fluent 2 tokens, layout, icons, themes, high contrast, keyboard, Narrator |
| Runtime and containers | Parker | WSLc CLI/SDK, sessions, containers, images, volumes, networks, logs, exec, stats, Compose translation |
| Distribution and Store | Brett | Velopack, MSIX, signing, release pipelines, Partner Center, policy, certification |
| Tests, CI gates, quality | Ash | xUnit, contract fixtures, UI automation, accessibility verification, regression evidence |

## Issue Routing

| Label | Action | Who |
|-------|--------|-----|
| `squad` | Triage and select one accountable specialist | Ripley |
| `squad:ripley` | Architecture and scope | Ripley |
| `squad:dallas` | WinUI and shell presentation | Dallas |
| `squad:lambert` | Design and accessibility | Lambert |
| `squad:parker` | Runtime and containers | Parker |
| `squad:brett` | Distribution and Store | Brett |
| `squad:ash` | Quality and CI gates | Ash |

### How Issue Assignment Works

Ripley triages the `squad` inbox and selects the primary concern. A named specialist
owns the assigned outcome; cross-domain reassignment is coordinated explicitly.
Labels are routing instructions, not authorization to mutate runtime state or publish.

## Rules

1. Select one accountable owner; do not spawn anticipatory downstream work or fan out on "Team".
2. Quick facts may be answered directly. Request bounded collaboration only when an actual dependency or risk requires it.
3. Dallas owns App presentation and consent surfaces; Parker owns runtime contracts and orchestration in UI-independent Core. Ripley resolves boundary changes.
4. Lambert defines design/accessibility acceptance; Dallas implements presentation; Ash independently verifies behavior and records test evidence.
5. Brett owns packaging and release-pipeline behavior; Ash owns test/CI acceptance gates. Shared workflow changes require an explicit handoff.
6. Follow repository and active review policy. After review rejection, the original author is locked out from producing or contributing to the next revision; a different qualified owner revises. The reviewer may rereview and approve.
7. Copilot model policy: Ripley uses `claude-opus-5.6` for lead and architectural work; Dallas, Lambert, Parker, Brett and Ash use `mai-code-2.1` for development and testing. The `defaultModel` is `mai-code-2.1`; Scribe uses `mai-code-2-flash`. Documentation-only, release-note and changelog assignments that change no code or tests use `mai-code-2-flash` as a per-spawn override, whoever owns them. Assignments that change code or tests use the developer model, even when they also edit documentation. Keep standalone cloud profiles and Claude Code settings separate.

## Built-in Support

- **Scribe:** Merge accepted durable decisions, append verified outcomes to agent histories, and draft release-note and changelog entries; preserve cross-agent context through the canonical decision record. Run only when needed, never automatically after every task. Documentation, release-note, and changelog spawns that change no code or tests use `mai-code-2-flash` as a per-spawn model override, whoever owns them; spawns that change code or tests use the developer model `mai-code-2.1`.
- **Ralph:** Monitor and route authorized work; no product implementation or autonomous merge/release authority.
- **Rai:** Bounded Responsible AI review on request or when selected as a gate.
- **Fact Checker:** Bounded evidence verification and counter-hypothesis review on request or when selected as a gate.

These are support identities, not ordinary specialist routing destinations. Existing
support charters and policies govern their responsibilities; no blanket fan-out is implied.
