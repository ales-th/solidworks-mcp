using System.Runtime.InteropServices;
using SolidWorks.Interop.cosworks;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorksMcp.Core.Com;
using SolidWorksMcp.Core.Geometry;
using SolidWorksMcp.Core.Model;

namespace SolidWorksMcp.Core.Services;

// ====================================================================== DTOs (sim_study)

/// <summary>The mesh state and settings of a study.</summary>
public sealed class SimStudyMeshInfo
{
    /// <summary>none | current | outdated | failed | interrupted.</summary>
    public required string State { get; init; }
    /// <summary>solid | mid_surface | surfaces | mixed | beam.</summary>
    public required string Type { get; init; }
    /// <summary>high | draft (the mesh quality setting).</summary>
    public string? Quality { get; init; }
    /// <summary>Mesh counts as stored in the study (they can be present while <see cref="State"/> is none).</summary>
    public int? Nodes { get; init; }
    public int? Elements { get; init; }
    /// <summary>Global element size (mm).</summary>
    public double? ElementSizeMm { get; init; }
    public int? MeshControls { get; init; }
    /// <summary>Weldment structural-member bodies Simulation treats as beam bodies in this study.</summary>
    public int? Beams { get; init; }
}

/// <summary>A material used by the bodies of a study, with the number of bodies that use it.</summary>
public sealed class SimStudyMaterial
{
    public required string Name { get; init; }
    public int Bodies { get; init; }
    /// <summary>solidworks | custom | centor_library | library.</summary>
    public string? Source { get; init; }
    public double? YoungsModulusGpa { get; init; }
    public double? PoissonRatio { get; init; }
    public double? DensityKgM3 { get; init; }
    public double? YieldStrengthMpa { get; init; }
}

/// <summary>A fixture (restraint) of a study.</summary>
public sealed class SimStudyFixture
{
    public required string Name { get; init; }
    /// <summary>fixed | immovable | symmetric | roller | hinge | …</summary>
    public required string Kind { get; init; }
    public bool Suppressed { get; init; }
    /// <summary>Entities the fixture selects (as SOLIDWORKS reports them).</summary>
    public int Entities { get; init; }
    public string? ReferenceGeometry { get; init; }
}

/// <summary>A load of a study (values converted to N, N·m, MPa and °C; kinds without decoded values carry name, kind and counts only).</summary>
public sealed class SimStudyLoad
{
    public required string Name { get; set; }
    /// <summary>force | pressure | gravity | temperature | convection | heat_power | heat_flux | remote_load | …</summary>
    public required string Kind { get; set; }
    public bool Suppressed { get; set; }
    /// <summary>Entities the load selects (as SOLIDWORKS reports them).</summary>
    public int Entities { get; set; }
    /// <summary>The reference geometry the load is oriented to (e.g. the Front plane), if any.</summary>
    public string? ReferenceGeometry { get; set; }

    // Force (swsForceType_e)
    /// <summary>force_or_moment | normal | torque.</summary>
    public string? ForceType { get; set; }
    /// <summary>Force components in the reference geometry's axes (direction 1, direction 2, normal), N; unused components are 0.</summary>
    public double[]? ForceN { get; set; }
    /// <summary>The same force in the model axes (only when the reference geometry is a datum plane, e.g. Front).</summary>
    public double[]? GlobalForceN { get; set; }
    /// <summary>Moment components in the reference geometry's axes, N·m.</summary>
    public double[]? MomentNm { get; set; }
    /// <summary>The same moment in the model axes.</summary>
    public double[]? GlobalMomentNm { get; set; }
    /// <summary>Normal force magnitude (ForceType normal), N.</summary>
    public double? NormalForceN { get; set; }
    /// <summary>Torque magnitude (ForceType torque), N·m.</summary>
    public double? TorqueNm { get; set; }

    // Pressure
    public double? PressureMpa { get; set; }
    /// <summary>normal | reference_geometry.</summary>
    public string? PressureType { get; set; }
    /// <summary>True when the load acts in the reversed direction.</summary>
    public bool? Reversed { get; set; }

    // Gravity
    /// <summary>Acceleration components in the reference plane's axes (direction 1, direction 2, normal), m/s².</summary>
    public double[]? AccelerationMs2 { get; set; }
    /// <summary>The same acceleration in the model axes.</summary>
    public double[]? GlobalAccelerationMs2 { get; set; }

    // Thermal
    public double? TemperatureC { get; set; }
    public double? CoefficientWm2K { get; set; }
    public double? AmbientC { get; set; }
    public double? PowerW { get; set; }
    public double? FluxWm2 { get; set; }
}

/// <summary>A local contact set of a study.</summary>
public sealed class SimStudyContactSet
{
    public required string Name { get; init; }
    public required string Kind { get; init; }
    public bool Suppressed { get; init; }
    public int SourceEntities { get; init; }
    public int TargetEntities { get; init; }
    public bool? Friction { get; init; }
    public double? FrictionCoefficient { get; init; }
}

/// <summary>A component contact of a study (including Simulation's "global interaction" entry when present).</summary>
public sealed class SimStudyContactComponent
{
    public required string Name { get; init; }
    public required string Kind { get; init; }
    public bool Suppressed { get; init; }
    public bool? GlobalInteraction { get; init; }
    public string? MeshCompatibility { get; init; }
    public bool? Friction { get; init; }
    public double? FrictionCoefficient { get; init; }
}

/// <summary>Contact settings of a study.</summary>
public sealed class SimStudyContacts
{
    /// <summary>Global contact: bonded | free | no_penetration (thermal: thermal_resistance | bonded | insulated).</summary>
    public string? Global { get; init; }
    /// <summary>compatible | incompatible (mesh compatibility of the global contact).</summary>
    public string? MeshCompatibility { get; init; }
    public int Sets { get; init; }
    public required IReadOnlyList<SimStudyContactSet> ContactSets { get; init; }
    public required IReadOnlyList<SimStudyContactComponent> Components { get; init; }
}

/// <summary>Static study options (ICWStaticStudyOptions).</summary>
public sealed class SimStudyStaticOptions
{
    /// <summary>automatic | direct_sparse | ffe_plus | intel | …</summary>
    public required string Solver { get; init; }
    public bool LargeDisplacement { get; init; }
    public bool SoftSpring { get; init; }
    public bool InertialRelief { get; init; }
    public bool InPlaneEffect { get; init; }
    public bool GlobalFriction { get; init; }
    public bool NoPenetration { get; init; }
    public bool FreeBodyForce { get; init; }
}

/// <summary>sim_study: one study's setup as stored in the document (read-only).</summary>
public sealed class SimStudyResult : ToolResult
{
    public bool AddinLoaded { get; init; }
    public string? Message { get; init; }
    public string? Study { get; init; }
    /// <summary>static | frequency | buckling | thermal | nonlinear | …</summary>
    public string? Type { get; init; }
    public string? Configuration { get; init; }
    public bool? Active { get; init; }
    public SimStudyMeshInfo? Mesh { get; init; }
    public IReadOnlyList<SimStudyMaterial>? Materials { get; init; }
    public IReadOnlyList<SimStudyFixture>? Fixtures { get; init; }
    public IReadOnlyList<SimStudyLoad>? Loads { get; init; }
    public SimStudyContacts? Contacts { get; init; }
    public SimStudyStaticOptions? Options { get; init; }
    /// <summary>Whether the study holds results (ICWStudy.Results is present).</summary>
    public bool? HasResults { get; init; }
}

// ====================================================================== service: sim_study

public sealed partial class SimulationService
{
    /// <summary>
    /// Reads one study's setup without changing anything: mesh settings and beam bodies, materials, fixtures, loads,
    /// contacts, static options and whether results exist. Selects the named study, else the active one (or the only one).
    /// Does not load the Simulation add-in; when it isn't loaded the result says so (like sim_list).
    /// </summary>
    public Task<SimStudyResult> StudyAsync(string? doc, string? study, CancellationToken ct = default) =>
        session.RunAsync("sim_study", ctx =>
        {
            var d = ctx.DocOfType(swDocumentTypes_e.swDocPART, swDocumentTypes_e.swDocASSEMBLY);
            string title = ctx.Title(d);
            var cb = ctx.App.SimulationAddin();
            if (cb is null)
                return new SimStudyResult
                {
                    Doc = title, AddinLoaded = false,
                    Message = $"The SOLIDWORKS Simulation add-in is not loaded, so the studies in '{title}' cannot be read. " +
                              "Run a study (sim_static) or turn Simulation on under Tools > Add-Ins to load it.",
                };
            var cw = cb.CosmosWorks ?? throw new SwException(ErrorCodes.AddinUnavailable, "The Simulation add-in returned no API object.");
            return OnActive(ctx, d, () => ReadStudy(ctx, cw, title, study));
        }, RunOptions.Read(doc) with { Timeout = TimeSpan.FromSeconds(Math.Max(120, session.Options.DefaultTimeout.TotalSeconds)) }, ct);

    private static SimStudyResult ReadStudy(SwContext ctx, CosmosWorks cw, string title, string? wanted)
    {
        var manager = WaitForDoc(cw)?.StudyManager
                      ?? throw new SwException(ErrorCodes.AddinUnavailable, $"Simulation has no study data for '{title}'.",
                          "Activate the document (doc_activate) and retry.");
        var rows = Studies(manager).ToList();
        var names = rows.Select(r => r.Study.Name ?? "").ToList();
        if (rows.Count == 0)
            throw new SwException(ErrorCodes.EntityNotFound, $"'{title}' has no Simulation study to inspect.",
                "Create one with sim_static or sim_run (keepStudy:true), or in SOLIDWORKS.");
        int activeIndex = SafeActive(manager);
        (int Index, CWStudy Study) pick;
        if (!string.IsNullOrWhiteSpace(wanted))
        {
            string want = wanted.Trim();
            var found = rows.Where(r => string.Equals((r.Study.Name ?? "").Trim(), want, StringComparison.OrdinalIgnoreCase)).ToList();
            if (found.Count == 0)
                throw new SwException(ErrorCodes.EntityNotFound, $"'{title}' has no study named '{want}'.", $"Studies: {Quote(names)}.");
            pick = found[0];
        }
        else
        {
            var current = rows.Where(r => r.Index == activeIndex).ToList();
            if (current.Count == 1) pick = current[0];
            else if (rows.Count == 1) pick = rows[0];
            else
                throw new SwException(ErrorCodes.EntityAmbiguous, $"'{title}' has {rows.Count} studies and none is active; say which to inspect.",
                    $"Studies: {Quote(names)}.");
        }

        var s = pick.Study;
        string name = "";
        int analysis = -1;
        string? config = null;
        try { name = s.Name ?? ""; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
        try { analysis = s.AnalysisType; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
        try { config = s.ConfigurationName is { Length: > 0 } c ? c : null; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }

        var fixtures = new List<SimStudyFixture>();
        var loads = new List<SimStudyLoad>();
        ReadItems(ctx, s, fixtures, loads);

        return new SimStudyResult
        {
            Doc = title,
            AddinLoaded = true,
            Study = name,
            Type = analysis >= 0 ? SimulationMath.StudyType(analysis) : null,
            Configuration = config,
            Active = activeIndex == pick.Index,
            Mesh = ReadMesh(ctx, s),
            Materials = ReadMaterials(ctx, s),
            Fixtures = fixtures,
            Loads = loads,
            Contacts = ReadContacts(ctx, s, analysis),
            Options = ReadStaticOptions(ctx, s, analysis),
            HasResults = ReadHasResults(s),
        };
    }

    // ------------------------------------------------------------------ mesh, materials, results

    private static SimStudyMeshInfo? ReadMesh(SwContext ctx, CWStudy s)
    {
        try
        {
            int apiType = 0, state = 0, nodes = 0, elements = 0, quality = 0, controls = 0, beams = 0;
            double size = 0;
            try { apiType = s.MeshType; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            try { beams = s.BeamManager?.BeamCount ?? 0; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            var mesh = s.Mesh;
            if (mesh is null) return new SimStudyMeshInfo { State = "unknown", Type = SimulationMath.MeshTypeName(apiType), Beams = beams };
            try { state = mesh.MeshState; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            try { nodes = mesh.NodeCount; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            try { elements = mesh.ElementCount; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            try { quality = mesh.Quality; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            try { controls = mesh.MeshControlCount; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            try { size = mesh.ElementSize; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            return new SimStudyMeshInfo
            {
                State = SimulationMath.MeshState(state),
                Type = SimulationMath.MeshTypeName(apiType),
                Quality = quality == (int)swsMeshQuality_e.swsMeshQualityHigh ? "high" : "draft",
                Nodes = nodes,
                Elements = elements,
                ElementSizeMm = size > 0 ? SimulationMath.Sig(Units.Mm(size), 6) : null,
                MeshControls = controls,
                Beams = beams,
            };
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex))
        {
            ctx.Warn($"The study's mesh settings could not be read: {ex.Message}");
            return null;
        }
    }

    private static List<SimStudyMaterial> ReadMaterials(SwContext ctx, CWStudy s)
    {
        var rows = new List<SimStudyMaterial>();
        try
        {
            var solids = s.SolidManager;
            if (solids is null) return rows;
            var byName = new Dictionary<string, (int Bodies, CWMaterial Material)>(StringComparer.Ordinal);
            int comps = solids.ComponentCount;
            for (int c = 0; c < comps; c++)
            {
                CWSolidComponent? comp;
                try { comp = solids.GetComponentAt(c, out _); } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { continue; }
                if (comp is null) continue;
                int bodies;
                try { bodies = comp.SolidBodyCount; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { continue; }
                for (int b = 0; b < bodies; b++)
                {
                    CWMaterial? mat;
                    try { mat = comp.GetSolidBodyAt(b, out _)?.GetSolidBodyMaterial(); }
                    catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { continue; }
                    if (mat is null) continue;
                    string mn = "";
                    try { mn = mat.MaterialName ?? ""; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
                    if (mn.Length == 0) mn = "(unnamed)";
                    byName[mn] = byName.TryGetValue(mn, out var cur) ? (cur.Bodies + 1, cur.Material) : (1, mat);
                }
            }
            foreach (var (mn, (bodies, mat)) in byName.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                int? source = null;
                try { source = mat.Source; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
                double? e = MaterialProp(mat, "EX"), nu = MaterialProp(mat, "NUXY"), rho = MaterialProp(mat, "DENS"), yield = MaterialProp(mat, "SIGYLD");
                rows.Add(new SimStudyMaterial
                {
                    Name = mn,
                    Bodies = bodies,
                    Source = source is int sc ? SimulationMath.MaterialSourceName(sc) : null,
                    YoungsModulusGpa = e is double ev ? SimulationMath.Sig(ev / 1e9, 6) : null,
                    PoissonRatio = nu is double nv ? SimulationMath.Sig(nv, 6) : null,
                    DensityKgM3 = rho is double rv ? SimulationMath.Sig(rv, 6) : null,
                    YieldStrengthMpa = yield is double yv ? SimulationMath.Sig(yv / 1e6, 6) : null,
                });
            }
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex))
        {
            ctx.Warn($"The study materials could not be read: {ex.Message}");
        }
        return rows;
    }

    /// <summary>A material property in SI units (EX and SIGYLD in N/m², DENS kg/m³), or null when missing or not positive.</summary>
    private static double? MaterialProp(CWMaterial mat, string property)
    {
        try
        {
            double v = mat.GetPropertyByName2(SI, property, out _);
            return double.IsFinite(v) && v > 0 ? v : null;
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { return null; }
    }

    private static bool? ReadHasResults(CWStudy s)
    {
        try { return s.Results is not null; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { return null; }
    }

    // ------------------------------------------------------------------ fixtures and loads

    private static void ReadItems(SwContext ctx, CWStudy s, List<SimStudyFixture> fixtures, List<SimStudyLoad> loads)
    {
        CWLoadsAndRestraintsManager? lr;
        int count;
        try
        {
            lr = s.LoadsAndRestraintsManager;
            if (lr is null) return;
            count = lr.Count;
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex))
        {
            ctx.Warn($"The study's fixtures and loads could not be listed: {ex.Message}");
            return;
        }
        for (int i = 0; i < count; i++)
        {
            CWLoadsAndRestraints? item;
            try { item = lr.GetLoadsAndRestraints(i, out _); }
            catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { ctx.Warn($"A fixture or load could not be read: {ex.Message}"); continue; }
            if (item is null) continue;
            string name;
            int type, state, entities;
            try
            {
                name = item.Name ?? "";
                type = item.Type;
                state = item.State;
                entities = item.EntityCount;
            }
            catch (COMException ex) when (!ComArgs.IsDisconnect(ex))
            {
                ctx.Warn($"A fixture or load could not be read: {ex.Message}");
                continue;
            }
            // VERIFIED: State is 0 when unsuppressed (active) and 1 after SuppressUnSuppress (the interop enum is mislabelled).
            bool suppressed = state != 0;
            var (refName, axes) = ReferenceFrame(item);
            if (entities > 0 && ReadableEntities(item, entities) == 0)
                ctx.Warn($"'{(name.Length > 0 ? name : "?")}': none of its {entities} entity reference(s) could be read back (Simulation may hold beam bodies, or the geometry changed).");

            if (type == (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeRestraint)
            {
                string kind = "restraint";
                if (item is CWRestraint r)
                    try { kind = SimulationMath.RestraintName(r.RestraintType); } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
                fixtures.Add(new SimStudyFixture { Name = name, Kind = kind, Suppressed = suppressed, Entities = entities, ReferenceGeometry = refName });
            }
            else
            {
                loads.Add(ReadLoad(ctx, item, name, type, suppressed, entities, refName, axes));
            }
        }
    }

    private static int ReadableEntities(CWLoadsAndRestraints item, int entities)
    {
        int n = 0;
        for (int e = 0; e < entities; e++)
        {
            try { if (item.GetEntityAt(e, out _) is not null) n++; }
            catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { /* counted as unreadable */ }
        }
        return n;
    }

    /// <summary>
    /// The load's reference geometry: its feature name (e.g. "Front") and, when it is a datum plane, the plane's
    /// [x axis, y axis, normal] unit vectors (meters transform rows, as ForceReference uses them).
    /// </summary>
    private static (string? Name, double[][]? Axes) ReferenceFrame(CWLoadsAndRestraints item)
    {
        try
        {
            if (item.GetReferenceGeometry(out _) is not IFeature feat) return (null, null);
            string? name = null;
            try { name = feat.Name; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            double[][]? axes = null;
            try
            {
                if (feat.Specific() is IRefPlane rp)
                {
                    var t = rp.RefPlaneXform();
                    if (t.Length >= 9)
                        axes = [[t[0], t[1], t[2]], [t[3], t[4], t[5]], [t[6], t[7], t[8]]];
                }
            }
            catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
            return (name, axes);
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { return (null, null); }
    }

    private static SimStudyLoad ReadLoad(SwContext ctx, CWLoadsAndRestraints item, string name, int type, bool suppressed, int entities,
        string? refName, double[][]? axes)
    {
        var row = new SimStudyLoad
        {
            Name = name, Kind = SimulationMath.LoadTypeName(type), Suppressed = suppressed, Entities = entities, ReferenceGeometry = refName,
        };
        try
        {
            switch (type)
            {
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeForce:
                    if (item is CWForce f)
                    {
                        int forceType = f.ForceType, unit = f.Unit;
                        row.ForceType = SimulationMath.ForceTypeName(forceType);
                        if (forceType == (int)swsForceType_e.swsForceTypeForceOrMoment)
                        {
                            f.GetForceComponentValues2(out bool fx, out bool fy, out bool fz, out double vx, out double vy, out double vz);
                            double[] local = [fx ? SimulationMath.ForceToN(vx, unit) : 0, fy ? SimulationMath.ForceToN(vy, unit) : 0, fz ? SimulationMath.ForceToN(vz, unit) : 0];
                            row.ForceN = Round(local);
                            if (axes is not null) row.GlobalForceN = Round(ToGlobal(local, axes));
                            f.GetMomentComponentValues2(out bool mx, out bool my, out bool mz, out double wx, out double wy, out double wz);
                            if (mx || my || mz)
                            {
                                double[] localM = [mx ? SimulationMath.MomentToNm(wx, unit) : 0, my ? SimulationMath.MomentToNm(wy, unit) : 0, mz ? SimulationMath.MomentToNm(wz, unit) : 0];
                                row.MomentNm = Round(localM);
                                if (axes is not null) row.GlobalMomentNm = Round(ToGlobal(localM, axes));
                            }
                        }
                        else if (forceType == (int)swsForceType_e.swsForceTypeNormal)
                            row.NormalForceN = RoundScalar(SimulationMath.ForceToN(f.NormalForceOrTorqueValue, unit));
                        else if (forceType == (int)swsForceType_e.swsForceTypeTorque)
                            row.TorqueNm = RoundScalar(SimulationMath.MomentToNm(f.NormalForceOrTorqueValue, unit));
                    }
                    break;
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypePressure:
                    if (item is CWPressure p)
                    {
                        row.PressureType = SimulationMath.PressureTypeName(p.PressureType);
                        row.PressureMpa = RoundScalar(SimulationMath.PressureToMpa(p.Value, p.Unit));
                        if (p.ReverseDirection2) row.Reversed = true;
                    }
                    break;
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeGravity:
                    if (item is CWGravity g)
                    {
                        int unit = g.Unit;
                        g.GetGravitationalAcclerationValues(out double a1, out double a2, out double a3);
                        if (unit is (int)swsUnitSystem_e.swsUnitSystemSI or (int)swsUnitSystem_e.swsUnitSystemMKS or (int)swsUnitSystem_e.swsUnitSystemSIWithMPA)
                        {
                            double[] local = [a1, a2, a3];
                            row.AccelerationMs2 = Round(local);
                            if (axes is not null) row.GlobalAccelerationMs2 = Round(ToGlobal(local, axes));
                        }
                        else ctx.Warn($"Gravity '{(name.Length > 0 ? name : "?")}' uses the English unit system; its acceleration is not converted to m/s².");
                    }
                    break;
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeTemperature:
                    if (item is CWTemperature t)
                        row.TemperatureC = RoundScalar(SimulationMath.TemperatureToC(t.TemperatureValue, t.Unit));
                    break;
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeConvection:
                    if (item is CWConvection cv)
                    {
                        int unit = cv.Unit;
                        row.AmbientC = RoundScalar(SimulationMath.TemperatureToC(cv.BulkAmbientTemperature, unit));
                        if (unit is (int)swsTemperatureUnit_e.swsTemperatureUnitKelvin or (int)swsTemperatureUnit_e.swsTemperatureUnitCelsius)
                            row.CoefficientWm2K = RoundScalar(cv.ConvectionCoefficient);
                        else ctx.Warn($"Convection '{(name.Length > 0 ? name : "?")}' uses Fahrenheit units; its coefficient is not converted (ambient temperature is in °C).");
                    }
                    break;
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeHeatPower:
                    if (item is CWHeatPower hp)
                    {
                        if (hp.Unit == 0) row.PowerW = RoundScalar(hp.HPValue);
                        else ctx.Warn($"Heat power '{(name.Length > 0 ? name : "?")}' uses unit code {hp.Unit}; its value is not converted to W.");
                    }
                    break;
                case (int)swsLoadsAndRestraintsType_e.swsLoadsAndRestraintsTypeHeatFlux:
                    if (item is CWHeatFlux hf)
                    {
                        if (hf.Unit == 0) row.FluxWm2 = RoundScalar(hf.HFValue);
                        else ctx.Warn($"Heat flux '{(name.Length > 0 ? name : "?")}' uses unit code {hf.Unit}; its value is not converted to W/m².");
                    }
                    break;
                // Other kinds (centrifugal, remote load, bearing load, radiation, connectors, distributed mass, base
                // excitation) are listed by name, kind, suppression state and entity count; their values are not decoded.
            }
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex))
        {
            ctx.Warn($"Load '{(name.Length > 0 ? name : "?")}' could not be read completely: {ex.Message}");
        }
        return row;
    }

    private static double RoundScalar(double v) => SimulationMath.Sig(v, 6);

    private static double[] Round(double[] v) => SimulationMath.Sig(new Vec3(v[0], v[1], v[2]), 6);

    /// <summary>A vector along a reference plane's axes [dir 1, dir 2, normal] to the model axes.</summary>
    private static double[] ToGlobal(double[] local, double[][] axes)
    {
        var x = new Vec3(axes[0][0], axes[0][1], axes[0][2]);
        var y = new Vec3(axes[1][0], axes[1][1], axes[1][2]);
        var z = new Vec3(axes[2][0], axes[2][1], axes[2][2]);
        var g = x * local[0] + y * local[1] + z * local[2];
        return [g.X, g.Y, g.Z];
    }

    // ------------------------------------------------------------------ contacts and static options

    private static SimStudyContacts? ReadContacts(SwContext ctx, CWStudy s, int studyType)
    {
        CWContactManager? cm;
        try { cm = s.ContactManager; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { ctx.Warn($"The study's contacts could not be read: {ex.Message}"); return null; }
        if (cm is null) return null;
        string? global = null, compatibility = null;
        try
        {
            cm.GetGlobalContact(out int contact, out int option);
            global = SimulationMath.GlobalContactName(studyType, contact);
            compatibility = SimulationMath.MeshCompatibilityName(option);
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { ctx.Warn($"The global contact could not be read: {ex.Message}"); }

        var sets = new List<SimStudyContactSet>();
        int setCount = 0;
        try { setCount = cm.ContactSetCount; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
        for (int i = 0; i < setCount; i++)
        {
            CWContactSet? cs;
            try { cs = cm.GetContactSetAt(i); } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { continue; }
            if (cs is null) continue;
            try
            {
                bool friction = cs.IncludeFriction2;
                sets.Add(new SimStudyContactSet
                {
                    Name = cs.ContactName ?? "",
                    Kind = SimulationMath.ContactSetName(studyType, cs.ContactSetType),
                    Suppressed = cs.State != 0,
                    SourceEntities = cs.SourceEntityCount,
                    TargetEntities = cs.TargetEntityCount,
                    Friction = friction,
                    FrictionCoefficient = friction ? RoundScalar(cs.FrictionValue) : null,
                });
            }
            catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { ctx.Warn($"A contact set could not be read completely: {ex.Message}"); }
        }

        var comps = new List<SimStudyContactComponent>();
        int compCount = 0;
        try { compCount = cm.ContactComponentCount; } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { }
        for (int i = 0; i < compCount; i++)
        {
            CWContactComponent? cc;
            try { cc = cm.GetContactComponentAt(i); } catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { continue; }
            if (cc is null) continue;
            try
            {
                bool friction = cc.IncludeFriction2;
                int option = cc.Option;
                comps.Add(new SimStudyContactComponent
                {
                    Name = cc.ContactName ?? "",
                    Kind = SimulationMath.ContactName(cc.ContactComponentType),
                    Suppressed = cc.State != 0,
                    GlobalInteraction = cc.GlobalContact2,
                    MeshCompatibility = SimulationMath.MeshCompatibilityName(option),
                    Friction = friction,
                    FrictionCoefficient = friction ? RoundScalar(cc.FrictionValue) : null,
                });
            }
            catch (COMException ex) when (!ComArgs.IsDisconnect(ex)) { ctx.Warn($"A component contact could not be read completely: {ex.Message}"); }
        }
        return new SimStudyContacts { Global = global, MeshCompatibility = compatibility, Sets = setCount, ContactSets = sets, Components = comps };
    }

    private static SimStudyStaticOptions? ReadStaticOptions(SwContext ctx, CWStudy s, int studyType)
    {
        if (studyType != (int)swsAnalysisStudyType_e.swsAnalysisStudyTypeStatic) return null;
        try
        {
            var o = s.StaticStudyOptions;
            if (o is null) return null;
            return new SimStudyStaticOptions
            {
                Solver = SimulationMath.SolverName(o.SolverType),
                LargeDisplacement = o.LargeDisplacement2,
                SoftSpring = o.UseSoftSpring2,
                InertialRelief = o.UseInertialRelief2,
                InPlaneEffect = o.UseInPlaneEffect2,
                GlobalFriction = o.IncludeGlobalFriction2,
                NoPenetration = o.NoPenetration2,
                FreeBodyForce = o.ComputeFreeBodyForce2,
            };
        }
        catch (COMException ex) when (!ComArgs.IsDisconnect(ex))
        {
            ctx.Warn($"The static study options could not be read: {ex.Message}");
            return null;
        }
    }
}
