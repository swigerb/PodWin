# Fact Checker Audit Trail

> Append-only evidence log. Entries are succinct — verdict + citation, never raw source material.

<!-- Fact Checker appends findings below -->

## 2026-11-25 - PR #542 (dev to main) exact-head verification of 1005876: VERIFIED, merged

- Verdict: ✅ Verified. The Ripley-credited lines in 843cfc5 are accurate: README.rst:70-72; docs/user-guide.rst:81-85, 146-152 and 633-634; docs/troubleshooting.rst:33-37; Resources.resw:650. Evidence: Package.appxmanifest:22 (MinVersion 10.0.26300.0), PodWin.App.csproj:8-9 and :44, HostArchitecture.cs:8-16, RuntimeCapabilities.cs:142-154, RuntimePrerequisites.cs:62,106, PrivateSessionStorage.cs:472-487 and :573-597, New-StoreUpload.ps1:30-41, Prepare-StoreBundle.ps1:17, build.yml:192.
- Counter-hypothesis checked and refuted: .NET RuntimeInformation.OSArchitecture uses IsWow64Process2, so emulated x64 on Arm64 still reports Arm64 and stays gated.
- Merge conditions held: open, not draft, MERGEABLE, base main, head dev at exactly 1005876; no threads or formal reviews; runs 45641546136 and 45641560818 failed only in actions/upload-artifact (artifact storage quota), confirmed from job logs. No packaged input differs between 4f9bc3d and 1005876.
- Merge-message corrections: 180 s close-timeout fact replaces the unmeasured "about 3.5 minutes" (VM artifacts ShipX6 attempt 2); open-source scope limited to the paste-ready copy; "reliably" replaced by the bounded wait the code performs; after-connect access-denied now reads "not reachable".
- Comment: https://github.com/swigerb/PodWin/pull/542#issuecomment-7167291358. Merge commit: 649dad88157a1393672d13a8f124bf46dd5646fb (squash, pinned to 1005876, tree identical to the reviewed head; dev kept).
- Limits: the Fact Checker ran no build or tests. Not verified: real-WSLc behavior beyond the recorded VM artifacts (published ports, MCP elevation refusal, Ctrl+K, legal documents and Start at sign-in were not run on this payload).
