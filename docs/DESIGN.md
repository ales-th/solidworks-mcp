# solidworks-mcp: design and implementation plan

Status: **0.1.4** · Supported platform: Windows 10/11 x64. Tested: SOLIDWORKS 2025 SP5 Premium (English UI) since
0.1.1 (0.1.0: 2025 SP1.2); live testing was performed on Windows 11. Other SOLIDWORKS versions are untested. Built with
the .NET 11 SDK (`global.json`: 11.0.100), target `net11.0-windows`.
License: MIT.

This document is the design reference for the repository: architecture, conventions and the quality bar. The generated
tool reference is [docs/tools.md](tools.md); user-facing setup, configuration, troubleshooting, known issues and
migration are in [docs/USAGE.md](USAGE.md) and [README.md](../README.md); developer commands are in
[CONTRIBUTING.md](../CONTRIBUTING.md); the open backlog is [ROADMAP.md](../ROADMAP.md).
When the design and the code disagree, update one of them in the same change.

---

## 1. Goals and non-goals

### Goals
1. **LLM agents drive SOLIDWORKS reliably** from any MCP client (Claude Code, Claude Desktop, VS Code, Cursor, …). They can
   model parts, build assemblies, make drawings, inspect geometry, export and import, and run basic FEA.
2. **Correct by construction.** The code is typed against SolidWorks' official interop and `dynamic` is forbidden. A wrong
   member or argument count is a build error.
3. **Truthful results.** Every state-changing tool checks its own effect and reports a failure as a failure. If a call
   fails, it rolls back what it created. No tool reports success for something it didn't do.
4. **It never hangs silently and never corrupts user settings.** It never modifies, closes or overwrites the user's
   documents or files unless the user allowed it explicitly.
5. **Built for agents.** Tools are focused and composable. Selection is geometric (by point, query or id). Units are mm
   and degrees. Results carry the ids and names needed for the next step, and error messages say what to do next.
6. **Easy to adopt.** One build command. No proprietary binaries in the repo. Clear documentation. A Claude Code skill
   ships with it.

### Non-goals (v1)
- PDM, Electrical, Routing, Composer, CAM, Visualize, Plastics and Flow Simulation (separate products).
- Excel-backed design tables, full mold-tooling suites and motion studies remain outside the current shipped scope;
  `vba_run` remains the escape hatch for unsupported workflows.
- Platforms other than Windows. The transport is stdio only in v1.
- An in-process add-in mode (future).

---

## 2. Lessons that drive this design

These come from live-testing an earlier SolidWorks MCP server and from the design review. They remain the rules behind
the current implementation.

| # | Observed failure | Design response |
|---|---|---|
| L1 | Calls to members that don't exist, wrong argument counts and wrong enums, hidden by late binding. | C# typed against `SolidWorks.Interop.*`; named enum constants; a live test for every tool. |
| L2 | "Fake success": an empty chamfer feature, a cut that made a boss, an ignored material, a hard-coded geometry check, a close-all that did nothing. | Mandatory verification (§3.12): feature-identity diff, error codes, face count, intent checks and rollback on failure. |
| L3 | Faces, edges and vertices could not be selected. | EntityRef (§3.8) by id, by point, by query or by name; listings return pick points that resolve back. |
| L4 | Selection marks were impossible to set. | Feature tools take explicit entity parameters and set marks internally. No selection state carries over between calls. |
| L5 | One modal dialog froze every later call. | An STA dispatcher with per-call timeouts and BUSY; a watchdog with provenance; an early DIALOG_BLOCKING; the dialog tools bypass the queue. |
| L6 | Exports overwrote unrelated system preferences. | PreferenceScope (§3.10): an allow-list, a per-process journal and compare-and-swap restore. |
| L7 | The default template was CGS, so bare numbers in equations meant cm. | New documents use MMGS; inputs and outputs are mm, degrees and kg. |
| L8 | Sketch inference snapped points (r = 1 became 0.9289). | `AddToDB` is on while the server draws, and restored afterwards. |
| L9 | The VBA tool reported success when the macro crashed or never compiled. | `vba_run` wraps the code, traps errors, captures output and detects macros that didn't compile. It is off by default. |
| L10 | Screenshots were BMP files under a `.png` name. | `view_screenshot` returns an inline PNG, downscaled. |
| L11 | The bounding box covered one body; documents had null titles. | Typed interop; boxes computed over all bodies. |
| L12 | A decimal-comma locale broke number formatting. | Invariant culture everywhere; values come from the API as doubles, never from display strings. |
| L13 | A bloated catalog with redundant or fake tools used up client context. | A focused catalog with one naming rule; toolsets (`SWMCP_TOOLSETS`); a size budget for `tools/list`. |
| L14 | Tools acted on whatever document was active, and could close the user's work. | A target document, ownership classes, close by identity and no discards (§3.7). |
| L15 | Arrays and Nothing/Empty were marshalled wrongly. | `ComArgs` holds the VARIANT constants and array builders; recipes record which VARTYPE they need. |
| L16 | With embedded interop types the compiler imports every VARIANT as `dynamic`, so typed calls silently become late-bound. An extension method named like an interop member is shadowed by that member. | The `ForbidDynamic` build target removes `Microsoft.CSharp`, so any dynamic use is a build error. VARIANT results go through `SwExt` and `ComArgs`, and extension names must not clash with interop members. |
| L17 | The SDK hides every exception except `McpException`, silently ignores misspelled arguments, emits only the annotations that are explicitly set, and logs to stdout by default. | A call-tool filter maps errors and validates argument names (§3.5); all four annotations are set on every tool; the host is empty and logs to stderr. |
| L18 | Component bodies report part-space geometry. | Assembly queries map points through the component transform (§3.8). |

---

## 3. Architecture

```
MCP client (Claude Code / Desktop / …)
        │  JSON-RPC over stdio (protocol 2025-06-18 and 2026-07-28)
┌───────▼─────────────────────────────────────────────────────────────┐
│ SolidWorksMcp.Server  (net11.0-windows exe "solidworks-mcp")        │
│  • empty Host, stderr + file logging, invariant culture, Console.Out→stderr
│  • ServerInstructions, McpJson (snake_case enums), ToolErrorFilter, catalog check
│  • Tool classes [McpServerToolType] per area → Core services → JSON text
└───────┬─────────────────────────────────────────────────────────────┘
        │  plain DTOs (no COM types cross this boundary)
┌───────▼─────────────────────────────────────────────────────────────┐
│ SolidWorksMcp.Core  (class library; embeds the SolidWorks interop types)
│  • SwSession: attach, StaDispatcher, OleMessageFilter, DialogWatchdog, cross-process lock
│  • DocumentRegistry (target, ownership), EntityRegistry/Resolver/TopoQuery
│  • PreferenceScope + journal, PathPolicy, Verify (snapshots, predicates, rollback)
│  • Services per area: Documents, Inspect, Sketch, Features, Reference, Bodies, SheetMetal,
│    Weldments, Assembly, Drawing, Export, Properties, Simulation, Automation, TopDown, Hardware
└───────┬─────────────────────────────────────────────────────────────┘
        │  COM (out of process) on one STA thread
┌───────▼──────────┐
│ SLDWORKS.exe     │
└──────────────────┘
```

### 3.1 Projects
| Project | Kind | Notes |
|---|---|---|
| `src/SolidWorksMcp.Core` | class library | The only assembly that references `SolidWorks.Interop.{sldworks,swconst,cosworks,fworks,sldcostingapi}`, embedded. Its public API exposes DTOs and services only. Its `ForbidDynamic` target makes any `dynamic` use a build error. |
| `src/SolidWorksMcp.Server` | console exe `solidworks-mcp` | The MCP host and tools. It depends on Core, `ModelContextProtocol` 2.3.0 and `Microsoft.Extensions.Hosting` 11.0.1. The SDK analyzer is removed by a build target. |
| `tests/SolidWorksMcp.UnitTests` | xUnit v3 | **Offline; CI.** It compiles the interop-free Core files (units, transforms, dispatcher, journal, path policy, dialog rules, JSON, filters, pure geometry helpers) as linked sources. It needs no SOLIDWORKS to build or run. |
| `tests/SolidWorksMcp.LiveTests` | xUnit v3 | It needs a SOLIDWORKS installation to build. The catalog contract tests always run. Live tests run only with `SWMCP_LIVE_TESTS=1`, and then FAIL (never skip) if SOLIDWORKS can't be attached. |
| `tools/` | scripts | `mcp_client.py` (JSON-RPC stdio client), `mcp_smoke.py` (protocol and scenario runner), `install.ps1` (publish into a versioned folder and register), `check_repo.py` (forbidden-file guard), `dump_typelib.py` (writes local API dumps to `artifacts/typelib/`, which git ignores and which are never committed), `roadmap_totals.py` (validates and updates the roadmap effort tables). |

### 3.2 Threading and the COM dispatcher
- **One dedicated background STA thread** owns every SolidWorks COM object (`IsBackground = true`, so a hung COM call
  can't keep the process alive). Tool methods run on MTA thread-pool threads, several at once, and never touch COM.
- **OLE message filter** on the STA. It retries `SERVERCALL_RETRYLATER` every 150 ms, for up to 30 s, and stops as soon
  as the caller of the running operation has given up. Incoming calls are accepted.
- **Queue and timeouts.**
  - `InvokeAsync` waits at most `SWMCP_QUEUE_WAIT_S` (default 20 s) for its turn. Otherwise it is dropped (it can never
    run later) and fails with `BUSY`, naming the running operation.
  - The execution time limit counts from start: `SWMCP_TIMEOUT_S`, default **50 s**. That is below the 60 s request
    timeout of many clients. Long tools set their own limits and report progress.
  - A started call that overruns gets `TIMEOUT` and is *abandoned*: it keeps running, because COM can't be aborted, and
    its eventual outcome is recorded in `lateCompletions` and `recentOps` (exposed by `sw_status`; `recentOps` holds the
    last 10 operations). Tool results have no late-completion field: check `sw_status` before retrying.
- **Early `DIALOG_BLOCKING`.** The SolidWorks main window is disabled (a modal dialog is up) for more than 2.5 s
  during a call, the dialog was not there before the call started, and no rule of the call covers it. The caller then
  gets `DIALOG_BLOCKING`, with the dialog's text and buttons, instead of waiting for the timeout.
- **Cross-process lock.** Every operation holds the mutex `Local\solidworks-mcp-com`. Several MCP sessions or clients
  therefore never interleave calls into one SolidWorks. If the lock can't be acquired within the queue wait, the call
  fails with `BUSY`.
- **Cancellation.** The MCP CancellationToken drops a queued call. A running call is abandoned, as on timeout.
- **Bypass.** `dialog_list`, `dialog_respond` and the Win32 part of `sw_status` never enter the queue, so they work
  while the STA is blocked.
- **RCW hygiene.** After each operation that ran longer than 100 ms, the dispatcher runs `GC.Collect()` plus
  `WaitForPendingFinalizers()` on the STA, which releases transient faces, edges and features. Long-lived RCWs (the
  application, registry documents) are never force-released.
- **Progress.** Tools that can run for more than about 5 s report progress every 5 s with a heartbeat message
  (`<operation>: running for <n> s`; simulation calls append the current simulation phase). This resets idle timers in
  clients that honour progress.

### 3.3 Connection lifecycle
- **Attach** with `GetActiveObject("SldWorks.Application")` (P/Invoke). If SLDWORKS.exe is running but can't be
  attached (still starting, or a different elevation), the call returns `NOT_CONNECTED` with that diagnosis. **A
  second instance is never launched.**
- **Launch** happens only through `sw_connect {launch:true}`, or with `SWMCP_AUTO_LAUNCH=1` on the process's first
  attach. It uses COM activation (never `Process.Start`), so SolidWorks isn't a child of the server and survives it. It
  sets `Visible` and `UserControl` to true, then waits for `StartupProcessCompleted`.
- **On every attach:** cache the pid, the revision and the main-window HWND (`IFrame.GetHWndx64`); replay orphaned
  preference journals; reload the persisted document registry.
- **Disconnects** are `RPC_E_DISCONNECTED`, `RPC_S_SERVER_UNAVAILABLE`, `RPC_S_CALL_FAILED(_DNE)`,
  `RPC_E_SERVER_DIED(_DNE)`, `CO_E_OBJNOTCONNECTED` and `RPC_E_INVALID_OBJECT`. One of them triggers a probe of the
  application object; only a failed probe means SolidWorks is gone. A dead application drops every RCW, clears the
  registries and reports `NOT_CONNECTED`; the next call re-attaches. A stale document proxy raises `ENTITY_STALE`.
  `RPC_E_SERVERFAULT` becomes `INTERNAL`. Mutating calls are never retried across a reconnect.

### 3.4 Version support
The build compiles against the local installation's interop. A prebuilt binary that calls a member newer than the user's
SolidWorks is undefined behaviour, so current 0.1.x releases ship source builds only. Releases wait for a computed API
floor (from the embedded member list joined with the API help's availability data) and signed binaries. `sw_status`
reports the revision, and `sw_connect` adds a warning to its result when the SOLIDWORKS major revision is untested (the
tested major is 33.x = 2025).

### 3.5 Error model
- Core throws `SwException(code, message, hint)`; the codes are defined in `src/SolidWorksMcp.Core/SwException.cs`. The
  Server's **ToolErrorFilter** turns any exception (from a tool, from argument binding or from serialization) into
  `CallToolResult{isError:true}` with the text `CODE: message Hint: hint`. The SDK's generic "An error occurred invoking"
  message is never used. Unknown argument names are rejected with suggestions, `null` for an optional argument means
  "use the default", and binding errors name the argument.
- Keep error messages and hints concise for readability. `ToolErrorFilter` hard-clips the formatted
  `CODE: message Hint: hint` text at 4,000 characters and appends an ellipsis, so returned text is at most about 4,003
  characters (`src/SolidWorksMcp.Server/Hosting/ToolErrorFilter.cs`). Candidate lists are capped at 6.

| Code | Meaning |
|---|---|
| `NOT_CONNECTED` | SolidWorks isn't attached (not running, still starting, or at another elevation). |
| `NO_ACTIVE_DOC` | No document is open. |
| `WRONG_DOC_TYPE` | The target is the wrong document type. |
| `NOT_OWNED` | A write to a document the user didn't allow (§3.7). |
| `DOC_CLOSED` | The session's target document was closed. |
| `DIRTY` | Closing a document with unsaved changes needs `save` or `discard`. |
| `USER_BUSY` | The user is in a SolidWorks command (a PropertyManager is open). |
| `INVALID_ARGUMENT` | A parameter is invalid, missing or unknown. |
| `ENTITY_NOT_FOUND` | No entity matched; the nearest candidates are listed. |
| `ENTITY_AMBIGUOUS` | Several entities matched; candidates are listed with unique pick points. |
| `ENTITY_STALE` | An id no longer resolves, or its geometry changed. |
| `SKETCH_STATE` | A sketch is open when it must be closed, or the reverse. |
| `FEATURE_FAILED` | The API created nothing. |
| `REBUILD_ERROR` | The feature was created with an error (it was rolled back). |
| `VERIFY_FAILED` | The expected change didn't happen (it was rolled back). |
| `TIMEOUT` | The call exceeded its limit; it may still complete (see `recentOps`). |
| `BUSY` | Another operation or server holds SolidWorks; this call was dropped. |
| `DIALOG_BLOCKING` | A modal dialog blocks SolidWorks. |
| `IO_ERROR` | A file problem (including a refused overwrite). |
| `NOT_SUPPORTED` | The operation isn't supported (version, add-in, lightweight component). |
| `ADDIN_UNAVAILABLE` | A required SOLIDWORKS add-in (Simulation, FeatureWorks) is missing, disabled or failed to load. |
| `DISABLED` | The tool is disabled by configuration: VBA is off, or the tool is excluded by `SWMCP_TOOLSETS` / `SWMCP_READ_ONLY`. |
| `VBA_ERROR` | The VBA code failed. |
| `INTERNAL` | An unexpected error (type and message included). |

Warnings (rebuild warnings, a re-activated target, a nearest-entity pick, a preference changed externally) don't fail a
call. They come back in `warnings[]`.

### 3.6 Dialog watchdog
- **Discovery** uses Win32 only, never COM. It finds visible top-level windows of the *attached* SLDWORKS pid with class
  `#32770`. Titles come from `GetWindowText`. Control texts come from `SendMessageTimeout(WM_GETTEXT)` with
  abort-if-hung, so a hung SolidWorks can't block `dialog_list`. The modal state is `!IsWindowEnabled(mainHwnd)`.
- **Provenance.** Each operation snapshots the visible dialogs when it starts, and **pre-existing dialogs are never
  auto-answered**. If the main window is already disabled when a COM tool is called, the call fails at once with
  `DIALOG_BLOCKING` and issues no COM call.
- **Auto-answers** come only from the running operation's rules: a title regex, a text regex and an exact button
  caption, pressed with `PostMessage(WM_COMMAND, ctrlId)`. A failed post is reported; GetLastError 5 means an
  elevation mismatch.

| Dialog | Operation | Answer |
|---|---|---|
| `Microsoft Visual Basic` run-time error | `vba_run` | Capture the text, press **End**, return `VBA_ERROR`. |
| `Modify` (dimension) | dimension tools (fallback; toggle 10 is off during them) | **OK** |
| `Simulation` + "save" | `doc_close` of an owned document | **No**, or **Yes** with `save:true` |

- **Prevention beats answering.** Each operation's PreferenceScope pins the options that would open a dialog: 10
  (input dimension value), 230 (rebuild on activation), 291 and 690 (import diagnostics), 691 (3D Interconnect), 353
  (sheet-format dialog), 77 (errors at every rebuild), 70 (the STL info box). Open uses `swOpenDocOptions_Silent`.
- **`dialog_respond`** targets a handle from `dialog_list`. On dialogs the server didn't cause, it refuses buttons that
  discard, overwrite or delete (Don't Save, No on save prompts, Discard, Delete, Replace) unless `confirm:true` is given.
  Its description tells the agent to ask the user first.

### 3.7 Documents: target and ownership
- The registry tracks every document seen, with a handle (`D1`, `D2`, …) and a **class**:
  - **owned**: created, imported, or opened (and not already open) by this server. Full access.
  - **adopted**: a user document the agent was allowed to edit, through `doc_activate {doc, allowEdit:true}`. A backup
    copy is saved first under `backups\` in the server's data directory (`SWMCP_DATA_DIR`, default
    `%LOCALAPPDATA%\solidworks-mcp`; see [docs/USAGE.md](USAGE.md#configuration)). Adopted documents can be edited, but
    they are never discarded and never renamed by Save As.
  - **foreign**: everything else. The server only reads these.
- **The target document.** `doc_new`, `doc_open` and `doc_activate` set it.
  - Every document tool acts on the target, or on an explicit `doc` parameter (a handle, title or path). Tools never act
    on `ActiveDoc` implicitly.
  - Before each **write**, the target is checked:
    - a foreign target gives `NOT_OWNED`;
    - a closed target gives `DOC_CLOSED`;
    - an open user command gives `USER_BUSY`;
    - a target that isn't active is re-activated, with a warning;
    - an update stamp that changed since the server's last write gives a warning ("modified outside the server").
- **Close.** It closes by identity: it refuses when two open documents share the title, and it reports any other
  document that disappeared. A dirty document needs `save:true` or `discard:true`. Foreign documents are never
  closed, and the user's documents are never discarded. Nothing is closed at shutdown.
- **Persistence.** The registry is persisted per SolidWorks session (`registry-<swPid>-<swStartTicks>.json`), so a
  restarted server re-claims what it created.
- **Undo.** `doc_undo` is allowed only when the document's update stamp still equals the one recorded after the server's
  last write, and only up to the number of server operations since then. Each mutating tool is wrapped in a named undo
  object (to verify live).

### 3.8 Entity references (selection model)
```jsonc
{ "id": "E12" }                                          // from a listing or a feature result (session-unique)
{ "at": [x, y, z] }                                      // nearest face/edge/vertex; type inferred from the parameter
{ "type": "face", "at": [x, y, z], "tolMm": 0.05 }
{ "where": { "type": "edge", "curve": "line", "parallelTo": "y" }, "expect": 4 }   // query (list parameters)
{ "name": "top" }                                        // standard plane, language-independent: front/top/right (xy/xz/yz)
{ "name": "Sketch2" }  { "name": "Fillet1" }  { "type": "body", "id": "B1" }
{ "type": "face", "component": "shaft-1", "at": [x, y, z] }   // assemblies: 'at' in that part's own coordinates
{ "type": "sketch_segment", "name": "Line3" }  { "type": "sketch_point", "at": [x, y] }  { "type": "origin" }
```
- **Ids** are session-unique and bound to their document. Each holds the persistent reference plus a signature: the
  kind, the surface or curve type, and a pick point in the entity's own coordinates. On resolution the
  persistent-reference status is mapped (Invalid or Deleted → `ENTITY_STALE`; Suppressed → a hint about the
  suppressed feature) and the signature is re-checked. A split or merged face therefore can't silently stand in for the
  original.
- **Point resolution** is a geometric search, independent of the view. It runs over all bodies, prefiltered by body box.
  - In assemblies, each component's bodies report part-space geometry, so the query point is mapped into component
    space through `Transform2`.
  - A hit within `tolMm` (default 0.01 mm) wins. Otherwise the nearest entity is accepted with a warning, if it lies
    within max(1 mm, 1% of the model diagonal) and the runner-up is at least twice as far (`strict:true` disables this).
  - Ties within max(1e-9 m, 1e-3·tol) give `ENTITY_AMBIGUOUS`, which lists the candidates with **interior pick
    points** that resolve uniquely.
- **Queries** (`where` plus `expect`) reuse the `face_list` / `edge_list` filter: type, surface or curve, normal,
  parallelTo, radius, length, near and within, extreme, feature, body, ofFace with loop, and component. A count other
  than `expect` gives an error that lists the matches.
- **Pick points.** For faces, the centroid of a large tessellation triangle, projected onto the face and kept away from
  its edges. For edges, the mid-parameter point. A pick point always resolves back to the same id (live test).
- **Selection** goes through `Select4`/`Select2` with `SelectData.Mark`, and is read back. Owned documents are cleared
  before and after each tool. In other documents the user's selection is preserved
  (`SuspendSelectionList`/`ResumeSelectionList`).

### 3.9 Sketch coordinates and directions
- SolidWorks is **Y-up**:
  - Top Plane = XZ, normal +Y;
  - Front Plane = XY, normal +Z;
  - Right Plane = YZ, normal +X.
- "Top" means +Y, and flat parts get their footprint on Top Plane.
- In sketch tools, `[x, y]` is sketch-local mm, and `[x, y, z]` is model mm projected along the sketch normal.
  `sketch_start` returns the sketch frame (origin, x axis, y axis and normal, in model space).
  - On Top Plane, the sketch point (x, y) is the model point (x, 0, −y).
  - On Right Plane, the sketch point (x, y) is the model point (0, y, −x).
- **Directions are intents, not API flags.**
  - Extrude takes `direction`: `"normal"` (the default for a boss), `"reverse"`, a model axis such as `"+y"`, or `"auto"`
    for cuts (into the material, chosen from the body box against the sketch plane).
  - Patterns take a model direction plus a spacing.
  - Results report `directionModel`.

### 3.10 Preferences
- `PreferenceScope` writes only allow-listed system ids (`Prefs/SystemPrefIds.cs`). Before each change it journals the
  original value to its process's journal (`prefs-journal-<pid>-<startTicks>.json`), then sets the value and reads it
  back.
- **On dispose** it restores in reverse order, verifies each value, and retries once, for pairs that depend on each
  other (STL quality after deviation and angle). Restore is **compare-and-swap**: a value that someone else changed in
  the meantime is left alone and reported.
- **Crash recovery.** On every attach, the server replays the journals of dead processes with the same compare-and-swap
  rule, into the same SolidWorks major version only.
- **Document-level transient state** is restored in a `finally` without a journal: display toggles 5/196/4/6,
  `AddToDB`, the view orientation and the display mode.

### 3.11 Files (PathPolicy)
- Relative paths resolve under `SWMCP_OUTPUT_DIR` (default `%USERPROFILE%\Documents\solidworks-mcp`), never under the
  working directory.
- Writes are allowed only under the user profile, `%TEMP%`, the output folder and `SWMCP_WRITE_ROOTS`, plus one
  call-scoped `allowedRoot` that `weldment_profile_add` passes for a discovered weldment profile root
  (`PathPolicy.ForWrite`; see `src/SolidWorksMcp.Core/Services/WeldmentService.Profiles.cs`).
- `material_add` is a deliberate exception: it writes a custom material library directly into SOLIDWORKS' first
  configured custom material folder (Tools > Options > File Locations > Material Databases, outside the installation),
  outside the PathPolicy write roots. It only changes libraries carrying this server's marker
  (`src/SolidWorksMcp.Core/Services/PropertiesService.MaterialAdd.cs`).
- UNC, device, `\\?\` and ADS paths are rejected; `SWMCP_ALLOW_NETWORK_PATHS=1` allows shares.
- **Overwrites.**
  - Writing over an existing file needs `overwrite:true`.
  - A file this server didn't write in this session is first copied to `backups\<timestamp>\` under the server's data
    directory (`SWMCP_DATA_DIR`, default `%LOCALAPPDATA%\solidworks-mcp`), and the result reports `backupPath`.
  - Verification proves that the call wrote the file: the timestamp is fresh, the size is greater than 0, and the
    header magic and format details match. The result reports the path actually written.

### 3.12 Verification (the quality bar)
- **Tier A** applies to every feature-creating tool, inside the same STA operation.
  - **Before and after snapshots** of:
    - all feature IDs (`IFeature.GetID`, sub-features included);
    - per-body volume, area, box and count (`IBody2.GetMassProperties`, which also works while a sketch is open; else the
      sketch is closed first);
    - face and edge counts.
  - **Checks on the new features:**
    - the set of new feature IDs must be non-empty and match the tool's type signature (extrude → {ICE, Extrusion,
      Cut}; hole → HoleWzd + profile sketches; base flange → {SheetMetal, SMBaseFlange, FlatPattern});
    - `GetErrorCode2 == 0`;
    - solid features need `GetFaceCount() > 0`, which is what exposes the empty-chamfer fake.
  - **Volume sign**, asserted only where it is unambiguous:
    - cut and hole: ΔV < 0;
    - merged boss, revolve, sweep and loft: ΔV > 0, or one more body;
    - fillet, chamfer, draft and shell: |ΔV| > ε, or a face-count change, reported as `material: added | removed`.
- **Tier B** checks each tool's intent: the extrude cap at the requested depth, the hole diameter and depth, the pattern
  instance positions, the sketch geometry read back to 1e-6 m, the dimension value after the rebuild, the material name
  and density, and export headers and schemas.
- **Rollback.** When `FEATURE_FAILED`, `REBUILD_ERROR` or `VERIFY_FAILED` is raised after side effects, the server
  deletes the features it created (keeping the absorbed sketch) and checks that the baseline is back. The error says
  what was rolled back (`keepOnFailure:true` keeps it, for diagnosis).
- **Evidence.** Results report `verified {…}`, the created features' names and types, the `newFaces` ids with their
  geometry (up to 12), the model's new extents, and `resolved[]` (what each reference turned into).

### 3.13 Results
- Results are compact JSON text, built from camelCase DTOs with nulls omitted. Numbers are rounded: mm to 1e-6,
  derived quantities to sensible precision; NaN and Infinity never appear. Structured content is off.
- **Common envelope** (defined by `ToolResult` in `src/SolidWorksMcp.Core/Model/ToolResult.cs`):
  - `doc`: the document acted on;
  - `warnings[]`;
  - `dialogsHandled[]`.
  Late completions are not part of tool results: they are exposed by `sw_status` (`lateCompletions` and `recentOps`).
- Paginated list tools take `limit` and `offset`, report `total` and `truncated`, and use different defaults by tool
  (for example `face_list`, `edge_list` and `vertex_list` default to 50, while `feature_list`, `dimension_list`,
  `material_list` and the assembly component/mate lists default to 100; see [docs/tools.md](tools.md)).
- `face_list`, `edge_list`, `vertex_list` and `feature_list` set `_meta["anthropic/maxResultSizeChars"]`.

### 3.14 Configuration
Configuration comes from environment variables; no appsettings file or configuration from the client's working
directory is read. The user-facing variables, defaults and effects are documented in
[docs/USAGE.md](USAGE.md#configuration) and the source defaults live in `src/SolidWorksMcp.Core/SwOptions.cs`,
`PathPolicy`, `Toolsets`, `ServerSetup`, `src/SolidWorksMcp.Core/Services/PartFeatureService.cs` (experimental paths)
and `src/SolidWorksMcp.Core/Services/WeldmentService.Profiles.cs` (weldment profile roots).

Timing differs by variable: `SWMCP_TIMEOUT_S`, `SWMCP_QUEUE_WAIT_S`, `SWMCP_AUTO_LAUNCH`, `SWMCP_VBA`, `SWMCP_DATA_DIR`,
`SWMCP_TOOLSETS`, `SWMCP_READ_ONLY` and `SWMCP_LOG_LEVEL` are read at startup; `PathPolicy.FromEnvironment` reads
`SWMCP_OUTPUT_DIR`, `SWMCP_WRITE_ROOTS` and `SWMCP_ALLOW_NETWORK_PATHS` when `SwSession` constructs its `PathPolicy`;
`SWMCP_EXPERIMENTAL` is read per call in `PartFeatureService.Experimental`, and `SWMCP_WELDMENT_PROFILES` is read per
call by weldment profile discovery.

Architecture-only notes:
- `SWMCP_TIMEOUT_S` (default 50 s) and `SWMCP_QUEUE_WAIT_S` (default 20 s) configure the dispatcher described in §3.2.
- `SWMCP_TOOLSETS` and `SWMCP_READ_ONLY` filter the catalog at startup (`Toolsets`); `SWMCP_DATA_DIR` (default
  `%LOCALAPPDATA%\solidworks-mcp`) is the root for journals, registry, backups and logs; `SWMCP_OUTPUT_DIR` is the base
  for relative paths and `SWMCP_WRITE_ROOTS` / `SWMCP_ALLOW_NETWORK_PATHS` extend `PathPolicy`.
- `SWMCP_VBA` gates `vba_run`; `SWMCP_EXPERIMENTAL` gates experimental tool variants (read per call in
  `PartFeatureService.cs`); `SWMCP_WELDMENT_PROFILES` adds weldment profile roots (read per call); `SWMCP_LOG_LEVEL`
  sets the file-log level.

---

## 4. Tool catalog

The complete catalog is generated from the live server into [docs/tools.md](tools.md): **164 tools in 15 toolsets**,
with every parameter, default, description and annotation. Run `solidworks-mcp --tools-md docs/tools.md` after changing
tools; do not hand-maintain a second catalog in this document. Experimental or limited tools are called out in their
tool descriptions and in [docs/USAGE.md](USAGE.md#known-issues).

Conventions:
- **Names** are stable snake_case identifiers, generally `object_verb` (for example `feature_extrude`, `ref_plane`).
  Existing prefixes (`sw_`, `dialog_`, `doc_`, `sketch_`, `feature_`, `ref_`, `body_`, `surface_`, `sheetmetal_`,
  `weldment_`, `asm_`, `drw_`, `sim_`, `model_`) are preserved for compatibility.
- **Parameters** are camelCase. Scalars carry a unit suffix (`depthMm`, `angleDeg`, `radiusMm`). Coordinate arrays
  are in mm. Enums are snake_case strings.
- **Annotations:** all four hints (`ReadOnly`, `Destructive`, `Idempotent`, `OpenWorld`) and a `Title` on every tool.
  Only `vba_run` is `OpenWorld = true`, and it also carries `anthropic/requiresUserInteraction`. List tools may carry
  `anthropic/maxResultSizeChars`; `sw_status` carries `anthropic/alwaysLoad`.
- **Descriptions** start with the search keywords and say what is verified. Every parameter has a `[Description]`.
- **Common parameter:** document tools take an optional `doc` (handle, title or path).
- **Toolsets:** `SWMCP_TOOLSETS` selects exposed toolsets and `SWMCP_READ_ONLY=1` exposes read-only tools only; the
  complete set is the default.

### 4.1 Session (toolset `session`) - M0
Connection/status and dialog tools plus `sw_help`; full list: [tools.md § session](tools.md#session).

### 4.2 Documents (toolset `documents`) - M0/M1
Document lifecycle, open/import, save/copy, Pack and Go, rebuild, undo and units; full list:
[tools.md § documents](tools.md#documents).

### 4.3 Inspection (toolset `inspect`) - M0/M1
Feature/face/edge/vertex/body listings, summaries, measurement, mass properties, checks, review, compare, cost, cut
lists and screenshots; full list: [tools.md § inspect](tools.md#inspect).

### 4.4 Sketch (toolset `sketch`) - M0 basic, M1 complete
Sketch creation and editing, dimensions, relations, curves/patterns/mirror, construction geometry and DXF/DWG import;
full list: [tools.md § sketch](tools.md#sketch).

### 4.5 Part features (toolset `features`) - M0 basic, M1/M2 complete
Extrudes, revolves, sweeps, lofts, fillets, chamfers, shells, holes, patterns, mirror, threads, deform features, split
lines, mold split, feature recognition, management and dimensions/tolerances; full list:
[tools.md § features](tools.md#features).

### 4.6 Reference geometry (toolset `reference`) - M1
Planes, axes, points, coordinate systems and reference curves; full list:
[tools.md § reference](tools.md#reference).

### 4.7 Bodies and surfaces (toolset `bodies`) - M2
Body operations, direct face editing, surface creation/editing, saving bodies and derived/mirrored parts; full list:
[tools.md § bodies](tools.md#bodies).

### 4.8 Sheet metal (toolset `sheetmetal`) - M2
Base/edge/miter flanges, hems, sketched bends, flattening and flat-pattern export; full list:
[tools.md § sheetmetal](tools.md#sheetmetal).

### 4.9 Assembly (toolset `assembly`) - M3
Insertion, mates, component state, patterns, explode, BOM, fasteners/hardware, in-context parts, subassemblies,
interference and replace; full list: [tools.md § assembly](tools.md#assembly).

### 4.10 Drawing (toolset `drawing`) - M4
Sheets, standard/projected/section/detail/auxiliary/flat-pattern/broken views, dimensions, notes, annotations, tables,
center marks and drawing info; full list: [tools.md § drawing](tools.md#drawing).

### 4.11 Export (toolset `export`) - M1
`model_export` for native and neutral formats and `model_export_all` for a release package; full list:
[tools.md § export](tools.md#export).

### 4.12 Properties, materials, equations, configurations, appearance (toolset `properties`) - M1
Materials (including custom), properties, equations, configurations/display states/configuration tables/SpeedPak and
appearance; full list: [tools.md § properties](tools.md#properties).

### 4.13 Simulation (toolset `simulation`) - M5
Static, frequency, buckling and thermal studies, result plots, study listing/inspection and deletion; full list:
[tools.md § simulation](tools.md#simulation).

### 4.14 Automation (toolset `automation`) - M0, off by default
`vba_run`, gated by `SWMCP_VBA`; full list: [tools.md § automation](tools.md#automation).

### 4.15 Weldments (toolset `weldments`)
Structural members, trims/end caps/gussets/beads, and weldment profile discovery/creation; full list:
[tools.md § weldments](tools.md#weldments).

---

## 5. Implementation notes (the knowledge base)

The verified API recipes are in [docs/solidworks-api-notes.md](solidworks-api-notes.md), with exact calls, argument
meanings, marks, directions and pitfalls, all checked live on SOLIDWORKS 2025. The verified SDK behaviour is in
[docs/mcp-sdk-notes.md](mcp-sdk-notes.md). Always qualify members with their interface (`IFeatureManager.FeatureCut4`),
and never use the obsolete `IModelDoc2` overloads that share a name. Recipes proven in late-bound VBA must be ported
with the same VARTYPE (`ComArgs.Empty`, `Nothing`, `VariantArray`, `DispatchArray`). Never call the `I`-prefixed
in-process members (for example `IGetFaces`) from out of process.

Banned in Core (enforced by a test): `CloseAllDocuments`, `ExitApp`, `QuitDoc`, `ClearUndoList`, `ResetUntitledCount`.

---

## 6. Testing strategy

### 6.1 Offline unit tests (`tests/SolidWorksMcp.UnitTests`, CI)
These run without SOLIDWORKS. They compile the interop-free Core sources as linked sources and cover pure logic across
the server: units and invariant formatting (under a forced non-English culture), transforms and geometry, the
dispatcher (queueing, BUSY, TIMEOUT, late completion, cancellation, lock), preference journal compare-and-swap and
recovery, PathPolicy, dialog-rule matching and provenance, JSON serialization (no NaN/Infinity), EntityRef/filter
validation, axis parsing, sketch/sheet-metal/assembly math and other pure helpers, and the VBA wrapper text. The list of
test files evolves with the code; CI runs the repository guard, Python syntax checks, roadmap-table checks and these
unit tests (`.github/workflows/ci.yml`).

### 6.2 Contract tests (`tests/SolidWorksMcp.LiveTests`, always run where SOLIDWORKS is installed)
These build the host without the transport and check:
- unique snake_case names, with the full client name at most 128 characters (`mcp__solidworks__` prefix included);
- a `Title`, a description on every tool, and a description on every parameter;
- all four annotations set, and `OpenWorld` false except for `vba_run`;
- camelCase parameter names with unit suffixes;
- snake_case string enums;
- a `tools/list` size budget: at most 6 KB per tool and 1.5 KB (1536 bytes) per tool on average. The EntityRef schema is
  inlined wherever a tool takes geometry, so `SchemaCompactor` drops its field descriptions there (the instructions
  explain the fields once) along with `"default": null`. Clients that load every tool up front can trim the list with
  toolsets;
- instructions present, and under 4,096 characters;
- banned members absent (by reflection over the embedded interop members);
- no `I`-prefixed in-process members.

### 6.3 Live tests (`SWMCP_LIVE_TESTS=1`)
- **Gating.** The tests run serialized, under the cross-process lock. If the variable is set and SOLIDWORKS can't be
  attached, every test FAILS.
- **Hygiene fingerprint**, taken at the start and around every test:
  - the allow-listed system preferences, plus a sample of others;
  - the open documents, with identity, dirty state and update stamp;
  - the visible dialogs;
  - the open sketch;
  - the temporary files.

  Any difference fails the test. The tests create their own documents, including "foreign" ones through the raw API,
  and never touch pre-existing documents. The run refuses to start while a foreign document is dirty, unless
  `SWMCP_TEST_ALLOW_USER_DOCS=1`.
- **Oracles with tolerances** (planar 1e-6 relative; quadric 1e-5; swept and spline 5e-3):

| Scenario | Expected |
|---|---|
| Box 100 × 60 × 20 | V = 120 000 mm³; box 100 × 60 × 20 |
| Fillet r5 on a convex 100 mm edge | ΔV = −536.5 mm³ |
| Fillet r5 on a concave 100 mm edge (L-block) | ΔV = +536.5 mm³ |
| Chamfer 3 × 3 on a 100 mm edge | ΔV = −450 mm³ |
| Cut Ø10 through 20 from an open sketch | ΔV = −1 570.8 mm³ |
| Revolved tube r10–20, h40 | V = 37 699.1 mm³ |
| Swept r5 × 50 | V = 3 926.99 mm³ |
| Spring r1 on an r8 helix, pitch 5, 4 turns | 64π² = 631.65 ± 0.5 mm³ |
| Hole Wizard Ø6 × 10, 118° tip | a cylinder of r 3.000 and length 10.000; ΔV = −299.73 mm³ |
| Pattern of a Ø6 × 20 hole | ΔV = −565.49 mm³ per instance, at the expected positions |
| Base flange 50 × 30 × 2 | V = 3 000 mm³; flat 50 × 30 |
| Interference of two 20 mm cubes offset 10 | 4 000 mm³ |
| Cantilever 100 × 10 × 10 AISI 1020, 0.1 MPa | URES 0.0753 mm ± 3%; σvM in 28–40 MPa |
| Exports | fresh file; magic header; STEP AP214 → `AUTOMOTIVE_DESIGN` |

- **Regression ledger.** One test per old fake-success mode proves that Verify rejects it: chamfer type 0, Hole Wizard
  zeros, a partial sweep, a cut built as a boss, a wrong extrude direction, a wrong pattern direction, a snapped circle,
  an ignored material, `sgEQUAL`, both-sides offset.
- **Fault injection.**
  - A VBA runtime error: VBA_ERROR with the text.
  - A MsgBox: DIALOG_BLOCKING, with `dialog_list` answering in under 1 s.
  - A timeout: a late completion is recorded.
  - A second server process: BUSY.
  - Journal recovery after a simulated crash: restored, or left alone when changed externally.
  - A pre-existing dialog is never auto-answered.

### 6.4 MCP protocol and scenario tests (`tools/mcp_smoke.py`)
- **Protocol.** The script currently exercises the **2025-06-18 `initialize`** protocol; it does not run a separate
  `server/discover` (2026-07-28) pass. It checks `tools/list` conventions, error paths (`isError` with a code prefix),
  unknown arguments, an unknown tool as a JSON-RPC error, and server info/instructions. The script exits non-zero on
  any failed check. It does not currently test cancellation or progress notifications.
- **Golden scenarios with call budgets**, as exit criteria:

| Scenario | Budget | Milestone |
|---|---|---|
| plate | ≤ 8 calls | M1 |
| enclosure | ≤ 16 calls | M1 |
| edit an existing part | ≤ 7 calls | M1 |
| assembly | ≤ 10 calls | M3 |
| drawing | ≤ 10 calls | M4 |
| sheet-metal bracket (bend, flat blank, flat DXF) | ≤ 10 calls | M7 |

The runner currently has exactly these six scenarios. There are no toleranced-drawing or release-package scenarios in
`tools/mcp_smoke.py` yet.

### 6.5 Review
Each milestone gets an adversarial review across four lenses: COM correctness, verification honesty, safety, and agent
ergonomics. Each finding is verified before it is fixed.

### 6.6 Definition of done for a tool
- A catalog entry and status generated into `docs/tools.md`.
- Descriptions on the tool and every parameter.
- All four annotations and a title.
- Validation before any COM call.
- Error codes mapped.
- Tier-A and Tier-B verification.
- A positive and a negative live test, with an oracle.
- Contract tests green.
- The docs updated (`docs/tools.md` regenerated, and `README.md` / `docs/USAGE.md` / `ROADMAP.md` / `CHANGELOG.md` as
  applicable).

---

## 7. Milestones

The M0–M9 milestones are complete or partly complete as recorded below; the current release is 0.1.4. Detailed
delivery history is in [CHANGELOG.md](../CHANGELOG.md), open work and release planning are in
[ROADMAP.md](../ROADMAP.md), and verified API recipes are in [solidworks-api-notes.md](solidworks-api-notes.md).

### 7.1 Parallel work breakdown
M0 split the code by area. Each area owns its own files and needs no shared registration:
- `src/SolidWorksMcp.Core/Services/<Area>Service.cs` (and DTOs)
- `src/SolidWorksMcp.Server/Tools/<Area>Tools.cs`
- `tests/SolidWorksMcp.LiveTests/<Area>LiveTests.cs`
- pure logic in an interop-free source file linked into `tests/SolidWorksMcp.UnitTests`

Shared helpers needed by more than one area go into `Core/Com`, `Core/Geometry` or `Core/Verify` and are coordinated at
merge. The catalog check catches duplicate names. Live testing is serialized: one agent drives SolidWorks at a time.

### 7.2 M8 plan: engineering projects (audit of 2026-10-24)
M8 was delivered on 2026-10-31: tolerances and fits, production drawings, BOM as data and release packages, fabrication
data/cut lists, simulation breadth, engineering numbers/design reuse, standard hardware, top-down assembly design and
everyday modelling gaps. The original work-package plans, API probes and completed package notes are preserved in the
history of this file, [ROADMAP.md](../ROADMAP.md) and [solidworks-api-notes.md](solidworks-api-notes.md). Open
follow-ups (including bolt/pin connectors and other Tier 2 items) are tracked in `ROADMAP.md`, not duplicated here.

### 7.3 M9 plan: the Tier 2 backlog (2026-10-31)
M9 was delivered on 2026-10-31 for configuration tables and display states, surfaces/curves/shape features,
manufacturability checks and mold split, section screenshots, subassemblies and SpeedPak, local contacts/mesh
convergence/nonlinear statics/reports, feature recognition and per-call templates. Motion results, flex, renders, sheet
metal jogs, hole series, screw mates, bolt/pin connectors, the factor-of-safety plot and fatigue remain tracked in
[ROADMAP.md](../ROADMAP.md) and the API notes.

---

## 8. Distribution and installation
User installation, client registration, configuration, troubleshooting, known issues and migration from the legacy
Python server are documented in [README.md](../README.md) and [docs/USAGE.md](USAGE.md) (see
[Configuration](USAGE.md#configuration), [Troubleshooting](USAGE.md#troubleshooting),
[Known issues](USAGE.md#known-issues) and
[Migrating from the legacy Python server](USAGE.md#migrating-from-the-legacy-python-server)).
Developer build and test commands are in [CONTRIBUTING.md](../CONTRIBUTING.md); the security policy is
[SECURITY.md](../SECURITY.md); license and component notices are [LICENSE](../LICENSE) and
[THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md).

Architecture and distribution constraints:
- **Prerequisites:** Windows 10/11 x64, the .NET 11 SDK (pinned by `global.json`), and a SOLIDWORKS installation
  (tested: 2025 SP5; other versions untested) for source builds.
- **Build:** `dotnet build -c Release`. The interop location is read from `SOLIDWORKS_DIR`, then the registry
  (`HKLM\SOFTWARE\SolidWorks\SOLIDWORKS <year>\Setup\SolidWorks Folder`, checking 2026 down to 2023), then the default
  path. A clear error is raised when the interop isn't found.
- **Install script:** `tools/install.ps1` publishes into a version-stamped folder under
  `%LOCALAPPDATA%\solidworks-mcp\bin` (so a running exe is never locked), registers the server with Claude Code at user
  scope, and handles the Smart App Control / Application Control fallback (`dotnet <dll>`).
- **Runtime data:** journals, preference recovery, backups and logs live under the server's data directory
  (`SWMCP_DATA_DIR`, default `%LOCALAPPDATA%\solidworks-mcp`); the installer publishes binaries under
  `%LOCALAPPDATA%\solidworks-mcp\bin`. User-selectable paths and write roots are handled by §3.11 and
  [docs/USAGE.md](USAGE.md#configuration).
- **Licensing:** MIT. No Dassault binaries, typelib dumps or API-help text are committed (enforced by `.gitignore` and
  `tools/check_repo.py`; local `dump_typelib.py` output goes to the ignored `artifacts/typelib/`). It includes a
  trademark notice and third-party notices. The server makes no network calls and collects no telemetry.

---

## 9. Risks and mitigations
| Risk | Mitigation |
|---|---|
| COM marshalling quirks | `ComArgs` constants; record the recipe VARTYPE; a live test for every call. |
| Older SolidWorks versions | Current 0.1.x releases are source builds compiled against the user's own interop; a computed floor before binary releases. |
| Long operations | Per-tool timeouts, progress every 5 s, start-and-poll for unbounded work (launch, simulation). |
| SolidWorks crash or restart | Disconnect detection; re-attach; journal replay; registry reload. |
| VBA / macros (prompt injection) | Off by default; `vba_run` carries `requiresUserInteraction`; never wildcard-allow it in a client. |
| Several servers on one SolidWorks | Cross-process lock; per-process journals; `sw_status` shows other servers. |
| Application Control / Smart App Control | The SDK analyzer is removed; the `dotnet <dll>` fallback; signed releases later (see [docs/USAGE.md](USAGE.md#troubleshooting)). |
| The user working in SolidWorks at the same time | `USER_BUSY`; the target is re-activated with a warning; update-stamp warnings; safety guidance asks for one driver at a time. |
| Large models | Box prefilters, limits and pagination, time budgets in the resolver. |
| Non-English installs | Plane aliases resolved by geometry; view ids instead of names; file locations from preferences. |

## 10. Future work
The post-M9 backlog is [ROADMAP.md](../ROADMAP.md): planned work items with approach, oracle, estimate and priority,
and the release plan beyond 0.1.4. Among the open themes are the remaining M9 carry-over items, HTTP transport, add-in
mode, broader SOLIDWORKS version support and signed binary releases. When a new architecture-level milestone is
established, it can be recorded here alongside the preserved design sections.
