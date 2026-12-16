// The track verifier: walks every polygon of a placed track mesh and checks the material and picture
// it ends up with against the original game's own rules (docs/formats/trc-geometry.md, docs/track-verifier.md).
//
// The ground truth is OriginalTrackRules (Slipstream.Content), an independent reading of the raw
// .TRC/.MAT files following the original's code:
//
//   FUN_0003948C / FUN_0003872C  the panel walkers: the flag gate, the material word, the wide bit,
//                                the texture path (FUN_0001A342 -> FUN_00019E0D) vs the fill mode
//   FUN_00038B9F / FUN_00038C03  the panel material word IS a .TRC name-table key, remapped to .MAT
//   FUN_0001E2F3                 the .MAT texture field -> four LOD slots in the archive
//   FUN_000350C7 / [0x33CCA]     the detail word 0..3 ("Very Low".."High"); the verifier expects the
//                                highest-detail slot (3), the choice the port makes elsewhere too
//
// The verifier compares that expectation with the actual runtime build (TrackMeshBuilder +
// TrackMaterialBuilder through TrackMeshHydrator): which panels exist, which material slot and
// texture id each panel's triangles landed in, how many vertices the panel emitted, and, when the
// Editor supplies the built Material objects, the shader/_MainTex/palette values the renderer sees.
//
// No silent passes: every panel that is not proven OK is listed in a finding (or, if a rule cannot be
// proven from the decoded code, as an Uncertain finding) with its exact data identity.  False
// positives cost a look; a false negative would hide a wrong texture.
using System;
using System.Collections.Generic;
using System.Text;
using Slipstream.Content;
using UnityEngine;

namespace Slipstream.Game
{
    public enum TrackVerifySeverity
    {
        Issue,      // the port's output differs from the original's rule
        Uncertain,  // not proven either way; needs a look at the code or the data
    }

    public enum TrackVerifyCategory
    {
        WrongMaterial,
        WrongTexture,
        MissingTexture,
        UnexpectedTexture,
        MissingSourceTexture,
        WrongMaterialRamp,
        BadBuiltMaterial,
        SpriteUnreadable,
        FillModeNotImplemented,
        FillModeNotApplied,
        FillModeCornerMismatch,
        ProceduralNoiseFill,
        WrongBrightness,
        MissingAuxiliaryMaterial,
        PanelNotDrawn,
        PanelDrawnButGateSkips,
        ExtraPanel,
        ParserMismatch,
        MaterialFieldMismatch,
        OriginalRulesProblem,
        MissingMaterialObjects,
        Unverified,
    }

    /// <summary>A panel's data identity plus what the original and the port each make of it.</summary>
    public sealed class TrackVerifyPanelRow
    {
        public OriginalPanelBinding Expected;
        public int BoxOffset;
        public int SlotOffset;
        public int SlotIndex;
        public int PanelIndex;
        public int PanelOffset;
        public bool SceneryList;
        public bool PortDrawn;
        public int PortPanelId = -1;
        public int PortMaterialIndex = -1;
        public string PortMaterialName = "";
        public bool PortIsTextured;
        public string PortTextures = "";
        public int PortGroupCount;
        public int PortVertexCount;
        public int ExpectedVertexCount = -1;
        public string Status = "OK";
        public readonly List<TrackVerifyFinding> Findings = new List<TrackVerifyFinding>();

        public string Identity =>
            "slot 0x" + SlotOffset.ToString("x") + " box 0x" + BoxOffset.ToString("x") + " panel " + PanelIndex +
            " (" + (SceneryList ? "B" : "A") + ", .TRC 0x" + PanelOffset.ToString("x") + ")";

        public string ExpectedText
        {
            get
            {
                string material = Expected.MaterialIndex + " \"" + (Expected.MaterialIndex >= 0 ? ExpectedMaterialName : "?") + "\"";
                switch (Expected.Path)
                {
                    case OriginalPanelPath.Skipped: return "skipped (gate flags 0x" + Expected.Flags.ToString("x2") + ")";
                    case OriginalPanelPath.Texture:
                        return material + " texture " + Expected.TextureId + " (wide, detail 3)";
                    case OriginalPanelPath.FlatFill:
                        return material + " flat fill (mode 0" +
                               (Expected.NoiseMask > 0 ? ", procedural noise +0.." + Expected.NoiseMask : "") + ")";
                    default:
                        return material + " fill mode 0x" + Expected.Mode.ToString("x2") + (Expected.Wide && Expected.TextureId == null
                            ? " (wide, texture unresolvable -> fill fallback)" : "");
                }
            }
        }

        public string ExpectedMaterialName = "";

        public string FindingIds()
        {
            if (Findings.Count == 0) return "";
            var ids = new List<string>();
            foreach (var f in Findings) ids.Add(f.Id);
            return string.Join(",", ids);
        }
    }

    public sealed class TrackVerifyFinding
    {
        public string Id = "";
        public TrackVerifyCategory Category;
        public TrackVerifySeverity Severity;
        public string Title = "";
        public string Detail = "";
        public readonly List<TrackVerifyPanelRow> Panels = new List<TrackVerifyPanelRow>();
    }

    public sealed class TrackVerifyMaterialRow
    {
        public int Index;
        public string Name = "";
        public string TextureName = "";
        public string[] Slots;
        public IReadOnlyList<string> Members;
        public IReadOnlyList<string> Suggestions;
        public int Panels;
        public int Drawn;
        public int WideTextured;
        public int FlatPanels;
        public int Skipped;
        public string PortTextures = "";
        public string Notes = "";
        public string Status = "";
    }

    public sealed class TrackVerifyReport
    {
        public string Track = "";
        public int TrackId;
        public string SourceLabel = "";
        public string Generated = "";
        public int PanelsTotal;
        public int PanelsSkippedByGate;
        public int PanelsDrawnByOriginal;
        public int PanelsDrawnByPort;
        public int PanelsOk;
        public int PanelsIssue;
        public int PanelsUncertain;
        public int MaterialsReferenced;
        public int MaterialsWithTexture;
        public bool MaterialObjectsChecked;
        public readonly List<TrackVerifyPanelRow> Panels = new List<TrackVerifyPanelRow>();
        public readonly List<TrackVerifyMaterialRow> Materials = new List<TrackVerifyMaterialRow>();
        public readonly List<TrackVerifyFinding> Findings = new List<TrackVerifyFinding>();

        public int IssueFindings
        {
            get { int n = 0; foreach (var f in Findings) if (f.Severity == TrackVerifySeverity.Issue) n++; return n; }
        }

        public int UncertainFindings
        {
            get { int n = 0; foreach (var f in Findings) if (f.Severity == TrackVerifySeverity.Uncertain) n++; return n; }
        }

        /// <summary>Renders the Markdown report the Editor window writes next to the panel table.</summary>
        public string ToMarkdown()
        {
            var sb = new StringBuilder();
            sb.Append("# Track verification: ").Append(Track).Append(" (track id ").Append(TrackId).AppendLine(")");
            sb.AppendLine();
            sb.Append("- Generated: ").AppendLine(Generated);
            sb.Append("- Source: ").AppendLine(SourceLabel);
            sb.AppendLine("- Rules: `FUN_0003948C`/`FUN_0003872C` (panel gate, material word, wide/texture path, `+0x09` fill mode), `FUN_00038B31`/`FUN_00038B9F` (`.TRC` name-table remap), `FUN_0001E2F3` (`+0x22` texture field -> 4 LOD slots), `FUN_000350C7`/`[0x33CCA]` (detail 0..3).");
            sb.AppendLine("- Expected texture: detail level 3 (\"High\") slot of the original's LOD loader - the port draws the highest detail elsewhere too (`ShipAssemblyBuilder.HighestDetail`).");
            sb.AppendLine("- Scope: every panel record of every placed slot's box, both lists (`box+0x04` then `box+0x06`), compared with the mesh/material objects the runtime `TrackMeshHydrator` builds.  Scenery `.SHP` objects are not part of this pass.");
            sb.AppendLine();
            sb.AppendLine("## Summary");
            sb.AppendLine();
            sb.AppendLine("| | count |");
            sb.AppendLine("|---|---:|");
            sb.AppendLine("| panels in placed boxes | " + PanelsTotal + " |");
            sb.AppendLine("| skipped by the original's flag gate | " + PanelsSkippedByGate + " |");
            sb.AppendLine("| drawn by the original | " + PanelsDrawnByOriginal + " |");
            sb.AppendLine("| drawn by the port | " + PanelsDrawnByPort + " |");
            sb.AppendLine("| panels proven OK | " + PanelsOk + " |");
            sb.AppendLine("| panels with an Issue | " + PanelsIssue + " |");
            sb.AppendLine("| panels needing a look (Uncertain) | " + PanelsUncertain + " |");
            sb.AppendLine("| material records referenced | " + MaterialsReferenced + " |");
            sb.AppendLine("| material records naming a texture | " + MaterialsWithTexture + " |");
            sb.AppendLine("| findings (Issue / Uncertain) | " + IssueFindings + " / " + UncertainFindings + " |");
            sb.AppendLine();
            if (!MaterialObjectsChecked)
                sb.AppendLine("**Note:** built `Material` objects were not supplied; the shader / `_MainTex` / palette checks were not run.");
            sb.AppendLine();
            sb.AppendLine("## Findings");
            sb.AppendLine();
            if (Findings.Count == 0)
            {
                sb.AppendLine("None. Every drawn panel's material, texture and fill path matches the original's decoded rules.");
                sb.AppendLine();
            }
            for (int i = 0; i < Findings.Count; i++)
            {
                var f = Findings[i];
                sb.Append("### ").Append(f.Id).Append("  [").Append(f.Severity).Append(" / ").Append(f.Category).Append("] ")
                  .AppendLine(f.Title);
                sb.AppendLine();
                if (!string.IsNullOrEmpty(f.Detail))
                {
                    sb.AppendLine(f.Detail);
                    sb.AppendLine();
                }
                if (f.Panels.Count != 0)
                {
                    sb.AppendLine("| panel | expected | port | flags | +0x09 | wide |");
                    sb.AppendLine("|---|---|---|---:|---:|---:|");
                    foreach (var p in f.Panels)
                        sb.Append("| ").Append(p.Identity).Append(" | ").Append(Escape(p.ExpectedText)).Append(" | ")
                          .Append(Escape(PortText(p))).Append(" | 0x").Append(p.Expected.Flags.ToString("x2"))
                          .Append(" | 0x").Append(p.Expected.Mode.ToString("x2")).Append(" | ")
                          .Append(p.Expected.Wide ? "yes" : "no").AppendLine(" |");
                    sb.AppendLine();
                }
            }
            sb.AppendLine("## Materials");
            sb.AppendLine();
            sb.AppendLine("| mat | name | texture field | LOD slots 0/1/2/3 | members | port texture(s) | panels (drawn/wide-tex/flat/skipped) | notes |");
            sb.AppendLine("|---:|---|---|---|---|---|---|---|");
            foreach (var m in Materials)
            {
                sb.Append("| ").Append(m.Index).Append(" | ").Append(Escape(m.Name)).Append(" | ").Append(Escape(m.TextureName))
                  .Append(" | ").Append(Escape(SlotText(m.Slots))).Append(" | ").Append(Escape(Join(m.Members)))
                  .Append(" | ").Append(Escape(m.PortTextures)).Append(" | ").Append(m.Drawn).Append(" / ")
                  .Append(m.WideTextured).Append(" / ").Append(m.FlatPanels).Append(" / ").Append(m.Skipped)
                  .Append(" | ").Append(Escape(m.Notes)).AppendLine(" |");
            }
            sb.AppendLine();
            sb.AppendLine("## Per-panel table");
            sb.AppendLine();
            sb.AppendLine("The complete table of every panel is written beside this report as `<track>.panels.tsv` (`" +
                          Track.ToLowerInvariant() + ".panels.tsv`): slot, box, panel index, list, .TRC offset, material key and record, flags, `+0x09`, wide, expected path/texture, port group/material/texture, vertex count, status and finding ids.");
            return sb.ToString();
        }

        /// <summary>The complete panel table, one row per panel in the placed boxes (also skipped ones).</summary>
        public string ToPanelTsv()
        {
            var sb = new StringBuilder();
            sb.AppendLine("slot_hex\tbox_hex\tslot_index\tpanel_index\tlist\tpanel_offset_hex\tkind_hex\tflags_hex\tmode_hex\twide\t" +
                          "raw_material_word_hex\tmaterial_key_hex\tmaterial_index\texpected_material\tmaterial_key_resolved\t" +
                          "expected_path\texpected_texture\tport_drawn\tport_material_index\tport_material\tport_textured\t" +
                          "port_groups\tport_textures\tport_vertices\tvertex_count_expected\tstatus\tfinding_ids\tnote");
            foreach (var p in Panels)
            {
                var e = p.Expected;
                sb.Append("0x").Append(e.SlotOffset.ToString("x")).Append('\t')
                  .Append("0x").Append(e.BoxOffset.ToString("x")).Append('\t')
                  .Append(e.SlotIndex).Append('\t')
                  .Append(e.PanelIndex).Append('\t')
                  .Append(e.IsSceneryList ? "B" : "A").Append('\t')
                  .Append("0x").Append(e.PanelOffset.ToString("x")).Append('\t')
                  .Append("0x").Append(e.Kind.ToString("x")).Append('\t')
                  .Append("0x").Append(e.Flags.ToString("x2")).Append('\t')
                  .Append("0x").Append(e.Mode.ToString("x2")).Append('\t')
                  .Append(e.Wide ? "1" : "0").Append('\t')
                  .Append("0x").Append(e.RawMaterialWord.ToString("x4")).Append('\t')
                  .Append("0x").Append(e.MaterialKey.ToString("x")).Append('\t')
                  .Append(e.MaterialIndex).Append('\t')
                  .Append(Clean(p.ExpectedMaterialName)).Append('\t')
                  .Append(e.MaterialKeyResolved ? "1" : "0").Append('\t')
                  .Append(e.Path).Append('\t')
                  .Append(Clean(e.TextureId ?? "")).Append('\t')
                  .Append(p.PortDrawn ? "1" : "0").Append('\t')
                  .Append(p.PortMaterialIndex).Append('\t')
                  .Append(Clean(p.PortMaterialName)).Append('\t')
                  .Append(p.PortIsTextured ? "1" : "0").Append('\t')
                  .Append(p.PortGroupCount).Append('\t')
                  .Append(Clean(p.PortTextures)).Append('\t')
                  .Append(p.PortVertexCount).Append('\t')
                  .Append(p.ExpectedVertexCount).Append('\t')
                  .Append(Clean(p.Status)).Append('\t')
                  .Append(Clean(p.FindingIds())).Append('\t')
                  .Append(Clean(e.Note ?? "")).AppendLine();
            }
            return sb.ToString();
        }

        public int ExpectedVertexCountFor(TrackVerifyPanelRow row) => row.ExpectedVertexCount;

        static string PortText(TrackVerifyPanelRow p)
        {
            if (!p.PortDrawn) return "(not drawn)";
            var sb = new StringBuilder();
            sb.Append(p.PortMaterialIndex).Append(" \"").Append(p.PortMaterialName).Append('"');
            if (!string.IsNullOrEmpty(p.PortTextures)) sb.Append(" texture ").Append(p.PortTextures);
            else sb.Append(" flat");
            sb.Append(" (").Append(p.PortVertexCount).Append(" vertices, ").Append(p.PortGroupCount).Append(" group(s))");
            return sb.ToString();
        }

        static string SlotText(string[] slots)
        {
            if (slots == null) return "";
            string s = "";
            for (int i = 0; i < slots.Length; i++)
            {
                if (i != 0) s += " | ";
                s += slots[i] ?? "(none)";
            }
            return s;
        }

        static string Join(IReadOnlyList<string> values)
        {
            if (values == null) return "";
            return string.Join(", ", values);
        }

        static string Escape(string value) =>
            string.IsNullOrEmpty(value) ? "" : value.Replace("|", "\\|").Replace("\n", " ");

        static string Clean(string value) =>
            string.IsNullOrEmpty(value) ? "" : value.Replace('\t', ' ').Replace('\r', ' ').Replace('\n', ' ');
    }

    /// <summary>The verifier itself: original expectation (Slipstream.Content) against the built mesh.</summary>
    public static class TrackMeshVerifier
    {
        static readonly Dictionary<byte, string> UnreadModeRoutines = new Dictionary<byte, string>
        {
            { 0x8E, "FUN_00040396" },
        };

        /// <summary>
        /// Verifies one track.  <paramref name="built"/> is the runtime build (TrackMeshBuilder through the
        /// hydrator), <paramref name="groups"/> its submesh list and <paramref name="builtMaterials"/> the
        /// renderer's materials in the same order (null skips the shader/_MainTex checks).
        /// </summary>
        public static TrackVerifyReport Verify(
            string trackId, int trackNumber,
            byte[] trd, byte[] trc, byte[] mat,
            TrackSlotGraph graph, TrackScenery scenery, TrackGeometry geometry, MaterialFile materials,
            TrackMeshResult built, IReadOnlyList<TrackMeshGroup> groups, Material[] builtMaterials,
            ContentRegistry registry, Func<string, byte[]> readEntry, string sourceLabel = "")
        {
            if (registry == null) throw new ArgumentNullException(nameof(registry));
            var report = new TrackVerifyReport
            {
                Track = trackId,
                TrackId = trackNumber,
                SourceLabel = sourceLabel ?? "",
                Generated = DateTime.UtcNow.ToString("yyyy-MM-dd HH:mm:ss") + " UTC",
                MaterialObjectsChecked = builtMaterials != null,
            };

            var expectation = OriginalTrackRules.Evaluate(trd, trc, mat, registry, trackId);
            var materialInfos = expectation.Materials;
            var findingsByKey = new Dictionary<string, TrackVerifyFinding>();
            var materialFindings = new Dictionary<int, List<TrackVerifyFinding>>();
            var rowsByMaterial = new Dictionary<int, List<TrackVerifyPanelRow>>();
            var spriteCache = new Dictionary<string, SpriteFile>(StringComparer.OrdinalIgnoreCase);
            var spriteBytes = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

            TrackVerifyFinding Find(string key, TrackVerifyCategory category, TrackVerifySeverity severity,
                                    string title, string detail)
            {
                TrackVerifyFinding finding;
                if (findingsByKey.TryGetValue(key, out finding)) return finding;
                finding = new TrackVerifyFinding { Category = category, Severity = severity, Title = title, Detail = detail };
                findingsByKey[key] = finding;
                report.Findings.Add(finding);
                return finding;
            }

            void Attach(TrackVerifyPanelRow row, TrackVerifyFinding finding)
            {
                if (!row.Findings.Contains(finding)) row.Findings.Add(finding);
                if (!finding.Panels.Contains(row)) finding.Panels.Add(row);
                int material = row.Expected.MaterialIndex;
                List<TrackVerifyFinding> list;
                if (!materialFindings.TryGetValue(material, out list)) materialFindings[material] = list = new List<TrackVerifyFinding>();
                if (!list.Contains(finding)) list.Add(finding);
            }

            // --- 0. problems the independent raw walk found in the files themselves --------------------
            foreach (string problem in expectation.Problems)
            {
                Find("problem|" + problem, TrackVerifyCategory.OriginalRulesProblem, TrackVerifySeverity.Uncertain,
                     "The raw original-rules walk reported a file problem",
                     problem);
            }

            // --- 1. geometry panels by (slot, panel index) and parser cross-check ----------------------
            var geometryPanels = new Dictionary<long, TrackPanel>();
            var geometryIsScenery = new Dictionary<long, bool>();
            if (graph != null && scenery != null && geometry != null)
            {
                foreach (var slot in TrackMeshBuilder.Placements(graph, scenery))
                {
                    if (slot.BoxOffset == 0) continue;
                    TrackBoxGeometry box;
                    if (!geometry.Boxes.TryGetValue(slot.BoxOffset, out box))
                    {
                        Find("parser-missing-box|" + slot.BoxOffset, TrackVerifyCategory.ParserMismatch,
                             TrackVerifySeverity.Issue, "TrackGeometry has no box for a placed slot",
                             "slot 0x" + slot.Offset.ToString("x") + " names box 0x" + slot.BoxOffset.ToString("x") +
                             " but TrackGeometry.Boxes does not hold it.");
                        continue;
                    }
                    for (int pi = 0; pi < box.PanelCount; pi++)
                    {
                        long key = PanelKey(slot.Offset, pi);
                        geometryPanels[key] = box.PanelAt(pi);
                        geometryIsScenery[key] = box.IsSceneryPanel(pi);
                    }
                }
            }

            var expectedPanels = expectation.Panels;
            for (int i = 0; i < expectedPanels.Count; i++)
            {
                var e = expectedPanels[i];
                var row = new TrackVerifyPanelRow
                {
                    Expected = e,
                    BoxOffset = e.BoxOffset,
                    SlotOffset = e.SlotOffset,
                    SlotIndex = e.SlotIndex,
                    PanelIndex = e.PanelIndex,
                    PanelOffset = e.PanelOffset,
                    SceneryList = e.IsSceneryList,
                    ExpectedMaterialName = e.MaterialIndex >= 0 && e.MaterialIndex < materialInfos.Count
                        ? materialInfos[e.MaterialIndex].Name : "?",
                };
                report.Panels.Add(row);
                List<TrackVerifyPanelRow> list;
                if (!rowsByMaterial.TryGetValue(e.MaterialIndex, out list)) rowsByMaterial[e.MaterialIndex] = list = new List<TrackVerifyPanelRow>();
                list.Add(row);

                long key = PanelKey(e.SlotOffset, e.PanelIndex);
                TrackPanel gp;
                if (!geometryPanels.TryGetValue(key, out gp))
                {
                    if (e.Path != OriginalPanelPath.Skipped)
                    {
                        var finding = Find("parser-no-panel|" + key, TrackVerifyCategory.ParserMismatch,
                                           TrackVerifySeverity.Issue, "TrackGeometry does not contain a panel the raw .TRC walk finds",
                                           "Expected " + row.Identity + " (kind 0x" + e.Kind.ToString("x") + ", material key 0x" +
                                           e.MaterialKey.ToString("x") + ") is not in TrackGeometry.Boxes.");
                        Attach(row, finding);
                    }
                }
                else
                {
                    bool sceneryParsed = geometryIsScenery.ContainsKey(key) && geometryIsScenery[key];
                    string mismatch = "";
                    if (gp.Kind != e.Kind) mismatch += "kind 0x" + gp.Kind.ToString("x") + " vs 0x" + e.Kind.ToString("x") + "; ";
                    if (gp.Flags != e.Flags) mismatch += "flags 0x" + gp.Flags.ToString("x2") + " vs 0x" + e.Flags.ToString("x2") + "; ";
                    if (gp.Unknown09 != e.Mode) mismatch += "+0x09 0x" + gp.Unknown09.ToString("x2") + " vs 0x" + e.Mode.ToString("x2") + "; ";
                    if (gp.MaterialIndex != e.MaterialIndex) mismatch += "material " + gp.MaterialIndex + " vs " + e.MaterialIndex + "; ";
                    if (gp.Offset != e.PanelOffset) mismatch += "offset 0x" + gp.Offset.ToString("x") + " vs 0x" + e.PanelOffset.ToString("x") + "; ";
                    if (sceneryParsed != e.IsSceneryList) mismatch += "list " + (sceneryParsed ? "B" : "A") + " vs " + (e.IsSceneryList ? "B" : "A") + "; ";
                    if (mismatch.Length != 0)
                    {
                        var finding = Find("parser-panel|" + key, TrackVerifyCategory.ParserMismatch,
                                           TrackVerifySeverity.Issue,
                                           "TrackGeometry's parsed panel differs from the raw .TRC panel",
                                           row.Identity + ": " + mismatch.TrimEnd(' ', ';'));
                        Attach(row, finding);
                    }
                }
            }

            // panels TrackGeometry found that the raw walk did not produce
            foreach (var pair in geometryPanels)
            {
                long key = pair.Key;
                bool known = false;
                for (int i = 0; i < expectedPanels.Count; i++)
                {
                    if (PanelKey(expectedPanels[i].SlotOffset, expectedPanels[i].PanelIndex) == key) { known = true; break; }
                }
                if (known) continue;
                int slotOffset = (int)(key >> 32);
                int panelIndex = (int)(key & 0xFFFFFFFF);
                Find("parser-extra|" + key, TrackVerifyCategory.ParserMismatch, TrackVerifySeverity.Issue,
                     "TrackGeometry has a panel the raw .TRC walk does not produce",
                     "slot 0x" + slotOffset.ToString("x") + " panel index " + panelIndex + " is in TrackGeometry but not in the raw walk.");
            }

            // --- 2. map the port's built mesh ---------------------------------------------------------
            var instancesByKey = new Dictionary<long, TrackPanelInstance>();
            int instanceCount = built != null && built.PanelInstances != null ? built.PanelInstances.Count : 0;
            var vertexCountByPanel = new int[instanceCount];
            var verticesByPanel = new List<int>[instanceCount];
            for (int i = 0; i < instanceCount; i++) verticesByPanel[i] = new List<int>();
            var usedGroupsByPanel = new List<int>[instanceCount];
            for (int i = 0; i < instanceCount; i++) usedGroupsByPanel[i] = new List<int>();
            if (built != null && built.PanelInstances != null)
            {
                foreach (var inst in built.PanelInstances)
                {
                    long key = PanelKey(inst.SlotOffset, inst.PanelIndex);
                    if (instancesByKey.ContainsKey(key))
                    {
                        Find("port-duplicate|" + key, TrackVerifyCategory.ExtraPanel, TrackVerifySeverity.Issue,
                             "The port emitted the same panel twice",
                             "slot 0x" + inst.SlotOffset.ToString("x") + " panel index " + inst.PanelIndex + " has more than one TrackPanelInstance.");
                    }
                    else instancesByKey[key] = inst;
                }
                if (built.CornerSources != null)
                {
                    for (int v = 0; v < built.CornerSources.Count; v++)
                    {
                        var source = built.CornerSources[v];
                        if (source != null && source.PanelId >= 0 && source.PanelId < instanceCount)
                        {
                            vertexCountByPanel[source.PanelId]++;
                            verticesByPanel[source.PanelId].Add(v);
                        }
                    }
                }
                if (built.Mesh != null && built.CornerSources != null)
                {
                    for (int s = 0; s < built.Mesh.subMeshCount; s++)
                    {
                        var indices = built.Mesh.GetIndices(s);
                        foreach (int v in indices)
                        {
                            if (v < 0 || v >= built.CornerSources.Count) continue;
                            int panelId = built.CornerSources[v].PanelId;
                            if (panelId < 0 || panelId >= instanceCount) continue;
                            if (!usedGroupsByPanel[panelId].Contains(s)) usedGroupsByPanel[panelId].Add(s);
                        }
                    }
                }
            }
            report.PanelsDrawnByPort = instanceCount;

            // --- 3. material records: parser comparison and material-level findings -------------------
            var materialsByIndex = new Dictionary<int, MaterialRecord>();
            if (materials != null)
                for (int i = 0; i < materials.Count; i++) materialsByIndex[i] = materials.Materials[i];

            for (int m = 0; m < materialInfos.Count; m++)
            {
                if (!rowsByMaterial.ContainsKey(m)) continue;   // no polygon of this track uses the record
                var info = materialInfos[m];
                MaterialRecord parsed;
                if (materialsByIndex.TryGetValue(m, out parsed))
                {
                    string parsedTexture = parsed.TextureName ?? "";
                    if (!string.Equals(parsedTexture, CString(info.TextureName), StringComparison.Ordinal))
                    {
                        var finding = Find("mat-field|" + m, TrackVerifyCategory.MaterialFieldMismatch,
                                           TrackVerifySeverity.Issue,
                                           "MaterialFile's texture field differs from the raw .MAT record",
                                           "material " + m + " \"" + info.Name + "\": MaterialFile reads \"" + parsedTexture +
                                           "\", the raw 12 bytes are \"" + CString(info.TextureName) + "\".");
                        List<TrackVerifyPanelRow> rows;
                        if (rowsByMaterial.TryGetValue(m, out rows)) foreach (var row in rows) Attach(row, finding);
                    }
                    int recordAt = 4 + m * 46;
                    if (recordAt + 0x20 <= mat.Length)
                    {
                        int rampBase = mat[recordAt + 0x10];
                        int rampGreen = mat[recordAt + 0x11];
                        int shift = mat[recordAt + 0x1E] | (mat[recordAt + 0x1F] << 8);
                        int delta = rampGreen - rampBase;
                        if (delta < 0 || delta > 0x70) delta = 0x70;
                        int rampTop = rampBase + delta - ((1 << (shift & 31)) - 1);
                        if (parsed.ShadeBase != rampBase || parsed.Green != rampGreen ||
                            parsed.Shift != shift || parsed.ShadeGreen != rampTop)
                        {
                            var finding = Find("mat-ramp|" + m, TrackVerifyCategory.MaterialFieldMismatch,
                                               TrackVerifySeverity.Issue,
                                               "MaterialFile's shade ramp differs from the raw .MAT record",
                                               "material " + m + " \"" + info.Name + "\": raw bytes +0x10/+0x11/shift = " +
                                               rampBase + "/" + rampGreen + "/" + shift + " (loader top " + rampTop +
                                               "), MaterialFile says " + parsed.ShadeBase + "/" + parsed.Green + "/" +
                                               parsed.Shift + " (top " + parsed.ShadeGreen + ").");
                            List<TrackVerifyPanelRow> rows;
                            if (rowsByMaterial.TryGetValue(m, out rows)) foreach (var row in rows) Attach(row, finding);
                        }
                    }
                }
                if (info.MissingFromArchive)
                {
                    var sb = new StringBuilder();
                    sb.Append("The material record names texture \"").Append(info.TextureName).Append("\" but the original's LOD loader (FUN_0001E2F3) resolves no archive entry for it.\n");
                    sb.Append("- LOD slots: ").Append(SlotList(info.Slots)).Append('\n');
                    if (info.MalformedWildcard)
                        sb.Append("- The '*' is not followed by a NUL or '.', so 0x1E365 ignores the whole field.\n");
                    if (info.Suggestions != null && info.Suggestions.Count != 0)
                        sb.Append("- Similar archive entries: ").Append(string.Join(", ", info.Suggestions)).Append('\n');
                    sb.Append("- Consequence: the original falls back to the fill path (+0x09) for wide panels of this record and to the ramp fill for flat ones; the port does the same when it cannot resolve the texture.");
                    if (info.HasWildcard)
                        sb.Append("  A missing family member may also mean the data's family prefix does not match the archive.");
                    var finding = Find("missing-source|" + m, TrackVerifyCategory.MissingSourceTexture,
                                       TrackVerifySeverity.Uncertain,
                                       "Material " + m + " \"" + info.Name + "\" names a texture absent from the archive (" + info.TextureName + ")",
                                       sb.ToString());
                    List<TrackVerifyPanelRow> rows;
                    if (rowsByMaterial.TryGetValue(m, out rows)) foreach (var row in rows) Attach(row, finding);
                }
                else if (info.MalformedWildcard)
                {
                    var finding = Find("malformed|" + m, TrackVerifyCategory.MissingSourceTexture,
                                       TrackVerifySeverity.Uncertain,
                                       "Material " + m + " \"" + info.Name + "\" has a malformed wildcard texture field",
                                       "raw field \"" + info.TextureName + "\": FUN_0001E2F3 only accepts a '*' followed by NUL or '.' (0x1E365); the slots it loads are " +
                                       SlotList(info.Slots) + ".");
                    List<TrackVerifyPanelRow> rows;
                    if (rowsByMaterial.TryGetValue(m, out rows)) foreach (var row in rows) Attach(row, finding);
                }

                foreach (string slot in info.Slots)
                {
                    if (slot == null) continue;
                    SpriteFile sprite;
                    if (!spriteCache.TryGetValue(slot, out sprite))
                    {
                        byte[] bytes = null;
                        if (readEntry != null)
                        {
                            try { bytes = readEntry(slot); } catch { bytes = null; }
                        }
                        if (bytes == null)
                        {
                            sprite = null;
                        }
                        else
                        {
                            spriteBytes[slot] = bytes;
                            ContentId id;
                            ContentId.TryParse(slot, out id);
                            var parsedSprite = SpriteFile.Parse(bytes, id.FileName);
                            sprite = parsedSprite.Ok ? parsedSprite.Value : null;
                        }
                        spriteCache[slot] = sprite;
                    }
                    if (sprite == null)
                    {
                        var finding = Find("sprite|" + slot, TrackVerifyCategory.SpriteUnreadable,
                                           TrackVerifySeverity.Uncertain,
                                           "Archive entry " + slot + " named by material " + m + " cannot be read as a .SPR",
                                           "Material " + m + " \"" + info.Name + "\" names " + slot +
                                           "; the archive holds " + (spriteBytes.ContainsKey(slot) ? "bytes that SpriteFile.Parse rejects" : "no readable bytes for it") +
                                           ".  The original blits the raw bytes without validating the header; the port's SpriteFile would refuse it.");
                        List<TrackVerifyPanelRow> rows;
                        if (rowsByMaterial.TryGetValue(m, out rows)) foreach (var row in rows) Attach(row, finding);
                    }
                }
            }

            // --- 4. per-panel comparison --------------------------------------------------------------
            int borderMaterial = TrackMeshBuilder.FindBorderMaterial(materials);
            for (int ri = 0; ri < report.Panels.Count; ri++)
            {
                var row = report.Panels[ri];
                var e = row.Expected;
                long key = PanelKey(e.SlotOffset, e.PanelIndex);
                TrackPanelInstance instance;
                row.PortDrawn = instancesByKey.TryGetValue(key, out instance);
                TrackPanel gp;
                geometryPanels.TryGetValue(key, out gp);
                int n = gp != null ? gp.Indices.Count : -1;
                MaterialRecord record = default(MaterialRecord);
                bool hasRecord = e.MaterialIndex >= 0 && materialsByIndex.TryGetValue(e.MaterialIndex, out record);

                if (e.Path == OriginalPanelPath.Skipped)
                {
                    if (row.PortDrawn)
                    {
                        row.PortMaterialIndex = instance.MaterialIndex;
                        row.PortMaterialName = MaterialNameOf(materials, instance.MaterialIndex);
                        var finding = Find("gate-drawn|" + key, TrackVerifyCategory.PanelDrawnButGateSkips,
                                           TrackVerifySeverity.Issue,
                                           "The port draws a panel the original's flag gate skips",
                                           row.Identity + " has flags 0x" + e.Flags.ToString("x2") + " (" + (e.IsSceneryList ? "list B gate 0x15" : "list A gate 0x05") +
                                           "); the original's walker skips it (0x394B8 / 0x38736).");
                        Attach(row, finding);
                        row.Status = "ISSUE";
                    }
                    else row.Status = "skipped";
                    continue;
                }

                if (!row.PortDrawn)
                {
                    string materialName = e.MaterialIndex >= 0 && e.MaterialIndex < materialInfos.Count ? materialInfos[e.MaterialIndex].Name : "?";
                    bool dummy = string.Equals(materialName, "Dummy", StringComparison.OrdinalIgnoreCase);
                    var finding = Find(dummy ? "not-drawn-dummy|" + e.MaterialIndex : "not-drawn|" + key,
                                       TrackVerifyCategory.PanelNotDrawn,
                                       dummy ? TrackVerifySeverity.Uncertain : TrackVerifySeverity.Issue,
                                       dummy ? "Panels with material \"Dummy\" pass the original's gate but the port skips them (its extra Dummy-name gate)" : "The port does not draw a panel the original's gate lets through",
                                       dummy
                                           ? "TrackMeshBuilder.IsDrawn additionally drops every record named \"Dummy\"; that rule is not in the original's panel gate (FUN_0003948C/FUN_0003872C).  The original may reject the shell in its per-view plane test (FUN_000193FF) instead; this needs a running-game check."
                                           : row.Identity + ": flags 0x" + e.Flags.ToString("x2") + " pass the original's gate (" +
                                             (e.IsSceneryList ? "list B: flags & 0x15 == 0" : "list A: flags & 0x05 == 0") +
                                             "), material " + e.MaterialIndex + " \"" + materialName + "\", +0x09 0x" + e.Mode.ToString("x2") +
                                             ".  The port emitted no TrackPanelInstance for it (Indices.Count < 3 or an extra gate).");
                    Attach(row, finding);
                    row.Status = dummy ? "UNCERTAIN" : "ISSUE";
                    continue;
                }

                int panelId = instance.Id;
                row.PortPanelId = panelId;
                row.PortMaterialIndex = instance.MaterialIndex;
                row.PortMaterialName = MaterialNameOf(materials, instance.MaterialIndex);
                row.PortIsTextured = instance.IsTextured;
                row.PortVertexCount = panelId >= 0 && panelId < instanceCount ? vertexCountByPanel[panelId] : 0;
                var usedGroups = panelId >= 0 && panelId < usedGroupsByPanel.Length ? usedGroupsByPanel[panelId] : new List<int>();
                row.PortGroupCount = usedGroups.Count;
                var portTextures = new List<string>();
                foreach (int g in usedGroups)
                {
                    if (groups == null || g < 0 || g >= groups.Count) continue;
                    string tid = groups[g].TextureId;
                    if (!string.IsNullOrEmpty(tid) && !containsIgnoreCase(portTextures, tid)) portTextures.Add(tid);
                }
                row.PortTextures = string.Join(", ", portTextures);

                // the panel's material index as the port recorded it
                if (instance.MaterialIndex != e.MaterialIndex)
                {
                    var finding = Find("wrong-material|" + e.MaterialIndex + "|" + instance.MaterialIndex,
                                       TrackVerifyCategory.WrongMaterial, TrackVerifySeverity.Issue,
                                       "Panel material record differs from the original's remap",
                                       "expected material " + e.MaterialIndex + " \"" + MaterialNameOf(materials, e.MaterialIndex) +
                                       "\" (raw key 0x" + e.MaterialKey.ToString("x") + (e.MaterialKeyResolved ? "" : ", unresolved -> 0") +
                                       "), port built " + instance.MaterialIndex + " \"" + row.PortMaterialName + "\".");
                    Attach(row, finding);
                }

                if (usedGroups.Count == 0)
                {
                    var finding = Find("no-triangles|" + key, TrackVerifyCategory.Unverified, TrackVerifySeverity.Uncertain,
                                       "The port emitted the panel but none of its triangles reached a submesh",
                                       row.Identity + ": " + row.PortVertexCount + " vertices exist in CornerSources for panel id " + panelId +
                                       " but no triangle references them.");
                    Attach(row, finding);
                }

                if (e.Path == OriginalPanelPath.Texture)
                {
                    row.ExpectedVertexCount = n;
                    if (usedGroups.Count != 0 && usedGroups.Count != 1)
                    {
                        var finding = Find("tex-groups|" + key, TrackVerifyCategory.Unverified, TrackVerifySeverity.Issue,
                                           "A textured panel emitted triangles in more than one submesh",
                                           row.Identity + ": expected only the panel's own polygon in one textured group (" + e.TextureId +
                                           "), port emitted " + usedGroups.Count + " groups: " + DescribeGroups(groups, usedGroups) + ".");
                        Attach(row, finding);
                    }
                    foreach (int g in usedGroups)
                    {
                        if (groups == null || g < 0 || g >= groups.Count) continue;
                        var group = groups[g];
                        if (group.MaterialIndex != e.MaterialIndex)
                        {
                            var finding = Find("wrong-group-material|" + g + "|" + e.MaterialIndex,
                                               TrackVerifyCategory.WrongMaterial, TrackVerifySeverity.Issue,
                                               "The textured panel's group carries a different .MAT record",
                                               row.Identity + ": expected material " + e.MaterialIndex + " \"" + MaterialNameOf(materials, e.MaterialIndex) +
                                               "\", group " + g + " is \"" + group.MaterialName + "\" (" + group.MaterialIndex + ").");
                            Attach(row, finding);
                        }
                        if (string.IsNullOrEmpty(group.TextureId))
                        {
                            var finding = Find("missing-tex|" + e.MaterialIndex + "|" + e.TextureId,
                                               TrackVerifyCategory.MissingTexture, TrackVerifySeverity.Issue,
                                               "A wide panel expected to draw a texture was built flat",
                                               row.Identity + ": the original's texture path draws \"" + e.TextureId + "\" (material " + e.MaterialIndex +
                                               " \"" + MaterialNameOf(materials, e.MaterialIndex) + "\", texture field \"" + e.TextureName +
                                               "\", detail-3 slot), but the port's group " + g + " has no TextureId (flat material).");
                            Attach(row, finding);
                        }
                        else if (!string.Equals(group.TextureId, e.TextureId, StringComparison.OrdinalIgnoreCase))
                        {
                            var info = e.MaterialIndex >= 0 && e.MaterialIndex < materialInfos.Count ? materialInfos[e.MaterialIndex] : null;
                            bool inFamily = info != null && containsIgnoreCase(info.Members, group.TextureId);
                            var finding = Find("wrong-tex|" + e.MaterialIndex + "|" + e.TextureId + "|" + group.TextureId,
                                               TrackVerifyCategory.WrongTexture, TrackVerifySeverity.Issue,
                                               "Panel draws the wrong texture (" + group.TextureId + " instead of " + e.TextureId + ")",
                                               row.Identity + ": material " + e.MaterialIndex + " \"" + MaterialNameOf(materials, e.MaterialIndex) +
                                               "\" names texture field \"" + e.TextureName + "\".\n" +
                                               "- the original's detail-3 slot is \"" + e.TextureId + "\";\n" +
                                               "- the port resolved \"" + group.TextureId + "\"\n" +
                                               (inFamily ? "  (another member of the same family - a LOD/detail member or a different slot)\n" : "  (not one of the members the original loader names for this field)\n") +
                                               (info != null ? "- LOD slots: " + SlotList(info.Slots) + "\n- TextureFamily.Resolve matches the prefix loosely (any archive entry starting with the prefix); the original only tries prefix0..3 and the exact name (FUN_0001E2F3)." : ""));
                            Attach(row, finding);
                        }
                        else
                        {
                            CheckTextureMaterial(row, g, e.TextureId, groups, builtMaterials, readEntry, registry,
                                                 spriteCache, spriteBytes, Find, Attach);
                        }
                    }
                    if (n >= 0 && row.PortVertexCount != n)
                    {
                        var finding = Find("tex-vertices|" + key, TrackVerifyCategory.Unverified, TrackVerifySeverity.Issue,
                                           "A textured panel emitted an unexpected number of vertices",
                                           row.Identity + ": expected " + n + " (the panel's own corners), port emitted " + row.PortVertexCount +
                                           " across " + row.PortGroupCount + " group(s) " + DescribeGroups(groups, usedGroups) + ".");
                        Attach(row, finding);
                    }
                }
                else if (e.Path == OriginalPanelPath.FlatFill)
                {
                    row.ExpectedVertexCount = n;
                    bool anyTexture = usedGroups.Count > 0 && !string.IsNullOrEmpty(row.PortTextures);
                    if (anyTexture)
                    {
                        string reason = !e.Wide && e.TextureName.Length != 0
                            ? "flat panel (kind bit 15 clear) of a textured record - FUN_00019E0D only blits when the panel is wide"
                            : e.Wide && e.TextureName.Length != 0
                                ? "wide panel whose texture field resolves no archive entry - the original falls back to the fill path"
                                : "record has no texture";
                        var finding = Find("unexpected-tex|" + e.MaterialIndex + "|" + row.PortTextures,
                                           TrackVerifyCategory.UnexpectedTexture, TrackVerifySeverity.Issue,
                                           "The port draws a texture where the original fills the panel flat",
                                           row.Identity + ": " + reason + "; original +0x09 mode 0 -> flat ramp fill.  Port drew " + row.PortTextures + ".");
                        Attach(row, finding);
                    }
                    if (usedGroups.Count == 1)
                    {
                        int g = usedGroups[0];
                        if (groups != null && g >= 0 && g < groups.Count)
                        {
                            var group = groups[g];
                            if (group.MaterialIndex != e.MaterialIndex)
                            {
                                var finding = Find("wrong-group-material|" + g + "|" + e.MaterialIndex,
                                                   TrackVerifyCategory.WrongMaterial, TrackVerifySeverity.Issue,
                                                   "The flat panel's group carries a different .MAT record",
                                                   row.Identity + ": expected material " + e.MaterialIndex + " \"" + MaterialNameOf(materials, e.MaterialIndex) +
                                                   "\", group " + g + " is \"" + group.MaterialName + "\" (" + group.MaterialIndex + ").");
                                Attach(row, finding);
                            }
                            if (!string.IsNullOrEmpty(group.TextureId)) { /* already reported above */ }
                            else
                            {
                                if (hasRecord && (group.PaletteIndex != record.ShadeBase || group.PaletteTop != record.ShadeGreen))
                                {
                                    var finding = Find("ramp-group|" + g + "|" + e.MaterialIndex,
                                                       TrackVerifyCategory.WrongMaterialRamp, TrackVerifySeverity.Issue,
                                                       "A flat group's shade ramp differs from its .MAT record",
                                                       row.Identity + ": material " + e.MaterialIndex + " \"" + MaterialNameOf(materials, e.MaterialIndex) +
                                                       "\" ramp " + record.ShadeBase + ".." + record.ShadeGreen + ", group " + g + " carries " +
                                                       group.PaletteIndex + ".." + group.PaletteTop + ".");
                                    Attach(row, finding);
                                }
                                CheckFlatMaterial(row, g, groups, materialsByIndex, builtMaterials, Find, Attach);
                            }
                        }
                    }
                    else if (usedGroups.Count > 1)
                    {
                        var finding = Find("flat-groups|" + key, TrackVerifyCategory.Unverified, TrackVerifySeverity.Issue,
                                           "A flat fill panel emitted triangles in more than one submesh",
                                           row.Identity + ": expected one flat group, port emitted " + usedGroups.Count + ": " +
                                           DescribeGroups(groups, usedGroups) + ".");
                        Attach(row, finding);
                    }
                    if (n >= 0 && row.PortVertexCount != n)
                    {
                        var finding = Find("flat-vertices|" + key, TrackVerifyCategory.Unverified, TrackVerifySeverity.Issue,
                                           "A flat panel emitted an unexpected number of vertices",
                                           row.Identity + ": expected " + n + ", port emitted " + row.PortVertexCount + ".");
                        Attach(row, finding);
                    }
                }
                else // OriginalPanelPath.Mode
                {
                    CheckModePanel(row, e, gp, n, usedGroups, groups, materials, materialsByIndex, builtMaterials,
                                   borderMaterial, record, hasRecord, Find, Attach);
                }
                if (e.Path != OriginalPanelPath.Texture && row.PortPanelId >= 0 &&
                    row.PortPanelId < verticesByPanel.Length)
                    CheckBrightness(row, e, trd, trc, materialsByIndex, built, verticesByPanel[row.PortPanelId],
                                    Find, Attach);
            }

            // --- 5. built panels the expectation does not name ---------------------------------------
            if (built != null && built.PanelInstances != null)
            {
                foreach (var inst in built.PanelInstances)
                {
                    long key = PanelKey(inst.SlotOffset, inst.PanelIndex);
                    bool known = false;
                    for (int i = 0; i < report.Panels.Count; i++)
                        if (PanelKey(report.Panels[i].SlotOffset, report.Panels[i].PanelIndex) == key) { known = true; break; }
                    if (!known)
                    {
                        Find("extra-panel|" + key, TrackVerifyCategory.ExtraPanel, TrackVerifySeverity.Issue,
                             "The port emitted a panel the track's placed boxes do not contain",
                             "slot 0x" + inst.SlotOffset.ToString("x") + " box 0x" + inst.BoxOffset.ToString("x") +
                             " panel index " + inst.PanelIndex + " (.TRC 0x" + inst.PanelOffset.ToString("x") + "), material " +
                             inst.MaterialIndex + ".");
                    }
                }
            }

            // --- 6. finalize: ids, statuses, counts, material rows -----------------------------------
            for (int i = 0; i < report.Findings.Count; i++) report.Findings[i].Id = "F" + (i + 1);
            foreach (var row in report.Panels)
            {
                bool issue = false, uncertain = false;
                foreach (var f in row.Findings)
                {
                    if (f.Severity == TrackVerifySeverity.Issue) issue = true;
                    else uncertain = true;
                }
                if (row.Expected.Path == OriginalPanelPath.Skipped && !row.PortDrawn) row.Status = "skipped";
                else if (issue) row.Status = "ISSUE";
                else if (uncertain) row.Status = "UNCERTAIN";
                else row.Status = "OK";
            }

            report.PanelsTotal = report.Panels.Count;
            foreach (var row in report.Panels)
            {
                var e = row.Expected;
                if (e.Path == OriginalPanelPath.Skipped)
                {
                    report.PanelsSkippedByGate++;
                    if (row.PortDrawn) { /* counted as issue below */ }
                    else continue;
                }
                else
                {
                    report.PanelsDrawnByOriginal++;
                }
                if (row.Status == "OK") report.PanelsOk++;
                else if (row.Status == "ISSUE") report.PanelsIssue++;
                else if (row.Status == "UNCERTAIN") report.PanelsUncertain++;
            }

            // materials referenced by any panel (drawn or skipped)
            var referenced = new List<int>(rowsByMaterial.Keys);
            referenced.Sort();
            report.MaterialsReferenced = referenced.Count;
            foreach (int m in referenced)
            {
                List<TrackVerifyPanelRow> rows = rowsByMaterial[m];
                var info = m >= 0 && m < materialInfos.Count ? materialInfos[m] : null;
                var mrow = new TrackVerifyMaterialRow
                {
                    Index = m,
                    Name = info != null ? info.Name : (materialsByIndex.ContainsKey(m) ? materialsByIndex[m].Name : "?"),
                    TextureName = info != null ? info.TextureName : "",
                    Slots = info != null ? info.Slots : new string[4],
                    Members = info != null ? info.Members : new List<string>(),
                    Suggestions = info != null ? info.Suggestions : new List<string>(),
                };
                if (info != null && info.HasTextureName) report.MaterialsWithTexture++;
                var notes = new List<string>();
                var portTextures = new List<string>();
                foreach (var row in rows)
                {
                    mrow.Panels++;
                    if (row.Expected.Path == OriginalPanelPath.Skipped) { mrow.Skipped++; continue; }
                    mrow.Drawn++;
                    if (row.Expected.Path == OriginalPanelPath.Texture) mrow.WideTextured++;
                    else mrow.FlatPanels++;
                    if (row.PortDrawn && !string.IsNullOrEmpty(row.PortTextures))
                    {
                        foreach (string t in row.PortTextures.Split(','))
                        {
                            string trimmed = t.Trim();
                            if (trimmed.Length != 0 && !containsIgnoreCase(portTextures, trimmed)) portTextures.Add(trimmed);
                        }
                    }
                }
                mrow.PortTextures = string.Join(", ", portTextures);
                if (info != null)
                {
                    if (info.LodDependent) notes.Add("LOD-dependent: detail 0/1/2/3 = " + SlotList(info.Slots));
                    if (info.Members.Count > 1) notes.Add("family has " + info.Members.Count + " archive members");
                    if (info.MissingFromArchive)
                        notes.Add("MISSING from archive" + (info.Suggestions.Count != 0 ? " (similar: " + string.Join(", ", info.Suggestions) + ")" : ""));
                    if (info.MalformedWildcard) notes.Add("malformed wildcard");
                    if (info.HasTextureName && mrow.FlatPanels > 0) notes.Add(mrow.FlatPanels + " flat panel(s) of a textured record (bit 15 clear -> ramp fill)");
                    int shift = m >= 0 && m < materialInfos.Count ? materialInfos[m].Shift : 0;
                    if (info != null && shift <= 0 && materialsByIndex.ContainsKey(m)) shift = materialsByIndex[m].Shift;
                    if (shift > 0 && mrow.FlatPanels > 0)
                        notes.Add("procedural noise fill: material shift " + shift + ", +0.." + ((1 << (shift & 31)) - 1) +
                                  " (FUN_000312D4, fill mode 4)");
                }
                List<TrackVerifyFinding> mfindings;
                if (materialFindings.TryGetValue(m, out mfindings) && mfindings.Count != 0)
                {
                    bool issue = false;
                    foreach (var f in mfindings) if (f.Severity == TrackVerifySeverity.Issue) issue = true;
                    mrow.Status = issue ? "ISSUE" : "UNCERTAIN";
                }
                else mrow.Status = "OK";
                mrow.Notes = string.Join("; ", notes);
                report.Materials.Add(mrow);
            }
            return report;
        }

        /// <summary>Checks one Mode panel (original +0x09 != 0) against the port's pattern/light tables.</summary>
        static void CheckModePanel(TrackVerifyPanelRow row, OriginalPanelBinding e, TrackPanel gp, int n,
                                   List<int> usedGroups, IReadOnlyList<TrackMeshGroup> groups, MaterialFile materials,
                                   Dictionary<int, MaterialRecord> records, Material[] builtMaterials, int borderMaterial,
                                   MaterialRecord record, bool hasRecord,
                                   Func<string, TrackVerifyCategory, TrackVerifySeverity, string, string, TrackVerifyFinding> find,
                                   Action<TrackVerifyPanelRow, TrackVerifyFinding> attach)
        {
            byte mode = (byte)e.Mode;
            var pattern = TrackPatternTable.For(mode);
            var lights = TrackLightTable.For(mode);
            bool unsupported = pattern == null && lights == null;

            if (unsupported)
            {
                string routine;
                UnreadModeRoutines.TryGetValue(mode, out routine);
                var detail = new StringBuilder();
                detail.Append("Original: HIGH/LOW fill mode +0x09 = 0x").Append(mode.ToString("x2"))
                      .Append(" on material ").Append(e.MaterialIndex).Append(" \"").Append(MaterialNameOf(materials, e.MaterialIndex))
                      .Append("\" (material ").Append(e.Wide ? "wide" : "flat").Append(", texture field \"")
                      .Append(e.TextureName).Append("\").\n");
                detail.Append("- The original dispatches through 0x3F").Append(mode >= 0x80 ? "10C" : "080")
                      .Append(mode >= 0x80 ? "[0x" + (mode - 0x80).ToString("x") + "]" : "[0x" + mode.ToString("x") + "]")
                      .Append(routine != null ? " -> " + routine : "").Append(" (the port's TrackPatternTable / TrackLightTable have no entry for this mode).\n");
                detail.Append("- The port draws the panel's own polygon as a plain palette fill, so the surface differs from the original.\n");
                detail.Append("- Next step: read the routine in re/disasm/slipstrm.asm and transcribe it (docs/formats/trc-geometry.md, \"What is *not* decoded\"); keep the verifier's expectation unchanged until the table exists.");
                var finding = find("fill-mode|" + mode, TrackVerifyCategory.FillModeNotImplemented, TrackVerifySeverity.Issue,
                                   "Fill mode 0x" + mode.ToString("x2") + " is not transcribed (material " + e.MaterialIndex + " \"" +
                                   MaterialNameOf(materials, e.MaterialIndex) + "\")", detail.ToString());
                attach(row, finding);
                row.ExpectedVertexCount = -1;
                // The port's plain fill should at least carry the right material and no texture.
                foreach (int g in usedGroups)
                {
                    if (groups == null || g < 0 || g >= groups.Count) continue;
                    var group = groups[g];
                    if (group.MaterialIndex != e.MaterialIndex)
                    {
                        var wrong = find("wrong-group-material|" + g + "|" + e.MaterialIndex,
                                         TrackVerifyCategory.WrongMaterial, TrackVerifySeverity.Issue,
                                         "The fill-mode panel's group carries a different .MAT record",
                                         row.Identity + ": expected material " + e.MaterialIndex + ", group " + g + " is \"" + group.MaterialName + "\".");
                        attach(row, wrong);
                    }
                    if (!string.IsNullOrEmpty(group.TextureId))
                    {
                        var tex = find("mode-tex|" + e.MaterialIndex + "|" + group.TextureId,
                                       TrackVerifyCategory.UnexpectedTexture, TrackVerifySeverity.Issue,
                                       "A fill-mode panel drew a texture the original's mode path never blits",
                                       row.Identity + ": +0x09 mode 0x" + mode.ToString("x2") + " is a fill-mode dispatch (FUN_0003F2C8), not a sprite blit; port drew " + group.TextureId + ".");
                        attach(row, tex);
                    }
                }
                return;
            }

            if (lights != null)
            {
                int lightRecord = TrackMeshBuilder.FindRecord(materials, lights.MaterialName);
                if (lightRecord < 0)
                {
                    var finding = find("missing-light-material|" + lights.MaterialName,
                                       TrackVerifyCategory.MissingAuxiliaryMaterial, TrackVerifySeverity.Uncertain,
                                       "Mode 0x" + mode.ToString("x2") + " draws its quads in \"" + lights.MaterialName + "\", which this .MAT does not hold",
                                       row.Identity + ": FUN_0001A024 looks \"" + lights.MaterialName + "\" up by name at load; the .MAT has no such record.  " +
                                       "The port falls back to the panel material; what the original does on a failed lookup is not decoded.");
                    attach(row, finding);
                }
                if (n >= 0 && n < lights.CornerCount)
                {
                    var finding = find("mode-corners|" + mode + "|" + n,
                                       TrackVerifyCategory.FillModeCornerMismatch, TrackVerifySeverity.Uncertain,
                                       "Mode 0x" + mode.ToString("x2") + " block expects " + lights.CornerCount + " corners, the panel has " + n,
                                       row.Identity + ": the original's FUN_0003F32A projects the descriptor's corners; the port's LightFor returns null when the panel has fewer.");
                    attach(row, finding);
                }
                int expectedVertex = n >= 0 && n >= lights.CornerCount ? n + lights.VertexCount : -1;
                row.ExpectedVertexCount = expectedVertex;

                if (gp != null && expectedVertex >= 0)
                {
                    var portLights = TrackMeshBuilder.LightFor(gp, materials);
                    if (portLights == null)
                    {
                        var finding = find("mode-not-applied|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                           TrackVerifyCategory.FillModeNotApplied, TrackVerifySeverity.Issue,
                                           "The port skipped a light mode the original draws",
                                           ModeSkipReason(row, gp, materials, mode, "light", lights.CornerCount) + "\n" +
                                           row.Identity + ": expected " + expectedVertex + " vertices (" + n + " corners + " + lights.VertexCount + " light vertices), port emitted " + row.PortVertexCount + ".");
                        attach(row, finding);
                    }
                    else if (row.PortVertexCount != expectedVertex)
                    {
                        var finding = find("mode-vertices|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                           TrackVerifyCategory.FillModeNotApplied, TrackVerifySeverity.Issue,
                                           "A light-mode panel emitted the wrong number of vertices",
                                           row.Identity + ": expected " + expectedVertex + ", port emitted " + row.PortVertexCount + ".");
                        attach(row, finding);
                    }
                }
                bool hasLightGroup = false, hasBodyGroup = false;
                foreach (int g in usedGroups)
                {
                    if (groups == null || g < 0 || g >= groups.Count) continue;
                    var group = groups[g];
                    if (group.MaterialIndex == lightRecord && group.IsCeilingLight) hasLightGroup = true;
                    if (group.MaterialIndex == e.MaterialIndex) hasBodyGroup = true;
                    if (group.MaterialIndex != e.MaterialIndex && group.MaterialIndex != lightRecord)
                    {
                        var wrong = find("wrong-group-material|" + g + "|" + e.MaterialIndex,
                                         TrackVerifyCategory.WrongMaterial, TrackVerifySeverity.Issue,
                                         "A light-mode panel emitted a group with an unexpected material",
                                         row.Identity + ": expected material " + e.MaterialIndex + " or light material " + lightRecord + ", group " + g + " is \"" + group.MaterialName + "\".");
                        attach(row, wrong);
                    }
                    if (!string.IsNullOrEmpty(group.TextureId))
                    {
                        var tex = find("mode-tex|" + e.MaterialIndex + "|" + group.TextureId,
                                       TrackVerifyCategory.UnexpectedTexture, TrackVerifySeverity.Issue,
                                       "A light-mode panel drew a texture the original's mode path never blits",
                                       row.Identity + ": +0x09 mode 0x" + mode.ToString("x2") + ", port drew " + group.TextureId + ".");
                        attach(row, tex);
                    }
                }
                if (lightRecord >= 0 && row.PortVertexCount != 0 && !hasLightGroup)
                {
                    var finding = find("no-light-group|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                       TrackVerifyCategory.BadBuiltMaterial, TrackVerifySeverity.Issue,
                                       "The light-mode panel has no light group in the mesh",
                                       row.Identity + ": expected a group with material " + lightRecord + " \"" + lights.MaterialName + "\" (ceiling-light); groups used: " + DescribeGroups(groups, usedGroups) + ".");
                    attach(row, finding);
                }
                if (!hasBodyGroup && row.PortVertexCount != 0 && n >= 0)
                {
                    var finding = find("no-body-group|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                       TrackVerifyCategory.BadBuiltMaterial, TrackVerifySeverity.Issue,
                                       "The light-mode panel has no body group in the mesh",
                                       row.Identity + ": expected the panel's own fill in material " + e.MaterialIndex + "; groups used: " + DescribeGroups(groups, usedGroups) + ".");
                    attach(row, finding);
                }
                return;
            }

            // pattern modes
            if (n >= 0 && n < pattern.CornerCount)
            {
                var finding = find("mode-corners|" + mode + "|" + n,
                                   TrackVerifyCategory.FillModeCornerMismatch, TrackVerifySeverity.Uncertain,
                                   "Mode 0x" + mode.ToString("x2") + " block expects " + pattern.CornerCount + " corners, the panel has " + n,
                                   row.Identity + ": the original's FUN_0003F32A projects the descriptor's corners; the port's PatternFor returns null when the panel has fewer.");
                attach(row, finding);
            }
            if (pattern.UsesBorder && borderMaterial < 0)
            {
                var finding = find("missing-border",
                                   TrackVerifyCategory.MissingAuxiliaryMaterial, TrackVerifySeverity.Uncertain,
                                   "The strip modes' border material \"" + TrackPatternTable.BorderMaterialName + "\" is absent from this .MAT",
                                   row.Identity + ": TrackMeshBuilder.PatternFor requires the name FUN_0001A05F finds (SDYellow); with no such record the port falls back to a plain fill.  What the original does on a failed name lookup is not decoded.");
                attach(row, finding);
            }
            var passMaterials = new HashSet<int> { e.MaterialIndex };
            if (pattern.UsesBorder && borderMaterial >= 0) passMaterials.Add(borderMaterial);
            foreach (string passMaterialName in pattern.PassMaterialNames)
            {
                if (string.Equals(passMaterialName, TrackPatternTable.BorderMaterialName, StringComparison.OrdinalIgnoreCase))
                    continue;
                int passMaterial = TrackMeshBuilder.FindRecord(materials, passMaterialName);
                passMaterials.Add(passMaterial >= 0 ? passMaterial : 0);
            }
            bool borderSatisfied = !pattern.UsesBorder || borderMaterial >= 0;
            int expectedPatternVertex = n >= 0 && n >= pattern.CornerCount
                ? pattern.VertexCount + (mode < 0x80 ? n : 0) : -1;
            row.ExpectedVertexCount = expectedPatternVertex;

            if (gp != null && expectedPatternVertex >= 0 && borderSatisfied)
            {
                var portPattern = TrackMeshBuilder.PatternFor(gp, materials, borderMaterial);
                if (portPattern == null)
                {
                    var finding = find("mode-not-applied|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                       TrackVerifyCategory.FillModeNotApplied, TrackVerifySeverity.Issue,
                                       "The port skipped a fill mode the original draws",
                                       ModeSkipReason(row, gp, materials, mode, "pattern", pattern.CornerCount) + "\n" +
                                       row.Identity + ": expected " + expectedPatternVertex + " vertices, port emitted " + row.PortVertexCount + ".");
                    attach(row, finding);
                }
                else if (row.PortVertexCount != expectedPatternVertex)
                {
                    var finding = find("mode-vertices|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                       TrackVerifyCategory.FillModeNotApplied, TrackVerifySeverity.Issue,
                                       "A fill-mode panel emitted the wrong number of vertices",
                                       row.Identity + ": expected " + expectedPatternVertex + " (mode block " + pattern.VertexCount +
                                       (mode < 0x80 ? " + body " + n : "") + "), port emitted " + row.PortVertexCount + ".");
                    attach(row, finding);
                }
            }

            bool hasMaterialGroup = false;
            foreach (int g in usedGroups)
            {
                if (groups == null || g < 0 || g >= groups.Count) continue;
                var group = groups[g];
                if (group.MaterialIndex == e.MaterialIndex) hasMaterialGroup = true;
                if (!passMaterials.Contains(group.MaterialIndex))
                {
                    var wrong = find("wrong-group-material|" + g + "|" + e.MaterialIndex,
                                     TrackVerifyCategory.WrongMaterial, TrackVerifySeverity.Issue,
                                     "A fill-mode panel emitted a group with an unexpected material",
                                     row.Identity + ": expected material " + e.MaterialIndex +
                                     (pattern.PassMaterialNames.Count != 0 ? " or a pass material (" + string.Join(", ", pattern.PassMaterialNames) + ")" : "") +
                                     ", group " + g + " is \"" + group.MaterialName + "\" (" + group.MaterialIndex + ").");
                    attach(row, wrong);
                }
                if (!string.IsNullOrEmpty(group.TextureId))
                {
                    var tex = find("mode-tex|" + e.MaterialIndex + "|" + group.TextureId,
                                   TrackVerifyCategory.UnexpectedTexture, TrackVerifySeverity.Issue,
                                   "A fill-mode panel drew a texture the original's mode path never blits",
                                   row.Identity + ": +0x09 mode 0x" + mode.ToString("x2") + " on material " + e.MaterialIndex + ", port drew " + group.TextureId + ".");
                    attach(row, tex);
                }
                else CheckFlatMaterial(row, g, groups, records, builtMaterials, find, attach);
            }
            if (row.PortVertexCount != 0 && !hasMaterialGroup && usedGroups.Count != 0)
            {
                var finding = find("no-material-group|" + row.Expected.SlotOffset + "|" + row.Expected.PanelIndex,
                                   TrackVerifyCategory.BadBuiltMaterial, TrackVerifySeverity.Issue,
                                   "The fill-mode panel has no group with its own material",
                                   row.Identity + ": expected material " + e.MaterialIndex + "; groups used: " + DescribeGroups(groups, usedGroups) + ".");
                attach(row, finding);
            }
        }

        static string ModeSkipReason(TrackVerifyPanelRow row, TrackPanel gp, MaterialFile materials, byte mode,
                                     string kind, int corners)
        {
            string reason = "TrackMeshBuilder's " + (kind == "light" ? "LightFor" : "PatternFor") + " returned null for mode 0x" + mode.ToString("x2") + ".  ";
            if (gp.Indices.Count < corners) reason += "The panel has " + gp.Indices.Count + " corners, the table expects " + corners + ".  ";
            if (gp.HasWideEntries && materials != null && gp.MaterialIndex >= 0 && gp.MaterialIndex < materials.Count)
            {
                string tex = materials.Materials[gp.MaterialIndex].TextureName;
                if (!string.IsNullOrEmpty(tex))
                    reason += "The panel is wide and its record names texture \"" + tex + "\"; TrackMeshBuilder.HasTexture returns true on the NAME, " +
                              "where the original checks the loaded handle (FUN_0001A342 != 0).  If the archive has no such texture this panel's mode is skipped wrongly.";
            }
            return reason;
        }

        /// <summary>Shader / _MainTex / size checks for a textured group's built Material.</summary>
        static void CheckTextureMaterial(TrackVerifyPanelRow row, int groupIndex, string expectedTextureId,
                                         IReadOnlyList<TrackMeshGroup> groups, Material[] builtMaterials,
                                         Func<string, byte[]> readEntry, ContentRegistry registry,
                                         Dictionary<string, SpriteFile> spriteCache, Dictionary<string, byte[]> spriteBytes,
                                         Func<string, TrackVerifyCategory, TrackVerifySeverity, string, string, TrackVerifyFinding> find,
                                         Action<TrackVerifyPanelRow, TrackVerifyFinding> attach)
        {
            if (builtMaterials == null) return;
            if (groupIndex < 0 || groupIndex >= builtMaterials.Length || builtMaterials[groupIndex] == null)
            {
                var finding = find("bad-group-material|" + groupIndex, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "No built Material exists for a textured submesh",
                                   row.Identity + ": submesh " + groupIndex + " (group \"" + (groups != null && groupIndex < groups.Count ? groups[groupIndex].MaterialName : "?") +
                                   "\") has no Material in the renderer's array.");
                attach(row, finding);
                return;
            }
            var mat = builtMaterials[groupIndex];
            string shader = mat.shader != null ? mat.shader.name : "";
            if (!string.Equals(shader, "Slipstream/PaletteTexturedLit", StringComparison.Ordinal))
            {
                var finding = find("bad-shader|" + groupIndex + "|" + shader, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "A textured group was not built with the textured shader",
                                   row.Identity + ": group " + groupIndex + " (" + expectedTextureId + ") built with shader \"" + shader +
                                   "\", expected \"Slipstream/PaletteTexturedLit\".");
                attach(row, finding);
            }
            Texture2D tex = null;
            if (mat.HasProperty("_MainTex")) tex = mat.GetTexture("_MainTex") as Texture2D;
            if (tex == null)
            {
                var finding = find("bad-texture|" + groupIndex, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "A textured group's _MainTex is null",
                                   row.Identity + ": group " + groupIndex + " names " + expectedTextureId +
                                   " but its built Material has no _MainTex (TrackMaterialBuilder.LoadTexture returned null or reported an error).");
                attach(row, finding);
                return;
            }
            SpriteFile sprite = null;
            if (readEntry != null)
            {
                if (!spriteCache.TryGetValue(expectedTextureId, out sprite) || !spriteBytes.ContainsKey(expectedTextureId))
                {
                    byte[] bytes = null;
                    try { bytes = readEntry(expectedTextureId); } catch { bytes = null; }
                    if (bytes != null)
                    {
                        spriteBytes[expectedTextureId] = bytes;
                        ContentId id;
                        ContentId.TryParse(expectedTextureId, out id);
                        var parsed = SpriteFile.Parse(bytes, id.FileName);
                        sprite = parsed.Ok ? parsed.Value : null;
                    }
                    else sprite = null;
                    spriteCache[expectedTextureId] = sprite;
                }
            }
            if (sprite != null)
            {
                var s = sprite;
                if (tex.width != s.Width || tex.height != s.Height)
                {
                    var finding = find("texture-size|" + expectedTextureId + "|" + tex.width + "x" + tex.height,
                                       TrackVerifyCategory.BadBuiltMaterial, TrackVerifySeverity.Issue,
                                       "A textured group's _MainTex has the wrong size",
                                       row.Identity + ": " + expectedTextureId + " is " + s.Width + "x" + s.Height +
                                       ", the built texture is " + tex.width + "x" + tex.height + ".");
                    attach(row, finding);
                }
            }
            string fileName = expectedTextureId;
            int slash = Math.Max(fileName.LastIndexOf('/'), fileName.LastIndexOf('\\'));
            if (slash >= 0) fileName = fileName.Substring(slash + 1);
            string baseName = fileName;
            int dot = baseName.LastIndexOf('.');
            if (dot > 0) baseName = baseName.Substring(0, dot);
            if (tex.name.IndexOf(baseName, StringComparison.OrdinalIgnoreCase) < 0)
            {
                var finding = find("texture-name|" + groupIndex + "|" + tex.name, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "A textured group's _MainTex names a different picture",
                                   row.Identity + ": expected " + expectedTextureId + ", the built texture is named \"" + tex.name + "\".");
                attach(row, finding);
            }
        }

        static bool TryU16(byte[] bytes, int offset, out int value)
        {
            value = 0;
            if (bytes == null || offset < 0 || offset + 1 >= bytes.Length) return false;
            value = bytes[offset] | (bytes[offset + 1] << 8);
            return true;
        }

        static bool TryI16(byte[] bytes, int offset, out int value)
        {
            if (!TryU16(bytes, offset, out value)) return false;
            value = (short)value;
            return true;
        }

        /// <summary>
        /// The brightness check: the original computes a flat panel's palette index from the slot's
        /// +0x20 light (FUN_00039427), the material's factors and the panel's normal (FUN_0001C4B6 /
        /// FUN_0001CCE9), or from the slot's diffuse shade for a high mode's passes (FUN_0001A1C8).
        /// TrackMeshBuilder bakes both shades into TEXCOORD3 (x flat, y diffuse); compare them with the
        /// raw .TRD/.TRC/.MAT bytes so a constant mode shade, a missing slot light or a wrong normal
        /// factor shows up as WrongBrightness.
        /// </summary>
        static void CheckBrightness(TrackVerifyPanelRow row, OriginalPanelBinding e,
                                    byte[] trd, byte[] trc, Dictionary<int, MaterialRecord> records,
                                    TrackMeshResult built, List<int> vertices,
                                    Func<string, TrackVerifyCategory, TrackVerifySeverity, string, string, TrackVerifyFinding> find,
                                    Action<TrackVerifyPanelRow, TrackVerifyFinding> attach)
        {
            if (built == null || built.Mesh == null || vertices == null || vertices.Count == 0) return;
            int slotFlags, normalY;
            if (!TryU16(trd, e.SlotOffset + 0x20, out slotFlags)) return;
            if (!TryI16(trc, e.PanelOffset + 4, out normalY)) return;
            MaterialRecord record;
            if (!records.TryGetValue(e.MaterialIndex, out record)) record = default(MaterialRecord);
            TrackShading.SlotLight(slotFlags, out int ambient, out int diffuse);
            int expectedFlat = TrackShading.FlatFillShade(record, normalY, ambient, diffuse);
            int expectedDiffuse = diffuse;
            int expectedIndex = TrackShading.ShadeIndex(record.ShadeBase, record.ShadeTop, expectedFlat);
            var shade = built.Mesh.uv4;
            if (shade == null || shade.Length < built.Mesh.vertexCount)
            {
                var finding = find("brightness-channel", TrackVerifyCategory.WrongBrightness,
                                   TrackVerifySeverity.Issue,
                                   "A flat panel's baked brightness channel (TEXCOORD3) is missing",
                                   row.Identity + ": slot +0x20 light 0x" + slotFlags.ToString("x") +
                                   " and material " + e.MaterialIndex + " \"" + row.ExpectedMaterialName +
                                   "\" require flat shade " + expectedFlat + " / diffuse " + expectedDiffuse +
                                   " (palette index " + expectedIndex + "), but the built mesh has no TEXCOORD3 shade " +
                                   "(uv4 is " + (shade == null ? "null" : "length " + shade.Length) + ").");
                attach(row, finding);
                return;
            }
            foreach (int v in vertices)
            {
                if (v < 0 || v >= shade.Length) continue;
                float fx = shade[v].x, fy = shade[v].y;
                if (Math.Abs(fx - expectedFlat) <= 0.5f && Math.Abs(fy - expectedDiffuse) <= 0.5f) continue;
                int ax = (int)Math.Round(fx), ay = (int)Math.Round(fy);
                int actualIndex = TrackShading.ShadeIndex(record.ShadeBase, record.ShadeTop, ay < 0 ? 0 : ay);
                var finding = find("brightness|" + e.MaterialIndex + "|" + slotFlags + "|" +
                                   expectedFlat + "/" + expectedDiffuse + "|" + ax + "/" + ay,
                                   TrackVerifyCategory.WrongBrightness, TrackVerifySeverity.Issue,
                                   "A flat panel's brightness differs from the original slot light and material",
                                   row.Identity + ": slot +0x20 0x" + slotFlags.ToString("x") + " gives ambient " +
                                   ambient + " / diffuse " + diffuse + "; material " + e.MaterialIndex + " \"" +
                                   row.ExpectedMaterialName + "\" ramp " + record.ShadeBase + ".." + record.ShadeTop +
                                   " and normal y " + normalY + " require flat shade " + expectedFlat +
                                   " / diffuse " + expectedDiffuse + " (flat index " + expectedIndex +
                                   "), but TEXCOORD3 has " + fx.ToString("0.##") + " / " + fy.ToString("0.##") +
                                   " (" + ax + " / " + ay + ", diffuse index " + actualIndex + ").");
                attach(row, finding);
                return;
            }
        }

        /// <summary>Shader / palette checks for a flat (palette) group's built Material.</summary>
        static void CheckFlatMaterial(TrackVerifyPanelRow row, int groupIndex, IReadOnlyList<TrackMeshGroup> groups,
                                      Dictionary<int, MaterialRecord> records, Material[] builtMaterials,
                                      Func<string, TrackVerifyCategory, TrackVerifySeverity, string, string, TrackVerifyFinding> find,
                                      Action<TrackVerifyPanelRow, TrackVerifyFinding> attach)
        {
            if (builtMaterials == null || groups == null || groupIndex < 0 || groupIndex >= groups.Count) return;
            if (groupIndex >= builtMaterials.Length || builtMaterials[groupIndex] == null)
            {
                var finding = find("bad-group-material|" + groupIndex, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "No built Material exists for a flat submesh",
                                   row.Identity + ": submesh " + groupIndex + " (\"" + groups[groupIndex].MaterialName + "\") has no Material.");
                attach(row, finding);
                return;
            }
            var group = groups[groupIndex];
            var mat = builtMaterials[groupIndex];
            bool expectedFlatSource = group.IsShadedFill ||
                                      (group.PaletteOffset != 0 && row.Expected.Mode < 0x80);
            if (group.UsesFlatFillShade != expectedFlatSource)
            {
                var finding = find("brightness-source-group|" + groupIndex + "|" + expectedFlatSource,
                                   TrackVerifyCategory.WrongBrightness, TrackVerifySeverity.Issue,
                                   "A flat group takes its shade from the wrong light rule",
                                   row.Identity + ": group " + groupIndex + " (\"" + group.MaterialName + "\", offset " +
                                   group.PaletteOffset + ", mode 0x" + row.Expected.Mode.ToString("x2") +
                                   ") " + (expectedFlatSource
                                       ? "must use the flat-fill shade (FUN_0001CCE9: slot ambient/diffuse + material factors + normal), but carries UsesFlatFillShade=false"
                                       : "must use the high-mode diffuse shade (FUN_0001A1C8), but carries UsesFlatFillShade=true") + ".");
                attach(row, finding);
            }
            if (!mat.HasProperty("_UseBakedShade"))
            {
                var finding = find("brightness-prop|" + groupIndex, TrackVerifyCategory.WrongBrightness,
                                   TrackVerifySeverity.Issue,
                                   "The flat palette shader has no baked slot-light shade switch",
                                   row.Identity + ": group " + groupIndex + " material has no _UseBakedShade property.");
                attach(row, finding);
            }
            else if (mat.GetFloat("_UseBakedShade") <= 0.5f)
            {
                var finding = find("brightness-material|" + groupIndex + "|" + expectedFlatSource,
                                   TrackVerifyCategory.WrongBrightness, TrackVerifySeverity.Issue,
                                   "A flat Material does not read the baked slot-light shade",
                                   row.Identity + ": group " + groupIndex + " (\"" + group.MaterialName +
                                   "\") has _UseBakedShade = " + mat.GetFloat("_UseBakedShade") +
                                   " and therefore falls back to a constant/normal shade instead of the original's slot light.");
                attach(row, finding);
            }
            if (!mat.HasProperty("_FlatShadeSource"))
            {
                var finding = find("brightness-source-prop|" + groupIndex, TrackVerifyCategory.WrongBrightness,
                                   TrackVerifySeverity.Issue,
                                   "The flat palette shader has no flat-vs-diffuse shade source switch",
                                   row.Identity + ": group " + groupIndex + " material has no _FlatShadeSource property.");
                attach(row, finding);
            }
            else if ((mat.GetFloat("_FlatShadeSource") > 0.5f) != group.UsesFlatFillShade)
            {
                var finding = find("brightness-source-material|" + groupIndex + "|" + group.UsesFlatFillShade,
                                   TrackVerifyCategory.WrongBrightness, TrackVerifySeverity.Issue,
                                   "A flat Material's shade source differs from its group's fill rule",
                                   row.Identity + ": group " + groupIndex + " (\"" + group.MaterialName +
                                   "\") UsesFlatFillShade=" + group.UsesFlatFillShade + ", built Material has _FlatShadeSource = " +
                                   mat.GetFloat("_FlatShadeSource") + ".");
                attach(row, finding);
            }
            string shader = mat.shader != null ? mat.shader.name : "";
            if (!string.Equals(shader, "Slipstream/PaletteLit", StringComparison.Ordinal))
            {
                var finding = find("bad-flat-shader|" + groupIndex + "|" + shader, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "A flat group was not built with the palette shader",
                                   row.Identity + ": group " + groupIndex + " (\"" + group.MaterialName + "\") built with shader \"" + shader +
                                   "\", expected \"Slipstream/PaletteLit\".");
                attach(row, finding);
            }
            Texture2D tex = null;
            if (mat.HasProperty("_MainTex")) tex = mat.GetTexture("_MainTex") as Texture2D;
            if (tex == null)
            {
                var finding = find("bad-lut|" + groupIndex, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "A flat group's palette LUT (_MainTex) is null",
                                   row.Identity + ": group " + groupIndex + " (\"" + group.MaterialName + "\") has no palette texture.");
                attach(row, finding);
            }
            MaterialRecord record;
            if (records.TryGetValue(group.MaterialIndex, out record))
            {
                int expectedNoise = group.IsShadedFill && record.Shift > 0 ? (1 << (record.Shift & 31)) - 1 : 0;
                if (group.NoiseMask != expectedNoise)
                {
                    var finding = find("noise-group|" + groupIndex + "|" + group.MaterialIndex + "|" + expectedNoise,
                                       TrackVerifyCategory.ProceduralNoiseFill, TrackVerifySeverity.Issue,
                                       "A flat fill's procedural noise mask differs from the original's (material shift " +
                                       record.Shift + ")",
                                       row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name +
                                       "\" has shift " + record.Shift + " and is " + (group.IsShadedFill ? "a" : "not a") +
                                       " walker fill, so the original's fill mode 4 adds +0.." + expectedNoise +
                                       " to the truncated ramp index (FUN_000312D4); group " + groupIndex +
                                       " carries NoiseMask " + group.NoiseMask + ".");
                    attach(row, finding);
                }
                if (mat.HasProperty("_NoiseMask"))
                {
                    int actualNoise = (int)Math.Round(mat.GetFloat("_NoiseMask"));
                    if (actualNoise != expectedNoise)
                    {
                        var finding = find("noise-material|" + groupIndex + "|" + group.MaterialIndex + "|" + expectedNoise,
                                           TrackVerifyCategory.ProceduralNoiseFill, TrackVerifySeverity.Issue,
                                           "A flat Material's procedural noise mask differs from the original's (material shift " +
                                           record.Shift + ")",
                                           row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name +
                                           "\" shift " + record.Shift + " expects _NoiseMask " + expectedNoise +
                                           ", built Material has " + actualNoise + ".");
                        attach(row, finding);
                    }
                }
                else if (expectedNoise > 0)
                {
                    var finding = find("noise-shader|" + groupIndex + "|" + group.MaterialIndex,
                                       TrackVerifyCategory.ProceduralNoiseFill, TrackVerifySeverity.Issue,
                                       "The flat palette shader has no procedural noise property (_NoiseMask)",
                                       row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name +
                                       "\" has shift " + record.Shift + " and needs the FUN_000312D4 noise fill (+0.." +
                                       expectedNoise + "), but the built Material has no _NoiseMask.");
                    attach(row, finding);
                }
                if (group.PaletteIndex != record.ShadeBase || group.PaletteTop != record.ShadeGreen)
                {
                    var finding = find("ramp-group|" + groupIndex + "|" + group.MaterialIndex,
                                       TrackVerifyCategory.WrongMaterialRamp, TrackVerifySeverity.Issue,
                                       "A flat group's shade ramp differs from its .MAT record",
                                       row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name + "\" ramp " +
                                       record.ShadeBase + ".." + record.ShadeGreen + ", group " + groupIndex + " carries " +
                                       group.PaletteIndex + ".." + group.PaletteTop + ".");
                    attach(row, finding);
                }
                if (group.PaletteBelow != record.Blue)
                {
                    var finding = find("below-group|" + groupIndex + "|" + group.MaterialIndex + "|" + record.Blue,
                                       TrackVerifyCategory.WrongBrightness, TrackVerifySeverity.Issue,
                                       "A flat group's below-base palette entry differs from the record's B byte",
                                       row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name + "\" B (+0x12, runtime +0x50) = " +
                                       record.Blue + ", group " + groupIndex + " carries PaletteBelow " + group.PaletteBelow +
                                       " (a span/pass step below the ramp's base returns it - FUN_0001A98C/FUN_0001A1C8).");
                    attach(row, finding);
                }
                if (mat.HasProperty("_PaletteBelow"))
                {
                    int below = (int)Math.Round(mat.GetFloat("_PaletteBelow"));
                    if (below != record.Blue)
                    {
                        var finding = find("below-material|" + groupIndex + "|" + group.MaterialIndex + "|" + record.Blue,
                                           TrackVerifyCategory.WrongBrightness, TrackVerifySeverity.Issue,
                                           "A flat Material's below-base palette entry differs from the record's B byte",
                                           row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name + "\" B = " +
                                           record.Blue + ", built Material has _PaletteBelow " + below + ".");
                        attach(row, finding);
                    }
                }
                else
                {
                    var finding = find("below-prop|" + groupIndex, TrackVerifyCategory.WrongBrightness,
                                       TrackVerifySeverity.Issue,
                                       "The flat palette shader has no below-base palette property (_PaletteBelow)",
                                       row.Identity + ": group " + groupIndex + " cannot return material " +
                                       group.MaterialIndex + "'s B byte " + record.Blue + " when a span steps below the ramp base.");
                    attach(row, finding);
                }
                if (mat.HasProperty("_PaletteIndex") && mat.HasProperty("_PaletteTop"))
                {
                    int pi = (int)Math.Round(mat.GetFloat("_PaletteIndex"));
                    int pt = (int)Math.Round(mat.GetFloat("_PaletteTop"));
                    if (pi != record.ShadeBase || pt != record.ShadeGreen)
                    {
                        var finding = find("ramp-material|" + groupIndex + "|" + record.ShadeBase + "|" + record.ShadeGreen,
                                           TrackVerifyCategory.WrongMaterialRamp, TrackVerifySeverity.Issue,
                                           "A flat Material's palette ramp differs from its .MAT record",
                                           row.Identity + ": material " + group.MaterialIndex + " \"" + record.Name + "\" ramp " +
                                           record.ShadeBase + ".." + record.ShadeGreen + ", built Material has _PaletteIndex " + pi +
                                           " / _PaletteTop " + pt + ".");
                        attach(row, finding);
                    }
                }
            }
            if (mat.HasProperty("_UseShadeRamp") && mat.GetFloat("_UseShadeRamp") <= 0f)
            {
                var finding = find("no-ramp|" + groupIndex, TrackVerifyCategory.BadBuiltMaterial,
                                   TrackVerifySeverity.Issue, "A flat Material does not enable the shade ramp",
                                   row.Identity + ": group " + groupIndex + " has _UseShadeRamp = 0.");
                attach(row, finding);
            }
        }

        static string SlotList(string[] slots)
        {
            if (slots == null) return "";
            return "0=" + (slots[0] ?? "(none)") + ", 1=" + (slots[1] ?? "(none)") +
                   ", 2=" + (slots[2] ?? "(none)") + ", 3=" + (slots[3] ?? "(none)");
        }

        static string CString(string value)
        {
            if (string.IsNullOrEmpty(value)) return "";
            int nul = value.IndexOf('\0');
            return nul >= 0 ? value.Substring(0, nul) : value;
        }

        static string MaterialNameOf(MaterialFile materials, int index)
        {
            if (materials == null || index < 0 || index >= materials.Count) return "?";
            return materials.Materials[index].Name;
        }

        static bool containsIgnoreCase(IReadOnlyList<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static long PanelKey(int slotOffset, int panelIndex) => ((long)slotOffset << 32) | (uint)panelIndex;

        static string DescribeGroups(IReadOnlyList<TrackMeshGroup> groups, List<int> usedGroups)
        {
            if (usedGroups.Count == 0) return "(none)";
            var parts = new List<string>();
            foreach (int g in usedGroups)
            {
                if (groups == null || g < 0 || g >= groups.Count) { parts.Add("g" + g + "?"); continue; }
                var group = groups[g];
                parts.Add("g" + g + ":" + group.MaterialName + (string.IsNullOrEmpty(group.TextureId) ? "" : " " + group.TextureId));
            }
            return string.Join("; ", parts);
        }
    }
}
