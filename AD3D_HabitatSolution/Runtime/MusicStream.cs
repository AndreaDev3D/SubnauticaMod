using System.Collections.Generic;
using FMOD;
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // One music file streamed from disk through FMOD's core API, as a 3D sound at one point (a jukebox or one
    // speaker). Unity's own audio is off in this game, so AudioSource is no use; Nautilus' custom sounds are
    // registered once by id and share one FMOD sound, and a stream can only play on one channel at a time, so every
    // jukebox and speaker opens its own stream of the same file instead. The calls are the ones the game's own
    // Below Zero Jukebox makes (createSound with CREATESTREAM | NONBLOCKING, getOpenState, playSound paused into a bus's
    // channel group, set3DAttributes every frame, stop and release).
    //
    // FMOD handles are native: the sound and the channel are released exactly once, in Release(), which every path
    // (track change, unload, quit, error) goes through; after it both handles are cleared, so a second call does nothing.
    public sealed class MusicStream
    {
        public enum State { Closed, Opening, Ready, Playing, Ended, Failed }

        // 3D, streamed from disk, opened on FMOD's own thread; ACCURATETIME gives an exact length and exact seeks in
        // MP3s, which keeping speakers in step needs. The fall-off is the same curve the game's Below Zero Jukebox uses.
        public const MODE Mode = MODE._3D | MODE.CREATESTREAM | MODE.ACCURATETIME | MODE.NONBLOCKING
            | MODE._3D_LINEARSQUAREROLLOFF | MODE.LOOP_OFF;

        public string Path { get; private set; }
        public State Now { get; private set; } = State.Closed;
        public uint LengthMs { get; private set; }
        public uint LastPositionMs { get; private set; }   // the last position read while playing
        public bool Started { get; private set; }          // unpaused at least once since it was opened

        public float MinDistance = 3f;
        public float MaxDistance = 25f;

        private Sound _sound;
        private Channel _channel;
        private float _volume = -1f;
        private bool _paused = true;
        private string _owner;

        public MusicStream(string owner)
        {
            _owner = owner;
        }

        public bool IsOpen => Now == State.Opening || Now == State.Ready || Now == State.Playing;

        // Opens a file, paused. It plays once Poll() has seen it ready and Play() is called.
        public void Open(string path)
        {
            Release();
            Path = path;
            Started = false;
            LengthMs = 0;
            LastPositionMs = 0;
            _paused = true;
            _volume = -1f;
            if (!RuntimeManager.IsInitialized)
            {
                Fail($"FMOD is not running: cannot open {path}");
                return;
            }
            var result = RuntimeManager.CoreSystem.createSound(path, Mode, out _sound);
            if (result != RESULT.OK || !_sound.hasHandle())
            {
                _sound.clearHandle();
                Fail($"could not open {path}: {result}");
                return;
            }
            Now = State.Opening;
        }

        // Once a frame: makes the channel when the file is open, notices the end of the track or a lost channel.
        public State Poll()
        {
            if (Now == State.Opening)
            {
                var result = _sound.getOpenState(out var openState, out _, out _, out _);
                if (openState == OPENSTATE.ERROR || (result != RESULT.OK && openState != OPENSTATE.LOADING))
                {
                    // for a sound opened in the background, getOpenState returns the reason it failed
                    Fail($"could not read {Path}: {result} ({openState})");
                    ReleaseHandles();
                    return Now;
                }
                if (openState != OPENSTATE.READY)
                    return Now;
                if (!MusicBus.TryGetGroup(out var group))
                    return Now;   // the bus's channel group comes after the next Studio update

                result = RuntimeManager.CoreSystem.playSound(_sound, group, true, out _channel);
                if (result != RESULT.OK || !_channel.hasHandle())
                {
                    _channel.clearHandle();
                    if (result == RESULT.ERR_INVALID_HANDLE)
                        MusicBus.Forget();   // the bank holding the bus went away: look it up again
                    Fail($"could not play {Path}: {result}");
                    ReleaseHandles();
                    return Now;
                }
                if (_sound.getLength(out var length, TIMEUNIT.MS) == RESULT.OK)
                    LengthMs = length;
                Check(_channel.setPriority(64), "setPriority");   // above most game sounds, as the game's own jukebox
                Check(_channel.set3DMinMaxDistance(MinDistance, MaxDistance), "set3DMinMaxDistance");
                Now = State.Ready;
                return Now;
            }

            if (Now == State.Ready || Now == State.Playing)
            {
                var result = _channel.isPlaying(out var playing);
                if (result == RESULT.ERR_INVALID_HANDLE || result == RESULT.ERR_CHANNEL_STOLEN || (result == RESULT.OK && !playing))
                {
                    // the track has played out (FMOD frees a channel at the end of a sound) or the channel was taken
                    _channel.clearHandle();
                    Now = State.Ended;
                    return Now;
                }
                if (result != RESULT.OK)
                {
                    Check(result, "isPlaying");
                    return Now;
                }
                if (Started && _channel.getPosition(out var position, TIMEUNIT.MS) == RESULT.OK)
                    LastPositionMs = position;
            }
            return Now;
        }

        public bool Ready => Now == State.Ready || Now == State.Playing;

        // Unpauses from a position (ms). Jukebox and speakers call this in the same frame to start together.
        public void Play(uint positionMs)
        {
            if (!Ready)
                return;
            if (positionMs > 0)
                Seek(positionMs);
            SetPaused(false);
            Started = true;
            Now = State.Playing;
        }

        public void SetPaused(bool paused)
        {
            if (!Ready)
                return;
            // When the music had to go on the master channel group (no game bus found), the game's pause does not
            // reach it, so it pauses itself while the game is paused.
            var final = paused || (MusicBus.OnFallback && Time.timeScale <= 0f);
            if (final == _paused)
                return;
            if (Check(_channel.setPaused(final), "setPaused"))
                _paused = final;
            if (!final)
                Started = true;
            if (Started)
                Now = State.Playing;
        }

        public bool Paused => _paused;

        public bool TryGetPosition(out uint positionMs)
        {
            positionMs = 0;
            if (!Ready)
                return false;
            if (_channel.getPosition(out positionMs, TIMEUNIT.MS) != RESULT.OK)
                return false;
            LastPositionMs = positionMs;
            return true;
        }

        public void Seek(uint positionMs)
        {
            if (!Ready)
                return;
            if (LengthMs > 0 && positionMs >= LengthMs)
                positionMs = LengthMs > 50 ? LengthMs - 50 : 0;
            if (Check(_channel.setPosition(positionMs, TIMEUNIT.MS), "setPosition"))
                LastPositionMs = positionMs;
        }

        public void SetVolume(float volume)
        {
            if (!Ready || Mathf.Approximately(volume, _volume))
                return;
            if (Check(_channel.setVolume(volume), "setVolume"))
                _volume = volume;
        }

        public void SetPosition(Vector3 position)
        {
            if (!Ready)
                return;
            var pos = position.ToFMODVector();
            var vel = default(VECTOR);
            Check(_channel.set3DAttributes(ref pos, ref vel), "set3DAttributes");
        }

        // Stops and frees everything. Safe to call any number of times and from any path.
        public void Release()
        {
            ReleaseHandles();
            if (Now != State.Failed)
                Now = State.Closed;
            Started = false;
            _paused = true;
        }

        private void ReleaseHandles()
        {
            // After FMOD itself has shut down (the game is closing) its handles are already gone: only forget ours.
            var alive = RuntimeManager.IsInitialized;
            if (_channel.hasHandle())
            {
                if (alive)
                {
                    var result = _channel.stop();
                    if (result != RESULT.OK && result != RESULT.ERR_INVALID_HANDLE && result != RESULT.ERR_CHANNEL_STOLEN)
                        Check(result, "stop");
                }
                _channel.clearHandle();
            }
            if (_sound.hasHandle())
            {
                if (alive)
                    Check(_sound.release(), "release");
                _sound.clearHandle();
            }
        }

        private void Fail(string message)
        {
            Now = State.Failed;
            LogOnce($"{_owner}|{message}", $"{_owner}: {message}", true);
        }

        // false on anything but OK; each kind of failure is logged once per owner, not every frame
        private bool Check(RESULT result, string call)
        {
            if (result == RESULT.OK)
                return true;
            LogOnce($"{_owner}|{call}|{result}", $"{_owner}: FMOD {call} failed: {result} ({Path})", true);
            return false;
        }

        private static readonly HashSet<string> _logged = new HashSet<string>();

        public static void LogOnce(string key, string message, bool warning = false)
        {
            if (!_logged.Add(key))
                return;
            if (warning)
                Plugin.Logger.LogWarning(message);
            else
                Plugin.Logger.LogInfo(message);
        }
    }

    // The game mixer group the music plays through. Its volume follows the game's volume setting for that bus, and
    // it is under "bus:/master/SFX_for_pause", which the game pauses while its menu is open (UWE.FreezeTime,
    // Id.IngameMenu, the same in both games). The first path that exists is used; each is looked up with
    // FMOD.Studio.System.getBus, and its channel group is kept alive with Bus.lockChannelGroup, as the Below Zero
    // Jukebox does with its own bus.
    public static class MusicBus
    {
        public static string[] Paths =
        {
            "bus:/master/SFX_for_pause/PDA_pause/all/SFX",              // Nautilus' AudioUtils.BusPaths.SFX (Subnautica): world sound effects
            "bus:/master/SFX_for_pause/PDA_pause/all/SFX/reverbsend",   // Nautilus' AudioUtils.BusPaths.PlayerSFXs (both games)
            "bus:/master/SFX_for_pause/PDA_pause",                      // named in the game's FreezeTime (both games)
            "bus:/master/SFX_for_pause",                                // named in the game's FreezeTime (both games)
        };
        public static float GroupWaitSeconds = 3f;   // how long a locked bus may take to make its channel group

        public static bool OnFallback { get; private set; }
        public static string UsedPath { get; private set; }

        private static int _index;
        private static Bus _bus;
        private static bool _locked;
        private static float _lockedAt;
        private static ChannelGroup _group;

        public static bool TryGetGroup(out ChannelGroup group)
        {
            group = _group;
            if (_group.hasHandle())
                return true;
            // before the game's banks are in, no bus can be found: wait rather than give up on the paths
            if (!RuntimeManager.IsInitialized || !RuntimeManager.HasBanksLoaded)
                return false;

            while (_index < Paths.Length)
            {
                var path = Paths[_index];
                if (!_bus.hasHandle())
                {
                    var found = RuntimeManager.StudioSystem.getBus(path, out _bus);
                    if (found != RESULT.OK || !_bus.hasHandle())
                    {
                        Plugin.Logger.LogInfo($"Jukebox: game bus '{path}' not found ({found}), trying the next");
                        _bus.clearHandle();
                        _index++;
                        continue;
                    }
                }
                if (!_locked)
                {
                    var locked = _bus.lockChannelGroup();
                    if (locked != RESULT.OK)
                    {
                        Plugin.Logger.LogInfo($"Jukebox: could not lock bus '{path}' ({locked}), trying the next");
                        _bus.clearHandle();
                        _index++;
                        continue;
                    }
                    _locked = true;
                    _lockedAt = Time.realtimeSinceStartup;
                }
                var result = _bus.getChannelGroup(out _group);
                if (result == RESULT.OK && _group.hasHandle())
                {
                    UsedPath = path;
                    OnFallback = false;
                    Plugin.Logger.LogInfo($"Jukebox: music plays through the game bus '{path}'");
                    group = _group;
                    return true;
                }
                _group.clearHandle();
                if (Time.realtimeSinceStartup - _lockedAt < GroupWaitSeconds)
                    return false;   // Studio makes the group at its next update: wait a little
                Plugin.Logger.LogInfo($"Jukebox: bus '{path}' gave no channel group ({result}), trying the next");
                _bus.unlockChannelGroup();
                _locked = false;
                _bus.clearHandle();
                _index++;
            }

            // Last resort: FMOD's master group. Music still plays and falls off with distance, but the game's volume
            // settings do not reach it; it pauses itself while the game is paused (see MusicStream.SetPaused).
            var master = RuntimeManager.CoreSystem.getMasterChannelGroup(out _group);
            if (master == RESULT.OK && _group.hasHandle())
            {
                UsedPath = "master channel group";
                OnFallback = true;
                Plugin.Logger.LogWarning("Jukebox: none of the game buses was found: music plays on FMOD's master channel group and does not follow the game's volume settings");
                group = _group;
                return true;
            }
            _group.clearHandle();
            MusicStream.LogOnce("bus|none", $"Jukebox: no channel group to play music through ({master})", true);
            return false;
        }

        // The group handle went bad (the bank holding the bus was unloaded): look the bus up again from the start.
        public static void Forget()
        {
            if (_locked && _bus.hasHandle() && RuntimeManager.IsInitialized)
                _bus.unlockChannelGroup();
            _locked = false;
            _bus.clearHandle();
            _group.clearHandle();
            _index = 0;
            OnFallback = false;
        }
    }
}
