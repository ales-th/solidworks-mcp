# Usage

This is the canonical user reference for configuration, troubleshooting, known issues, the optional agent skill, and migration from the legacy Python SolidWorks MCP server. For the quickstart see [README.md](../README.md); for every tool and parameter see [docs/tools.md](tools.md).

## Configuration

The server reads configuration from environment variables; set them in your MCP client's `env` block or in the environment that launches the server. Defaults apply when a variable is unset or empty.

| Variable | Default | Effect |
|---|---|---|
| `SWMCP_TIMEOUT_S` | `50` | Per-call time limit in seconds, counted from when the call starts running. Long-running tools use their own longer limits and report progress. |
| `SWMCP_QUEUE_WAIT_S` | `20` | Seconds a call waits for its turn on the SOLIDWORKS thread before returning `BUSY`. |
| `SWMCP_AUTO_LAUNCH` | `off` | Enable with `1`, `true` or `on`. Launches SOLIDWORKS on the first attach if it is not running; after a disconnect only `sw_connect {launch:true}` may launch it. |
| `SWMCP_VBA` | `off` | Enable `vba_run` with `1`, `true` or `on`. Off by default because `vba_run` executes arbitrary code with your rights. |
| `SWMCP_DATA_DIR` | `%LOCALAPPDATA%\solidworks-mcp` | Folder for journals, registry, backups, scratch files and logs. |
| `SWMCP_OUTPUT_DIR` | `%USERPROFILE%\Documents\solidworks-mcp` | Base folder for relative file paths. |
| `SWMCP_WRITE_ROOTS` | user profile, `%TEMP%`, the output folder | Extra `;`-separated folders the server may write to, in addition to the default write roots below. |
| `SWMCP_ALLOW_NETWORK_PATHS` | `off` | Allow `\\server\share` paths. Only `1` or `true` enable it. |
| `SWMCP_WELDMENT_PROFILES` | none | Extra `;`-separated weldment profile root folders, searched besides SOLIDWORKS' Weldment Profiles location and per-version registry values. Discovered profile roots (including these) may also be written by `weldment_profile_add`. |
| `SWMCP_TOOLSETS` | all | Comma-separated toolset names to expose (for clients that cap the tool count), e.g. `session,documents,inspect,sketch,features`. Available: `session`, `documents`, `inspect`, `sketch`, `features`, `reference`, `bodies`, `sheetmetal`, `weldments`, `assembly`, `drawing`, `export`, `properties`, `simulation`, `automation`. `session` is always kept. |
| `SWMCP_READ_ONLY` | `off` | Enable with `1`, `true` or `on` to expose only read-only tools. |
| `SWMCP_LOG_LEVEL` | `Information` | File log level (`logs\solidworks-mcp-<date>.log` under `SWMCP_DATA_DIR`); stderr receives warnings and above. |
| `SWMCP_EXPERIMENTAL` | `off` | Enable with `1`, `true` or `on` to try unverified API paths (currently the Hole Wizard tapped-hole thread recipe; otherwise tapped holes are made as their tap-drill holes). |

Write access is limited to the user profile, `%TEMP%`, the output folder, extra `SWMCP_WRITE_ROOTS`, and the weldment profile root chosen by `weldment_profile_add` (discovered from SOLIDWORKS file locations, registry values and `SWMCP_WELDMENT_PROFILES`; passed as an allowed root for that call). Separately, `material_add` writes its custom material library directly into SOLIDWORKS' configured custom material folder (*Tools > Options > File Locations > Material Databases*), outside these PathPolicy write roots. Network paths are refused unless `SWMCP_ALLOW_NETWORK_PATHS` is set to `1` or `true`.

## Troubleshooting

Start with the error's `Hint`, and have the agent call `sw_help {topic:"recovery"}` for the full error-code guide (the server makes no SOLIDWORKS call for this). Typical situations:

| Symptom | What to do |
|---|---|
| `NOT_CONNECTED … running but can't be reached` | SOLIDWORKS is still starting, or SOLIDWORKS and your MCP client run at different privilege levels (one as administrator, the other not). Start SOLIDWORKS, run both at the same level, or call `sw_connect {launch:true}` if launching is intended. |
| `DIALOG_BLOCKING` | SOLIDWORKS has a dialog open. Answer it in SOLIDWORKS, or let the agent call `dialog_list` and ask you. `dialog_respond` is for the agent's own dialog or when you explicitly confirm the answer. |
| `TIMEOUT` | The call may still finish. Check `sw_status` and its `recentOps` before retrying; raise `SWMCP_TIMEOUT_S` for big models. |
| The client times out around 60 s (some clients, e.g. Claude Desktop) | Keep calls short; long operations report progress. The default per-call limit is 50 s (`SWMCP_TIMEOUT_S`). |
| A call seems stuck | Check `sw_status` first; if it does not recover, restart the MCP server, then SOLIDWORKS if needed (save your work before restarting SOLIDWORKS). |
| `BUSY` | Another call or server process holds the SOLIDWORKS thread, or the queue wait elapsed. Wait for the current call or SOLIDWORKS command to finish and retry; run one agent at a time per SOLIDWORKS. |
| `NOT_OWNED` | The agent tried to change one of your documents. Approve `doc_activate {doc, allowEdit:true}` (a backup is saved first) or let it work in a new document. |
| Build error "SOLIDWORKS interop assemblies not found" | Set `SOLIDWORKS_DIR` to your SOLIDWORKS install folder containing `api\redist`, or pass `-p:SolidWorksDir=...`. |
| Where are the logs? | `%LOCALAPPDATA%\solidworks-mcp\logs\solidworks-mcp-<date>.log` by default (or `logs\solidworks-mcp-<date>.log` under `SWMCP_DATA_DIR`). Include the relevant log lines and `sw_status` output in bug reports. |

### Smart App Control

Windows Smart App Control / Application Control can block an unsigned freshly built `solidworks-mcp.exe` or `SolidWorksMcp.Core.dll` with "An Application Control policy has blocked this file" (Code Integrity event 3077).

- `tools\install.ps1` first tries the exe and falls back to registering the DLL through the Microsoft-signed `dotnet` host when the exe cannot start. Pass `-Dotnet` to use that path from the start.
- Manual registration through the `dotnet` host:
  ```powershell
  claude mcp add --scope user solidworks -- dotnet "<folder>\solidworks-mcp.dll"
  ```
- This `dotnet` host fallback is the main workaround when the exe is blocked. If the DLL is also blocked, allow the built executable/DLL (or its containing folder) through Windows Security or the application-control policy UI. Rebuilding does not reliably change the block verdict because Release builds are deterministic (`Directory.Build.targets`). Signed releases are planned (ROADMAP T2.6).

## Known issues

- **Long sessions slow SOLIDWORKS down.** After a few hundred documents in one SOLIDWORKS session (heavy agent use or the test suite), creating and closing documents can take 20 seconds to minutes. Restart SOLIDWORKS.
- **Drawing annotations in a long session.** `drw_center_marks` and `drw_dimensions_auto` sometimes stop adding anything after other modelling in the same session, until SOLIDWORKS is restarted; the cause is unknown and their hints say so.
- **STEP AP242** may come out as AP203 depending on the installation's license; the export then refuses with `NOT_SUPPORTED` instead of writing a mislabelled file.
- **Experimental paths.** `SWMCP_EXPERIMENTAL=1` enables API paths that are not fully verified yet (currently the Hole Wizard tapped-hole thread recipe; otherwise tapped holes are tap-drill holes without thread geometry). Independently of that flag, tools with experimental variants are marked inline as experimental in their tool descriptions (for example, `body_combine` and `SWMCP_EXPERIMENTAL`-gated options); see [docs/tools.md](tools.md) and [ROADMAP.md](../ROADMAP.md).
- **Gear mates** read their ratio back reversed; the tool accepts this and reports it.
- **Unavailable capabilities.** Some features are blocked by the SOLIDWORKS API or not implemented yet. See the [Blocked by the API](../ROADMAP.md#blocked-by-the-api) list in [ROADMAP.md](../ROADMAP.md) and the per-tool notes in [docs/tools.md](tools.md).

## Agent skill

An optional agent skill ships in [`skills/solidworks-mcp`](../skills/solidworks-mcp/SKILL.md). It gives the agent conventions and worked workflows (modelling, editing existing parts and STEP files, assemblies, drawings, sheet metal, weldments, simulation and more).

- To use it with a client that supports skills, copy the `skills/solidworks-mcp` directory into your client's skills folder. For Claude Code, that is typically `~/.claude/skills/solidworks-mcp/` for user scope or `.claude/skills/solidworks-mcp/` inside a project; check your client's documentation for its exact skills location.
- The server also sends its core conventions (units, coordinate system, geometry references, document ownership and error recovery) to the client at connect time as server instructions.
- Inside a session, the agent can call `sw_help` for built-in help that makes no SOLIDWORKS call: `sw_help` lists the topics, and `sw_help {topic:"recovery"}` explains every error code. Available topics: `conventions`, `entityref`, `workflow_plate`, `workflow_enclosure`, `editing`, `recovery`, and `tools`.

## Migrating from the legacy Python server

To switch from the legacy Python SolidWorks MCP server:

1. Remove the old registration with `claude mcp remove solidworks -s user`, and remove its entry from the Claude Desktop configuration. Never register both servers at once.
2. Remove or rename any skill written for the old server; install this project's optional skill if wanted (see [Agent skill](#agent-skill)).
3. Check the SOLIDWORKS options the legacy server may have changed: system preference 75 (STEP application protocol, under *Tools > Options > Export*), toggle 10 (*Input dimension value*), and the preference IDs 228 and 74 flagged in the historical design notes (see git history). Current releases journal and restore the system options they change.
