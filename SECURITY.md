# Security policy

## Status and publication gate

This security policy is not a production-readiness claim. It does not promise
supported release lines, security-update lifetimes, or response and remediation
deadlines. See the [overview](README.rst) for what PodWin does.

Suspected vulnerabilities can be reported through GitHub private vulnerability
reporting at
[https://github.com/swigerb/PodWin/security/advisories/new](https://github.com/swigerb/PodWin/security/advisories/new).

## Reporting a suspected vulnerability

Do not put vulnerability details in ordinary issues, pull requests, comments,
or other shared reports. Private repository issues are visible to other people
with access and can become public if repository visibility changes; they are
**not a durable confidential disclosure channel**.

Submit suspected vulnerabilities through the GitHub private advisory route above.
Do not send reports to guessed email addresses or unverified reporting links.
Do not create a public issue for a vulnerability.

In the advisory, include the affected version/commit, a concise impact
description and a minimal synthetic reproduction, without real secrets or
personal data. Coordinate disclosure with the owner rather than posting exploit
details while a report is being assessed.

Never upload credentials, tokens, environment files or values, raw runtime
output, inspect payloads, application/container logs, or personal data in
ordinary reports. Do not run destructive WSL debugging steps to gather evidence.
For non-security bugs and usage questions, follow [Support](SUPPORT.rst).

## Security-relevant scope

PodWin is an agent sandbox runtime. Reports in scope include sandbox isolation
or network deny-all bypass, MCP request handling (the opt-in local named pipe and
its confirmation requirement), consent bypass for create, execute, or destroy,
secret or environment-value leakage into logs or diagnostics, and unsafe command
construction. With WSLc 3.1.0 or later, PodWin removes every Linux capability from the
container of an agent or trial sandbox. With an older WSLc the container keeps the default
ones, and the review says so before you agree. Removing them narrows what code in the
sandbox can do. It does not prove isolation. The Microsoft Store delivers every update. The
native sandbox path has not been live-qualified; do not run exploit attempts against real WSL
sessions or Docker Desktop.

## Private reporting route

Report suspected vulnerabilities privately through:

<https://github.com/swigerb/PodWin/security/advisories/new>

We aim to acknowledge reports within 5 business days. We target coordinated
disclosure within 90 days. These are goals, not guaranteed response or
remediation deadlines.
