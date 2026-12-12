// The mixer's two exposed volumes, so a settings screen can drive them later without the Mixer
// window: `Sound` and `Music` are the groups `SceneBuilder` routes the game's sources into, and a
// group's volume parameter is only addressable by name once it is exposed.
//
// The exposure list is edited in the asset's own text: its `guid` is a hash-typed serialised field
// that the SerializedObject API writes back empty, and this asset has exactly one of those.  The
// file is otherwise untouched, and the pass is idempotent (docs/race-screen.md section 15).
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;

namespace Slipstream.Editor
{
    public static class MixerSetup
    {
        /// <summary>The mixer every scene's sources play into (`Assets/Audio/MainMixer.mixer`).</summary>
        public const string MixerAssetPath = SceneBuilder.MixerAssetPath;

        /// <summary>The exposed parameter names: each is the name of a group plus "Volume".</summary>
        public static readonly string[] Parameters = { "MusicVolume", "SoundVolume" };

        [MenuItem("Slipstream/Expose the mixer's group volumes")]
        public static void ExposeGroupVolumes()
        {
            if (!File.Exists(MixerAssetPath))
            {
                Debug.LogError("Slipstream: no mixer at " + MixerAssetPath);
                return;
            }

            var lines = new List<string>(File.ReadAllLines(MixerAssetPath));
            List<Entry> entries = ReadExposed(lines, out int header, out int end);
            int changed = 0;

            foreach (string parameter in Parameters)
            {
                string guid = VolumeGuid(parameter);
                if (guid == null) continue;
                int existing = entries.FindIndex(e => e.Name == parameter);
                if (existing >= 0)
                {
                    if (entries[existing].Guid == guid) continue;
                    entries[existing] = new Entry(parameter, guid);
                }
                else
                {
                    entries.Add(new Entry(parameter, guid));
                }
                changed++;
            }

            if (changed == 0)
            {
                Debug.Log("Slipstream: " + MixerAssetPath + " already exposes " + string.Join(", ", Parameters));
                return;
            }

            lines.RemoveRange(header, end - header);
            lines.Insert(header, "  m_ExposedParameters:");
            for (int i = 0; i < entries.Count; i++)
            {
                lines.Insert(header + 1 + i * 2, "  - guid: " + entries[i].Guid);
                lines.Insert(header + 2 + i * 2, "    name: " + entries[i].Name);
            }

            File.WriteAllLines(MixerAssetPath, lines);
            AssetDatabase.ImportAsset(MixerAssetPath, ImportAssetOptions.ForceUpdate);
            Debug.Log("Slipstream: " + MixerAssetPath + " exposes " + string.Join(", ", Parameters) +
                      " (" + changed + " written)");
        }

        /// <summary>True when the mixer answers to a parameter name - what a settings screen will ask.</summary>
        public static bool Exposed(string parameter)
        {
            var mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(MixerAssetPath);
            return mixer != null && mixer.GetFloat(parameter, out float _);
        }

        struct Entry
        {
            public Entry(string name, string guid) { Name = name; Guid = guid; }
            public string Name;
            public string Guid;
        }

        /// <summary>The exposure list as it stands: its entries and the line range they occupy.</summary>
        static List<Entry> ReadExposed(List<string> lines, out int header, out int end)
        {
            string keyword = "  m_ExposedParameters:";
            header = lines.FindIndex(l => l.TrimEnd() == keyword || l.TrimEnd() == keyword + " []");
            if (header < 0) throw new InvalidDataException(MixerAssetPath + ": no m_ExposedParameters");

            var entries = new List<Entry>();
            end = header + 1;
            while (end + 1 < lines.Count && lines[end].StartsWith("  - guid:"))
            {
                string guid = lines[end].Substring("  - guid:".Length).Trim();
                string name = lines[end + 1].Trim();
                if (name.StartsWith("name:")) name = name.Substring("name:".Length).Trim();
                entries.Add(new Entry(name, guid));
                end += 2;
            }
            return entries;
        }

        /// <summary>
        /// The `m_Volume` GUID of the group a parameter names ("SoundVolume" -> "Sound").  That GUID is
        /// the parameter id a snapshot stores, and it is what the exposure list has to carry.
        /// </summary>
        static string VolumeGuid(string parameter)
        {
            string groupName = parameter.Substring(0, parameter.Length - "Volume".Length);
            string text = File.ReadAllText(MixerAssetPath);
            int at = text.IndexOf("AudioMixerGroupController:", System.StringComparison.Ordinal);
            while (at >= 0)
            {
                int end = text.IndexOf("\n--- ", at + 1, System.StringComparison.Ordinal);
                string block = end < 0 ? text.Substring(at) : text.Substring(at, end - at);
                if (block.Contains("\n  m_Name: " + groupName + "\n"))
                {
                    int volume = block.IndexOf("\n  m_Volume: ", System.StringComparison.Ordinal);
                    if (volume >= 0)
                    {
                        int start = volume + "\n  m_Volume: ".Length;
                        int stop = block.IndexOf('\n', start);
                        return block.Substring(start, (stop < 0 ? block.Length : stop) - start).Trim();
                    }
                }
                at = end < 0
                    ? -1
                    : text.IndexOf("AudioMixerGroupController:", end + 1, System.StringComparison.Ordinal);
            }
            Debug.LogError("Slipstream: " + MixerAssetPath + " has no \"" + groupName + "\" group");
            return null;
        }
    }
}
