using System;
using System.Collections.Generic;
using System.IO;
using Slipstream.Content;
using Xunit;

namespace ContentTests
{
    /// <summary>
    /// The `.ART` decode (docs/formats/art.md).  The structural proof is the file itself: every one of
    /// the 253 names in the eleven entries resolves to an entry of the shipped archive, and the node
    /// sizes tile each file exactly to EOF.  The state proof is the guest dump: the game's own copy of
    /// each entry is compared byte for byte, and the decode of the dumped bytes is compared with the
    /// decode of the file.
    /// </summary>
    public class ArtTests
    {
        static byte[] Art(string name)
        {
            string archive = TestContent.Archive();
            return archive == null ? null : TestContent.ReadEntry(archive, name, ".ART");
        }

        static ArtFile Model(string name)
        {
            var parsed = ArtFile.Parse(Art(name), name + ".ART");
            Assert.True(parsed.Ok, parsed.Problem?.ToString());
            return parsed.Value;
        }

        static string ArtDumpPath()
        {
            string path = Environment.GetEnvironmentVariable("SLIP_ART_DUMP");
            if (string.IsNullOrEmpty(path))
                path = Path.Combine(TestContent.RepoRoot(), "build32", "art_dump.bin");
            return File.Exists(path) ? path : null;
        }

        [Fact]
        public void Racer0HasTheMeasuredTree()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var art = Model("RACER0");
            Assert.Equal(0x7F8, art.Size);
            Assert.Equal(ArtFile.ExpectedWord00, art.Word00);
            Assert.Equal(-1, art.Word24);
            Assert.Equal(ArtFile.HeaderBytes, art.RootOffset);
            Assert.Equal(new[] { -2999, -880, -4472, 3000, 880, 4472 }, art.Bounds);

            Assert.Equal("main", art.Root.Tag);
            Assert.Equal(4, art.Nodes.Count);
            Assert.Equal(new[] { 0x58, 0x288, 0x458, 0x628 }, Offsets(art.Nodes));
            Assert.Equal(new[] { "main", "fan1", "shld", "drv1" }, Tags(art.Nodes));
            Assert.Equal(new[] { 0, 12, 12, 12 }, Kinds(art.Nodes));
            Assert.Equal(new[] { 0x230, 0x1D0, 0x1D0, 0x1D0 }, Spans(art.Nodes));

            // the tree: main has two sub-parts (fan1, shld) because shld's +0x08 closes the list by
            // pointing back at fan1 (the walker's 0x1207E guard), and drv1 hangs off shld
            Assert.Equal(0x288, art.Root.ChildOffset);
            Assert.Equal(0, art.Root.SiblingOffset);
            Assert.Equal(new[] { "fan1", "shld" }, Tags(art.Root.Children));
            Assert.Empty(art.Root.Children[0].Children);
            Assert.Equal(new[] { "drv1" }, Tags(art.Root.Children[1].Children));
            Assert.Equal(0x458, art.Nodes[1].SiblingOffset);
            Assert.Equal(art.Root.ChildOffset, art.Nodes[2].SiblingOffset);
            Assert.Equal(0, art.Nodes[3].SiblingOffset);

            var main = art.Root;
            Assert.Equal(new ArtPoint(0, 0, 0), main.Position);
            Assert.Equal(new ArtPoint(0, 48, -2300), art.Nodes[1].Position);
            Assert.Equal(new ArtPoint(0, 304, 844), art.Nodes[2].Position);
            Assert.Equal(new ArtPoint(0, 242, 0), art.Nodes[3].Position);

            // bank 1: the six body meshes; bank 2: the three s/ss/sd meshes
            Assert.Equal(8, main.Meshes.Count);
            Assert.Equal(new[]
            {
                "Racer0.Shp", "Racer0a.Shp", "Racer0b.Shp", "Racer0c.Shp", "Racer0d.Shp", "Racer0e.Shp",
                "", "",
            }, Names(main.Meshes));
            Assert.Equal(new[] { "RACER0", "RACER0A", "RACER0B", "RACER0C", "RACER0D", "RACER0E", "", "" },
                         MeshNames(main.Meshes));
            Assert.Equal(new[] { "Racer0s.Shp", "Racer0ss.Shp", "Racer0sd.Shp", "", "", "", "", "" },
                         Names(main.Meshes2));

            // the two positioned banks: the eight fragments, 4 + 4
            Assert.Equal(new[] { "R0frg00.SHP", "R0frg01.SHP", "R0frg02.SHP", "R0frg03.SHP" }, Names(main.Parts));
            Assert.Equal(new[] { "R0frg50.SHP", "R0frg51.SHP", "R0frg52.SHP", "R0frg53.SHP" }, Names(main.Parts2));
            foreach (var part in main.Parts) Assert.Equal(0x12, part.Word0C);
            Assert.Equal(new ArtPoint(3406, 3406, 3406), main.Parts[0].Position);
            Assert.Equal(new ArtPoint(-95, -95, -95), main.Parts[1].Position);

            // the tail: five named mounts and one empty slot
            Assert.Equal(6, main.Mounts.Count);
            Assert.Equal(new[] { "lasl", "lasr", "weap", "head", "smok", "" }, Tags(main.Mounts));
            Assert.Equal(new ArtPoint(-3382, -864, 144), main.Mounts[0].Position);
            Assert.Equal(new ArtPoint(3382, -864, 144), main.Mounts[1].Position);
            Assert.Equal(new ArtPoint(0, -1580, -368), main.Mounts[2].Position);
            Assert.Equal(new ArtPoint(0, 546, 1056), main.Mounts[3].Position);
            Assert.Equal(new ArtPoint(-454, -168, -5400), main.Mounts[4].Position);
            Assert.Equal("HEAD", ArtFile.FindMount(main, "head").Tag.ToUpperInvariant());

            // the node's own bytes come back verbatim
            byte[] node = art.NodeBytes(main);
            Assert.Equal(main.Bytes, node.Length);
            Assert.Equal((byte)'n', node[0]);                        // the tag is stored back to front
            Assert.Equal(0x288, BitConverter.ToInt32(node, 4));
        }

        [Fact]
        public void Racer8HasFourJetPodsAndTilesExactly()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var art = Model("RACER8");
            Assert.Equal(0x1848, art.Size);
            Assert.Equal(13, art.Nodes.Count);

            // main's six sub-parts are one closed list: jet1, shl1, shl2, jet2, jet3, jet4, and jet4
            // points back at jet1.  Each of them carries its own child (the fan or the driver).
            Assert.Equal(6, art.Root.Children.Count);
            Assert.Equal(new[] { "jet1", "shl1", "shl2", "jet2", "jet3", "jet4" }, Tags(art.Root.Children));
            Assert.Equal(new[] { "fan1", "drv1", "drv2", "fan2", "fan3", "fan4" },
                         Tags(Tails(art.Root.Children)));
            Assert.Equal(art.Root.ChildOffset, art.Root.Children[5].SiblingOffset);

            // the pod positions mirror left/right about x
            Assert.Equal(new ArtPoint(3226, -991, 2476), art.Root.Children[0].Position);
            Assert.Equal(new ArtPoint(-3226, -991, 2476), art.Root.Children[3].Position);

            // every node's span ends exactly where the next one starts, and the last ends at EOF
            var byOffset = new SortedDictionary<int, ArtNode>();
            foreach (var node in art.Nodes) byOffset[node.Offset] = node;
            int expected = ArtFile.HeaderBytes;
            int total = 0;
            foreach (var node in byOffset.Values)
            {
                Assert.Equal(expected, node.Offset);
                expected += node.Bytes;
                total += node.Bytes;
            }
            Assert.Equal(art.Size, expected);
            Assert.Equal(art.Size - ArtFile.HeaderBytes, total);
        }

        [Fact]
        public void DroneIsASingleNode()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var art = Model("DRONE");
            Assert.Equal(0x228, art.Size);
            Assert.Single(art.Nodes);
            Assert.Equal("main", art.Root.Tag);
            Assert.Empty(art.Root.Children);
            Assert.Empty(art.Root.Mounts);
            Assert.Equal(new ArtPoint(-5632, -1792, -5632), new ArtPoint(art.Bounds[0], art.Bounds[1], art.Bounds[2]));
            Assert.Equal(new ArtPoint(5632, 1792, 5632), new ArtPoint(art.Bounds[3], art.Bounds[4], art.Bounds[5]));
            Assert.Equal(new[] { "Drone.Shp", "Drone.Shp", "Drone.Shp", "Dronea.Shp", "Dronea.Shp", "Dronea.Shp", "", "" },
                         Names(art.Root.Meshes));
            Assert.Equal(new[] { "Drones.Shp", "Drones.Shp", "Droness.Shp", "", "", "", "", "" },
                         Names(art.Root.Meshes2));
            Assert.Equal(8, art.Root.Parts.Count + art.Root.Parts2.Count);
        }

        [Fact]
        public void EveryEntryIsSelfConsistent()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            using (var res = ResArchive.Open(archive).Value)
            {
                int entries = 0, nodes = 0, names = 0, parts = 0, mounts = 0;
                foreach (var entry in res.Entries)
                {
                    if (!string.Equals(entry.Extension, ".ART", StringComparison.OrdinalIgnoreCase)) continue;

                    byte[] bytes = res.Read(entry).Value;
                    var parsed = ArtFile.Parse(bytes, entry.FileName);
                    Assert.True(parsed.Ok, entry.FileName + ": " + parsed.Problem);
                    var art = parsed.Value;

                    Assert.Equal(ArtFile.ExpectedWord00, art.Word00);
                    Assert.Equal(bytes.Length, art.Size);
                    Assert.Equal(ArtFile.HeaderBytes, art.RootOffset);
                    Assert.Equal(-1, art.Word24);
                    Assert.Equal(12, art.Parameters.Count);
                    Assert.Equal("main", art.Root.Tag);

                    // the box is centred: min = -max on five of the six words for every racer
                    Assert.True(art.Bounds[0] <= art.Bounds[3]);
                    Assert.True(art.Bounds[1] <= art.Bounds[4]);
                    Assert.True(art.Bounds[2] <= art.Bounds[5]);

                    // every node's span fits, the spans tile the file, and the tree is acyclic
                    var byOffset = new SortedDictionary<int, ArtNode>();
                    foreach (var node in art.Nodes)
                    {
                        Assert.False(byOffset.ContainsKey(node.Offset), entry.FileName + ": node repeated");
                        byOffset[node.Offset] = node;
                    }
                    int expected = ArtFile.HeaderBytes;
                    foreach (var node in byOffset.Values)
                    {
                        Assert.Equal(expected, node.Offset);
                        expected += node.Bytes;
                        Assert.InRange(node.Kind, 0, 12);
                        Assert.Equal(0, node.Kind % 4);
                        Assert.NotEmpty(node.Tag);
                        foreach (var mount in node.Mounts)
                            Assert.True(mount.Tag.Length <= 4);
                    }
                    Assert.Equal(art.Size, expected);

                    foreach (var node in art.Nodes)
                    {
                        Assert.Equal(8, node.Meshes.Count);
                        Assert.Equal(8, node.Meshes2.Count);
                        Assert.Equal(4, node.Parts.Count);
                        Assert.Equal(4, node.Parts2.Count);

                        foreach (var reference in All(node))
                        {
                            if (reference.Name.Length == 0) continue;
                            names++;
                            Assert.True(res.Find(reference.MeshName, ".SHP") != null,
                                entry.FileName + ": '" + reference.Name + "' names no archive entry");
                        }
                        foreach (var part in node.Parts)
                        {
                            if (part.Name.Length == 0) continue;
                            parts++;
                            Assert.Equal(0x12, part.Word0C);
                        }
                        foreach (var part in node.Parts2)
                        {
                            if (part.Name.Length == 0) continue;
                            parts++;
                            Assert.Equal(0x12, part.Word0C);
                        }
                        mounts += node.Mounts.Count;
                    }

                    entries++;
                    nodes += art.Nodes.Count;
                }

                Assert.Equal(11, entries);
                Assert.Equal(47, nodes);
                Assert.Equal(165, names);          // the 8 + 8 + 4 + 4 slots hold 253 names, 88 of which
                Assert.Equal(88, parts);           // are the positioned records counted separately
                Assert.Equal(60, mounts);
                Console.WriteLine(entries + " models: " + nodes + " nodes, " + (names + parts) + " names, " +
                                  parts + " positioned parts, " + mounts + " mount records");
            }
        }

        [Fact]
        public void EveryRacersMountsAreMirroredAndCentred()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            for (int i = 0; i < 10; i++)
            {
                var art = Model("RACER" + i);
                var main = art.Root;

                var left = ArtFile.FindMount(main, "lasl");
                var right = ArtFile.FindMount(main, "lasr");
                Assert.NotNull(left);
                Assert.NotNull(right);
                Assert.Equal(-left.Position.X, right.Position.X);
                Assert.Equal(left.Position.Y, right.Position.Y);
                Assert.Equal(left.Position.Z, right.Position.Z);
                Assert.True(left.Position.X < 0);

                Assert.Equal(0, ArtFile.FindMount(main, "weap").Position.X);
                Assert.Equal(0, ArtFile.FindMount(main, "head").Position.X);
                Assert.Equal("", main.Mounts[5].Tag);              // the sixth slot is unused
                Assert.Equal(new ArtPoint(0, 0, 0), main.Mounts[5].Position);
            }
        }

        /// <summary>
        /// The state half: the game's own copy of each entry (an attract race loads all eleven - RACER0
        /// lands at 0x8BEC18) is compared byte for byte, and the decode of those dumped bytes is compared
        /// with the decode of the file, node by node.
        /// </summary>
        [Fact]
        public void DecodedModelEqualsTheGuestDump()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            string dumpPath = ArtDumpPath();
            if (dumpPath == null)
            {
                Console.WriteLine("build32/art_dump.bin (or SLIP_ART_DUMP) is absent; the state half of the " +
                                  ".ART proof is skipped");
                return;
            }

            byte[] dump = File.ReadAllBytes(dumpPath);
            int compared = 0;
            var names = new[] { "RACER0", "RACER1", "RACER2", "RACER3", "RACER4", "RACER5", "RACER6", "RACER7",
                                "RACER8", "RACER9", "DRONE" };
            foreach (string name in names)
            {
                byte[] bytes = Art(name);
                var art = ArtFile.Parse(bytes, name + ".ART");
                Assert.True(art.Ok, name + ": " + art.Problem);

                int at = FindModel(dump, bytes);
                if (at < 0)
                {
                    Console.WriteLine(name + ".ART is not in " + dumpPath);
                    continue;
                }

                for (int i = 0; i < bytes.Length; i++)
                    Assert.True(bytes[i] == dump[at + i],
                        name + ": byte 0x" + i.ToString("x") + " of the in-RAM copy differs from the file");

                var copy = new byte[bytes.Length];
                Array.Copy(dump, at, copy, 0, copy.Length);
                var runtime = ArtFile.Parse(copy, name + ".ART (guest copy)");
                Assert.True(runtime.Ok, name + " (guest copy): " + runtime.Problem);
                AssertSame(art.Value, runtime.Value);
                compared++;
            }

            Assert.Equal(11, compared);
            Console.WriteLine(compared + " models compared byte for byte against " + dumpPath);
        }

        static void AssertSame(ArtFile file, ArtFile copy)
        {
            Assert.Equal(file.Nodes.Count, copy.Nodes.Count);
            for (int i = 0; i < file.Nodes.Count; i++)
            {
                var a = file.Nodes[i];
                var b = copy.Nodes[i];
                Assert.Equal(a.Offset, b.Offset);
                Assert.Equal(a.Tag, b.Tag);
                Assert.Equal(a.Kind, b.Kind);
                Assert.Equal(a.Position, b.Position);
                Assert.Equal(a.Children.Count, b.Children.Count);
                Assert.Equal(Names(a.Meshes), Names(b.Meshes));
                Assert.Equal(Names(a.Meshes2), Names(b.Meshes2));
                Assert.Equal(Names(a.Parts), Names(b.Parts));
                Assert.Equal(Names(a.Parts2), Names(b.Parts2));
                Assert.Equal(a.Mounts.Count, b.Mounts.Count);
                for (int m = 0; m < a.Mounts.Count; m++)
                {
                    Assert.Equal(a.Mounts[m].Tag, b.Mounts[m].Tag);
                    Assert.Equal(a.Mounts[m].Position, b.Mounts[m].Position);
                }
            }
        }

        /// <summary>The dump offset of the copy of <paramref name="bytes"/>, or -1.</summary>
        static int FindModel(byte[] dump, byte[] bytes)
        {
            int size = BitConverter.ToInt32(bytes, 0x1C);
            if (size != bytes.Length) return -1;
            for (int at = 0; at + size <= dump.Length; at++)
            {
                if (BitConverter.ToInt32(dump, at) != ArtFile.ExpectedWord00) continue;
                if (BitConverter.ToInt32(dump, at + 0x1C) != size) continue;
                if (BitConverter.ToInt32(dump, at + 0x20) != ArtFile.HeaderBytes) continue;
                bool same = true;
                for (int i = 0; i < 0x20 && same; i++) same = dump[at + i] == bytes[i];
                if (same) return at;
            }
            return -1;
        }

        [Fact]
        public void RejectionsAreNamed()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            byte[] good = Art("DRONE");
            Assert.True(ArtFile.Parse(good, "DRONE.ART").Ok);

            Assert.Equal(ContentError.TooShort, ArtFile.Parse(new byte[8], "tiny").Problem.Code);

            var badWord = Copy(good);
            BitConverter.GetBytes(0x13).CopyTo(badWord, 0x00);
            Assert.Equal(ContentError.BadHeader, ArtFile.Parse(badWord, "word").Problem.Code);

            var badSize = Copy(good);
            BitConverter.GetBytes(0x229).CopyTo(badSize, 0x1C);
            Assert.Equal(ContentError.SizeMismatch, ArtFile.Parse(badSize, "size").Problem.Code);

            var badRoot = Copy(good);
            BitConverter.GetBytes(good.Length + 8).CopyTo(badRoot, 0x20);
            Assert.Equal(ContentError.BadHeader, ArtFile.Parse(badRoot, "root").Problem.Code);

            var badMounts = Copy(good);
            BitConverter.GetBytes(0x100).CopyTo(badMounts, ArtFile.HeaderBytes + ArtFile.NodeMountCountAt);
            Assert.Equal(ContentError.BadHeader, ArtFile.Parse(badMounts, "mounts").Problem.Code);

            var badName = Copy(good);
            badName[ArtFile.HeaderBytes + 0x1C] = 0x01;          // not printable
            Assert.Equal(ContentError.BadFormat, ArtFile.Parse(badName, "name").Problem.Code);

            var longName = Copy(good);
            for (int i = 0; i < 12; i++) longName[ArtFile.HeaderBytes + 0x1C + i] = (byte)'A';
            Assert.Equal(ContentError.BadFormat, ArtFile.Parse(longName, "long").Problem.Code);
        }

        static ArtPoint[] Positions(ArtNode[] nodes)
        {
            var positions = new ArtPoint[nodes.Length];
            for (int i = 0; i < nodes.Length; i++) positions[i] = nodes[i].Position;
            return positions;
        }

        static ArtNode[] Tails(IReadOnlyList<ArtNode> nodes)
        {
            var tails = new List<ArtNode>();
            foreach (var node in nodes) tails.AddRange(node.Children);
            return tails.ToArray();
        }

        static IEnumerable<ArtMeshReference> All(ArtNode node)
        {
            foreach (var reference in node.Meshes) yield return reference;
            foreach (var reference in node.Meshes2) yield return reference;
        }

        static int[] Offsets(IReadOnlyList<ArtNode> nodes)
        {
            var values = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) values[i] = nodes[i].Offset;
            return values;
        }

        static int[] Kinds(IReadOnlyList<ArtNode> nodes)
        {
            var values = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) values[i] = nodes[i].Kind;
            return values;
        }

        static int[] Spans(IReadOnlyList<ArtNode> nodes)
        {
            var values = new int[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) values[i] = nodes[i].Bytes;
            return values;
        }

        static string[] Tags(IReadOnlyList<ArtNode> nodes)
        {
            var values = new string[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) values[i] = nodes[i].Tag;
            return values;
        }

        static string[] Tags(IReadOnlyList<ArtMount> mounts)
        {
            var values = new string[mounts.Count];
            for (int i = 0; i < mounts.Count; i++) values[i] = mounts[i].Tag;
            return values;
        }

        static string[] Names(IReadOnlyList<ArtMeshReference> slots)
        {
            var values = new string[slots.Count];
            for (int i = 0; i < slots.Count; i++) values[i] = slots[i].Name;
            return values;
        }

        static string[] MeshNames(IReadOnlyList<ArtMeshReference> slots)
        {
            var values = new string[slots.Count];
            for (int i = 0; i < slots.Count; i++) values[i] = slots[i].MeshName;
            return values;
        }

        static string[] Names(IReadOnlyList<ArtPart> slots)
        {
            var values = new string[slots.Count];
            for (int i = 0; i < slots.Count; i++) values[i] = slots[i].Name;
            return values;
        }

        static byte[] Copy(byte[] bytes)
        {
            var copy = new byte[bytes.Length];
            Array.Copy(bytes, copy, bytes.Length);
            return copy;
        }

        /// <summary>
        /// The assembly (docs/assemblies.md): every mesh the model places, in tree order, at its world
        /// position - the node's offset accumulated down the path plus the slot's own.  `RACER0` places
        /// 9 bank-1/2 meshes, 8 fragments and 6 mounts; they sit where the tree puts them.
        /// </summary>
        [Fact]
        public void Racer0AssemblesIntoSeventeenPlacementsAndSixMounts()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            var assembly = ArtAssembly.Create(Model("RACER0"));
            Assert.Equal(4, assembly.NodeCount);
            Assert.Equal(3, assembly.Depth);                 // main/shld/drv1
            Assert.Equal(21, assembly.Placements.Count);     // 17 on main (6 + 3 names, 4 + 4 positioned),
                                                            //   fan1 2, shld 1, drv1 1
            Assert.Equal(6, assembly.Mounts.Count);

            var fan = Find(assembly, "RACER0F0");
            Assert.Equal("main/fan1", fan.NodePath);
            Assert.Equal(0, fan.X);
            Assert.Equal(48, fan.Y);
            Assert.Equal(-2300, fan.Z);

            // the driver hangs off the shield, so its world position is the sum of the two offsets
            var driver = Find(assembly, "RACER0H");
            Assert.Equal("main/shld/drv1", driver.NodePath);
            Assert.Equal(0, driver.X);
            Assert.Equal(304 + 242, driver.Y);
            Assert.Equal(844 + 0, driver.Z);

            // a positioned bank adds the slot's own offset to the node's
            var fragment = Find(assembly, "R0FRG50");
            Assert.Equal(4, fragment.Bank);
            Assert.Equal(0, fragment.Slot);
            Assert.Equal(-757, fragment.X);
            Assert.Equal(93, fragment.Y);
            Assert.Equal(-1664, fragment.Z);

            var lasl = Check(assembly, "lasl");
            var lasr = Check(assembly, "lasr");
            Assert.Equal(-lasl.X, lasr.X);
            Assert.Equal(lasl.Y, lasr.Y);
            Assert.Equal(lasl.Z, lasr.Z);
            Assert.True(assembly.Mounts[5].IsEmpty, "the sixth mount slot is an empty record");

            Assert.Equal(-3382, lasl.X);
            Assert.Equal(-864, lasl.Y);
            Assert.Equal(144, lasl.Z);
        }

        /// <summary>
        /// Every model assembles, and the totals are the measured ones: 47 nodes, 253 names, 60 mounts
        /// over the eleven entries (art.md), now with world positions attached to each.
        /// </summary>
        [Fact]
        public void EveryModelAssembles()
        {
            string archive = TestContent.Archive();
            if (TestContent.Skipped(archive)) return;

            int nodes = 0, placements = 0, mounts = 0;
            foreach (string name in new[] { "RACER0", "RACER1", "RACER2", "RACER3", "RACER4", "RACER5",
                                            "RACER6", "RACER7", "RACER8", "RACER9", "DRONE" })
            {
                var assembly = ArtAssembly.Create(Model(name));
                nodes += assembly.NodeCount;
                placements += assembly.Placements.Count;
                mounts += assembly.Mounts.Count;

                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var placement in assembly.Placements)
                    Assert.True(seen.Add(placement.NodePath + "|" + placement.Bank + "|" + placement.Slot),
                                name + ": two placements share a node, bank and slot - the identity is not unique");
            }

            Assert.Equal(47, nodes);
            Assert.Equal(253, placements);
            Assert.Equal(60, mounts);
        }

        static AssemblyPlacement Find(ArtAssembly assembly, string meshName)
        {
            foreach (var placement in assembly.Placements)
                if (string.Equals(placement.MeshName, meshName, StringComparison.OrdinalIgnoreCase))
                    return placement;
            throw new Xunit.Sdk.XunitException(meshName + " is not placed by the assembly");
        }

        static AssemblyMount Check(ArtAssembly assembly, string tag)
        {
            foreach (var mount in assembly.Mounts)
                if (string.Equals(mount.Tag, tag, StringComparison.OrdinalIgnoreCase)) return mount;
            throw new Xunit.Sdk.XunitException("no mount '" + tag + "' in the assembly");
        }
    }
}