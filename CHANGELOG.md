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
- Docs: verified Simulation study-reading recipes in `docs/solidworks-api-notes.md` §19; tool reference regenerated
  (162 tools); README updated.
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
- Tools (161):
  - session: `sw_status`, `sw_connect`, `sw_help`, `dialog_list`, `dialog_respond`;
  - documents: `doc_new` (part, assembly, drawing), `doc_open` (native files and STEP/IGES/Parasolid/SAT/STL imports),
    `doc_list`, `doc_activate`, `doc_save`, `doc_close`, `doc_rebuild`, `doc_undo`, `doc_units_set`, `doc_pack` (Pack and Go,
    the copies referencing each other);
  - inspection: `model_info`, `feature_list`, `face_list`, `edge_list`, `vertex_list`, `body_list`, `model_measure`,
    `model_mass`, `model_section` (area, centroid, principal second moments, section moduli), `model_check` (also draft,
    undercut and wall thickness by ray casts), `model_review`
    (rebuild errors, sketch definition, suppressed features, material, components and mates in one report), `model_compare`
    (two revisions: measures, features, dimensions), `model_cost` (SOLIDWORKS Costing), `model_cut_list` (weldment and
    sheet-metal cut lists), `view_screenshot` (also with a 3D section);
  - sketch: `sketch_start`, `sketch_add` (also text), `sketch_import` (DXF/DWG into a sketch), `sketch_finish`, `sketch_edit`, `sketch_info`, `sketch_dimension_add`,
    `sketch_relation_add`, `sketch_trim`, `sketch_extend`, `sketch_offset`, `sketch_fillet`, `sketch_chamfer`,
    `sketch_pattern`, `sketch_mirror`, `sketch_convert`, `sketch_construction_set`, `sketch_delete`;
  - features: `feature_extrude`, `feature_revolve`, `feature_sweep`, `feature_loft`, `feature_fillet` (constant, variable,
    face, full round), `feature_split_line`, `feature_thread` (modelled ISO metric threads), `feature_pattern_curve`,
    `feature_pattern_fill`,
    `feature_chamfer`, `feature_shell`, `feature_hole`, `feature_draft`, `feature_rib`, `feature_helix`,
    `feature_thread_cosmetic`, `feature_pattern_linear`, `feature_pattern_circular`, `feature_mirror`,
    `feature_deform` (wrap, dome, indent), `mold_split` (cavity and core with shrinkage), `feature_recognize`
    (FeatureWorks on imported bodies),
    `feature_info`, `feature_delete`, `feature_suppress_set`, `feature_rename`, `feature_rollback`,
    `dimension_list`, `dimension_set`, `dimension_tolerance_set` (bilateral, limit, symmetric, basic, min/max, ISO fits);
  - reference geometry: `ref_plane`, `ref_axis`, `ref_point`, `ref_coordsys`, `ref_curve` (projected, composite, XYZ);
  - bodies and surfaces: `body_move`, `body_delete`, `body_combine`, `body_split`, `face_edit` (delete and heal, offset,
    move faces of any body, imported ones too), `surface_extrude`,
    `surface_revolve`, `surface_planar`, `surface_offset`, `surface_knit`, `surface_thicken`, `surface_fill`, `surface_trim`
    (trim, extend, untrim), `body_save` (bodies as parts,
    with an assembly of them), `part_derive` (insert a part; mirror into a new part);
  - sheet metal: `sheetmetal_base_flange`, `sheetmetal_edge_flange`, `sheetmetal_miter_flange` (around corners and
    closed trays), `sheetmetal_hem`, `sheetmetal_bend` (sketched bend), `sheetmetal_flatten`, `sheetmetal_export_flat`;
  - weldments: `weldment_member` (structural members along 2D or 3D sketch lines), `weldment_finish` (trim/extend,
    end caps, gussets, weld beads);
  - assembly: `asm_part_new` (a new part in the assembly's frame, or in context of a face), `asm_insert`, `asm_mate_add` (also limit distance/angle, symmetric, width, hinge, gear and rack-and-pinion
    mates), `asm_mate_list`, `asm_component_list`, `asm_component_set`,
    `asm_component_move`, `asm_interference`, `asm_replace`, `asm_pattern` (linear, circular, mirror, opposite-hand parts),
    `asm_explode` (exploded views), `asm_bom` (bill of materials as data or CSV: top level, parts only, indented),
    `hardware_part` (ISO 4762, 4017, 4032, 7089, 8734 and ISO 15 parts from their tables, without Toolbox), `asm_fastener`
    (screws into holes by their centres, with washers and nuts, mated and seated; the bolt length through a nut),
    `asm_structure` (form and dissolve subassemblies);
  - drawing: `drw_sheet_setup`, `drw_sheet_add`, `drw_views_standard`, `drw_view_projected`, `drw_view_section`, `drw_view_detail`,
    `drw_view_add` (flat-pattern and auxiliary views), `drw_view_edit` (broken views, broken-out sections),
    `drw_dimensions_auto`, `drw_dimension_add` (also hole callouts), `drw_note_add`, `drw_annotation_add` (datum, surface finish, tolerance frame, weld symbol,
    balloons), `drw_table_add` (hole, weldment cut-list and revision tables), `drw_bom_add`, `drw_center_marks`, `drw_info`;
  - export: `model_export`, `model_export_all` (release package: a STEP per model, a PDF per drawing, a flat DXF per
    sheet-metal part, the BOM);
  - properties: `material_list`, `material_set`, `material_add` (custom materials), `prop_list`, `prop_set`, `prop_delete`, `equation_list`,
    `equation_set`, `equation_delete`, `config_list`, `config_add`, `config_activate`, `config_delete` (also display states),
    `config_table` (design-table style: dimensions, suppression, properties, material and component configurations per
    configuration, each rebuilt and read back), SpeedPak configurations, `appearance_set`;
  - simulation: `sim_static` (parts and assemblies; fixed, roller, symmetry, hinge fixtures; pressure, force, gravity
    loads; local contact sets; mesh convergence; the nonlinear solver; Word reports), `sim_run` (natural frequencies, buckling load factors, steady-state thermal), `sim_plot` (result plots as images),
    `sim_list`, `sim_delete`;
  - automation: `vba_run` (off by default).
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

