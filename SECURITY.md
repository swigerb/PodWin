# Security policy

## Status and publication gate

This security policy is not a production-readiness claim. It does not promise
supported release lines, security-update lifetimes, or response and remediation
deadlines. See the [overview](README.rst) for the current 1.0 scope.

**No confidential vulnerability-reporting route is set up yet.** This policy
names no verified reporting destination. Do not assume GitHub private
vulnerability reporting is enabled.

## Reporting a suspected vulnerability

Do not put vulnerability details in ordinary issues, pull requests, comments,
or other shared reports. Private repository issues are visible to other people
with access and can become public if repository visibility changes; they are
**not a durable confidential disclosure channel**.

If you already have a trusted direct contact with the repository owner, ask for
a verified confidential route without sending vulnerability details. Otherwise,
retain the details privately until the owner publishes a verified route here.
Do not send reports to guessed email addresses or unverified reporting links.
This interim guidance does not establish a new support or disclosure channel.

Once a route is verified, start with the affected version/commit, a concise
impact description and a minimal synthetic reproduction, without real secrets
or personal data. Coordinate disclosure with the owner rather than posting
exploit details while a report is being assessed.

Never upload credentials, tokens, environment files or values, raw runtime
output, inspect payloads, application/container logs, or personal data in
ordinary reports. Do not run destructive WSL debugging steps to gather evidence.
For non-security bugs and usage questions, follow [Support](SUPPORT.rst).

## Security-relevant scope

PodWin is an agent sandbox runtime. Reports in scope include sandbox isolation
or network deny-all bypass, MCP request handling (the opt-in local named pipe and
its confirmation requirement), consent bypass for create, execute, or destroy,
secret or environment-value leakage into logs or diagnostics, unsafe command
construction, and update-feed authenticity. The native sandbox path has not been
live-qualified; do not run exploit attempts against real WSL sessions or Docker
Desktop.

## Private reporting route

No confidential reporting route is set up yet, so this policy names no email
address or link. Until one is published here, do not post vulnerability details,
exploit steps, credentials or other sensitive data in public issues, discussions
or pull requests.
