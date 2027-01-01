# Changelog

## 0.1.4 (2027-01-01)
- `feature_mirror` also mirrors bodies (roadmap T5.11, bodies): pass `bodies` (body ids, names, or points on their
  faces) instead of `features`, plus `plane` (a reference plane or planar face). Uses `InsertMirrorFeature2` with the
  bodies selected on mark 256, creating a verified `MirrorSolid` feature.
  - Default (`merge:false`): each seed body is copied as a new body (single seed `Mirror1`, several `Mirror1[1..n]`);
    the originals stay untouched. Verified by the reflected center, volume, area, vertices, face signatures and
    bounding box (axis-aligned and oblique planes); checks name the new bodies and their ids.
  - `merge:true` (solid bodies only): touching or overlapping mirrored solids fuse with the bodies they touch; verified
    by volume growth, reflected geometry inside the result and the union bounding box. SOLIDWORKS creates no feature
    when a mirrored solid touches nothing, and a symmetric mirror adding no material is rolled back.
  - Surface bodies mirror into new surface bodies (merge refused); failures roll back.
  - `features` and `bodies` are mutually exclusive; argument errors are checked before anything changes.
- Docs: API notes for body mirroring, tool reference regenerated (164 tools, same catalog size), README and skill
  updated. Live tests: 434 (7 new mirror-body cases, including planar-face, oblique-plane, merged, surface and
  rollback cases).

## 0.1.3 (2026-12-30)
- Weldments: custom profile libraries and custom profiles (roadmap T8.1).
  - `weldment_member` finds profile folders from SOLIDWORKS' current Weldment Profiles file location, the
    `SWMCP_WELDMENT_PROFILES` environment variable, and every installed SOLIDWORKS version's
    `HKCU\Software\SolidWorks\SOLIDWORKS <year>\ExtReferences` `Weldment Profile Folders` value (so a custom library
    left in older settings, e.g. 2024, is found from 2025). It reads configured profiles
    (`<standard>\<type>.sldlfp`, sizes as configurations) and per-size folder layouts (`<standard>\<type>\<size>.sldlfp`).
  - Sizes in parentheses such as `(30x3)` match `30x3` / `30 x 3`; the real configuration name is passed back.
  - Single-configuration custom profiles are inserted with an empty configuration name (SOLIDWORKS returns no feature
    when given a configuration name for them); multi-configuration profiles use the matched configuration.
  - New read-only `weldment_profile_list`: profile roots with their source and SOLIDWORKS version, standards, types and
    sizes (summary with type size counts; every size when `standard` and/or `type` is given).
  - New `weldment_profile_add`: saves a closed 2D sketch of the current part as a custom profile
    (`<root>\<standard>\<type>.sldlfp` with one configuration named `size`) in a profile folder. It works on a temporary
    copy of the part, so the source part's path, configurations and freeze bar stay untouched (a frozen feature lock
    otherwise makes SOLIDWORKS return `swGenericSaveError`); an existing type is refused unless `overwrite=true`
    (backup kept), and the file/configuration is read back. Names, 3D sketches, open sketches and unknown roots are
    refused with hints.
  - Fixed `weldment_member` reporting 0 mm lengths for round-tube members (their bodies have no vertices to project;
    the body's extreme points along the path now give the extent).
  - `doc_open` opens `.sldlfp` library/profile parts as parts.
- Docs: API notes for profile discovery, layouts, saving and single-configuration behaviour; tool reference regenerated
  (164 tools); README and skill updated. Live tests: 427 (weldments 12, including custom profile creation/discovery).

## 0.1.2 (2026-12-30)
- New read-only tool `sim_study` in the simulation toolset: reads one saved Simulation study's setup without changing
  anything or loading the add-in - type, configuration, mesh state/counts/quality/element size/mesh controls, beam
  bodies, materials with properties, fixtures, decoded force/pressure/gravity/thermal loads (other kinds by name),
  contacts, static solver options and the results flag.
- Docs: verified Simulation study-reading recipes in `docs/solidworks-api-notes.md` §14 (Reading a saved Simulation
  study); tool reference regenerated (162 tools); README updated.
- Tested on SOLIDWORKS 2025 SP5 (since 0.1.1; 0.1.0 was tested on SOLIDWORKS 2025 SP1.2).

## 0.1.1 (2026-12-30)
- Fork release based on 0.1.0.
- Upgraded to .NET 11: `net11.0-windows`, SDK `11.0.100` in `global.json`, `Microsoft.Extensions.Hosting` 11.0.1;
  removed explicit `Microsoft.Extensions.Logging.Abstractions` references; updated docs and `install.ps1` for .NET 11.
- Tested on SOLIDWORKS 2025 SP5 (revision 33.5.0, Simulation 33.5.0.53); 0.1.0 was tested on 2025 SP1.2.
- Simulation fixes (SOLIDWORKS 2025 SP5, Simulation 33.5.0.53):
  - weldment structural members are treated as solid bodies before fixtures/loads (Simulation's default beam bodies
    reject face fixtures/loads), and touching planar joints between converted bodies are bonded with local contact sets
    when global contact stays free;
  - Simulation entity arrays are always VARIANT arrays: the old VT_DISPATCH fallback crashed `cosworks` 33.5
    (`0xC0000005`);
  - face references are re-resolved after material assignment, which disconnects faces resolved before it;
  - Simulation COM objects are released before `UnloadAddIn`, which otherwise crashed SOLIDWORKS in `combase.dll` a few
    seconds later;
  - added a welded square-tube frame live regression test.

## 0.1.0
- Foundation:
  - STA COM dispatcher with timeouts, BUSY, late completions, early DIALOG_BLOCKING and a cross-process lock;
  - Win32 dialog watchdog with provenance;
  - target-document ownership (owned/adopted/foreign);
  - path policy with backups;
  - per-process preference journal with compare-and-swap restore;
  - verified feature creation with automatic rollback;
  - entity references by id, point, query and name;
  - compact input schemas (the EntityRef fields are explained once, in the server instructions).
- Tools (161 at release; see [`docs/tools.md`](docs/tools.md) for the current 164-tool reference with parameters):
  - session, documents and inspection: connection/status, dialogs, help; new/open/save/close/rebuild/undo/units/Pack
    and Go; model, feature, face, edge, vertex and body listings; measure, mass, section properties, geometry check,
    design review, revision compare, Costing, cut lists and screenshots (with 3D sections);
  - sketch, features and reference geometry: 2D/3D sketch creation and editing, dimensions, relations and tolerances;
    extrude, revolve, sweep, loft, helix, fillets, chamfer, shell, Hole Wizard holes, draft, rib, threads, patterns,
    mirror, split lines, wrap/dome/indent, mold split, feature recognition and feature management; planes, axes, points,
    coordinate systems and curves;
  - bodies, surfaces, sheet metal and weldments: move/delete/combine/split bodies, direct face editing, surface tools,
    saved/derived/mirrored bodies; flanges, hems, bends, flatten and flat-pattern DXF; structural members, trims, end
    caps, gussets and weld beads;
  - assembly and drawing: insert, mates, components, interference, replace, patterns/mirror, exploded views, BOM, ISO
    hardware and fasteners, subassemblies and in-context parts; drawing sheets/views, dimensions, annotations, tables
    and BOMs;
  - export, properties, simulation and automation: STEP/IGES/Parasolid/STL/3MF/images, drawings to PDF/DWG/DXF and
    release packages; materials (including custom), properties, equations, configurations, config tables, display states
    and appearance; static, frequency, buckling and thermal studies with plots; `vba_run` (off by default).
- Tests: unit tests, offline contract tests, live tests per area with exact oracles, and `tools/mcp_smoke.py` with the
  golden scenarios (plate, enclosure, edit, assembly, drawing, sheet metal).
- Install: `tools/install.ps1` publishes into a versioned folder and registers the server with Claude Code; when Smart
  App Control blocks the exe, it registers `dotnet solidworks-mcp.dll` instead.
- Roadmap: `ROADMAP.md` lists what is done and every planned work item (331, with approach, oracle, estimate and
  priority) and the release plan to 1.0; `tools/roadmap_totals.py` keeps its effort table in step (checked in CI).
- Live-tested against SOLIDWORKS 2025 SP1.2: 425 live tests across all areas pass. Fixes found that way include:
  - coupled system options (STL quality with deviation and angle) are saved and restored as one group, also after a
    crash (an STL export had left a user's STL quality at coarse);
  - Hole Wizard holes are placed exactly (a model-space ray pick) and through-all holes work;
  - the standard material databases are found, so materials and simulation work;
  - body_split goes through Intersect; surface_knit can close a surface into a solid; sheet-metal reverse works;
  - drawing views, sections, details, BOMs, model-edge dimensions and sheet scales work (an empty sheet that SOLIDWORKS
    rescales on its first view gets the planned scale back);
  - measurements with arcs report the minimum distance; assembly mates report their real entity kinds;
  - surface bodies' areas (body_list, the verified area change) are summed from their faces: SOLIDWORKS' mass properties
    give a wrong area for sheet bodies;
  - doc_new refuses a template of the wrong kind and closes the document it made;
  - optional parameters no longer list a "null" type in the tool schemas (leaving them out means the same), which keeps
    tools/list within its size budget.

