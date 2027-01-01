# solidworks-mcp

solidworks-mcp is an MCP server written in C#/.NET 11 that lets AI agents (Claude Code, Claude Desktop and other MCP clients) drive a locally running SOLIDWORKS through its official COM API. It provides 164 tools in 15 toolsets for sketching, part, assembly and drawing work, direct face editing, sheet metal and weldments, import/export, inspection, measurement, screenshots and static/simulation studies.

**Status: 0.1.4.** Windows 10/11 x64 only. The server is built against the interop assemblies of the local SOLIDWORKS installation; it is tested on SOLIDWORKS 2025 SP5, and other versions are untested (the build probes the SOLIDWORKS 2026-2023 registry keys for those assemblies). Please report what you find on other versions.

## Requirements

- Windows 10/11 x64
- SOLIDWORKS (tested on 2025 SP5; other versions are untested)
- [.NET 11 SDK](https://dotnet.microsoft.com/download) (`global.json` pins 11.0.100)
- git

## Quickstart (build from source)

```powershell
git clone https://github.com/ales-th/solidworks-mcp.git
cd solidworks-mcp
powershell -ExecutionPolicy Bypass -File tools\install.ps1
```

`tools\install.ps1` publishes the server into a versioned folder `%LOCALAPPDATA%\solidworks-mcp\bin\<version>-<timestamp>` (so a running copy never blocks an update), runs `--check-catalog`, and registers the server with Claude Code at user scope if the `claude` CLI is found; otherwise it warns and prints the manual registration command. It also prints a Claude Desktop JSON snippet for `%APPDATA%\Claude\claude_desktop_config.json` but never writes that file. Use `-Dotnet` to run through the `dotnet` host from the start, or `-NoRegister` to skip registration. If Windows blocks the freshly built binary, see [Smart App Control](docs/USAGE.md#smart-app-control).

To publish and register it yourself instead:

```powershell
dotnet publish src\SolidWorksMcp.Server -c Release -o "$env:LOCALAPPDATA\solidworks-mcp\bin\dev"
claude mcp add --scope user solidworks -- "$env:LOCALAPPDATA\solidworks-mcp\bin\dev\solidworks-mcp.exe"
```

For Claude Desktop, add the published executable under `mcpServers` in `%APPDATA%\Claude\claude_desktop_config.json` (the install script prints the exact snippet using the path it just built). For example, with the manual `bin\dev` publish above:

```json
{
  "mcpServers": {
    "solidworks": {
      "command": "C:\\Users\\<you>\\AppData\\Local\\solidworks-mcp\\bin\\dev\\solidworks-mcp.exe",
      "env": { "SWMCP_VBA": "off" }
    }
  }
}
```

You can check a manual publish with `solidworks-mcp.exe --check-catalog`, which should print `CATALOG: ok` (or `dotnet "<folder>\solidworks-mcp.dll" --check-catalog` if using the dotnet host).

## Try it

Start SOLIDWORKS, restart your MCP client if needed, then ask the agent something like:

> "Check the SOLIDWORKS status" or "Make a 100 × 60 × 6 mm plate with rounded corners and two 6 mm holes, then show me a screenshot."

The agent drives SOLIDWORKS through tool calls such as `doc_new` → `sketch_start {on:{name:"top"}}` → `sketch_add` → `feature_extrude {depthMm:6}` → `feature_fillet {radiusMm:5, edges:[{where:{curve:"line",parallelTo:"y"},expect:4}]}` → `view_screenshot` → `doc_save {mode:"as", path:"plate.sldprt"}`. Units are mm, degrees and kg, SOLIDWORKS is Y-up, and geometry references use ids, points, names or queries; the server sends these conventions to the client as instructions, and `sw_help` explains them in detail.

## Safety and data — read this first

- **Live SOLIDWORKS:** The server drives your running SOLIDWORKS. Save your work before letting an agent use it and avoid working in SOLIDWORKS at the same time; a SOLIDWORKS crash loses unsaved work in every open document.
- **Documents:** Your documents are read-only to the server unless you allow edits. Activate one with `doc_activate {doc, allowEdit:true}` (a backup is saved first); the server refuses to close documents it does not own until you adopt them, and it never discards unsaved changes in your documents.
- **Data leaves your machine:** Screenshots, geometry, names, properties and file paths go to your model provider, which matters for NDAs and export control (ITAR/EAR). The server makes no network calls and collects no telemetry.
- **VBA is off by default:** `vba_run` executes arbitrary code with your rights. Enable it only if needed (`SWMCP_VBA=on`) and never wildcard-allow it in your client.
- **Files and settings:** Relative paths go under `Documents\solidworks-mcp`; writes are limited to your profile, `%TEMP%`, the output folder, `SWMCP_WRITE_ROOTS` and allowed weldment profile roots for `weldment_profile_add`, and network paths are refused unless allowed. `material_add` also writes a custom material library directly into SOLIDWORKS' configured custom material folder. Overwriting needs `overwrite:true`, files the server did not write are backed up under `<SWMCP_DATA_DIR>\backups` (default `%LOCALAPPDATA%\solidworks-mcp\backups`), and SOLIDWORKS system options changed during a call are restored even after a crash.
- **One agent at a time:** Several server processes serialize through a lock but still share one SOLIDWORKS.

See [SECURITY.md](SECURITY.md) for the security policy and [docs/DESIGN.md](docs/DESIGN.md) for the safety and verification design.

## Documentation

- [docs/USAGE.md](docs/USAGE.md) — canonical user reference: [configuration](docs/USAGE.md#configuration), [troubleshooting](docs/USAGE.md#troubleshooting), [Smart App Control](docs/USAGE.md#smart-app-control), [known issues](docs/USAGE.md#known-issues), [agent skill](docs/USAGE.md#agent-skill) and [migrating from the legacy Python server](docs/USAGE.md#migrating-from-the-legacy-python-server).
- [docs/tools.md](docs/tools.md) — generated reference for all 164 tools and their parameters.
- [skills/solidworks-mcp/SKILL.md](skills/solidworks-mcp/SKILL.md) — optional agent skill with conventions and worked workflows; copy `skills/solidworks-mcp` into your client's skills folder.
- [CONTRIBUTING.md](CONTRIBUTING.md) — build, test and coding rules; [docs/DESIGN.md](docs/DESIGN.md) — architecture and rationale.
- [ROADMAP.md](ROADMAP.md) — current work, planned items and blocked capabilities; [CHANGELOG.md](CHANGELOG.md) — release history.

## License and trademark

MIT; see [LICENSE](LICENSE). **Unofficial:** this project is not affiliated with, endorsed by or supported by Dassault Systèmes. SOLIDWORKS is a trademark of Dassault Systèmes SolidWorks Corporation. The build embeds type information from your own SOLIDWORKS installation's interop assemblies; no Dassault Systèmes binaries are included in this repository. See [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for third-party notices.
