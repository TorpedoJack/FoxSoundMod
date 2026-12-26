using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Audio.Data;
using EFT;
using SPTushonka.Reflection.Patching;

namespace SoundReplacer
{
    /// <summary>
    /// The rattle of raising the sights: aiming\{the game's clip name}.wav, for example aim_on_riffle_01.wav (the game's spelling).
    /// The game has one set for each kind of gun (riffle, smg, machinegun, pistol), shared by everyone, so the sets are
    /// changed in memory for everyone.
    /// </summary>
    internal static class AimingSounds
    {
        private static readonly Dictionary<string, Sound> Sounds = new(StringComparer.OrdinalIgnoreCase);
        private static readonly List<SoundBankWithSettings> Edited = new();
        private static readonly HashSet<string> Reported = new();

        public static void Load(string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }
            foreach (var file in Directory.GetFiles(path, "*.wav"))
            {
                var name = Path.GetFileNameWithoutExtension(file);
                try
                {
                    // Not Sound.FromFiles: each clip must keep its own name, it is found by it.
                    Sounds[name] = new Sound(name, WavFile.Load(file));
                }
                catch (Exception ex)
                {
                    Plugin.Logger.LogError($"[aiming] {name}.wav could not be read: {ex.Message}");
                }
            }
            if (Sounds.Count > 0)
            {
                Plugin.Logger.LogInfo($"[aiming] loaded {Sounds.Count} sounds");
            }
        }

        /// <summary>Called for every gun that is set up, because the game can load the sets again between raids.</summary>
        public static void ApplyTo(SoundBankWithSettings bank)
        {
            if (Sounds.Count == 0 || bank == null)
            {
                return;
            }
            Edited.RemoveAll(known => known == null);
            if (!Edited.Exists(known => known == bank))
            {
                Edited.Add(bank);
                var replaced = Replace(bank);
                if (Reported.Add(bank.name))
                {
                    Plugin.Logger.LogInfo($"[aiming] {bank.name}: {replaced} of {bank.Clips?.Count ?? 0} sounds replaced");
                }
            }
        }

        /// <summary>
        /// After an audio engine reset. Call it after Sound.RemakeAll and before the old clips are destroyed, because they
        /// are found by their name.
        /// </summary>
        public static void Refresh()
        {
            Edited.RemoveAll(bank => bank == null);
            Edited.ForEach(bank => Replace(bank));
        }

        private static int Replace(SoundBankWithSettings bank)
        {
            var clips = bank.Clips;
            var replaced = 0;
            for (var i = 0; clips != null && i < clips.Count; i++)
            {
                if (clips[i] != null && Sounds.TryGetValue(clips[i].name, out var sound))
                {
                    clips[i] = sound.GetClip();
                    replaced++;
                }
            }
            if (replaced > 0)
            {
                bank.ResetData(); // the game plays from a second list, which this fills again
            }
            return replaced;
        }
    }

    /// <summary>InitInternal is where a gun gets the set for its kind.</summary>
    public class AimingSoundPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(WeaponSoundPlayer).GetMethod("InitInternal",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly);

        [PatchPostfix]
        private static void Postfix(WeaponSoundPlayer __instance)
        {
            try
            {
                AimingSounds.ApplyTo(__instance._aimingSoundsBank);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"aiming sounds could not be replaced: {ex}");
            }
        }
    }
}
