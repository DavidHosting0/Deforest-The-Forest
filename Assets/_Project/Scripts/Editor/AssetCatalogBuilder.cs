using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace DeforestTheForest.EditorTools
{
    /// <summary>
    /// Scans Assets/_Project against the convention in ASSETS.md, writes ASSET_CATALOG.md and validates the rules.
    /// Menu: Tools/Deforest/Rebuild Asset Catalog and Tools/Deforest/Validate Asset Rules.
    /// Batch: Unity -batchmode -nographics -projectPath . -executeMethod DeforestTheForest.EditorTools.AssetCatalogBuilder.RunBatch
    ///   [-assetCatalogValidate] [-assetCatalogStrict] [-assetCatalogWriteBaseline]
    /// Exit code: 0 ok, 1 validation failed, 2 exception.
    /// </summary>
    public static class AssetCatalogBuilder
    {
        public const string Root = "Assets/_Project";
        public const string CatalogPath = Root + "/ASSET_CATALOG.md";
        private const string BaselineRelPath = "Docs/AssetMetaBaseline.txt";

        private const string ArgValidate = "-assetCatalogValidate";
        private const string ArgStrict = "-assetCatalogStrict";
        private const string ArgWriteBaseline = "-assetCatalogWriteBaseline";

        private enum Severity { Error, Warn, Legacy }

        private static readonly string[] TopFolders =
            { "Art", "Audio", "Data", "Materials", "Prefabs", "Resources", "Scenes", "Scripts", "Shaders", "UI" };

        private static readonly string[] RootFilesAllowed = { "ASSETS.md", "ASSET_CATALOG.md", "README.md" };

        // Folders that predate the convention. Issues below these prefixes are reported as Legacy (never fail
        // validation unless -assetCatalogStrict). Shrink this list when a folder is migrated.
        private static readonly string[] LegacyPrefixes =
        {
            Root + "/Art/Models/Kenney",
            Root + "/Art/Models/Quaternius",
            Root + "/Art/Models/Player",
            Root + "/Art/Models/Machines/Sawmill",
            Root + "/Art/Textures/Bark",
            Root + "/Art/Textures/Foliage",
            Root + "/Art/Textures/Ground",
            Root + "/Art/Textures/Lighting",
            Root + "/Art/Textures/Quaternius",
            Root + "/Art/Environment",
            Root + "/Art/Trees",
            Root + "/Art/FactoryMachines",
            Root + "/Art/Vehicles",
            Root + "/Art/UI"
        };

        private static readonly string[] ModelExts = { ".fbx", ".glb", ".gltf", ".obj", ".blend", ".dae", ".3ds", ".max", ".ma", ".mb" };
        private static readonly string[] TextureExts = { ".png", ".jpg", ".jpeg", ".tga", ".psd", ".exr", ".tif", ".tiff", ".bmp" };
        private static readonly string[] AudioExts = { ".wav", ".mp3", ".ogg", ".aif", ".aiff", ".flac" };
        private static readonly string[] ShaderExts = { ".shader", ".shadergraph", ".hlsl", ".cginc", ".compute", ".subgraph" };
        private static readonly string[] AnimExts = { ".controller", ".anim", ".overridecontroller", ".mask" };
        private static readonly string[] DocExts = { ".md", ".txt" };
        private static readonly string[] ReferrerExts = { ".prefab", ".unity", ".mat", ".asset", ".controller", ".overridecontroller", ".anim" };

        // Texture suffixes. The first three are the Unity-ready set, the rest are raw Tripo/DCC channels or extras.
        private static readonly string[] TextureSuffixes =
        {
            "basecolor", "normal", "metallicSmoothness",
            "emission", "occlusion", "opacity", "height", "mask",
            "metallic", "roughness", "rm", "orm"
        };

        private static readonly string[] ReservedAssetSubfolders = { "Textures", "Variants", "Source", "Materials", "Animations" };

        private static readonly Regex PascalName = new Regex(@"^[A-Z][A-Za-z0-9]*(_[A-Za-z0-9]+)*$", RegexOptions.Compiled);

        private sealed class Entry
        {
            public string Path;
            public bool IsDir;
            public string Ext;
            public string Name;
        }

        private sealed class Issue
        {
            public Severity Severity;
            public string Code;
            public string Path;
            public string Message;
        }

        [Serializable]
        private sealed class TripoIds
        {
            public string taskId;
            public string modelId;
            public string prompt;
        }

        [Serializable]
        private sealed class AssetInfo
        {
            public string assetName;
            public string source;
            public string author;
            public string created;
            public string license;
            public string notes;
            public TripoIds tripo;
            public string taskId;
            public string modelId;
        }

        private sealed class AssetEntry
        {
            public string Category;
            public string Name;
            public string Folder;
            public bool OwnFolder;
            public List<string> Models = new List<string>();
            public List<string> Variants = new List<string>();
            public List<string> Textures = new List<string>();
            public string MainModel;
            public int Tris = -1;
            public string InfoPath;
            public AssetInfo Info;
            public List<string> Prefabs = new List<string>();
            public List<Issue> Issues = new List<Issue>();
        }

        private sealed class ScanResult
        {
            public string ProjectRoot;
            public List<Entry> Entries = new List<Entry>();
            public List<AssetEntry> Assets = new List<AssetEntry>();
            public List<string> SharedTextures = new List<string>();
            public List<Issue> Issues = new List<Issue>();
            public Dictionary<string, HashSet<string>> Refs = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            public string CodeBlob = "";
            public HashSet<string> Tracked;
            public HashSet<string> Baseline = new HashSet<string>(StringComparer.Ordinal);
            public int ErrorCount => Issues.Count(i => i.Severity == Severity.Error);
            public int WarnCount => Issues.Count(i => i.Severity == Severity.Warn);
            public int LegacyCount => Issues.Count(i => i.Severity == Severity.Legacy);
        }

        [MenuItem("Tools/Deforest/Rebuild Asset Catalog")]
        public static void RebuildCatalogMenu()
        {
            ScanResult scan = Scan();
            WriteCatalog(scan);
            LogSummary(scan, false);
            EditorUtility.DisplayDialog("Asset Catalog",
                $"Wrote {CatalogPath}\n\nErrors: {scan.ErrorCount}\nWarnings: {scan.WarnCount}\nLegacy notes: {scan.LegacyCount}", "OK");
        }

        [MenuItem("Tools/Deforest/Validate Asset Rules")]
        public static void ValidateMenu()
        {
            ScanResult scan = Scan();
            LogSummary(scan, false);
            EditorUtility.DisplayDialog("Asset Rules",
                scan.ErrorCount == 0
                    ? $"No rule violations.\nWarnings: {scan.WarnCount}, legacy notes: {scan.LegacyCount} (see Console)."
                    : $"{scan.ErrorCount} rule violation(s). See Console and rebuild the catalog for details.", "OK");
        }

        public static void RunBatch()
        {
            int exitCode = 0;
            try
            {
                string[] args = Environment.GetCommandLineArgs();
                bool validate = args.Contains(ArgValidate);
                bool strict = args.Contains(ArgStrict);
                bool writeBaseline = args.Contains(ArgWriteBaseline);

                AssetDatabase.Refresh();
                ScanResult scan = Scan();

                if (writeBaseline)
                {
                    WriteBaseline(scan);
                    scan = Scan();
                }

                WriteCatalog(scan);
                LogSummary(scan, true);

                if (validate)
                {
                    int failing = scan.ErrorCount + (strict ? scan.LegacyCount : 0);
                    if (failing > 0)
                    {
                        Debug.LogError($"[AssetCatalog] VALIDATION FAILED: {scan.ErrorCount} error(s)" +
                                       (strict ? $", {scan.LegacyCount} legacy issue(s) (strict mode)" : "") + ".");
                        exitCode = 1;
                    }
                    else
                    {
                        Debug.Log($"[AssetCatalog] Validation passed ({scan.WarnCount} warning(s), {scan.LegacyCount} legacy note(s)).");
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogError("[AssetCatalog] Exception: " + ex);
                exitCode = 2;
            }

            EditorApplication.Exit(exitCode);
        }

        private static ScanResult Scan()
        {
            var scan = new ScanResult { ProjectRoot = Path.GetDirectoryName(Application.dataPath) };
            scan.Tracked = LoadTrackedFiles(scan.ProjectRoot);
            scan.Baseline = LoadBaseline(scan.ProjectRoot);

            Walk(scan, Root);
            FindAssetFolders(scan);
            CollectReferences(scan);
            CheckEntries(scan);
            FinishAssets(scan);
            return scan;
        }

        private static string AbsPath(ScanResult scan, string rel) => Path.Combine(scan.ProjectRoot, rel.Replace('/', Path.DirectorySeparatorChar));

        private static void Walk(ScanResult scan, string rel)
        {
            string abs = AbsPath(scan, rel);
            if (!Directory.Exists(abs))
                return;

            foreach (string dir in Directory.GetDirectories(abs).OrderBy(d => d, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(dir);
                if (IsHidden(name))
                    continue;
                string childRel = rel + "/" + name;
                scan.Entries.Add(new Entry { Path = childRel, IsDir = true, Name = name, Ext = "" });
                Walk(scan, childRel);
            }

            foreach (string file in Directory.GetFiles(abs).OrderBy(f => f, StringComparer.Ordinal))
            {
                string name = Path.GetFileName(file);
                if (IsHidden(name) || name.EndsWith(".meta", StringComparison.Ordinal))
                    continue;
                string childRel = rel + "/" + name;
                if (childRel == CatalogPath)
                    continue;
                scan.Entries.Add(new Entry
                {
                    Path = childRel,
                    IsDir = false,
                    Name = name,
                    Ext = Path.GetExtension(name).ToLowerInvariant()
                });
            }
        }

        private static bool IsHidden(string name) =>
            name.StartsWith(".", StringComparison.Ordinal) || name.EndsWith("~", StringComparison.Ordinal);

        private static string Rel(string path) => path.Length > Root.Length + 1 ? path.Substring(Root.Length + 1) : "";

        private static bool IsLegacyPath(string path)
        {
            foreach (string prefix in LegacyPrefixes)
            {
                if (path == prefix || path.StartsWith(prefix + "/", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        private static Severity Sev(string path, Severity normal) => IsLegacyPath(path) ? Severity.Legacy : normal;

        private static void AddIssue(ScanResult scan, AssetEntry asset, Severity severity, string code, string path, string message)
        {
            var issue = new Issue { Severity = severity, Code = code, Path = path, Message = message };
            scan.Issues.Add(issue);
            asset?.Issues.Add(issue);
        }

        private static string FileBaseName(string fileName)
        {
            if (fileName.EndsWith(".asset.json", StringComparison.Ordinal))
                return fileName.Substring(0, fileName.Length - ".asset.json".Length);
            return Path.GetFileNameWithoutExtension(fileName);
        }

        private static void FindAssetFolders(ScanResult scan)
        {
            string modelsRoot = Root + "/Art/Models";
            var ownFolders = new Dictionary<string, AssetEntry>(StringComparer.Ordinal);

            foreach (Entry dir in scan.Entries.Where(e => e.IsDir && e.Path.StartsWith(modelsRoot + "/", StringComparison.Ordinal)))
            {
                string[] segs = dir.Path.Substring(modelsRoot.Length + 1).Split('/');
                if (segs.Length < 2 || ReservedAssetSubfolders.Contains(segs[segs.Length - 1]))
                    continue;
                if (segs.Skip(2).Any(s => ReservedAssetSubfolders.Contains(s)))
                    continue;

                bool holdsModel = scan.Entries.Any(e => !e.IsDir && GetParent(e.Path) == dir.Path && ModelExts.Contains(e.Ext));
                bool holdsInfo = scan.Entries.Any(e => !e.IsDir && GetParent(e.Path) == dir.Path && e.Name.EndsWith(".asset.json", StringComparison.Ordinal));
                if (!holdsModel && !holdsInfo)
                    continue;

                ownFolders[dir.Path] = new AssetEntry
                {
                    Name = segs[segs.Length - 1],
                    Category = string.Join("/", segs.Take(segs.Length - 1)),
                    Folder = dir.Path,
                    OwnFolder = true
                };
            }

            string[] folderPaths = ownFolders.Keys.OrderByDescending(p => p.Length).ToArray();
            var standalone = new List<Entry>();

            foreach (Entry file in scan.Entries.Where(e => !e.IsDir))
            {
                string owner = folderPaths.FirstOrDefault(f => file.Path.StartsWith(f + "/", StringComparison.Ordinal));
                if (owner != null)
                {
                    AssetEntry asset = ownFolders[owner];
                    if (ModelExts.Contains(file.Ext))
                    {
                        bool isVariant = file.Path.StartsWith(owner + "/Variants/", StringComparison.Ordinal);
                        (isVariant ? asset.Variants : asset.Models).Add(file.Path);
                    }
                    else if (TextureExts.Contains(file.Ext) && !file.Name.EndsWith("_preview" + file.Ext, StringComparison.Ordinal))
                    {
                        asset.Textures.Add(file.Path);
                    }
                    else if (file.Name == asset.Name + ".asset.json")
                    {
                        asset.InfoPath = file.Path;
                    }
                }
                else if (ModelExts.Contains(file.Ext))
                {
                    standalone.Add(file);
                }
            }

            scan.Assets.AddRange(ownFolders.Values);

            foreach (Entry model in standalone)
            {
                string folder = GetParent(model.Path);
                string[] segs = folder.Substring(Root.Length + 1).Split('/');
                string category = segs.Length > 2 && segs[0] == "Art" && segs[1] == "Models"
                    ? string.Join("/", segs.Skip(2))
                    : string.Join("/", segs.Skip(segs[0] == "Art" ? 1 : 0));
                scan.Assets.Add(new AssetEntry
                {
                    Name = Path.GetFileNameWithoutExtension(model.Name),
                    Category = string.IsNullOrEmpty(category) ? "(root)" : category,
                    Folder = folder,
                    OwnFolder = false,
                    Models = { model.Path }
                });
            }

            foreach (Entry tex in scan.Entries.Where(e => !e.IsDir && TextureExts.Contains(e.Ext)
                                                          && e.Path.StartsWith(Root + "/Art/Textures/", StringComparison.Ordinal)))
                scan.SharedTextures.Add(tex.Path);

            scan.Assets.Sort((a, b) =>
            {
                int c = string.CompareOrdinal(a.Category, b.Category);
                return c != 0 ? c : string.CompareOrdinal(a.Name, b.Name);
            });
        }

        private static string GetParent(string path)
        {
            int i = path.LastIndexOf('/');
            return i < 0 ? "" : path.Substring(0, i);
        }

        private static void CollectReferences(ScanResult scan)
        {
            foreach (Entry e in scan.Entries.Where(e => !e.IsDir && ReferrerExts.Contains(e.Ext)))
            {
                string[] deps;
                try
                {
                    deps = AssetDatabase.GetDependencies(e.Path, false);
                }
                catch (Exception)
                {
                    continue;
                }

                foreach (string dep in deps)
                {
                    if (dep == e.Path)
                        continue;
                    if (!scan.Refs.TryGetValue(dep, out HashSet<string> set))
                        scan.Refs[dep] = set = new HashSet<string>(StringComparer.Ordinal);
                    set.Add(e.Path);
                }
            }

            var sb = new StringBuilder();
            foreach (Entry e in scan.Entries.Where(e => !e.IsDir && e.Ext == ".cs" && e.Name != "AssetCatalogBuilder.cs"))
            {
                try
                {
                    sb.AppendLine(File.ReadAllText(AbsPath(scan, e.Path)));
                }
                catch (IOException)
                {
                }
            }

            scan.CodeBlob = sb.ToString();
        }

        private static bool IsReferenced(ScanResult scan, string path)
        {
            if (scan.Refs.TryGetValue(path, out HashSet<string> set) && set.Count > 0)
                return true;
            string file = Path.GetFileName(path);
            string stem = Path.GetFileNameWithoutExtension(path);
            return scan.CodeBlob.Contains(file) || scan.CodeBlob.Contains(stem);
        }

        private static void CheckEntries(ScanResult scan)
        {
            foreach (Entry e in scan.Entries)
            {
                CheckMeta(scan, e);
                CheckPlacementAndName(scan, e);
            }

            foreach (AssetEntry asset in scan.Assets)
                CheckAsset(scan, asset);

            foreach (string tex in scan.SharedTextures)
            {
                if (!IsReferenced(scan, tex))
                    AddIssue(scan, null, Sev(tex, Severity.Warn), "UNREFERENCED", tex, "No material, prefab, scene or script references this texture.");
            }
        }

        private static void CheckMeta(ScanResult scan, Entry e)
        {
            string metaPath = e.Path + ".meta";
            Severity sev = scan.Baseline.Contains(e.Path) ? Severity.Legacy : Severity.Error;

            if (!File.Exists(AbsPath(scan, metaPath)))
            {
                AddIssue(scan, null, sev, "MISSING_META", e.Path, "No .meta file next to this " + (e.IsDir ? "folder." : "file."));
                return;
            }

            if (scan.Tracked != null && !scan.Tracked.Contains(metaPath))
                AddIssue(scan, null, sev, "META_NOT_COMMITTED", e.Path, ".meta exists but is not in git (git add it with the asset).");
        }

        private static void CheckPlacementAndName(ScanResult scan, Entry e)
        {
            string rel = Rel(e.Path);
            string[] segs = rel.Split('/');
            string top = segs[0];

            if (segs.Length == 1)
            {
                if (e.IsDir)
                {
                    if (!TopFolders.Contains(top))
                        AddIssue(scan, null, Sev(e.Path, Severity.Error), "OUTSIDE_CONVENTION", e.Path,
                            "Unknown top-level folder. Allowed: " + string.Join(", ", TopFolders) + ".");
                }
                else if (!RootFilesAllowed.Contains(e.Name))
                {
                    AddIssue(scan, null, Sev(e.Path, Severity.Error), "OUTSIDE_CONVENTION", e.Path, "Files do not belong directly in " + Root + ".");
                }

                return;
            }

            if (!TopFolders.Contains(top))
                return;

            if (e.IsDir)
            {
                CheckFolder(scan, e, segs);
                return;
            }

            bool isDoc = DocExts.Contains(e.Ext);
            string placement = isDoc ? null : CheckPlacement(rel, e.Ext, segs);
            if (placement != null)
            {
                bool unknown = placement.StartsWith("Unknown file type", StringComparison.Ordinal);
                AddIssue(scan, null, Sev(e.Path, unknown ? Severity.Warn : Severity.Error),
                    unknown ? "UNKNOWN_TYPE" : "OUTSIDE_CONVENTION", e.Path, placement);
            }

            CheckName(scan, e, segs, isDoc);
        }

        private static void CheckFolder(ScanResult scan, Entry e, string[] segs)
        {
            string top = segs[0];
            if (top == "Art" && segs.Length == 2 && segs[1] != "Models" && segs[1] != "Textures")
                AddIssue(scan, null, Sev(e.Path, Severity.Error), "OUTSIDE_CONVENTION", e.Path, "Under Art/ only Models/ and Textures/ are allowed.");

            bool nameChecked = top == "Art" || top == "Prefabs" || top == "Materials" || top == "Audio" || top == "UI";
            if (nameChecked && !PascalName.IsMatch(e.Name))
                AddIssue(scan, null, Sev(e.Path, Severity.Error), "BAD_NAME", e.Path, "Folder name must be PascalCase (letters/digits, optional _ segments, no spaces or hyphens).");
        }

        private static string CheckPlacement(string rel, string ext, string[] segs)
        {
            bool Under(string prefix, int minSegs = 0) => rel.StartsWith(prefix + "/", StringComparison.Ordinal) && segs.Length >= minSegs;

            if (ModelExts.Contains(ext))
                return Under("Art/Models", 5) ? null : "Models belong in Art/Models/<Category>/<AssetName>/ (own folder per asset).";
            if (TextureExts.Contains(ext))
                return Under("Art/Models", 5) || Under("Art/Textures", 4) || Under("UI") || Under("Resources")
                    ? null
                    : "Textures belong in Art/Models/<Category>/<AssetName>/Textures/, Art/Textures/<Group>/, UI/ or Resources/.";
            if (AudioExts.Contains(ext))
                return Under("Audio") ? null : "Audio files belong in Audio/.";
            if (ext == ".prefab")
                return Under("Prefabs", 3) || Under("Resources") ? null : "Prefabs belong in Prefabs/<Category>/ (or Resources/ when loaded at runtime).";
            if (ext == ".mat")
                return Under("Materials") || Under("Resources") || Under("Art/Models", 5) ? null : "Materials belong in Materials/.";
            if (ext == ".unity")
                return Under("Scenes") ? null : "Scenes belong in Scenes/.";
            if (ext == ".cs" || ext == ".asmdef" || ext == ".asmref")
                return Under("Scripts") ? null : "Scripts belong in Scripts/.";
            if (ShaderExts.Contains(ext))
                return Under("Shaders") ? null : "Shaders belong in Shaders/.";
            if (AnimExts.Contains(ext))
                return Under("Art/Models", 5) || Under("Data") ? null : "Animation assets belong with their model or in Data/.";
            if (ext == ".asset")
                return Under("Data") || Under("Resources") || Under("Scenes") || Under("UI") || Under("Audio") || Under("Art/Models", 5)
                    ? null
                    : "ScriptableObject/other .asset files belong in Data/ (or Resources/ when loaded at runtime).";
            if (ext == ".json")
                return Under("Art/Models", 5) || Under("Data") || Under("Resources") ? null : "JSON files belong next to their model or in Data/.";
            if (ext == ".ttf" || ext == ".otf" || ext == ".uxml" || ext == ".uss" || ext == ".tss")
                return Under("UI") ? null : "Fonts and UI Toolkit files belong in UI/.";
            if (ext == ".inputactions")
                return Under("Data") || Under("Scripts") ? null : "Input actions belong in Data/ or Scripts/.";
            return "Unknown file type '" + ext + "': add a rule or move it.";
        }

        private static void CheckName(ScanResult scan, Entry e, string[] segs, bool isDoc)
        {
            string top = segs[0];
            if (isDoc || top == "Scripts" || top == "Shaders" || top == "Scenes" || top == "Data" || top == "Resources")
                return;
            if (e.Ext == ".cs" || e.Ext == ".unity")
                return;

            string baseName = FileBaseName(e.Name);
            Severity sev = Sev(e.Path, Severity.Error);

            if (!PascalName.IsMatch(baseName))
            {
                AddIssue(scan, null, sev, "BAD_NAME", e.Path, "Name must be PascalCase (optional _ segments, no spaces or hyphens).");
                return;
            }

            if (e.Ext == ".mat" && !baseName.StartsWith("Mat_", StringComparison.Ordinal))
                AddIssue(scan, null, sev, "BAD_NAME", e.Path, "Material names start with Mat_.");

            bool inModelTextures = TextureExts.Contains(e.Ext) && segs.Length >= 5 && segs[0] == "Art" && segs[1] == "Models"
                                   && segs.Take(segs.Length - 1).Contains("Textures");
            if (inModelTextures)
            {
                int us = baseName.LastIndexOf('_');
                string suffix = us >= 0 ? baseName.Substring(us + 1) : "";
                if (!TextureSuffixes.Contains(suffix))
                    AddIssue(scan, null, sev, "BAD_NAME", e.Path,
                        "Texture needs a suffix: _basecolor, _normal, _metallicSmoothness (or _emission/_occlusion/_opacity/_height/_mask; raw: _metallic/_roughness/_rm/_orm).");
            }
        }

        private static void CheckAsset(ScanResult scan, AssetEntry asset)
        {
            if (!asset.OwnFolder)
            {
                string main = asset.Models.FirstOrDefault();
                if (main != null && !IsReferenced(scan, main))
                    AddIssue(scan, asset, Sev(main, Severity.Warn), "UNREFERENCED", main, "No prefab, scene, material or script references this model.");
                return;
            }

            string folderPath = asset.Folder;
            Severity soft = Sev(folderPath, Severity.Warn);

            asset.Models.Sort(StringComparer.Ordinal);
            asset.Variants.Sort(StringComparer.Ordinal);
            asset.Textures.Sort(StringComparer.Ordinal);

            asset.MainModel = asset.Models.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m) == asset.Name && m.EndsWith(".fbx", StringComparison.Ordinal))
                              ?? asset.Models.FirstOrDefault(m => Path.GetFileNameWithoutExtension(m) == asset.Name)
                              ?? asset.Models.Where(m => m.EndsWith(".fbx", StringComparison.Ordinal)).OrderBy(m => m.Length).FirstOrDefault()
                              ?? asset.Models.FirstOrDefault();

            if (!asset.Models.Any(m => Path.GetFileNameWithoutExtension(m) == asset.Name))
                AddIssue(scan, asset, soft, "MISSING_MAIN_MODEL", folderPath, $"Expected a main model named {asset.Name}.fbx (or .glb) in the asset folder.");

            foreach (string variant in asset.Variants)
            {
                if (!Path.GetFileName(variant).StartsWith(asset.Name + "_", StringComparison.Ordinal))
                    AddIssue(scan, asset, Sev(variant, Severity.Warn), "BAD_NAME", variant, $"Variants are named {asset.Name}_<Variant>.fbx.");
            }

            if (asset.InfoPath == null)
            {
                AddIssue(scan, asset, soft, "MISSING_ASSET_JSON", folderPath, $"Add {asset.Name}.asset.json (source, Tripo task/model ids).");
            }
            else
            {
                try
                {
                    asset.Info = JsonUtility.FromJson<AssetInfo>(File.ReadAllText(AbsPath(scan, asset.InfoPath)));
                }
                catch (Exception ex)
                {
                    AddIssue(scan, asset, Sev(asset.InfoPath, Severity.Error), "BAD_ASSET_JSON", asset.InfoPath, "Cannot parse JSON: " + ex.Message);
                }

                if (asset.Info != null)
                {
                    string source = (asset.Info.source ?? "").Trim();
                    if (source.Length == 0)
                        AddIssue(scan, asset, soft, "BAD_ASSET_JSON", asset.InfoPath, "Missing \"source\" (tripo, blender, kenney, handmade, ...).");
                    else if (source.Equals("tripo", StringComparison.OrdinalIgnoreCase)
                             && (string.IsNullOrWhiteSpace(TaskId(asset.Info)) || string.IsNullOrWhiteSpace(ModelId(asset.Info))))
                        AddIssue(scan, asset, Sev(asset.InfoPath, Severity.Error), "BAD_ASSET_JSON", asset.InfoPath, "source is tripo but tripo.taskId / tripo.modelId are missing.");

                    if (!string.IsNullOrEmpty(asset.Info.assetName) && asset.Info.assetName != asset.Name)
                        AddIssue(scan, asset, soft, "BAD_ASSET_JSON", asset.InfoPath, $"assetName \"{asset.Info.assetName}\" does not match folder name {asset.Name}.");
                }
            }

            foreach (string child in scan.Entries.Where(e => e.IsDir && GetParent(e.Path) == folderPath).Select(e => e.Name))
            {
                if (!ReservedAssetSubfolders.Contains(child))
                    AddIssue(scan, asset, soft, "OUTSIDE_CONVENTION", folderPath + "/" + child,
                        "Unexpected folder inside an asset. Use Textures/, Variants/, Source/, Materials/ or Animations/.");
            }

            if (asset.MainModel != null && !IsReferenced(scan, asset.MainModel))
                AddIssue(scan, asset, soft, "UNREFERENCED", asset.MainModel, "No prefab, scene, material or script references this model.");
        }

        private static string TaskId(AssetInfo info) => !string.IsNullOrEmpty(info.tripo?.taskId) ? info.tripo.taskId : info.taskId;
        private static string ModelId(AssetInfo info) => !string.IsNullOrEmpty(info.tripo?.modelId) ? info.tripo.modelId : info.modelId;

        private static void FinishAssets(ScanResult scan)
        {
            foreach (AssetEntry asset in scan.Assets)
            {
                string main = asset.MainModel ?? asset.Models.FirstOrDefault();
                asset.MainModel = main;
                if (main != null)
                    asset.Tris = CountTriangles(main);

                var prefabs = new SortedSet<string>(StringComparer.Ordinal);
                foreach (string model in asset.Models.Concat(asset.Variants))
                {
                    if (!scan.Refs.TryGetValue(model, out HashSet<string> refs))
                        continue;
                    foreach (string r in refs.Where(r => r.EndsWith(".prefab", StringComparison.Ordinal)))
                        prefabs.Add(Path.GetFileNameWithoutExtension(r));
                }

                asset.Prefabs = prefabs.ToList();
            }
        }

        private static int CountTriangles(string modelPath)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(modelPath);
            if (go == null)
                return -1;

            long total = 0;
            var meshes = new HashSet<Mesh>();
            foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh != null) meshes.Add(mf.sharedMesh);
            foreach (SkinnedMeshRenderer smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                if (smr.sharedMesh != null) meshes.Add(smr.sharedMesh);

            foreach (Mesh mesh in meshes)
            {
                for (int i = 0; i < mesh.subMeshCount; i++)
                {
                    long idx = mesh.GetIndexCount(i);
                    switch (mesh.GetTopology(i))
                    {
                        case MeshTopology.Triangles: total += idx / 3; break;
                        case MeshTopology.Quads: total += idx / 4 * 2; break;
                    }
                }
            }

            return (int)total;
        }

        private static HashSet<string> LoadTrackedFiles(string projectRoot)
        {
            try
            {
                var psi = new ProcessStartInfo("git", "-c core.quotepath=false ls-files -- " + Root)
                {
                    WorkingDirectory = projectRoot,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8
                };
                using (Process p = Process.Start(psi))
                {
                    string output = p.StandardOutput.ReadToEnd();
                    p.StandardError.ReadToEnd();
                    if (!p.WaitForExit(15000) || p.ExitCode != 0)
                        return null;
                    return new HashSet<string>(
                        output.Split(new[] { '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()),
                        StringComparer.Ordinal);
                }
            }
            catch (Exception)
            {
                return null;
            }
        }

        private static HashSet<string> LoadBaseline(string projectRoot)
        {
            var set = new HashSet<string>(StringComparer.Ordinal);
            string path = Path.Combine(projectRoot, BaselineRelPath.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(path))
                return set;
            foreach (string line in File.ReadAllLines(path))
            {
                string t = line.Trim();
                if (t.Length > 0 && !t.StartsWith("#", StringComparison.Ordinal))
                    set.Add(t);
            }

            return set;
        }

        private static void WriteBaseline(ScanResult scan)
        {
            if (scan.Tracked == null)
            {
                Debug.LogWarning("[AssetCatalog] git not available; baseline not written.");
                return;
            }

            var lines = new List<string>();
            foreach (Entry e in scan.Entries)
            {
                if (scan.Tracked.Contains(e.Path + ".meta"))
                    continue;
                bool tracked = e.IsDir
                    ? scan.Tracked.Any(t => t.StartsWith(e.Path + "/", StringComparison.Ordinal))
                    : scan.Tracked.Contains(e.Path);
                if (tracked)
                    lines.Add(e.Path);
            }

            lines.Sort(StringComparer.Ordinal);
            var sb = new StringBuilder();
            sb.Append("# Grandfathered assets whose .meta was never committed (GUIDs live only in local Unity projects).\n");
            sb.Append("# These are reported as Legacy instead of Error. Delete a line once its .meta is committed.\n");
            sb.Append("# Never add new assets here: commit their .meta instead.\n");
            foreach (string l in lines)
                sb.Append(l).Append('\n');

            string path = Path.Combine(scan.ProjectRoot, BaselineRelPath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(false));
            Debug.Log($"[AssetCatalog] Wrote baseline with {lines.Count} entries to {BaselineRelPath}");
        }

        private static string Cell(string s) => (s ?? "").Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");

        private static void WriteCatalog(ScanResult scan)
        {
            var sb = new StringBuilder();
            sb.Append("# Asset Catalog\n\n");
            sb.Append("Generated by `Tools/Deforest/Rebuild Asset Catalog` (`AssetCatalogBuilder.cs`). Do not edit by hand; rules are in [ASSETS.md](ASSETS.md).\n\n");

            sb.Append("## Summary\n\n");
            sb.Append("| Item | Count |\n|---|---|\n");
            sb.Append($"| Model assets | {scan.Assets.Count} |\n");
            sb.Append($"| Model assets in their own `Art/Models/<Category>/<Asset>/` folder | {scan.Assets.Count(a => a.OwnFolder)} |\n");
            sb.Append($"| Shared textures (`Art/Textures`) | {scan.SharedTextures.Count} |\n");
            sb.Append($"| Rule errors | {scan.ErrorCount} |\n");
            sb.Append($"| Warnings | {scan.WarnCount} |\n");
            sb.Append($"| Legacy notes (warn-only) | {scan.LegacyCount} |\n\n");
            if (scan.Tracked == null)
                sb.Append("_git was not available: .meta commit checks were skipped._\n\n");

            sb.Append("## Models\n\n");
            sb.Append("| Category | Asset | Path | Tris | Textures | Prefabs | Tripo task / model | Notes |\n|---|---|---|---|---|---|---|---|\n");
            foreach (AssetEntry a in scan.Assets)
            {
                string tris = a.Tris >= 0 ? a.Tris.ToString() : "n/a";
                string textures = a.OwnFolder
                    ? (a.Textures.Count == 0 ? "-" : string.Join(", ", a.Textures.Select(Path.GetFileName)))
                    : "(embedded / none)";
                string prefabs = a.Prefabs.Count == 0 ? "-" : string.Join(", ", a.Prefabs);
                string tripo = a.Info != null && (!string.IsNullOrEmpty(TaskId(a.Info)) || !string.IsNullOrEmpty(ModelId(a.Info)))
                    ? $"{TaskId(a.Info)} / {ModelId(a.Info)}"
                    : "-";
                string path = a.OwnFolder ? a.Folder.Substring(Root.Length + 1) + "/" : (a.MainModel ?? a.Folder).Substring(Root.Length + 1);
                var notes = a.Issues.Select(i => (i.Severity == Severity.Legacy ? "legacy " : "") + i.Code).Distinct().ToList();
                if (!a.OwnFolder && !notes.Contains("legacy OUTSIDE_CONVENTION") && !notes.Contains("OUTSIDE_CONVENTION"))
                    notes.Insert(0, IsLegacyPath(a.Folder) ? "legacy location" : "no asset folder");
                sb.Append($"| {Cell(a.Category)} | {Cell(a.Name)} | `{Cell(path)}` | {tris} | {Cell(textures)} | {Cell(prefabs)} | {Cell(tripo)} | {Cell(string.Join(", ", notes))} |\n");
            }

            AppendDetails(scan, sb);
            AppendSharedTextures(scan, sb);
            AppendOtherFolders(scan, sb);
            AppendIssues(scan, sb);

            string text = sb.ToString();
            string abs = AbsPath(scan, CatalogPath);
            string existing = File.Exists(abs) ? File.ReadAllText(abs) : null;
            if (existing != text)
                File.WriteAllText(abs, text, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(CatalogPath, ImportAssetOptions.ForceSynchronousImport);
        }

        private static void AppendDetails(ScanResult scan, StringBuilder sb)
        {
            var detailed = scan.Assets.Where(a => a.OwnFolder && (a.Models.Count > 1 || a.Variants.Count > 0 || a.Info != null)).ToList();
            if (detailed.Count == 0)
                return;

            sb.Append("\n## Model details\n\n");
            foreach (AssetEntry a in detailed)
            {
                sb.Append($"### {a.Category}/{a.Name}\n\n");
                if (a.Info != null)
                {
                    sb.Append($"- Source: {Cell(a.Info.source)}");
                    if (!string.IsNullOrEmpty(a.Info.author)) sb.Append($", author {Cell(a.Info.author)}");
                    if (!string.IsNullOrEmpty(a.Info.created)) sb.Append($", created {Cell(a.Info.created)}");
                    if (!string.IsNullOrEmpty(a.Info.license)) sb.Append($", license {Cell(a.Info.license)}");
                    sb.Append('\n');
                    if (!string.IsNullOrEmpty(a.Info.tripo?.prompt)) sb.Append($"- Prompt: {Cell(a.Info.tripo.prompt)}\n");
                    if (!string.IsNullOrEmpty(a.Info.notes)) sb.Append($"- Notes: {Cell(a.Info.notes)}\n");
                }

                foreach (string m in a.Models)
                    sb.Append($"- Model `{m.Substring(a.Folder.Length + 1)}`: {TriText(CountTriangles(m))}\n");
                foreach (string v in a.Variants)
                    sb.Append($"- Variant `{v.Substring(a.Folder.Length + 1)}`: {TriText(CountTriangles(v))}\n");
                sb.Append('\n');
            }
        }

        private static string TriText(int tris) => tris >= 0 ? tris + " tris" : "tris n/a";

        private static void AppendSharedTextures(ScanResult scan, StringBuilder sb)
        {
            sb.Append("\n## Shared textures (Art/Textures)\n\n");
            if (scan.SharedTextures.Count == 0)
            {
                sb.Append("_None._\n");
                return;
            }

            foreach (IGrouping<string, string> g in scan.SharedTextures.GroupBy(GetParent).OrderBy(g => g.Key, StringComparer.Ordinal))
                sb.Append($"- `{g.Key.Substring(Root.Length + 1)}/` ({g.Count()}): {string.Join(", ", g.Select(Path.GetFileName))}\n");
        }

        private static void AppendOtherFolders(ScanResult scan, StringBuilder sb)
        {
            sb.Append("\n## Other asset folders\n\n");
            sb.Append("Models and shared textures are listed above. Scripts are summarised by folder.\n\n");

            var files = scan.Entries.Where(e => !e.IsDir && !DocExts.Contains(e.Ext)
                                                && !e.Path.StartsWith(Root + "/Art/", StringComparison.Ordinal)).ToList();
            if (files.Count == 0)
            {
                sb.Append("_None._\n");
                return;
            }

            foreach (IGrouping<string, Entry> g in files.GroupBy(e => GetParent(e.Path)).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                string folder = g.Key.Substring(Root.Length + 1);
                if (folder.StartsWith("Scripts", StringComparison.Ordinal))
                    sb.Append($"- `{folder}/`: {g.Count()} file(s)\n");
                else
                    sb.Append($"- `{folder}/` ({g.Count()}): {string.Join(", ", g.Select(e => e.Name))}\n");
            }
        }

        private static void AppendIssues(ScanResult scan, StringBuilder sb)
        {
            sb.Append("\n## Warnings\n\n");

            void Table(string title, Severity sev)
            {
                List<Issue> list = scan.Issues.Where(i => i.Severity == sev).OrderBy(i => i.Path, StringComparer.Ordinal).ThenBy(i => i.Code, StringComparer.Ordinal).ToList();
                sb.Append($"### {title} ({list.Count})\n\n");
                if (list.Count == 0)
                {
                    sb.Append("_None._\n\n");
                    return;
                }

                sb.Append("| Code | Path | Message |\n|---|---|---|\n");
                foreach (Issue i in list)
                    sb.Append($"| {i.Code} | `{Cell(i.Path.Substring(Root.Length + 1))}` | {Cell(i.Message)} |\n");
                sb.Append('\n');
            }

            Table("Errors (fail validation)", Severity.Error);
            Table("Warnings", Severity.Warn);

            List<Issue> legacy = scan.Issues.Where(i => i.Severity == Severity.Legacy).ToList();
            sb.Append($"### Legacy (warn-only, {legacy.Count})\n\n");
            if (legacy.Count == 0)
            {
                sb.Append("_None._\n");
                return;
            }

            sb.Append("Grouped by code and folder. These predate the convention (see ASSETS.md, \"Legacy locations\").\n\n");
            sb.Append("| Code | Folder | Count | Example |\n|---|---|---|---|\n");
            foreach (var g in legacy.GroupBy(i => (i.Code, Folder: GetParent(i.Path)))
                         .OrderBy(g => g.Key.Code, StringComparer.Ordinal).ThenBy(g => g.Key.Folder, StringComparer.Ordinal))
            {
                Issue first = g.OrderBy(i => i.Path, StringComparer.Ordinal).First();
                string folder = g.Key.Folder.Length > Root.Length ? g.Key.Folder.Substring(Root.Length + 1) : "(root)";
                sb.Append($"| {g.Key.Code} | `{Cell(folder)}` | {g.Count()} | {Cell(first.Message)} |\n");
            }
        }

        private static void LogSummary(ScanResult scan, bool batch)
        {
            Debug.Log($"[AssetCatalog] {scan.Assets.Count} model asset(s), {scan.SharedTextures.Count} shared texture(s); " +
                      $"{scan.ErrorCount} error(s), {scan.WarnCount} warning(s), {scan.LegacyCount} legacy note(s). Catalog: {CatalogPath}");

            foreach (Issue i in scan.Issues.Where(i => i.Severity == Severity.Error))
                Debug.LogError($"[AssetCatalog] {i.Code}: {i.Path} - {i.Message}");
            foreach (Issue i in scan.Issues.Where(i => i.Severity == Severity.Warn))
                Debug.LogWarning($"[AssetCatalog] {i.Code}: {i.Path} - {i.Message}");
        }
    }
}
