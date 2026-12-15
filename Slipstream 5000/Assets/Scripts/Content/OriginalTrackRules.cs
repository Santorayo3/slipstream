// The original game's own rules for which material and which picture a track panel draws, read off
// the listing (docs/formats/trc-geometry.md, docs/formats/mat.md, docs/formats/track.md):
//
//   * a panel's material word (`+0x0A`) is a key into the .TRC name table; FUN_00038B9F masks it to
//     15 bits and FUN_00038C03 finds the first name record whose `+0x10` equals that key; the record's
//     name is looked up in the loaded .MAT table by name (FUN_0001A024, 16 uppercase bytes padded
//     with spaces).  When either lookup fails the word keeps/gets bit 15 and FUN_0003948C uses
//     material 0 (`TEST DX,0x8000` -> `XOR EDX,EDX`).
//   * the draw gate is the flag byte `+0x08`: list A (box+0x04) skips `flags & 0x05`, list B
//     (box+0x06) skips `flags & 0x15` (FUN_0003948C at 0x394B8, FUN_0003872C at 0x38736).
//   * a wide panel (kind bit 15) whose material has a texture handle at the current detail level is
//     blitted as that sprite (FUN_0001A342 then FUN_00019E0D, at 0x39532..0x3959e / 0x38795..0x387ef).
//     Otherwise - a flat panel, or a wide one whose texture did not load - it takes the fill-mode
//     path `+0x09` (FUN_0003F2C8, mode 0 being the walker's shaded fill FUN_00019DD8).
//   * the texture field (`+0x22` of the .MAT record) is resolved once at load by FUN_0001E2F3 into
//     four LOD handles at the runtime record's `+0x40..+0x4C`; the draw picks
//     `[+0x40 + 4 * detail]` where `detail` is the 0..3 settings word `[0x33CCA]` ("Very Low" ..
//     "High", FUN_000350C7).  The loader accepts an exact name, or `prefix*.ext` (the `*` followed
//     by NUL or `.`) which tries prefix0..prefix3 then prefix.ext; each found member fills its own
//     and every higher slot, and the exact name fills whatever is still empty.
//
// This file implements that as an independent reference: it reads the raw .TRC/.MAT bytes rather
// than trusting TrackGeometry/MaterialFile, so the verifier can compare the two.  It mirrors the
// original's rule for the highest detail level (detail 3, "High"): the port draws the most detailed
// content elsewhere (ShipAssemblyBuilder.HighestDetail), so that is what the verifier expects a
// textured panel to show; a panel whose family only has a lower-detail member resolves to that
// member through the slots.
using System;
using System.Collections.Generic;
using System.Text;

namespace Slipstream.Content
{
    /// <summary>What the original's walker does with a panel once the gate lets it through.</summary>
    public enum OriginalPanelPath
    {
        /// <summary>The flag gate drops the panel (list A: flags &amp; 0x05; list B: flags &amp; 0x15).</summary>
        Skipped,
        /// <summary>Wide panel and the material's detail-3 texture slot resolved: FUN_00019E0D blits it.</summary>
        Texture,
        /// <summary>Fill-mode 0: the walker's shaded fill of the material record's ramp (FUN_00019DD8).</summary>
        FlatFill,
        /// <summary>Fill-mode != 0: FUN_0003F2C8 dispatches through 0x3F080 / 0x3F10C.</summary>
        Mode,
    }

    /// <summary>One .MAT record as the original's texture loader (FUN_0001E2F3) sees it.</summary>
    public sealed class OriginalMaterialTexture
    {
        public OriginalMaterialTexture(int index, string name, string textureName, string[] slots,
                                       IReadOnlyList<string> members, IReadOnlyList<string> suggestions,
                                       bool malformedWildcard, int shift)
        {
            Index = index;
            Name = name;
            TextureName = textureName;
            Slots = slots;
            Members = members;
            Suggestions = suggestions;
            MalformedWildcard = malformedWildcard;
            Shift = shift;
        }

        public int Index { get; }
        /// <summary>The record name, trimmed for display.</summary>
        public string Name { get; }
        /// <summary>The raw 12-byte texture field as a C string (stops at the first NUL); "" when none.</summary>
        public string TextureName { get; }
        /// <summary>Record +0x1E: the shift; nonzero turns the walker's flat fill into procedural noise.</summary>
        public int Shift { get; }
        public bool HasTextureName => TextureName.Length != 0;
        /// <summary>The four LOD slots FUN_0001E2F3 fills: archive file names ("lontry2.spr") or null.</summary>
        public string[] Slots { get; }
        /// <summary>The detail-3 ("High") slot - what the verifier expects a textured panel to draw.</summary>
        public string HighDetail => Slots[OriginalTrackRules.HighestDetail];
        /// <summary>Archive entries the field names: the digit members and the exact name, in slot order.</summary>
        public IReadOnlyList<string> Members { get; }
        /// <summary>Archive .SPR entries with a similar name, for a texture the loader cannot find.</summary>
        public IReadOnlyList<string> Suggestions { get; }
        /// <summary>A `*` not followed by NUL or `.` - FUN_0001E2F3 ignores the whole field (0x1E365).</summary>
        public bool MalformedWildcard { get; }
        public bool LodDependent =>
            !string.Equals(Slots[0], Slots[1], StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Slots[1], Slots[2], StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(Slots[2], Slots[3], StringComparison.OrdinalIgnoreCase);
        public bool MissingFromArchive => HasTextureName && HighDetail == null;
        public bool HasWildcard => TextureName.IndexOf('*') >= 0;
    }

    /// <summary>One panel of one placed slot, with the material and picture the original draws.</summary>
    public sealed class OriginalPanelBinding
    {
        public OriginalPanelBinding(int slotIndex, int slotOffset, int boxOffset, int panelIndex, int panelOffset,
                                    bool isSceneryList, int kind, int flags, int mode, int rawMaterialWord,
                                    int materialKey, int materialIndex, bool materialKeyResolved, bool wide,
                                    OriginalPanelPath path, string textureId, string textureName, string note,
                                    int noiseMask)
        {
            SlotIndex = slotIndex;
            SlotOffset = slotOffset;
            BoxOffset = boxOffset;
            PanelIndex = panelIndex;
            PanelOffset = panelOffset;
            IsSceneryList = isSceneryList;
            Kind = kind;
            Flags = flags;
            Mode = mode;
            RawMaterialWord = rawMaterialWord;
            MaterialKey = materialKey;
            MaterialIndex = materialIndex;
            MaterialKeyResolved = materialKeyResolved;
            Wide = wide;
            Path = path;
            TextureId = textureId;
            TextureName = textureName;
            Note = note;
            NoiseMask = noiseMask;
        }

        public int SlotIndex { get; }
        public int SlotOffset { get; }
        public int BoxOffset { get; }
        /// <summary>Index in the box's combined panel list: list A, then list B (box+0x06).</summary>
        public int PanelIndex { get; }
        public int PanelOffset { get; }
        public bool IsSceneryList { get; }
        /// <summary>The raw panel kind word (+0x00): bit 15 wide, low 15 bits corner count.</summary>
        public int Kind { get; }
        public int Flags { get; }
        public int Mode { get; }
        public int RawMaterialWord { get; }
        public int MaterialKey { get; }
        public int MaterialIndex { get; }
        public bool MaterialKeyResolved { get; }
        public bool Wide { get; }
        public OriginalPanelPath Path { get; }
        /// <summary>The detail-3 archive texture when <see cref="Path"/> is Texture, else null.</summary>
        public string TextureId { get; }
        public string TextureName { get; }
        public string Note { get; }
        /// <summary>
        /// `(1 &lt;&lt; material shift) - 1` when the walker's flat fill is the original's procedural noise
        /// (`FUN_000312D4`, fill mode 4, set from `FUN_0001BA7D` at 0x1BBC1 when material +0x2C != 0),
        /// else 0.  Applies to the panel's own flat fill (mode 0) and a low mode's body fill; high-mode
        /// passes take their own constant colour and are not noise.
        /// </summary>
        public int NoiseMask { get; }
    }

    /// <summary>The whole track, evaluated by the original's rules.</summary>
    public sealed class OriginalTrackBinding
    {
        public OriginalTrackBinding(IReadOnlyList<OriginalPanelBinding> panels,
                                    IReadOnlyList<OriginalMaterialTexture> materials,
                                    IReadOnlyDictionary<int, int> materialByKey,
                                    IReadOnlyList<string> problems)
        {
            Panels = panels;
            Materials = materials;
            MaterialByKey = materialByKey;
            Problems = problems;
        }

        public IReadOnlyList<OriginalPanelBinding> Panels { get; }
        public IReadOnlyList<OriginalMaterialTexture> Materials { get; }
        public IReadOnlyDictionary<int, int> MaterialByKey { get; }
        public IReadOnlyList<string> Problems { get; }
    }

    public static class OriginalTrackRules
    {
        /// <summary>The detail level the verifier expects: 3 = "High" (FUN_000350C7's 0..3 word).</summary>
        public const int HighestDetail = 3;

        public const int MaterialRecordBytes = 46;
        public const int MaterialNameBytes = 16;
        public const int MaterialTextureOffset = 0x22;
        public const int MaterialTextureBytes = 12;

        /// <summary>
        /// The four LOD texture slots FUN_0001E2F3 resolves a .MAT texture field into, as archive
        /// file names (never null strings; absent slots are null).  Mirrors the listing at 0x1E2F3.
        /// </summary>
        public static string[] TextureSlots(string textureName, ContentRegistry registry)
        {
            var slots = new string[4];
            if (registry == null || string.IsNullOrEmpty(textureName)) return slots;
            if (textureName[0] == '\0') return slots;

            int length = 0;
            while (length < textureName.Length && length < MaterialTextureBytes && textureName[length] != '\0') length++;
            string name = textureName.Substring(0, length);

            int star = name.IndexOf('*');
            if (star < 0)
            {
                string exact = FindArchiveFile(name, registry);
                if (exact != null) for (int i = 0; i < 4; i++) slots[i] = exact;
                return slots;
            }

            // 0x1E35E: the wildcard must be followed by a NUL or a dot, else the field is ignored.
            if (star + 1 < name.Length && name[star + 1] != '.') return slots;

            string prefix = name.Substring(0, star);
            string suffix = name.Substring(star + 1);
            for (int d = 0; d <= 3; d++)
            {
                string candidate = FindArchiveFile(prefix + (char)('0' + d) + suffix, registry);
                if (candidate == null) continue;
                for (int k = d; k <= 3; k++) slots[k] = candidate;
            }
            // 0x1E39B: remove the '*', try "prefix.ext", fill whatever is still empty.
            string exactName = FindArchiveFile(prefix + suffix, registry);
            if (exactName != null)
                for (int k = 0; k <= 3; k++) if (slots[k] == null) slots[k] = exactName;
            return slots;
        }

        /// <summary>The archive's own file name for <paramref name="file"/>, or null when it is absent.</summary>
        public static string FindArchiveFile(string file, ContentRegistry registry)
        {
            if (string.IsNullOrEmpty(file)) return null;
            if (file.Trim().Length != file.Length) return null;   // the original compares the C string verbatim
            ContentId id;
            if (!ContentId.TryParse(file, out id)) return null;
            if (!string.Equals(id.FileName, file, StringComparison.OrdinalIgnoreCase)) return null;
            return registry.Contains(id) ? id.FileName : null;
        }

        /// <summary>Evaluates every placed slot's panels by the original's rules, from the raw files.</summary>
        public static OriginalTrackBinding Evaluate(byte[] trd, byte[] trc, byte[] mat, ContentRegistry registry,
                                                    string label = "track")
        {
            if (trd == null) throw new ArgumentNullException(nameof(trd));
            if (trc == null) throw new ArgumentNullException(nameof(trc));
            if (mat == null) throw new ArgumentNullException(nameof(mat));
            if (registry == null) throw new ArgumentNullException(nameof(registry));

            var problems = new List<string>();
            var materials = ReadMaterials(mat, registry, problems);
            var materialByKey = ReadNameTable(trc, mat, materials, problems);

            var graph = TrackSlotGraph.Parse(trd, label + ".TRD");
            if (!graph.Ok) { problems.Add("TRD: " + graph.Problem); return new OriginalTrackBinding(new OriginalPanelBinding[0], materials, materialByKey, problems); }
            var scenery = TrackScenery.Parse(trd, label + ".TRD");
            if (!scenery.Ok) { problems.Add("TRD scenery: " + scenery.Problem); return new OriginalTrackBinding(new OriginalPanelBinding[0], materials, materialByKey, problems); }

            var placed = new List<TrackSlot>();
            var seen = new HashSet<int>();
            foreach (var slot in scenery.Value.Slots) if (seen.Add(slot.Offset)) placed.Add(slot);
            foreach (var slot in graph.Value.Slots) if (seen.Add(slot.Offset)) placed.Add(slot);

            var boxes = new Dictionary<int, BoxLists>();
            var panels = new List<OriginalPanelBinding>();
            for (int slotIndex = 0; slotIndex < placed.Count; slotIndex++)
            {
                var slot = placed[slotIndex];
                if (slot.BoxOffset == 0) continue;
                BoxLists box;
                if (!boxes.TryGetValue(slot.BoxOffset, out box))
                {
                    box = ReadBox(trc, slot.BoxOffset, problems);
                    boxes[slot.BoxOffset] = box;
                }
                AppendPanels(panels, box.FirstOffset, slot, slotIndex, slot.BoxOffset, false, materials, materialByKey, trc, problems);
                AppendPanels(panels, box.SecondOffset, slot, slotIndex, slot.BoxOffset, true, materials, materialByKey, trc, problems);
            }

            return new OriginalTrackBinding(panels, materials, materialByKey, problems);
        }

        /// <summary>Archive .SPR entries with a similar base name, for a field the loader cannot resolve.</summary>
        public static IReadOnlyList<string> Suggest(string textureName, ContentRegistry registry)
        {
            var result = new List<string>();
            if (registry == null || string.IsNullOrEmpty(textureName)) return result;
            string baseName = textureName;
            int star = baseName.IndexOf('*');
            if (star >= 0) baseName = baseName.Substring(0, star);
            int dot = baseName.IndexOf('.');
            if (dot > 0) baseName = baseName.Substring(0, dot);
            baseName = baseName.Trim();
            if (baseName.Length < 3) return result;

            var scored = new List<KeyValuePair<int, string>>();
            foreach (var id in registry.Ids)
            {
                if (!string.Equals(id.Extension, ".SPR", StringComparison.OrdinalIgnoreCase)) continue;
                string entry = id.Name;
                int common = 0;
                while (common < entry.Length && common < baseName.Length &&
                       char.ToUpperInvariant(entry[common]) == char.ToUpperInvariant(baseName[common])) common++;
                if (common < 3) continue;
                bool related = entry.StartsWith(baseName, StringComparison.OrdinalIgnoreCase) ||
                               baseName.StartsWith(entry, StringComparison.OrdinalIgnoreCase);
                if (!related && common < baseName.Length - 1) continue;
                scored.Add(new KeyValuePair<int, string>(common, entry + ".SPR"));
            }
            scored.Sort((a, b) => a.Key != b.Key ? b.Key.CompareTo(a.Key) : string.CompareOrdinal(a.Value, b.Value));
            for (int i = 0; i < scored.Count && i < 8; i++) result.Add(scored[i].Value);
            return result;
        }

        static OriginalMaterialTexture[] ReadMaterials(byte[] mat, ContentRegistry registry, List<string> problems)
        {
            if (mat.Length < 4) { problems.Add("MAT is shorter than 4 bytes"); return new OriginalMaterialTexture[0]; }
            int count = mat[0] | (mat[1] << 8);
            int version = mat[2] | (mat[3] << 8);
            if (version != 1) problems.Add("MAT version is " + version + ", the loader only accepts 1");
            long expected = 4L + (long)count * MaterialRecordBytes;
            if (expected != mat.Length)
                problems.Add("MAT says " + count + " records, which needs " + expected + " bytes; the entry is " + mat.Length);
            int usable = (int)Math.Min(count, Math.Max(0, (mat.Length - 4) / MaterialRecordBytes));
            var materials = new OriginalMaterialTexture[usable];
            for (int i = 0; i < usable; i++)
            {
                int at = 4 + i * MaterialRecordBytes;
                string name = Ascii(mat, at, MaterialNameBytes).TrimEnd(' ', '\0');
                string texture = RawTextureName(mat, at + MaterialTextureOffset);
                string[] slots = TextureSlots(texture, registry);
                var members = new List<string>();
                foreach (string slot in slots)
                    if (slot != null && !containsIgnoreCase(members, slot)) members.Add(slot);
                string trimmed = texture;
                int nul = trimmed.IndexOf('\0');
                if (nul >= 0) trimmed = trimmed.Substring(0, nul);
                bool malformed = false;
                int star = trimmed.IndexOf('*');
                if (star >= 0 && star + 1 < trimmed.Length && trimmed[star + 1] != '.') malformed = true;
                var suggestions = trimmed.Length == 0 ? new List<string>() : new List<string>(Suggest(trimmed, registry));
                int shift = mat[at + 0x1E] | (mat[at + 0x1F] << 8);
                materials[i] = new OriginalMaterialTexture(i, name, texture, slots, members, suggestions, malformed,
                                                           shift);
            }
            return materials;
        }

        static bool containsIgnoreCase(List<string> list, string value)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], value, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>The 12 texture bytes as the original's C string: everything before the first NUL.</summary>
        static string RawTextureName(byte[] mat, int at)
        {
            var sb = new StringBuilder(MaterialTextureBytes);
            for (int i = 0; i < MaterialTextureBytes; i++)
            {
                byte b = mat[at + i];
                if (b == 0) break;
                sb.Append((char)b);
            }
            return sb.ToString();
        }

        /// <summary>
        /// The .TRC name table (`poolEnd` = u16 at +0x08: count, then 18-byte records char[16] + key) and
        /// the original loader's key -> .MAT index remap (FUN_00038B9F: mask the word to 15 bits, find
        /// the first record with that key, look the name up in the .MAT table; absent -> -1 / material 0).
        /// </summary>
        static Dictionary<int, int> ReadNameTable(byte[] trc, byte[] mat, OriginalMaterialTexture[] materials,
                                                  List<string> problems)
        {
            var map = new Dictionary<int, int>();
            if (trc.Length < 10) { problems.Add("TRC is shorter than its 10-byte header"); return map; }
            int poolEnd = trc[8] | (trc[9] << 8);
            if (poolEnd + 2 > trc.Length) { problems.Add("TRC pool end 0x" + poolEnd.ToString("x") + " is past EOF"); return map; }
            int count = trc[poolEnd] | (trc[poolEnd + 1] << 8);
            if (poolEnd + 2 + count * 18 > trc.Length)
            {
                problems.Add("TRC name table says " + count + " records, which does not fit");
                count = Math.Max(0, (trc.Length - poolEnd - 2) / 18);
            }
            for (int i = 0; i < count; i++)
            {
                int at = poolEnd + 2 + i * 18;
                int key = trc[at + 16] | (trc[at + 17] << 8);
                if (map.ContainsKey(key)) continue;      // FUN_00038C03 scans in order: the first match wins
                int material = FindMaterialByRawName(mat, materials.Length, trc, at);
                map[key] = material;
            }
            return map;
        }

        /// <summary>FUN_0001A024: 16 uppercase bytes, NUL-terminated then space-padded, compared to the .MAT names.</summary>
        public static int FindMaterialByRawName(byte[] mat, int materialCount, byte[] source, int sourceOffset)
        {
            var key = new byte[16];
            int written = 0;
            bool terminated = false;
            for (int i = 0; i < 16; i++)
            {
                byte b = source[sourceOffset + i];
                if (!terminated && b == 0) terminated = true;
                if (terminated) key[i] = 0x20;
                else { key[i] = Upper(b); written++; }
            }
            for (int m = 0; m < materialCount; m++)
            {
                int at = 4 + m * MaterialRecordBytes;
                bool equal = true;
                for (int i = 0; i < 16; i++)
                    if (key[i] != Upper(mat[at + i])) { equal = false; break; }
                if (equal) return m;
            }
            return -1;
        }

        static byte Upper(byte b) => b >= 0x61 && b <= 0x7A ? (byte)(b - 0x20) : b;

        sealed class BoxLists
        {
            public int FirstOffset;
            public int SecondOffset;
        }

        static BoxLists ReadBox(byte[] trc, int box, List<string> problems)
        {
            var result = new BoxLists();
            if (box < 0 || box + 8 > trc.Length) { problems.Add("TRC box 0x" + box.ToString("x") + " is outside the entry"); return result; }
            result.FirstOffset = trc[box + 4] | (trc[box + 5] << 8);
            result.SecondOffset = trc[box + 6] | (trc[box + 7] << 8);
            return result;
        }

        static void AppendPanels(List<OriginalPanelBinding> panels, int listOffset, TrackSlot slot, int slotIndex,
                                 int boxOffset, bool sceneryList, OriginalMaterialTexture[] materials,
                                 Dictionary<int, int> materialByKey, byte[] trc, List<string> problems)
        {
            if (listOffset == 0) return;
            if (listOffset + 2 > trc.Length)
            {
                problems.Add("panel list 0x" + listOffset.ToString("x") + " of box 0x" + boxOffset.ToString("x") + " is past EOF");
                return;
            }
            int count = trc[listOffset] | (trc[listOffset + 1] << 8);
            int at = listOffset + 2;
            int panelIndex = sceneryList ? CountPanels(trc, trc[boxOffset + 4] | (trc[boxOffset + 5] << 8)) : 0;
            for (int i = 0; i < count; i++)
            {
                if (at + 0x0C > trc.Length)
                {
                    problems.Add("panel list 0x" + listOffset.ToString("x") + " of box 0x" + boxOffset.ToString("x") + " runs past EOF");
                    return;
                }
                int kind = trc[at] | (trc[at + 1] << 8);
                int flags = trc[at + 8];
                int mode = trc[at + 9];
                int rawWord = trc[at + 0x0A] | (trc[at + 0x0B] << 8);
                bool wide = (kind & 0x8000) != 0;
                int corners = kind & 0x7FFF;
                int stride = wide ? 0x0C + corners * 6 : 0x0C + corners * 2;

                int key = rawWord & 0x7FFF;
                bool resolved;
                int material = MapMaterial(key, materialByKey, out resolved);
                string textureName = material < materials.Length ? materials[material].TextureName : "";
                string highDetail = material < materials.Length ? materials[material].HighDetail : null;

                bool gate = (flags & (sceneryList ? 0x15 : 0x05)) == 0;
                OriginalPanelPath path;
                string textureId = null;
                var note = new StringBuilder();
                if (!gate)
                {
                    path = OriginalPanelPath.Skipped;
                }
                else if (wide && highDetail != null)
                {
                    path = OriginalPanelPath.Texture;
                    textureId = highDetail;
                    if (mode != 0)
                        note.Append("wide panel with a resolved texture: +0x09 mode 0x").Append(mode.ToString("x2"))
                            .Append(" is not drawn (FUN_0003948C returns from the texture path before 0x3F2C8)");
                }
                else
                {
                    path = mode == 0 ? OriginalPanelPath.FlatFill : OriginalPanelPath.Mode;
                    if (wide && textureName.Length != 0)
                    {
                        note.Append("wide panel, material names texture '").Append(textureName)
                            .Append("' but the original's LOD loader resolves no archive entry (FUN_0001E2F3 slots all empty); ")
                            .Append("the original falls back to the fill path, +0x09 mode 0x").Append(mode.ToString("x2"));
                    }
                    else if (!wide && textureName.Length != 0 && mode == 0)
                    {
                        note.Append("flat panel (bit 15 clear) of a textured record '").Append(textureName)
                            .Append("': the original fills the record's ramp (FUN_00019E0D checks the panel's bit 15)");
                    }
                }
                if (!resolved && gate)
                    note.Append("material key 0x").Append(key.ToString("x")).Append(" does not resolve through the name table/.MAT: material 0");

                int noiseMask = 0;
                if (path == OriginalPanelPath.FlatFill || (path == OriginalPanelPath.Mode && mode < 0x80))
                {
                    int shift = material < materials.Length ? materials[material].Shift : 0;
                    if (shift > 0) noiseMask = (1 << (shift & 31)) - 1;
                    if (noiseMask > 0)
                        note.Append("material shift ").Append(shift)
                            .Append(": the walker fill is the procedural noise of FUN_000312D4 (fill mode 4, +0..")
                            .Append(noiseMask).Append(")");
                }

                panels.Add(new OriginalPanelBinding(slotIndex, slot.Offset, boxOffset, panelIndex, at, sceneryList,
                    kind, flags, mode, rawWord, key, material, resolved, wide, path, textureId, textureName,
                    note.ToString(), noiseMask));
                at += stride;
                panelIndex++;
            }
        }

        static int CountPanels(byte[] trc, int listOffset)
        {
            if (listOffset == 0 || listOffset + 2 > trc.Length) return 0;
            return trc[listOffset] | (trc[listOffset + 1] << 8);
        }

        static int MapMaterial(int key, Dictionary<int, int> materialByKey, out bool resolved)
        {
            int material;
            if (materialByKey.TryGetValue(key, out material) && material >= 0)
            {
                resolved = true;
                return material;
            }
            resolved = false;
            return 0;
        }

        static string Ascii(byte[] bytes, int at, int count)
        {
            var chars = new char[count];
            for (int i = 0; i < count; i++)
            {
                byte b = bytes[at + i];
                chars[i] = b == 0 ? ' ' : (char)b;
            }
            return new string(chars);
        }
    }
}
