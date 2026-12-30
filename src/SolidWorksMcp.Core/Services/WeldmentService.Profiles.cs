using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using SolidWorks.Interop.sldworks;
using SolidWorks.Interop.swconst;
using SolidWorksMcp.Core.Com;
using SolidWorksMcp.Core.Documents;
using SolidWorksMcp.Core.Geometry;
using SolidWorksMcp.Core.Model;

namespace SolidWorksMcp.Core.Services;

/// <summary>Input of weldment_profile_add: save a 2D sketch as a custom weldment profile (.sldlfp).</summary>
public sealed record WeldmentProfileAddRequest
{
    public string? Doc { get; init; }
    /// <summary>2D sketch of the part; default: the open sketch, else the last finished one.</summary>
    public string? Sketch { get; init; }
    /// <summary>Standard folder (new or existing), e.g. "custom".</summary>
    public string? Standard { get; init; }
    /// <summary>Profile type (file name without .sldlfp), e.g. "my tube".</summary>
    public string Type { get; init; } = "";
    /// <summary>Profile size (the configuration name), e.g. "50 x 30 x 2".</summary>
    public string Size { get; init; } = "";
    /// <summary>A root folder from weldment_profile_list; default: the first profile folder.</summary>
    public string? Root { get; init; }
    public bool Overwrite { get; init; }
}

public sealed class WeldmentProfileRoot
{
    public required string Path { get; init; }
    /// <summary>environment | file location | registry.</summary>
    public required string Source { get; init; }
    /// <summary>SOLIDWORKS release year, when the source has one (e.g. "2024").</summary>
    public string? Version { get; init; }
}

public sealed class WeldmentProfileType
{
    public required string Name { get; init; }
    /// <summary>The .sldlfp file (configured profile) or the type folder (one file per size).</summary>
    public required string Path { get; init; }
    public int SizeCount { get; init; }
    public IReadOnlyList<string>? Sizes { get; init; }
}

public sealed class WeldmentProfileStandard
{
    public required string Name { get; init; }
    public required string Root { get; init; }
    public required IReadOnlyList<WeldmentProfileType> Types { get; init; }
}

public sealed class WeldmentProfileListResult : ToolResult
{
    public required IReadOnlyList<WeldmentProfileRoot> Roots { get; init; }
    public required IReadOnlyList<WeldmentProfileStandard> Standards { get; init; }
    public string? Note { get; init; }
}

public sealed class WeldmentProfileAddResult : ToolResult
{
    /// <summary>"standard / type / size".</summary>
    public required string Profile { get; init; }
    public required string Standard { get; init; }
    public required string Type { get; init; }
    public required string Size { get; init; }
    public required string Path { get; init; }
    public required string Root { get; init; }
    public string? BackupPath { get; init; }
    public bool Replaced { get; init; }
    public required IReadOnlyList<string> Configurations { get; init; }
    public required IReadOnlyList<string> Checks { get; init; }
}

/// <summary>
/// Weldment profile libraries (API notes §6): discovery across SOLIDWORKS' current Weldment Profiles file location,
/// SWMCP_WELDMENT_PROFILES and the Weldment Profile Folders registry values of every SOLIDWORKS release installed for
/// the user (so a custom library left in older settings is still found), listing, and saving a sketch of a part as a
/// custom configured profile.
/// </summary>
public sealed partial class WeldmentService
{
    private sealed record ProfileRootInfo(string Path, string Source, string? Version);
    private sealed record ProfileTypeEntry(string Name, string Path, bool Folder);
    private sealed record ProfileStandardEntry(string Name, string Root, string Dir, List<ProfileTypeEntry> Types);
    private sealed record ResolvedProfile(string Path, string Standard, string Type, string Size, string ConfigName);

    private static readonly Regex SwVersionKey = new(@"^SOLIDWORKS\s+(\d{4})$", RegexOptions.IgnoreCase);
    private const string ProfilesEnvironmentVariable = "SWMCP_WELDMENT_PROFILES";
    private const string DefaultProfileStandard = "custom";

    // ------------------------------------------------------------------ profile library

    public Task<WeldmentProfileListResult> ProfileListAsync(string? standard = null, string? type = null, CancellationToken ct = default) =>
        session.RunAsync("weldment_profile_list", ctx => ProfileList(ctx, standard, type),
            new RunOptions { Timeout = TimeSpan.FromSeconds(120) }, ct);

    private static WeldmentProfileListResult ProfileList(SwContext ctx, string? standard, string? type)
    {
        var roots = DiscoverProfileRoots(ctx);
        if (roots.Count == 0)
            throw NoProfileFolders();
        var all = ScanStandards(roots);

        string? wantStd = string.IsNullOrWhiteSpace(standard) ? null : WeldmentSpec.Norm(standard);
        string? wantType = string.IsNullOrWhiteSpace(type) ? null : WeldmentSpec.Norm(type);
        bool withSizes = wantStd is not null || wantType is not null;
        var selected = all;

        if (wantStd is not null)
        {
            selected = selected.Where(s => WeldmentSpec.Norm(s.Name) == wantStd).ToList();
            if (selected.Count == 0)
                throw new SwException(ErrorCodes.InvalidArgument, $"No weldment standard '{standard}'.",
                    $"Standards: {WeldmentSpec.Few(all.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase))}.");
        }
        if (wantType is not null)
        {
            var narrowed = new List<ProfileStandardEntry>();
            foreach (var s in selected)
            {
                var types = s.Types.Where(t => WeldmentSpec.Norm(t.Name) == wantType).ToList();
                if (types.Count > 0) narrowed.Add(s with { Types = types });
            }
            var available = selected.SelectMany(s => s.Types).Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase);
            if (narrowed.Count == 0)
                throw new SwException(ErrorCodes.InvalidArgument, $"No profile type '{type}'{(wantStd is null ? "" : $" in the {standard} standard")}.",
                    $"Profiles: {WeldmentSpec.Few(available, 20)}.");
            selected = narrowed;
        }

        var standards = selected.Select(s => new WeldmentProfileStandard
        {
            Name = s.Name,
            Root = s.Root,
            Types = s.Types.Select(t =>
            {
                var sizes = SizesOf(ctx, t);
                return new WeldmentProfileType
                {
                    Name = t.Name, Path = t.Path, SizeCount = sizes.Count, Sizes = withSizes ? sizes : null,
                };
            }).ToList(),
        }).ToList();
        return new WeldmentProfileListResult
        {
            Roots = roots.Select(r => new WeldmentProfileRoot { Path = r.Path, Source = r.Source, Version = r.Version }).ToList(),
            Standards = standards,
            Note = withSizes ? null : "Sizes are listed when standard or type is given.",
        };
    }

    public Task<WeldmentProfileAddResult> ProfileAddAsync(WeldmentProfileAddRequest q, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(q.Type)) throw SwException.InvalidArgument("'type' is required (the profile type / file name, e.g. \"my tube\").");
        string typeRaw = q.Type.Trim();
        if (typeRaw.EndsWith(".sldlfp", StringComparison.OrdinalIgnoreCase)) typeRaw = typeRaw[..^7].TrimEnd();
        string type = WeldmentSpec.CheckName(typeRaw, "type");
        string size = WeldmentSpec.CheckName(q.Size, "size");
        string standard = WeldmentSpec.CheckName(q.Standard ?? DefaultProfileStandard, "standard");
        return session.RunAsync("weldment_profile_add", ctx => ProfileAdd(ctx, q, standard, type, size),
            RunOptions.Write(q.Doc) with { Timeout = TimeSpan.FromSeconds(Math.Max(session.Options.DefaultTimeout.TotalSeconds, 180)) }, ct);
    }

    private static WeldmentProfileAddResult ProfileAdd(SwContext ctx, WeldmentProfileAddRequest q, string standard, string type, string size)
    {
        var part = ctx.Part();
        var d = (IModelDoc2)part;
        var (sketchFeat, _) = ProfileSketch(ctx, d, q.Sketch);

        var roots = DiscoverProfileRoots(ctx);
        if (roots.Count == 0) throw NoProfileFolders();
        ProfileRootInfo root;
        if (!string.IsNullOrWhiteSpace(q.Root))
        {
            string wanted;
            try
            {
                wanted = Path.GetFullPath(Environment.ExpandEnvironmentVariables(q.Root.Trim().Trim('"'))).TrimEnd('\\', '/');
            }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
            {
                throw SwException.InvalidArgument($"'root' is not a valid folder path: '{q.Root}'.");
            }
            root = roots.FirstOrDefault(r => string.Equals(r.Path, wanted, StringComparison.OrdinalIgnoreCase))
                   ?? throw new SwException(ErrorCodes.InvalidArgument, $"'{q.Root}' is not a weldment profile folder.",
                       $"Profile folders: {WeldmentSpec.Few(roots.Select(r => r.Path), 8)}.");
        }
        else root = roots[0];

        var rootStandards = ScanStandards([root]);
        var matchingStd = rootStandards.FirstOrDefault(s => WeldmentSpec.Norm(s.Name) == WeldmentSpec.Norm(standard));
        string stdName = matchingStd?.Name ?? standard;
        string stdDir = matchingStd?.Dir ?? Path.Combine(root.Path, stdName);
        string? existingFile = null;
        string? existingFolder = null;
        var existingTypes = matchingStd?.Types ?? [];
        foreach (var t in existingTypes)
        {
            if (WeldmentSpec.Norm(t.Name) != WeldmentSpec.Norm(type)) continue;
            if (t.Folder) existingFolder = t.Path; else { existingFile = t.Path; break; }
        }
        if (existingFolder is not null)
            throw new SwException(ErrorCodes.IoError, $"Profile type '{type}' already exists as a folder of profile files in standard '{stdName}'.",
                $"Use another type, or add sizes to '{existingFolder}' as files there.");
        string typeName = existingFile is not null ? Path.GetFileNameWithoutExtension(existingFile) : type;
        string target = existingFile ?? Path.Combine(stdDir, typeName + ".sldlfp");
        bool replaced = File.Exists(target);
        if (replaced && !q.Overwrite)
        {
            var oldSizes = ctx.App.ConfigNamesOf(target);
            throw new SwException(ErrorCodes.IoError, $"Profile '{type}' already exists in standard '{stdName}': '{target}'.",
                "Pass overwrite=true to replace it (the old file is backed up), or choose another type, standard or root." +
                (oldSizes.Length > 0 ? $" Its sizes: {WeldmentSpec.Few(oldSizes, 20)}." : ""));
        }
        string targetPath = ctx.Paths.ForWrite(target, overwrite: replaced, out string? backupPath, "profile", allowedRoot: root.Path);

        string tempDir = Path.Combine(Path.GetTempPath(), "swmcp_profile_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        string tempPart = Path.Combine(tempDir, "source.sldprt");
        string tempProfile = Path.Combine(tempDir, "profile.sldlfp");
        IModelDoc2? copy = null;
        string sourceTitle = ctx.Title(d);
        var checks = new List<string>();
        try
        {
            // Work on a copy of the source part so its freeze bar, configurations and path stay untouched.
            int copyErr = 0, copyWarn = 0;
            bool copied = d.Extension.SaveAs3(tempPart, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)(swSaveAsOptions_e.swSaveAsOptions_Silent | swSaveAsOptions_e.swSaveAsOptions_Copy), null, null, ref copyErr, ref copyWarn);
            if (!copied || copyErr != 0 || !File.Exists(tempPart))
                throw new SwException(ErrorCodes.IoError, $"Could not copy '{sourceTitle}' to save its sketch as a profile ({DocumentService.SaveErrors(copyErr)}).",
                    "The part may have unresolved references or be read-only.");
            int openErr = 0, openWarn = 0;
            copy = (object?)ctx.App.OpenDoc6(tempPart, (int)swDocumentTypes_e.swDocPART, (int)swOpenDocOptions_e.swOpenDocOptions_Silent, "", ref openErr, ref openWarn) as IModelDoc2
                   ?? throw new SwException(ErrorCodes.FeatureFailed, $"SOLIDWORKS could not open the temporary part copy (errors {openErr}, warnings {openWarn}).");

            // A freeze bar blocks saving a library feature part (SaveAs returned swGenericSaveError 1); this copy is disposable.
            if ((object?)copy.FeatureManager.GetFreezeLocation() is not null)
            {
                copy.FeatureManager.EditFreeze2((int)swMoveFreezeBarTo_e.swMoveFreezeBarToTop, "", true, true);
                if ((object?)copy.FeatureManager.GetFreezeLocation() is not null)
                    throw new SwException(ErrorCodes.FeatureFailed, "Could not move the freeze bar of the temporary part copy.",
                        "The sketch could not be saved as a library feature part while a frozen feature lock is present.");
                checks.Add("cleared the freeze bar on the temporary copy");
            }

            string actualSize = EnsureProfileConfiguration(ctx, copy, size);
            if (actualSize != size) ctx.Warn($"SOLIDWORKS kept the existing configuration name '{actualSize}' for size '{size}'.");

            var copySketch = EntityResolver.FeatureByName(copy, sketchFeat.Name)
                             ?? throw new SwException(ErrorCodes.EntityNotFound, $"The temporary copy has no sketch named '{sketchFeat.Name}'.");
            copy.ClearSelection2(true);
            bool selected = copy.Extension.SelectByID2(copySketch.Name, "SKETCH", 0, 0, 0, false, 0, null, 0) || copySketch.Select2(false, 0);
            if (!selected || copy.Sel().GetSelectedObjectCount2(-1) != 1)
                throw new SwException(ErrorCodes.FeatureFailed, $"Could not select sketch '{copySketch.Name}' in the temporary copy.",
                    "The sketch may be suppressed or hidden in the active configuration.");

            int saveErr = 0, saveWarn = 0;
            bool saved = copy.Extension.SaveAs3(tempProfile, (int)swSaveAsVersion_e.swSaveAsCurrentVersion,
                (int)swSaveAsOptions_e.swSaveAsOptions_Silent, null, null, ref saveErr, ref saveWarn);
            copy.ClearSelection2(true);
            if (!saved || saveErr != 0 || !File.Exists(tempProfile) || new FileInfo(tempProfile).Length == 0)
                throw new SwException(ErrorCodes.FeatureFailed, $"SOLIDWORKS could not save sketch '{copySketch.Name}' as a library feature part ({DocumentService.SaveErrors(saveErr)}).",
                    "The sketch must be a closed 2D profile; parts with frozen features are handled on the temporary copy.");
            if (saveWarn != 0) ctx.Warn($"Profile save warnings: {DocumentService.SaveWarnings(saveWarn)}.");

            CloseCopy(ctx, ref copy);
            RestoreActive(ctx, d, sourceTitle);

            var configs = ctx.App.ConfigNamesOf(tempProfile);
            if (configs.Length != 1 || !string.Equals(configs[0], actualSize, StringComparison.Ordinal))
                throw new SwException(ErrorCodes.VerifyFailed,
                    $"The saved profile has {configs.Length} configuration(s) ({WeldmentSpec.Few(configs)}), not just '{actualSize}'.",
                    "SOLIDWORKS may have refused to remove the source part's other configurations; try a part with only the profile sketch.");
            checks.Add($"saved sketch '{sketchFeat.Name}' as a library feature part with configuration '{actualSize}'");

            // The SOLIDWORKS save is complete and the copy is closed: put the file in place (a pre-existing file was backed up).
            try
            {
                File.Copy(tempProfile, targetPath, overwrite: true);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                throw new SwException(ErrorCodes.IoError, $"Could not write '{targetPath}': {e.Message}", "Check that the profile folder can be written.");
            }
            ctx.Paths.RecordWritten(targetPath);
            var finalConfigs = ctx.App.ConfigNamesOf(targetPath);
            if (!File.Exists(targetPath) || new FileInfo(targetPath).Length == 0 || finalConfigs.Length != 1 || finalConfigs[0] != actualSize)
                throw new SwException(ErrorCodes.VerifyFailed, $"'{targetPath}' does not read back as profile configuration '{actualSize}'.");
            checks.Add($"'{Path.GetFileName(targetPath)}' reads back with configuration '{actualSize}'");

            return new WeldmentProfileAddResult
            {
                Doc = sourceTitle,
                Profile = $"{stdName} / {typeName} / {actualSize}",
                Standard = stdName,
                Type = typeName,
                Size = actualSize,
                Path = targetPath,
                Root = root.Path,
                BackupPath = backupPath,
                Replaced = replaced,
                Configurations = finalConfigs,
                Checks = checks,
            };
        }
        finally
        {
            CloseCopy(ctx, ref copy);
            RestoreActive(ctx, d, sourceTitle);
            try { Directory.Delete(tempDir, recursive: true); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* SOLIDWORKS may keep its cwd there; the temp folder is harmless */ }
        }
    }

    private static void CloseCopy(SwContext ctx, ref IModelDoc2? copy)
    {
        if (copy is null) return;
        try
        {
            string title = DocumentRegistry.SafeTitle(copy);
            ctx.App.CloseDoc(title);
        }
        catch (COMException e) when (!ComArgs.IsDisconnect(e)) { ctx.Warn($"Could not close the temporary profile copy: {e.Message}"); }
        finally { copy = null; }
    }

    private static void RestoreActive(SwContext ctx, IModelDoc2 source, string sourceTitle)
    {
        try
        {
            var active = ctx.ActiveDocOrNull;
            if (active is not null && DocLocator.SameDoc(active, source)) return;
            int err = 0;
            ctx.App.ActivateDoc3(sourceTitle, false, (int)swRebuildOnActivation_e.swDontRebuildActiveDoc, ref err);
        }
        catch (COMException e) when (!ComArgs.IsDisconnect(e)) { ctx.Warn($"Could not re-activate '{sourceTitle}': {e.Message}"); }
    }

    /// <summary>Makes <paramref name="size"/> the only configuration of the temp copy (or keeps it when it already exists).</summary>
    private static string EnsureProfileConfiguration(SwContext ctx, IModelDoc2 d, string size)
    {
        var names = d.ConfigNames();
        string? existing = names.FirstOrDefault(n => string.Equals(n, size, StringComparison.OrdinalIgnoreCase));
        string actual;
        if (existing is null)
        {
            var made = (object?)d.AddConfiguration3(size, "", "", 0) as IConfiguration; // creates and activates it
            string got = made?.Name ?? "";
            names = d.ConfigNames();
            if (got.Length == 0 || !names.Contains(got, StringComparer.Ordinal))
                throw new SwException(ErrorCodes.FeatureFailed, $"SOLIDWORKS did not create profile configuration '{size}'.",
                    "Try a simpler size name (letters, digits, spaces, '-' and '_').");
            actual = got;
            if (!string.Equals(actual, size, StringComparison.Ordinal))
                throw new SwException(ErrorCodes.VerifyFailed, $"SOLIDWORKS named the profile configuration '{actual}', not '{size}'.", "Use that name or a simpler one.");
        }
        else actual = existing;

        d.ShowConfiguration2(actual);
        string active = d.ConfigurationManager?.ActiveConfiguration?.Name ?? "";
        if (!string.Equals(active, actual, StringComparison.OrdinalIgnoreCase))
            throw new SwException(ErrorCodes.VerifyFailed, $"Configuration '{actual}' could not be activated in the temporary profile copy ('{active}' is active).");

        foreach (var n in d.ConfigNames().Where(n => !string.Equals(n, actual, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            if (!d.DeleteConfiguration2(n))
                ctx.Warn($"The source part's configuration '{n}' could not be removed from the temporary profile copy.");
        }
        var left = d.ConfigNames();
        if (!left.Contains(actual, StringComparer.Ordinal))
            throw new SwException(ErrorCodes.FeatureFailed, $"The temporary profile copy lost configuration '{actual}'.");
        return actual;
    }

    private static (IFeature Feature, ISketch Sketch) ProfileSketch(SwContext ctx, IModelDoc2 d, string? name)
    {
        var entry = ctx.DocEntry;
        var sm = d.SketchManager;
        if (sm.ActiveSketch is ISketch open)
        {
            string openName = ((IFeature)open).Name;
            if (entry.ServerSketch != openName)
                throw new SwException(ErrorCodes.SketchState, $"Sketch '{openName}' is open, but this server didn't open it.", "Ask the user to exit the sketch first.");
            if (name is not null && !string.Equals(name, openName, StringComparison.OrdinalIgnoreCase))
                throw new SwException(ErrorCodes.SketchState, $"Sketch '{openName}' is open; finish it before using '{name}'.");
            if (open.Is3D())
                throw SwException.InvalidArgument("A weldment profile must be a 2D sketch; a 3D sketch can't be a profile.", "Finish the 3D sketch, then draw the cross-section on a plane.");
            sm.InsertSketch(true);
            if (sm.ActiveSketch is not null) throw new SwException(ErrorCodes.SketchState, $"Sketch '{openName}' did not close.");
            entry.ServerSketch = null;
            entry.LastSketch = openName;
            name = openName;
        }
        name ??= entry.LastSketch ?? throw SwException.InvalidArgument("No sketch to save as a profile.",
            "Draw the closed cross-section with sketch_start / sketch_add, finish it, or pass 'sketch'.");
        var feat = EntityResolver.FeatureByName(d, name)
                   ?? throw new SwException(ErrorCodes.EntityNotFound, $"No sketch named '{name}'.", "feature_list shows the sketches.");
        if (feat.Specific() is not ISketch sk || EntityResolver.FeatureKind(feat) != EntityKind.Sketch)
            throw SwException.InvalidArgument($"'{name}' is a {feat.GetTypeName2()}, not a sketch.");
        if (sk.Is3D())
            throw SwException.InvalidArgument($"'{name}' is a 3D sketch; a weldment profile must be a 2D sketch.", "Draw the profile cross-section on a plane or planar face.");
        var contours = ComArgs.Objects<ISketchContour>((object?)sk.GetSketchContours());
        if (!contours.Any(c => c.IsClosed()))
            throw SwException.InvalidArgument($"Sketch '{name}' has no closed contour.",
                "A weldment profile is a closed cross-section (circle, rectangle, tube outline, …).");
        return (feat, sk);
    }

    // ------------------------------------------------------------------ roots, scanning and resolution

    private static SwException NoProfileFolders() => new(ErrorCodes.IoError,
        "No weldment profile folder is set (Tools > Options > File Locations > Weldment Profiles).",
        $"Add one there, set SWMCP_WELDMENT_PROFILES, or check HKCU\\Software\\SolidWorks\\SOLIDWORKS <year>\\ExtReferences -> Weldment Profile Folders.");

    private static List<ProfileRootInfo> DiscoverProfileRoots(SwContext ctx)
    {
        var list = new List<ProfileRootInfo>();
        void Add(string? raw, string source, string? version = null)
        {
            if (string.IsNullOrWhiteSpace(raw)) return;
            string p;
            try { p = Path.GetFullPath(Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'))).TrimEnd('\\', '/'); }
            catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return; }
            if (p.Length == 0 || !Directory.Exists(p)) return;
            if (list.Any(x => string.Equals(x.Path, p, StringComparison.OrdinalIgnoreCase))) return;
            list.Add(new ProfileRootInfo(p, source, version));
        }

        string env = Environment.GetEnvironmentVariable(ProfilesEnvironmentVariable) ?? "";
        foreach (var p in env.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Add(p, "environment");

        string current = ctx.App.GetUserPreferenceStringValue((int)swUserPreferenceStringValue_e.swFileLocationsWeldmentProfiles) ?? "";
        string? currentVersion = CurrentReleaseYear(ctx.App);
        foreach (var p in current.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) Add(p, "file location", currentVersion);

        foreach (var (version, value) in RegistryProfileFolders())
            foreach (var p in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                Add(p, "registry", version);
        return list;
    }

    private static string? CurrentReleaseYear(ISldWorks app)
    {
        try
        {
            // Revision 33 = SOLIDWORKS 2025.
            if (int.TryParse((app.RevisionNumber() ?? "").Split('.')[0], out int major) && major > 0)
                return (1992 + major).ToString();
        }
        catch (COMException e) when (!ComArgs.IsDisconnect(e)) { /* optional */ }
        return null;
    }

    private static List<(string Version, string Value)> RegistryProfileFolders()
    {
        var result = new List<(string, string)>();
        try
        {
            using var hkcu = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
            using var sw = hkcu.OpenSubKey(@"Software\SolidWorks");
            if (sw is null) return result;
            var keys = sw.GetSubKeyNames()
                .Select(n => (Name: n, Match: SwVersionKey.Match(n)))
                .Where(x => x.Match.Success)
                .OrderByDescending(x => int.Parse(x.Match.Groups[1].Value))
                .ToList();
            foreach (var (name, match) in keys)
            {
                using var ext = sw.OpenSubKey(name + @"\ExtReferences");
                if (ext is null) continue;
                string? value = ext.GetValue("Weldment Profile Folders") as string;
                if (string.IsNullOrWhiteSpace(value))
                {
                    string? valueName = ext.GetValueNames()
                        .FirstOrDefault(v => v.Contains("Weldment Profile Folder", StringComparison.OrdinalIgnoreCase));
                    if (valueName is not null) value = ext.GetValue(valueName) as string;
                }
                if (!string.IsNullOrWhiteSpace(value)) result.Add((match.Groups[1].Value, value));
            }
        }
        catch (Exception e) when (e is System.Security.SecurityException or IOException or UnauthorizedAccessException or PlatformNotSupportedException)
        {
            // Registry is optional: the current SOLIDWORKS file location still works.
        }
        return result;
    }

    private static List<ProfileStandardEntry> ScanStandards(IReadOnlyList<ProfileRootInfo> roots)
    {
        var list = new List<ProfileStandardEntry>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in roots)
        {
            string[] dirs;
            try { dirs = Directory.GetDirectories(root.Path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
            foreach (var dir in dirs.OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
            {
                string stdName = Path.GetFileName(dir);
                if (!seen.Add(root.Path + "|" + stdName)) continue;
                var types = new List<ProfileTypeEntry>();
                try
                {
                    foreach (var file in Directory.GetFiles(dir, "*.sldlfp").OrderBy(f => Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
                        types.Add(new ProfileTypeEntry(Path.GetFileNameWithoutExtension(file), file, false));
                    foreach (var sub in Directory.GetDirectories(dir).OrderBy(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase))
                    {
                        if (Directory.GetFiles(sub, "*.sldlfp").Length > 0)
                            types.Add(new ProfileTypeEntry(Path.GetFileName(sub), sub, true));
                    }
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* skip unreadable standard */ }
                list.Add(new ProfileStandardEntry(stdName, root.Path, dir, types));
            }
        }
        return list;
    }

    private static List<string> SizesOf(SwContext ctx, ProfileTypeEntry t)
    {
        if (!t.Folder) return [.. ctx.App.ConfigNamesOf(t.Path)];
        try
        {
            return Directory.GetFiles(t.Path, "*.sldlfp")
                .Select(f => Path.GetFileNameWithoutExtension(f))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    /// <summary>The profile file and size: a configured &lt;standard&gt;\&lt;type&gt;.sldlfp or a folder &lt;standard&gt;\&lt;type&gt;\&lt;size&gt;.sldlfp.</summary>
    private static ResolvedProfile ResolveProfile(SwContext ctx, string standard, string type, string size)
    {
        var roots = DiscoverProfileRoots(ctx);
        if (roots.Count == 0) throw NoProfileFolders();
        var all = ScanStandards(roots);
        string? wantStd = WeldmentSpec.Norm(standard);
        var stds = all.Where(s => WeldmentSpec.Norm(s.Name) == wantStd).ToList();
        if (stds.Count == 0)
            throw new SwException(ErrorCodes.InvalidArgument, $"No weldment standard '{standard}'.",
                $"Standards: {WeldmentSpec.Few(all.Select(s => s.Name).Distinct(StringComparer.OrdinalIgnoreCase))}.");
        string? wantType = WeldmentSpec.Norm(type);
        var matches = stds.SelectMany(s => s.Types.Where(t => WeldmentSpec.Norm(t.Name) == wantType).Select(t => (Std: s, Type: t))).ToList();
        if (matches.Count == 0)
            throw new SwException(ErrorCodes.InvalidArgument, $"No profile '{type}' in the {stds[0].Name} standard.",
                $"Profiles: {WeldmentSpec.Few(stds.SelectMany(s => s.Types).Select(t => t.Name).Distinct(StringComparer.OrdinalIgnoreCase), 20)}.");

        var sizes = new List<string>();
        foreach (var (std, t) in matches)
        {
            if (!t.Folder)
            {
                var configs = ctx.App.ConfigNamesOf(t.Path);
                if (configs.Length == 0) continue;
                sizes.AddRange(configs);
                string? got = WeldmentSpec.MatchSize(configs, size);
                if (got is not null)
                    return new ResolvedProfile(t.Path, std.Name, t.Name, got, configs.Length == 1 ? "" : got);
            }
            else
            {
                string[] files;
                try { files = Directory.GetFiles(t.Path, "*.sldlfp"); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { continue; }
                var fileSizes = files.Select(Path.GetFileNameWithoutExtension).OfType<string>().ToList();
                sizes.AddRange(fileSizes);
                string? got = WeldmentSpec.MatchSize(fileSizes, size);
                if (got is null) continue;
                string file = files.First(f => string.Equals(Path.GetFileNameWithoutExtension(f), got, StringComparison.OrdinalIgnoreCase));
                var configs = ctx.App.ConfigNamesOf(file);
                string config = configs.Length <= 1 ? "" : (WeldmentSpec.MatchSize(configs, got) ?? "");
                return new ResolvedProfile(file, std.Name, t.Name, got, config);
            }
        }
        throw new SwException(ErrorCodes.InvalidArgument, $"'{type}' has no size '{size}'.",
            $"Sizes: {WeldmentSpec.Few(sizes.Distinct(StringComparer.OrdinalIgnoreCase), 20)}.");
    }
}
