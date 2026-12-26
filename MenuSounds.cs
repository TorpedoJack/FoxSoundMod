using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using EFT.UI;
using SPTushonka.Reflection.Patching;

namespace SoundReplacer
{
    /// <summary>Replacement menu sounds: ui\{EUISoundType name}_{number}.wav</summary>
    internal static class MenuSounds
    {
        private static readonly Dictionary<EUISoundType, List<Sound>> Sounds = new();
        private static readonly HashSet<EUISoundType> Reported = new();
        private static readonly Random Random = new();

        public static void Load(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }
            foreach (var file in Directory.GetFiles(path, "*.wav"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                var key = Regex.Replace(name, "_[0-9]+$", "");
                if (key.Length == 0 || !char.IsLetter(key[0]) || !Enum.TryParse<EUISoundType>(key, true, out var type))
                {
                    Plugin.Logger.LogWarning($"[ui] {name}.wav ignored: the game has no menu sound with that name");
                    continue;
                }
                try
                {
                    var wav = WavFile.Load(file);
                    if (!Sounds.TryGetValue(type, out var list))
                    {
                        Sounds[type] = list = new List<Sound>();
                    }
                    list.Add(new Sound(name, wav));
                    Plugin.Logger.LogInfo($"[ui] loaded {name}.wav ({wav.Seconds:0.00} s)");
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError($"[ui] {name}.wav could not be read: {ex.Message}");
                }
            }
        }

        /// <summary>True if a custom sound was played instead of the original.</summary>
        public static bool TryPlay(GUISounds player, EUISoundType type)
        {
            var custom = Sounds.TryGetValue(type, out var list);
            if (Reported.Add(type))
            {
                Plugin.Logger.LogInfo($"[ui] menu sound in use: {type}{(custom ? " (custom)" : "")}");
            }
            if (!custom)
            {
                return false;
            }
            // The same source and volume channel the game uses, so the interface volume setting still applies.
            var source = player._uiAudioSource;
            var group = player._uiMixerGroup;
            var clip = list[Random.Next(list.Count)].GetClip();
            if (source == null || clip == null)
            {
                return false;
            }
            if (group != null && source.outputAudioMixerGroup != group)
            {
                source.outputAudioMixerGroup = group;
            }
            source.PlayOneShot(clip);
            return true;
        }
    }

    /// <summary>
    /// Not UISoundsWrapper.GetUIClip: the compiler copied that method into PlayUISound, so a hook on it never fires.
    /// </summary>
    public class MenuSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GUISounds).GetMethod(nameof(GUISounds.PlayUISound), BindingFlags.Instance | BindingFlags.Public);

        [PatchPrefix]
        private static bool Prefix(GUISounds __instance, EUISoundType soundType)
        {
            try
            {
                return !MenuSounds.TryPlay(__instance, soundType);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"menu sound {soundType} could not be replaced: {ex}");
                return true;
            }
        }
    }
}
