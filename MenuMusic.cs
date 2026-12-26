using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using BepInEx.Unity.IL2CPP;
using EFT.UI;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Il2Cpp;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using Object = UnityEngine.Object;

namespace SoundReplacer
{
    /// <summary>
    /// Replacement menu music: every music\*.wav, in random order. A track takes about 20 MB of memory per minute, so
    /// only the playing one is loaded, the next one shortly before it is needed, and none during a raid.
    /// Files are read in the background and handed to the game in small pieces, so the menu does not freeze.
    /// </summary>
    internal static class MenuMusic
    {
        private const float LoadNextBefore = 30f; // seconds before the end of the playing track

        private static readonly List<string> Files = new();
        private static readonly Queue<string> Order = new();
        private static readonly System.Random Random = new();

        private static GUISounds _player;
        private static AudioClip _current; // the track the game was given last
        private static AudioClip _next;    // loaded, not played yet
        private static MusicReader _reader;
        private static AudioClip _filling;
        private static string _lastFile;
        private static bool _waiting;      // the game asked for music and gets it as soon as a track is loaded
        private static bool _starting;     // the game is inside PlayNextMenuTrack

        /// <summary>Only looks which files there are.</summary>
        public static void Load(BasePlugin plugin, string path)
        {
            if (!Directory.Exists(path))
            {
                return;
            }
            Files.AddRange(Directory.GetFiles(path, "*.wav"));
            if (Files.Count == 0)
            {
                return;
            }
            plugin.AddComponent<MenuMusicHost>();
            Plugin.Logger.LogInfo($"[music] {Files.Count} tracks replace the menu music");
        }

        /// <summary>The game wants to start a track. False: it must not play anything yet.</summary>
        public static bool BeforeStart(GUISounds player)
        {
            _player = player;
            _starting = true;
            if (Files.Count == 0)
            {
                return true;
            }
            var clip = _next != null ? _next : _current;
            if (clip == null)
            {
                _waiting = true;
                StartLoading();
                return false;
            }
            _waiting = false;
            // The game picks from this list. With one track in it, it can only pick that one, and it does the rest itself.
            var playlist = player._menuPlaylist;
            playlist._preferUnique = false;
            playlist._activeTracks.Clear();
            playlist._activeTracks.Add(clip);
            return true;
        }

        public static void AfterStart(GUISounds player)
        {
            _starting = false;
            if (_next == null || player._backgroundMusicAudioSource.clip != _next)
            {
                return;
            }
            var old = _current;
            _current = _next;
            _next = null;
            Plugin.Logger.LogInfo($"[music] playing {_current.name}");
            Destroy(old);
        }

        /// <summary>The game also stops the music while it changes tracks; otherwise a raid starts, and the memory is given back.</summary>
        public static void AfterStop()
        {
            if (_starting || Files.Count == 0)
            {
                return;
            }
            _waiting = false;
            Clear();
        }

        /// <summary>An audio engine reset emptied the tracks. If music was playing, it goes on with a newly loaded one.</summary>
        public static void OnAudioReset()
        {
            if (Files.Count == 0 || _player == null)
            {
                return;
            }
            var source = _player._backgroundMusicAudioSource;
            if (_current != null && source != null && source.clip == _current)
            {
                source.Stop();
                source.clip = null;
                _waiting = true;
            }
            Clear();
            if (_waiting)
            {
                StartLoading();
            }
        }

        private static void Clear()
        {
            _reader?.Dispose();
            _reader = null;
            Destroy(_filling);
            Destroy(_next);
            Destroy(_current);
            _filling = _next = _current = null;
        }

        private static void Destroy(AudioClip clip)
        {
            if (clip != null)
            {
                Object.Destroy(clip);
            }
        }

        private static void StartLoading()
        {
            if (_reader != null || Files.Count == 0)
            {
                return;
            }
            if (Order.Count == 0)
            {
                var shuffled = Files.OrderBy(_ => Random.Next()).ToList();
                if (shuffled.Count > 1 && shuffled[0] == _lastFile)
                {
                    shuffled.Add(shuffled[0]);
                    shuffled.RemoveAt(0);
                }
                shuffled.ForEach(Order.Enqueue);
            }
            _lastFile = Order.Dequeue();
            _reader = new MusicReader(_lastFile);
        }

        /// <summary>Every frame. Never waits for the disk.</summary>
        public static void Update()
        {
            if (_reader != null)
            {
                try
                {
                    LoadPiece();
                }
                catch (Exception ex)
                {
                    GiveUpOn(_lastFile, ex.GetBaseException());
                }
                return;
            }
            if (_current == null || _next != null || Files.Count < 2)
            {
                return;
            }
            var source = _player == null ? null : _player._backgroundMusicAudioSource;
            if (source != null && source.isPlaying && source.clip == _current && source.time > _current.length - LoadNextBefore)
            {
                StartLoading();
            }
        }

        private static void LoadPiece()
        {
            if (!_reader.PieceReady)
            {
                return;
            }
            var at = _reader.FramesDone;
            var piece = _reader.TakePiece();
            if (_filling == null)
            {
                _filling = AudioClip.Create(Path.GetFileNameWithoutExtension(_reader.File), _reader.Frames, _reader.Channels, _reader.Rate, false)
                    .KeepLoaded();
            }
            if (!_filling.SetData(piece, at))
            {
                throw new InvalidDataException("the game did not accept the sound data");
            }
            if (!_reader.Finished)
            {
                _reader.ReadPiece();
                return;
            }
            _reader.Dispose();
            _reader = null;
            _next = _filling;
            _filling = null;
            if (_waiting)
            {
                StartWaiting();
            }
        }

        private static void GiveUpOn(string file, Exception reason)
        {
            Plugin.Logger.LogError($"[music] {Path.GetFileName(file)} could not be loaded: {reason.Message}");
            _reader?.Dispose();
            _reader = null;
            Destroy(_filling);
            _filling = null;
            Files.Remove(file);
            if (!_waiting)
            {
                return;
            }
            if (Files.Count > 0)
            {
                StartLoading();
                return;
            }
            StartWaiting(); // nothing left: the game's own music
        }

        private static void StartWaiting()
        {
            _waiting = false;
            if (_player == null)
            {
                return;
            }
            if (Files.Count == 0)
            {
                _player._menuPlaylist.Rebuild();
            }
            _player.PlayNextMenuTrack();
            if (!_player.BackgroundMusicActive)
            {
                _player.PauseMenuBackgroundMusic(); // faded out meanwhile, for example in the hideout; the game resumes it
            }
        }

        /// <summary>After an error: the game's own music again.</summary>
        public static void Disable()
        {
            Files.Clear();
            _waiting = false;
            _starting = false;
            _reader?.Dispose();
            _reader = null;
            if (_player != null)
            {
                _player._menuPlaylist.Rebuild();
            }
        }
    }

    /// <summary>Reads a 16-bit PCM WAV piece by piece in the background.</summary>
    internal sealed class MusicReader : IDisposable
    {
        private const int PieceFrames = 1 << 17; // about 3 seconds, half a megabyte to a megabyte per frame

        // The game's memory for such arrays never shrinks again, so one array is used over and over.
        private static readonly Dictionary<int, Il2CppStructArray<float>> Pieces = new();

        private readonly FileStream _stream;
        private Task<float[]> _task;

        public string File { get; }
        public int Channels { get; private set; }
        public int Rate { get; private set; }
        public int Frames { get; private set; }
        public int FramesDone { get; private set; }
        public bool Finished => FramesDone >= Frames;
        public bool PieceReady => _task.IsCompleted;

        public MusicReader(string file)
        {
            File = file;
            _stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            _task = Task.Run(() =>
            {
                ReadHeader();
                return Read(Math.Min(PieceFrames, Frames));
            });
        }

        public void ReadPiece()
        {
            var frames = Math.Min(PieceFrames, Frames - FramesDone);
            _task = Task.Run(() => Read(frames));
        }

        /// <summary>Throws what went wrong in the background, if anything did.</summary>
        public Il2CppStructArray<float> TakePiece()
        {
            var samples = _task.GetAwaiter().GetResult();
            FramesDone += samples.Length / Channels;
            if (samples.Length != PieceFrames * Channels)
            {
                return new Il2CppStructArray<float>(samples); // the end of the track
            }
            if (!Pieces.TryGetValue(samples.Length, out var piece))
            {
                Pieces[samples.Length] = piece = new Il2CppStructArray<float>(samples.Length);
            }
            samples.AsSpan().CopyTo(piece.AsSpan());
            return piece;
        }

        private float[] Read(int frames)
        {
            var bytes = new byte[frames * Channels * 2];
            _stream.ReadExactly(bytes);
            var samples = new float[frames * Channels];
            for (var i = 0; i < samples.Length; i++)
            {
                samples[i] = BitConverter.ToInt16(bytes, i * 2) / 32768f;
            }
            return samples;
        }

        private void ReadHeader()
        {
            var head = new byte[12];
            if (_stream.Length < 44)
            {
                throw new InvalidDataException("this is not a WAV file");
            }
            _stream.ReadExactly(head);
            if (Encoding.ASCII.GetString(head, 0, 4) != "RIFF" || Encoding.ASCII.GetString(head, 8, 4) != "WAVE")
            {
                throw new InvalidDataException("this is not a WAV file (renaming an MP3 does not convert it)");
            }
            while (_stream.Position + 8 <= _stream.Length)
            {
                _stream.ReadExactly(head, 0, 8);
                var id = Encoding.ASCII.GetString(head, 0, 4);
                var size = Math.Min(BitConverter.ToUInt32(head, 4), _stream.Length - _stream.Position);
                var next = _stream.Position + size + (size & 1);
                if (id == "fmt " && size >= 16)
                {
                    var format = new byte[Math.Min(size, 40)];
                    _stream.ReadExactly(format);
                    var type = BitConverter.ToUInt16(format, 0);
                    if (type == 0xFFFE && format.Length >= 26)
                    {
                        type = BitConverter.ToUInt16(format, 24); // extensible: the real format is further on
                    }
                    Channels = BitConverter.ToUInt16(format, 2);
                    Rate = BitConverter.ToInt32(format, 4);
                    if (type != 1 || BitConverter.ToUInt16(format, 14) != 16 || Channels < 1 || Channels > 2 || Rate < 8000 || Rate > 192000)
                    {
                        throw new InvalidDataException("music must be 16-bit PCM, mono or stereo");
                    }
                }
                else if (id == "data" && Channels > 0)
                {
                    Frames = (int)(size / (Channels * 2));
                    if (Frames > 0)
                    {
                        return;
                    }
                }
                _stream.Position = next;
            }
            throw new InvalidDataException("it contains no sound");
        }

        /// <summary>The file is closed once a read that is still running has ended.</summary>
        public void Dispose() => _task.ContinueWith(task =>
        {
            _ = task.Exception;
            _stream.Dispose();
        });
    }

    /// <summary>Unity's per-frame call. Only exists when there is music to play.</summary>
    public class MenuMusicHost : MonoBehaviour
    {
        public MenuMusicHost(IntPtr pointer) : base(pointer) { }

        private void Update()
        {
            try
            {
                MenuMusic.Update();
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[music] stopped after an error, the game's own music is used: {ex}");
                MenuMusic.Disable();
            }
        }
    }

    /// <summary>Every start of a menu track goes through this method, also the next one at the end of a track.</summary>
    public class MenuMusicStartPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GUISounds).GetMethod(nameof(GUISounds.PlayNextMenuTrack), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        [PatchPrefix]
        private static bool Prefix(GUISounds __instance, ref bool __result)
        {
            try
            {
                if (MenuMusic.BeforeStart(__instance))
                {
                    return true;
                }
                __result = true; // "music is playing": it will be in a moment
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[music] could not be replaced: {ex}");
                MenuMusic.Disable();
                return true;
            }
        }

        [PatchPostfix]
        private static void Postfix(GUISounds __instance)
        {
            try
            {
                MenuMusic.AfterStart(__instance);
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[music] {ex}");
            }
        }
    }

    /// <summary>The end of the menu music, when a raid starts.</summary>
    public class MenuMusicStopPatch : ModulePatch
    {
        protected override MethodBase GetTargetMethod() =>
            typeof(GUISounds).GetMethod(nameof(GUISounds.StopMenuBackgroundMusic), BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        [PatchPostfix]
        private static void Postfix()
        {
            try
            {
                MenuMusic.AfterStop();
            }
            catch (Exception ex)
            {
                Plugin.Logger.LogError($"[music] {ex}");
            }
        }
    }
}
