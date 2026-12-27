Getting help with PodWin
========================

Start with the `user guide <docs/user-guide.rst>`_ and
`troubleshooting guide <docs/troubleshooting.rst>`_. They describe PodWin
behavior and limits. Check their stated scope before treating an unavailable
feature as a regression.

Where to ask
------------

Email `support@podwin.app <mailto:support@podwin.app>`_ for general PodWin
support. Use `GitHub issues <https://github.com/swigerb/PodWin/issues>`_ for
non-sensitive bugs, feature requests and usage questions, choosing the matching
form. Search existing issues first and keep each report focused on one problem.
Discussions are not enabled. Support response times are not guaranteed.

Suspected vulnerabilities follow the `Security policy <SECURITY.md>`_, not
ordinary issues. Submit them privately through the
`GitHub advisory route <https://github.com/swigerb/PodWin/security/advisories/new>`_,
not in issues or pull requests. Private issues are not a durable confidential
channel: other collaborators can read them and they may become public after a
visibility change.

What to include safely
----------------------

Include the PodWin version from **Settings > About PodWin** (or the source commit
if you built it yourself), Windows edition/build, OS and app architecture, steps
using synthetic names/data, expected behavior, and actual behavior. Include a relevant WSL/WSLc
version only if already known; say "unknown" otherwise. Do not run runtime
commands merely to fill the form. Summarize fixed app error labels/codes and
what safe troubleshooting you already tried. For an Agent Sandbox or MCP
problem, include the sandbox state shown in the panel and whether MCP was
enabled for that launch; never paste MCP requests, commands, or output.

Do not upload secrets, credentials, tokens, environment files or values, raw
runtime output, inspect payloads, application/container logs, or personal data.
Use synthetic examples instead. Review screenshots before attaching them;
remove identifying paths, account/session/container names and sensitive content.
An app-created diagnostic file is not automatically safe to share. PodWin takes credentials and
your Windows user name out of ``podwin-<date>.log``, but the log has real folder paths, IDs and the
names of containers, images and registries: copy the one line that matters and read it first.

Never run ``wsl --shutdown``, create/terminate/mutate sessions or workloads,
change WSL configuration, or touch Docker Desktop to gather report evidence.
Inventory reads can activate a VM; reporting a bug is not consent for that.
For code changes and safe test commands, see `Contributing <CONTRIBUTING.rst>`_.
