Agent sandboxes and local MCP integration
=========================================

Overview
--------

PodWin ships an opt-in local MCP server, ``PodWin.McpServer``, that lets a local
AI coding agent request sandboxes. The listener is off by default. There is no
discovery file, saved credential, automatic App launch, or startup listener.
The protocol version is ``2025-11-25``, implemented with the official
ModelContextProtocol 2.4.0 SDK.

The human **Try an image in a sandbox** flow is separate from MCP and needs none of
this setup; see the Images section of the user guide.

Sidecar by channel
------------------

For the **Direct** channel, ``src\PodWin.McpServer`` remains a separate, opt-in
console sidecar. Publish it explicitly, and keep the complete publish output
together::

    dotnet publish src\PodWin.McpServer\PodWin.McpServer.csproj -c Release -p:PublishMcpSidecar=true -o artifacts\mcp

The Direct App publish and Velopack payload continue to use
``PodWin.McpServer.dll`` as an in-process implementation dependency; they do
not publish the Direct sidecar executable. Configure the MCP client with the
published sidecar's full path, or place ``PodWin.McpServer.exe`` where the
client can resolve it.

For the **Store** channel, the MSIX includes ``PodWin.McpServer.exe``, its
runtime files, and its dependency closure. The package has a single PodWin
``Application``. Its full-trust ``windows.appExecutionAlias`` extension
registers ``podwin-mcp.exe`` and selects ``PodWin.McpServer.exe`` with the
extension's ``Executable`` attribute. Invoking that alias therefore launches
the sidecar with PodWin's package identity
(``MightyB.PodWin_d0y5j9g26c5nc``), rather than launching ``PodWin.exe``. It is
installed with PodWin, but Windows never starts it automatically.

Enable the listener and configure a client
------------------------------------------

The listener is off by default. Confirm **Enable MCP for this launch** in
**Agent Sandboxes** to enable it for the current launch only. The App then
returns an ephemeral endpoint through the ``Endpoint`` property of
``AgentMcpHost.EnableFromUserAction``. While the listener is serving, the view
shows the sidecar command and its issued arguments on one line. **Copy client
config** copies the full client configuration as JSON.

Configure a trusted local MCP client to launch the channel's sidecar with these
exact arguments issued by the App::

    --pipe <exact-issued-name> --app-executable <absolute-trusted-PodWin.exe>

The Store configuration uses the bundled alias's absolute WindowsApps path::

    {
      "command": "C:\\Users\\<account>\\AppData\\Local\\Microsoft\\WindowsApps\\MightyB.PodWin_d0y5j9g26c5nc\\podwin-mcp.exe",
      "args": [
        "--pipe", "<exact-issued-name>",
        "--app-executable", "<absolute-Store-PodWin.exe>"
      ]
    }

The Direct command and argument shape stay unchanged::

    {
      "command": "PodWin.McpServer.exe",
      "args": [
        "--pipe", "<exact-issued-name>",
        "--app-executable", "<absolute-Direct-PodWin.exe>"
      ]
    }

You can replace the Direct command with that sidecar's absolute publish path if
the MCP client cannot resolve ``PodWin.McpServer.exe``. Do not replace either
endpoint argument from the JSON that PodWin issues. The Store alias does not
find or launch PodWin; both channels still require you to open PodWin and
enable MCP for the current launch first.

Run the MCP client as the same Windows user and at the same elevation as PodWin.
If PodWin runs as administrator, start the MCP client as administrator too.
Otherwise, PodWin refuses the sidecar before MCP bytes are sent. Running the
client at the same elevation never substitutes for the per-request UI
confirmation: an agent request is not user consent.

Sandbox data lifecycle
----------------------

Direct and Store use separate per-sandbox roots:
``%LOCALAPPDATA%\PodWin.Sandboxes.Direct`` and
``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. The App creates a GUID-named
directory only after the user confirms a sandbox create request. The sandbox
directory, its ownership record, and its disk directory use a private
current-user ACL. The listener never creates these directories merely by being
enabled.

Kill Switch and TTL expiry stop the exact container. Destroy also requires
fresh consent and deletes that container, but it does not delete the retained
GUID directory or reclaim the VHDX. Closing PodWin releases the manager's
owners and clears the process-local registry without proving native deletion.
The next launch does not scan, reconnect, or clean stale sandbox directories.
VHDX compaction is unavailable with the pinned SDK.

Store uninstall and Reset remove package-local settings and diagnostics but do
not remove ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. Use
**Remove retained data** on **Agent Sandboxes** to remove one stopped sandbox
folder. This app action is user-only: MCP has no remove or reclaim tool, and an
agent request cannot start it. The action requires specific UI confirmation,
rechecks ownership and WSLc registration, and deletes only the exact retained
sandbox folder. If PodWin cannot verify the folder, close PodWin and follow the
manual removal steps in the user guide after the exact WSLc registration is
absent. Do not delete the complete ``.podwin`` directory or any
PodWin-owned-session directory.

The listener calls the same DI-held ``ISandboxManager`` as the view, using a
fresh immutable snapshot of server defaults. Create overrides can only narrow
those defaults.

Listener shutdown closes admission and drains manager calls before retained
owners are released. A stalled SDK listener has a bounded drain after its pipe is
closed; actual owner work is not released prematurely.

Tools
-----

Exactly four tools are exposed:

* ``create_sandbox``
* ``exec_command``
* ``list_sandboxes``
* ``destroy_sandbox``

Create, execute, and destroy each need UI confirmation. Failures use protocol
errors or fixed, redacted tool errors, never an empty success. Command exit
codes, including nonzero codes, remain command results.

When WSLc refuses a call for a reason that the user or an administrator can fix,
the tool error names it: ``ContainersBlockedByPolicy``, ``RegistryBlockedByPolicy``,
``WslUpdateNeeded`` or ``PodWinUpdateNeeded``. Any other failure stays
``SandboxOperationFailed``. These codes carry no number, message or path. The
Agent Sandboxes page tells the user what to do about an agent's failed create.

``exec_command`` preserves the exact argv array across the MCP boundary. When
the image provides POSIX ``sh`` and the required private-tmp operations, PodWin
starts a minimal lifecycle wrapper. It uses one of two modes:

* **Process-group mode:** a foreground probe selects this mode only when
  ``setsid`` can start an inner shell whose process group ID equals the tracked
  PID. An outer ``sh`` then runs a foreground ``setsid sh -c`` without ``-w`` or a
  background job, passing the inner wrapper and argv as positional values. The
  inner shell records its own PID and start identity and owns its own process
  group; the wrapper uses ``exec "$@"``. The outer shell preserves stdin and the
  command's default SIGINT and SIGQUIT dispositions, then returns the child's
  status, including 128+signal for a signal death. The same foreground mode works
  with util-linux and BusyBox ``setsid``.
* **PID-only mode:** when no usable ``setsid`` is available, the wrapper
  records the PID and start identity and uses ``exec "$@"``. The kill addresses
  only the tracked process.

A missing command exits with status 127, and PodWin reports that status unchanged.
For a script file without a shebang, an ``exec "$@"`` result of ``ENOEXEC`` follows
POSIX shell rules: the shell runs the file under the sandbox's ``/bin/sh``.

The wrapper writes the relevant PID and start identity to a unique file under a
mode-0700 private temporary directory. The probe rejects that directory when it
is a symlink or is not owned by the current user, and the temporary PID write
uses atomic rename and noclobber semantics.
In every mode, user-supplied values remain positional arguments and are never
interpolated into a shell program. The host does not wrap an argv whose first
element starts with ``-``, because POSIX ``exec`` can interpret that value as an
option.

Canceling a request or reaching its deadline starts a fresh in-container
``sh`` exec. The shell reads only that command's file, verifies the recorded
start identity, and uses its built-in ``kill`` on the process group first and
falls back to the PID. In process-group mode it requires the current group ID
to equal the tracked PID before sending SIGKILL to the group. In PID-only mode
it addresses only the PID. PodWin waits for the original SDK process to report
``Exited`` within the bounded confirmation interval and removes the
per-command file afterward. A confirmed stop means only that the tracked
process exited. It is a best-effort stop for well-behaved commands, not
containment against a hostile workload, and it does not prove that children
that left that group stopped. PID-only mode confirms only the tracked process.
For immediate containment, only Kill Switch or Destroy contain the sandbox
workload on demand; TTL expiry also stops survivors when the container reaches
its deadline. A failed kill or missing exit remains an unconfirmed failure; it
is not presented as a successful stop and does not silently stop the whole
container. Images without the lifecycle-wrapper prerequisites execute the
original argv directly. Those direct-execution cases retain the honest
unconfirmed limitation for cancellation and timeout.

Removing retained data is not exposed by any of these four tools. It has no
MCP call, and an agent request is never confirmation for **Remove retained
data**.

``create_sandbox`` accepts an optional ``output_budget_bytes`` that can only lower
the cumulative per-sandbox output budget. ``exec_command`` always returns
``output_budget`` (``limit_bytes``, ``used_bytes``, ``remaining_bytes``, or null).
This is a byte budget over returned stdout and stderr, not a token count;
``tokens_used`` stays null. Once the budget is exhausted, ``exec_command`` fails
before dispatch with ``OutputBudgetExhausted``. The first text block is the bare
code, and the second is JSON with the byte counts. This is distinct from
``OutputLimitExceeded``.

Consent
-------

An agent request is not user consent. Every create, execute, and destroy request
presents its exact immutable image, ID, resources, allowlist, limits, and argv in
a UI confirmation. No client-supplied flag grants authority.

Closing the dialog, losing the window, cancellation, or changing the listener
invalidates pending consent. Cancel changes nothing. Automatic TTL and budget
stopping is disclosed before creation. Reconnecting does not reset a sandbox's
retained lifetime or consent.

Security model
--------------

The Windows-only named pipe uses:

* a protected DACL that grants access only to the current user SID;
* a pipe owner matching the token's default owner, as required by .NET's
  ``PipeOptions.CurrentUserOnly`` client check;
* matching peer account and elevation checks;
* channel and user fingerprints in each endpoint name, so Direct and Store
  sidecars for the same user use distinct pipes;
* one instance per client;
* ``FILE_FLAG_FIRST_PIPE_INSTANCE``;
* native ``PIPE_REJECT_REMOTE_CLIENTS`` (CreateNamedPipe pipe-mode bit 0x8), so
  remote clients are rejected;
* a server process ID check. Before sending MCP bytes, the sidecar verifies the
  server PID embedded in the nonce-bearing name and its exact configured App
  image path.

Before connecting, the sidecar verifies that the endpoint belongs to the same
distribution channel and current user. The App listener independently checks the
peer account and elevation, not its distribution channel. This sidecar-side
channel check prevents a Direct sidecar from connecting to a Store endpoint and
a Store sidecar from connecting to a Direct endpoint.

Windows API contracts:
`CreateNamedPipeW <https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-createnamedpipew>`_
and
`GetNamedPipeServerProcessId <https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-getnamedpipeserverprocessid>`_.

No impersonation, permissive DACL, remote endpoint, or default-session fallback
is used. No protocol payload logger is installed.

Troubleshooting
---------------

A refused tool call keeps the MCP response as the fixed ``AppUnavailable``
error. The sidecar writes one sanitized category line to stderr:

* ``AppUnavailable: PodWin refused this MCP sidecar (it must run as the same Windows user and at the same elevation as PodWin)``
  means that the client and PodWin have different users or elevations. Restart
  the MCP client in the same user session and at the same elevation as PodWin.
* ``AppUnavailable: the PodWin app identity did not match this configuration. Copy the client configuration from PodWin again.``
  means the configured PodWin process ID or exact executable path did not match
  the connected App. Copy the configuration from the enabled PodWin launch
  again.
* ``AppUnavailable: PodWin's MCP listener is not reachable (enable MCP for this launch and copy fresh client configuration)``
  means that the listener is closed, unavailable, or the issued endpoint is no
  longer current. Open PodWin, enable MCP for that launch, and copy fresh
  client configuration.

These diagnostics never include the pipe name, nonce, process ID, path, or
exception message. They do not grant consent or authorize a sandbox operation.

Limits
------

* UTF-8 request frames and arguments are limited to 65536 bytes and nesting depth
  to 16, checked before SDK parsing, including partial frames.
* Each connection permits at most 16 pending request IDs and 64 notifications,
  including initialization and cancellation. Exceeding either limit refuses the
  transport.
* Responses are limited to 16 MiB per frame, so a full 1 MiB command output still
  fits when duplicated as structured JSON and escaped JSON text.
* One tool call per connection is admitted. Excess calls return ``Busy``.

Duplicate keys, malformed or truncated JSON, and oversized frames explicitly
refuse the transport.

Current limitations
-------------------

* Live App and sidecar qualification is not complete.
* Native isolation is not complete.
* Native ARM64 hands-on verification covers one device only (build 28000, WSLc 3.1.0;
  container create, pull, inspect, logs, stats, events, Stop, Delete, image removal and
  Agent Sandbox). The human sandbox trial stays x64-only.
* Direct and Store expose the same Agent Sandboxes page, Ctrl+6 route, consent
  model, four MCP tools, and WSLc sandbox lifecycle.
* Network allowlisting beyond deny-all, token metering, and VHDX compaction
  aren't available yet.
* MCP-initiated retained-data removal is intentionally unsupported. The MCP
  tools have no removal or reclamation call, and only the consent-gated
  **Remove retained data** user action removes one stopped sandbox folder.
