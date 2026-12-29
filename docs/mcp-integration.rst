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

The sidecar
-----------

An MCP client talks to PodWin through a small console program, the *sidecar*. It is installed with
PodWin, but Windows never starts it automatically. The app package registers the alias
``podwin-mcp.exe`` for it (a ``windows.appExecutionAlias`` extension that starts
``PodWin.McpServer.exe``), so the sidecar runs with PodWin's package identity,
``MightyB.PodWin_d0y5j9g26c5nc``. Your MCP client starts the alias. The alias never starts
PodWin itself.

The same program has a second alias, ``podwin.exe``, for the read-only `command line
<user-guide.rst#command-line>`_. Only a first argument ``--pipe`` starts the MCP connection. MCP tools can't
reach the command line, and the command line can't reach the listener.

Enable the listener and configure a client
------------------------------------------

The listener is off by default. Confirm **Enable MCP for this launch** in
**Agent Sandboxes** to enable it for the current launch only. The App then
returns an ephemeral endpoint through the ``Endpoint`` property of
``AgentMcpHost.EnableFromUserAction``. While the listener is serving, the page
shows what its last copy action copies, and three actions copy it:

* **Copy JSON config** copies the server entry as JSON: the command and its
  arguments.
* **Copy raw command** copies the same command as one command line. An argument
  that needs quotes is double-quoted, so that Command Prompt and PowerShell both
  run the line as one command. A quoted program path needs ``&`` and a space in
  front of it in PowerShell. If a character in the line can't be quoted for both
  shells (a ``%`` for Command Prompt, or a ``$``, a backtick or a curly double
  quote for PowerShell), PodWin writes the line for the shell that takes it and
  says which shell that is.
* **Copy for** copies the complete configuration for GitHub Copilot, Visual
  Studio Code or Claude Desktop. The message afterwards names the file that the
  configuration belongs in.

The buttons are off while MCP is off, and say why. Copying changes nothing: it
doesn't turn MCP on, it never writes to another app's files, and PodWin saves
nothing about it. The message afterwards names the format and says how long the
configuration works. If the clipboard is unavailable, the message says so and
nothing was copied.

Configure a trusted local MCP client to start the sidecar with these exact
arguments issued by the App::

    --pipe <exact-issued-name> --app-executable <absolute-trusted-PodWin.exe>

The configuration uses the alias's full path::

    {
      "command": "C:\\Users\\<account>\\AppData\\Local\\Microsoft\\WindowsApps\\MightyB.PodWin_d0y5j9g26c5nc\\podwin-mcp.exe",
      "args": [
        "--pipe", "<exact-issued-name>",
        "--app-executable", "<absolute-PodWin.exe>"
      ]
    }

Do not change the arguments that PodWin issues. Open PodWin and enable MCP for the current launch
first.

A copied configuration works only until you turn off MCP or close PodWin. Each
time MCP starts, PodWin issues a new pipe name, so a configuration that you
copied before no longer works. Whenever MCP turns on, the page says so: a
configuration from an earlier launch no longer works, and neither does one that
you copied in this launch before MCP started again. A notice on the connection card
says it, and the result line doesn't repeat it. The notice also appears when PodWin
starts after it closed with MCP on. PodWin saves nothing for this except the MCP
preference that it already keeps, and it never saves a pipe name.

Any program that has the configuration can ask for sandboxes while MCP is on.
Creating a sandbox, running a command in it and destroying it still need your
approval in PodWin. Listing sandboxes doesn't: ``list_sandboxes`` reads only the
sandboxes that PodWin keeps in memory for this launch. For each sandbox, it
returns the ID, the container ID, the state, the time it was created, the time it
expires and the token count, and nothing else.

Client presets
--------------

**Copy for** writes the complete JSON for one client and names its file. You
paste it yourself. If that file already lists other servers, add only the
``podwin`` entry to them. PodWin isn't affiliated with these vendors. Each
preset follows only what the vendor's own page says, as read on 2026-12-23.
File names and JSON shapes have changed several times, so read the vendor's page
before you paste.

.. list-table::
   :header-rows: 1
   :widths: 18 32 50

   * - Client
     - File
     - Documentation
   * - GitHub Copilot
     - ``%USERPROFILE%\.copilot\mcp-config.json``, or
       ``%COPILOT_HOME%\mcp-config.json`` when ``COPILOT_HOME`` is set
     - `Adding MCP servers (GitHub Copilot CLI)
       <https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers>`_
       and `Customizing the GitHub Copilot app
       <https://docs.github.com/en/copilot/how-tos/github-copilot-app/customize-github-copilot-app>`_
   * - Visual Studio Code
     - ``%USERPROFILE%\.copilot\mcp-config.json``, or
       ``%COPILOT_HOME%\mcp-config.json`` when ``COPILOT_HOME`` is set
     - `MCP servers in Visual Studio Code
       <https://code.visualstudio.com/docs/agent-customization/mcp-servers>`_
       and `MCP configuration reference
       <https://code.visualstudio.com/docs/agents/reference/mcp-configuration>`_
   * - Claude Desktop
     - ``%APPDATA%\Claude\claude_desktop_config.json``
     - `Connect to local MCP servers
       <https://modelcontextprotocol.io/docs/develop/connect-local-servers>`_

GitHub's CLI command reference and the Visual Studio Code page both say that
the file is in the folder that ``COPILOT_HOME`` names when that variable is set.
So for GitHub Copilot and Visual Studio Code, PodWin names
``<COPILOT_HOME>\mcp-config.json`` when ``COPILOT_HOME`` is set in PodWin's own
environment to a full path, such as ``D:\Tools\Copilot`` or
``\\server\share\copilot``. One pair of quotes around the value doesn't matter.
If the variable holds anything else, such as a name with no drive or ``C:``
alone, PodWin can't tell which folder it means, so it names
``%COPILOT_HOME%\mcp-config.json`` instead. When the variable isn't set, PodWin
names the first path in the table. PodWin reads the variable when it builds the
message and only shows the path. It never opens, checks or writes it. If you set
the variable only in a terminal or only for the client, PodWin can't see it and
names the default path, so use the folder that your client reads.

GitHub Copilot and Visual Studio Code get the same text, because both pages name
the same user file. It has a top-level ``mcpServers`` object::

    {
      "mcpServers": {
        "podwin": {
          "type": "stdio",
          "command": "<command>",
          "args": [
            "--pipe",
            "<exact-issued-name>",
            "--app-executable",
            "<absolute-PodWin.exe>"
          ],
          "tools": ["*"]
        }
      }
    }

Claude Desktop gets the shape of the Model Context Protocol page, with no
``type`` and no ``tools``::

    {
      "mcpServers": {
        "podwin": {
          "command": "<command>",
          "args": [
            "--pipe",
            "<exact-issued-name>",
            "--app-executable",
            "<absolute-PodWin.exe>"
          ]
        }
      }
    }

What the vendors' pages settle, and what they leave open:

* GitHub's CLI page documents ``~/.copilot/mcp-config.json`` with a top-level
  ``mcpServers`` object, and its JSON example writes ``"type": "local"``. Its
  `CLI command reference
  <https://docs.github.com/en/copilot/reference/copilot-cli-reference/cli-command-reference>`_
  settles the type name: ``type`` accepts ``"local"`` or ``"stdio"``, and
  ``"local"`` is the default. The reference also says that ``COPILOT_HOME``
  replaces ``~/.copilot``. PodWin writes ``"type": "stdio"``, the standard
  protocol name, which is compatible with Visual Studio Code. GitHub's page about
  the GitHub Copilot app says that servers configured for the CLI are available
  in the app. GitHub's page for
  `Copilot Chat in an IDE
  <https://docs.github.com/en/copilot/how-tos/provide-context/use-mcp/extend-copilot-chat-with-mcp>`_
  still shows ``.vscode/mcp.json`` with ``servers``, which disagrees with the
  Visual Studio Code page.
* The Visual Studio Code page lists ``$COPILOT_HOME/mcp-config.json``, or
  ``~/.copilot/mcp-config.json`` when ``COPILOT_HOME`` is unset, and a
  ``.mcp.json`` file in the workspace root for the Copilot harness, both with
  ``mcpServers``. It calls the older ``.vscode/mcp.json`` format with ``servers``
  deprecated. PodWin doesn't write that format.
* The Model Context Protocol page opens the file with **Settings**,
  **Developer**, **Edit Config**, puts it at
  ``%APPDATA%\Claude\claude_desktop_config.json`` on Windows, and says that
  Claude Desktop has to be quit and started again. No page that was read says
  where a Microsoft Store installation of Claude Desktop keeps the file, or
  documents a ``type`` field for a local server. If **Edit Config** opens a
  different file, paste into that one.

Run the MCP client as the same Windows user and at the same elevation as PodWin.
If PodWin runs as administrator, start the MCP client as administrator too.
Otherwise, PodWin refuses the sidecar before MCP bytes are sent. Running the
client at the same elevation never substitutes for the per-request UI
confirmation: an agent request is not user consent.

Run the sidecar from a source build
-----------------------------------

A development build has no ``podwin-mcp.exe`` alias, because only the app package registers
it. Publish the sidecar yourself, and keep the whole publish output together::

    dotnet publish src\PodWin.McpServer\PodWin.McpServer.csproj -c Release -p:PublishMcpSidecar=true -o artifacts\mcp

The app's own publish uses ``PodWin.McpServer.dll`` as a library and does not publish the
sidecar program. The configuration that a development build copies names
``PodWin.McpServer.exe``. Replace that command with the full path of the published
``PodWin.McpServer.exe``, or put its folder where the MCP client can find it. Do not change
the arguments that PodWin issues.

What each stop or erase action does
-----------------------------------

Three actions sound alike. Each carries one short tag, and the same tag appears
next to the action on the page, in its dialog, in the user guide and here.

* **Kill Switch**: *Stops now. Keeps data.* One click on a sandbox card, with no
  second dialog. PodWin closes the sandbox to new requests, cancels the running
  command, releases the sandbox's network relay, and sends the container a kill
  signal. It then asks WSLc whether the container ended. Only with that proof the
  card shows **Stopped**, and Kill Switch is off for it. The container and its
  disk stay. If PodWin can't confirm the stop, the page says that it couldn't
  stop the sandbox and that the sandbox may still be running, and Kill Switch is
  on again.
* **Destroy**: *Deletes the container. Keeps its disk.* Only an agent can request
  it, through ``destroy_sandbox``, and the page has no Destroy button. You approve
  each request in a dialog whose default is **Cancel**. PodWin then force-deletes
  the exact container, which ends anything still running in it, and keeps the
  sandbox folder with its VHDX and ownership record. PodWin refuses while a
  command is running or the sandbox's identity is unproven. If the deletion
  fails, PodWin reports the failure and the sandbox stays closed to new requests.
* **Remove retained data**: *Deletes files for good.* Only you can do it, from the
  retained data list, never through MCP. PodWin first checks that the sandbox
  isn't active in this launch, that nothing is using its files and that WSLc no
  longer lists it. The dialog names the files, and its default is **Cancel**.
  **Remove permanently** deletes ``owner-v2.json``, ``storage\storage.vhdx``,
  ``storage\swap.vhdx`` and the sandbox folder. The files don't go to the
  Recycle Bin. If removal stops partway, the notice reports the verified bytes
  that were removed, and you can try again.

Other things stop sandboxes, or don't. TTL expiry and the token-budget limit stop
the container the way Kill Switch does. A command that is canceled or times out
stops only its own process. **Disable MCP** closes the listener and cancels
pending requests, but it stops and deletes no sandbox. Closing PodWin releases
its owners without proving that native cleanup happened.

Sandbox data lifecycle
----------------------

Each sandbox has its own folder under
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
The SDK has no compaction call. The **Storage** card can ask Windows to compact
one stopped disk after a review, but that is off until it has been proven on a
real PC, and MCP has no tool for it.

Uninstalling or resetting PodWin removes its settings and diagnostics but does
not remove ``%USERPROFILE%\.podwin\PodWin.Sandboxes.Store``. Use
**Remove retained data** on **Agent Sandboxes** to remove one stopped sandbox
folder, or select several and use **Remove selected**. This app action is user-only: MCP has no remove or reclaim tool, and an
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
* fingerprints of the build type and the user in each endpoint name, so the Store app and a
  development build use different pipes;
* one instance per client;
* ``FILE_FLAG_FIRST_PIPE_INSTANCE``;
* native ``PIPE_REJECT_REMOTE_CLIENTS`` (CreateNamedPipe pipe-mode bit 0x8), so
  remote clients are rejected;
* a server process ID check. Before sending MCP bytes, the sidecar verifies the
  server PID embedded in the nonce-bearing name and its exact configured App
  image path.

Before connecting, the sidecar verifies that the endpoint belongs to the same build type and
the current user. The App listener independently checks the peer account and elevation.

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
  longer current. This is what an old configuration reports after MCP was
  turned off, after PodWin closed, or after MCP started again. Open PodWin,
  enable MCP for that launch, and copy fresh client configuration.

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
  image pull and removal, Run, Start, Stop, Restart, Delete, inspect, logs, resource usage,
  session events and Agent Sandbox). The human sandbox trial is on there too, without a
  recorded check on an ARM64 PC.
* Network allowlisting beyond deny-all and token metering aren't available yet.
  Compacting a disk is off until it has been proven on a real PC, and only the
  **Storage** card can do it.
* MCP-initiated retained-data removal is intentionally unsupported. The MCP
  tools have no removal, reclamation, or compaction call, and only the consent-gated
  **Remove retained data** user action removes stopped sandbox folders.
