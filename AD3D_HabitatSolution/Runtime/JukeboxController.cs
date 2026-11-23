using System.Collections.Generic;
using AD3D_HabitatSolution.Data;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // The Jukebox. It plays the player's own music files (see MusicLibrary) on the base's power, as a 3D sound from
    // its HJ_Sound point. Four buttons, each its own click area: previous, play / pause, next, volume. When a track
    // ends the next one starts, and after the last the first. Every Speaker of the same base repeats it in step
    // (see SpeakerController): a new track starts on the jukebox and its speakers in the same frame.
    public class JukeboxController : MonoBehaviour
    {
        public static readonly List<JukeboxController> All = new List<JukeboxController>();

        // set per prefab in Plugin.cs / JukeboxStation
        public float PowerPerSecond = 0.1f;     // while music plays
        public float PowerReserve = 25f;        // it stops below this much base energy, and starts again above twice it
        public float TickSeconds = 1f;
        public float[] VolumeSteps = { 0.25f, 0.5f, 0.75f, 1f };
        public int DefaultVolumeStep = 2;       // 75%
        public float Loudness = 1f;             // on top of the volume step, for tuning against the game's sounds
        public float MinDistance = 3f;          // full volume within this, in metres
        public float MaxDistance = 25f;         // silent beyond this
        public float StartTimeout = 2f;         // how long a new track waits for its speakers to have the file open
        public float ButtonTravel = 0.010f;     // how far a pressed button goes in, in the piece's own units
        public float ButtonPressSeconds = 0.2f;
        public float CarouselDegreesPerSecond = 12f;   // the disc carousel turns slowly while music plays
        public float PlatterDegreesPerSecond = 200f;   // 33 1/3 turns a minute
        public float SpinUpSeconds = 0.8f;             // carousel and platter ease in and out
        public float GlowBreathSeconds = 4f;    // one slow breath of the glow while music plays
        public float GlowBreathDepth = 0.3f;    // how far the glow dims at the bottom of a breath

        public string ButtonPrefix = "HJ_Button";   // HJ_Button1 .. HJ_Button4: previous, play / pause, next, volume
        public string CarouselName = "HJ_Carousel";
        public string PlatterName = "HJ_Platter";
        public string SoundName = "HJ_Sound";
        public Color GlassTint = new Color(0.75f, 0.92f, 1f, 0.10f);

        // Each button's outward direction (the way its face looks), in the piece's own space, measured from the model
        // in JukeboxStation. Public so it is copied with the prefab. Zero: measured again at start.
        public Vector3[] ButtonOutward = new Vector3[0];

        public const int Previous = 0, PlayPause = 1, Next = 2, Volume = 3;

        public bool Powered { get; private set; } = true;
        public bool LowPower { get; private set; }
        public bool Wanted { get; private set; }        // the player wants music; it plays when there is power
        public int VolumeStep { get; private set; }
        public int TrackSerial { get; private set; }    // a new number for every track opened, so speakers know a new start
        public string TrackPath => _stream != null && _stream.IsOpen ? _stream.Path : null;
        public string TrackName => _track != null ? System.IO.Path.GetFileNameWithoutExtension(_track) : null;

        public bool Built => _constructable == null || _constructable.constructed;
        public bool CanPlay => Built && Powered && !LowPower;

        // what speakers follow: music is on, or about to start
        public bool Broadcasting => Wanted && CanPlay && _stream != null && _stream.IsOpen;
        public bool Running => Broadcasting && _stream.Started && !_stream.Paused;
        public float ChannelVolume => VolumeSteps.Length > 0
            ? VolumeSteps[Mathf.Clamp(VolumeStep, 0, VolumeSteps.Length - 1)] * Loudness : Loudness;

        private PrefabIdentifier _identifier;
        private Constructable _constructable;
        private PowerRelay _relay;
        private GlowControl _glow;
        private Transform _carousel, _platter, _sound;
        private Quaternion _carouselRest, _platterRest;
        private Vector3 _carouselAxis, _platterAxis;
        private float _carouselAngle, _platterAngle, _spin;
        private readonly List<Transform> _buttons = new List<Transform>();
        private readonly List<Vector3> _buttonRest = new List<Vector3>();
        private readonly List<float> _buttonNow = new List<float>();
        private readonly List<float> _pressedAt = new List<float>();

        private MusicStream _stream;
        private string _track;          // the file name of the current track (what is saved)
        private uint _resumeMs;         // where the next start begins: 0, unless the channel was lost mid-track
        private float _waitSince = -1f;
        private int _failures;          // tracks that would not play, one after another
        private string _problem;        // shown on hover: why there is no music
        private float _sinceTick;
        private bool _started;

        private void OnEnable() => All.Add(this);

        private void OnDisable()
        {
            All.Remove(this);
            // unloaded (far away, deconstructed, quit to menu): free FMOD's stream; Wanted is kept, so it starts the
            // track again from its start when it comes back
            StopStream();
        }

        private void OnApplicationQuit() => StopStream();   // while FMOD is still running

        private void OnDestroy() => StopStream();

        private void Start()
        {
            _identifier = GetComponent<PrefabIdentifier>();
            _constructable = GetComponent<Constructable>();
            _stream = new MusicStream($"Jukebox {Id() ?? name}") { MinDistance = MinDistance, MaxDistance = MaxDistance };

            for (var i = 1; i <= 4; i++)
            {
                var button = FindPart($"{ButtonPrefix}{i}");
                if (button == null)
                {
                    MusicStream.LogOnce($"jukebox|part|{ButtonPrefix}{i}", $"Jukebox: '{ButtonPrefix}{i}' is not in the model: that button does not move");
                    _buttons.Add(null);
                    _buttonRest.Add(Vector3.zero);
                }
                else
                {
                    _buttons.Add(button);
                    _buttonRest.Add(button.localPosition);
                }
                _buttonNow.Add(0f);
                _pressedAt.Add(-10f);
            }
            if (ButtonOutward == null || ButtonOutward.Length < _buttons.Count)
                System.Array.Resize(ref ButtonOutward, _buttons.Count);
            for (var i = 0; i < _buttons.Count; i++)
                if (_buttons[i] != null && ButtonOutward[i].sqrMagnitude < 0.5f)
                    ButtonOutward[i] = ClickBox.FaceOutward(gameObject, _buttons[i], out _);

            _carousel = FindPart(CarouselName);
            if (_carousel != null)
            {
                _carouselRest = _carousel.localRotation;
                _carouselAxis = _carousel.InverseTransformDirection(transform.forward);   // front to back, through its origin
            }
            else
                MusicStream.LogOnce("jukebox|part|carousel", $"Jukebox: '{CarouselName}' is not in the model: no turning carousel");
            _platter = FindPart(PlatterName);
            if (_platter != null)
            {
                _platterRest = _platter.localRotation;
                _platterAxis = _platter.InverseTransformDirection(transform.up);          // upright, through its origin
            }
            else
                MusicStream.LogOnce("jukebox|part|platter", $"Jukebox: '{PlatterName}' is not in the model: no spinning platter");
            _sound = FindPart(SoundName);
            if (_sound == null)
                MusicStream.LogOnce("jukebox|part|sound", $"Jukebox: '{SoundName}' is not in the model: the music comes from the middle of the piece");

            if (transform.childCount > 0)
            {
                var model = transform.GetChild(0).gameObject;
                _glow = new GlowControl(model);
                foreach (var renderer in model.GetComponentsInChildren<Renderer>(true))
                {
                    foreach (var material in renderer.materials)
                    {
                        if (material == null || !material.name.ToLowerInvariant().Contains("transparent"))
                            continue;
                        if (material.HasProperty("_Color"))
                            material.color = GlassTint;
                        material.renderQueue = 3102;
                    }
                }
            }

            // what it was doing when the game was saved; a track that was playing starts again from its start
            VolumeStep = Mathf.Clamp(DefaultVolumeStep, 0, Mathf.Max(0, VolumeSteps.Length - 1));
            MusicLibrary.Refresh();
            var id = Id();
            if (id != null && Plugin.ModData?.Jukeboxes != null && Plugin.ModData.Jukeboxes.TryGetValue(id, out var saved) && saved != null)
            {
                _track = saved.Track;
                VolumeStep = Mathf.Clamp(saved.VolumeStep, 0, Mathf.Max(0, VolumeSteps.Length - 1));
                Wanted = saved.Playing;
            }
            if (MusicLibrary.IndexOf(_track) < 0)
            {
                var first = MusicLibrary.Neighbour(_track, +1);   // gone from the folder: the one after it
                _track = first != null ? first.FileName : _track;
            }
            Tick(0f);   // the real power state at once, so a loaded jukebox never plays a moment without power
            _started = true;
        }

        // Only in the model itself (the first child): while a piece is being built the game adds a temporary copy of
        // the model under the same root, with parts of the same names.
        private Transform FindPart(string partName)
        {
            if (transform.childCount == 0)
                return null;
            foreach (var part in transform.GetChild(0).GetComponentsInChildren<Transform>(true))
                if (part.name == partName)
                    return part;
            return null;
        }

        private void Update()
        {
            if (!_started)
                return;
            if (Built)
            {
                _sinceTick += Time.deltaTime;
                if (_sinceTick >= TickSeconds)
                {
                    var seconds = _sinceTick;
                    _sinceTick = 0f;
                    Tick(seconds);
                }
            }
            UpdateMusic();
            Show();
        }

        private static bool NeedsPower()
        {
#if SN
            return GameModeUtils.RequiresPower();
#else
            return GameModeManager.GetOption<bool>(GameOption.TechnologyRequiresPower);
#endif
        }

        private void Tick(float seconds)
        {
            if (_relay == null)
                _relay = PowerSource.FindRelay(transform);
            var needsPower = NeedsPower();
            Powered = !needsPower || (_relay != null && _relay.IsPowered());

            // It never takes a base's last energy (see the water desalinator): below the reserve it rests.
            var available = _relay != null ? _relay.GetPower() : 0f;
            if (!needsPower)
                LowPower = false;
            else if (LowPower)
                LowPower = available < PowerReserve * 2f;
            else
                LowPower = available < PowerReserve;

            if (Running && needsPower && _relay != null)
                _relay.ModifyPower(-PowerPerSecond * seconds, out _);
        }

        // ---- the music ----

        private void UpdateMusic()
        {
            if (_stream == null)
                return;
            if (!Wanted || !CanPlay || string.IsNullOrEmpty(_track))
            {
                // Paused by the player or by power: the stream stays open and goes on from the same place.
                // Not built (being built or taken apart): nothing is kept.
                if (!Built)
                    StopStream();
                else if (_stream.IsOpen)
                {
                    _stream.Poll();
                    _stream.SetPaused(true);
                    SetSpeakers(false);
                }
                _waitSince = -1f;
                return;
            }

            if (!_stream.IsOpen && _stream.Now != MusicStream.State.Ended)
                OpenTrack(_track, 0);

            var state = _stream.Poll();
            _stream.SetPosition(SoundPoint());
            _stream.SetVolume(ChannelVolume);

            switch (state)
            {
                case MusicStream.State.Failed:
                    TrackFailed();
                    return;

                case MusicStream.State.Ended:
                    var playedTo = _stream.LastPositionMs;
                    var length = _stream.LengthMs;
                    if (length > 0 && playedTo + 1500 < length)
                    {
                        // the channel was lost before the end (FMOD gave it to another sound): carry on where it was
                        MusicStream.LogOnce($"jukebox|lost|{Id()}", $"Jukebox: lost its channel at {playedTo} ms of {length}: picking the track up again");
                        OpenTrack(_track, playedTo);
                    }
                    else
                        Advance(+1, true);
                    return;

                case MusicStream.State.Ready:
                    // A new track: start once every speaker following this jukebox has the file open too, so they all
                    // begin in the same frame; a speaker that is slow or broken holds it up StartTimeout at most.
                    if (_waitSince < 0f)
                        _waitSince = Time.unscaledTime;
                    var ready = true;
                    foreach (var speaker in SpeakerController.All)
                        if (speaker != null && speaker.Source == this && !speaker.IsReadyFor(TrackSerial))
                            ready = false;
                    if (ready || Time.unscaledTime - _waitSince > StartTimeout)
                    {
                        _stream.Play(_resumeMs);
                        var count = 0;
                        foreach (var speaker in SpeakerController.All)
                            if (speaker != null && speaker.Source == this && speaker.StartWith(TrackSerial, _resumeMs))
                                count++;
                        _waitSince = -1f;
                        _failures = 0;
                        _problem = null;
                        Plugin.Logger.LogInfo($"Jukebox: playing '{TrackName}' ({_stream.LengthMs / 1000} s) from {_resumeMs} ms, with {count} speaker(s), volume {ChannelVolume:0.##}");
                        _resumeMs = 0;
                    }
                    return;

                case MusicStream.State.Playing:
                    _stream.SetPaused(false);   // resumes after a pause by the player or by power
                    SetSpeakers(true);
                    return;
            }
        }

        private void OpenTrack(string fileName, uint fromMs)
        {
            var index = MusicLibrary.IndexOf(fileName);
            var track = MusicLibrary.At(index);
            SetSpeakers(false);
            if (track == null)
            {
                _stream.Release();
                _problem = MusicLibrary.Count == 0 ? null : $"'{System.IO.Path.GetFileNameWithoutExtension(fileName)}' is gone";
                Advance(+1, true);
                return;
            }
            _track = track.FileName;
            _resumeMs = fromMs;
            _waitSince = -1f;
            TrackSerial++;
            _stream.MinDistance = MinDistance;
            _stream.MaxDistance = MaxDistance;
            _stream.Open(track.Path);
            Save();
        }

        private void TrackFailed()
        {
            _failures++;
            var name = TrackName;
            _stream.Release();
            MusicLibrary.Refresh(true);
            if (_failures >= Mathf.Max(1, MusicLibrary.Count))
            {
                // nothing in the folder plays: stop trying until the player presses play again
                Wanted = false;
                _failures = 0;
                _problem = "the music files could not be played (see the log)";
                ErrorMessage.AddMessage("Jukebox: none of the music files could be played");
                Save();
                return;
            }
            ErrorMessage.AddMessage($"Jukebox: could not play '{name}'");
            Advance(+1, true);
        }

        // To the next (+1) or previous (-1) track; when music is on it starts that one.
        private void Advance(int step, bool keepPlaying)
        {
            MusicLibrary.Refresh();
            var next = MusicLibrary.Neighbour(_track, step);
            _stream.Release();
            SetSpeakers(false);
            _resumeMs = 0;
            _waitSince = -1f;
            if (next == null)
            {
                _track = null;
                Save();
                return;
            }
            _track = next.FileName;
            if (keepPlaying && Wanted && CanPlay)
                OpenTrack(_track, 0);
            else
                Save();
        }

        private void SetSpeakers(bool running)
        {
            foreach (var speaker in SpeakerController.All)
                if (speaker != null && speaker.Source == this)
                    speaker.SetRunning(running, TrackSerial);
        }

        private void StopStream()
        {
            if (_stream == null)
                return;
            _stream.Release();
            _waitSince = -1f;
            _resumeMs = 0;
        }

        public bool TryGetPosition(out uint positionMs)
        {
            positionMs = 0;
            return _stream != null && Running && _stream.TryGetPosition(out positionMs);
        }

        public Vector3 SoundPoint()
        {
            return _sound != null ? _sound.position : transform.position + transform.up * 0.8f;
        }

        // ---- the buttons ----

        public void HoverButton(int index)
        {
            if (!Built)
                return;
            MusicLibrary.Refresh();
            string text, sub;
            if (MusicLibrary.Count == 0)
            {
                text = "No music found";
                sub = $"Put .mp3, .ogg or .wav files in {MusicLibrary.Folder}";
            }
            else
            {
                var name = TrackName ?? MusicLibrary.At(0).Name;
                var why = !Powered ? "no power" : LowPower ? "base power is low" : null;
                switch (index)
                {
                    case Previous:
                        text = "Previous track";
                        break;
                    case Next:
                        text = "Next track";
                        break;
                    case Volume:
                        var percent = Mathf.RoundToInt(ChannelVolume / Mathf.Max(Loudness, 0.0001f) * 100f);
                        var nextStep = VolumeSteps.Length > 0 ? VolumeSteps[(VolumeStep + 1) % VolumeSteps.Length] : 1f;
                        text = $"Volume {percent}% (press for {Mathf.RoundToInt(nextStep * 100f)}%)";
                        break;
                    default:
                        text = Wanted ? "Pause" : "Play";
                        break;
                }
                if (Wanted && why != null)
                    sub = $"Paused, {why}: {name}";
                else if (Running)
                    sub = $"Playing: {name}";
                else if (Wanted)
                    sub = $"Starting: {name}";
                else if (_problem != null)
                    sub = $"Stopped, {_problem}. Next: {name}";
                else
                    sub = $"Track: {name}";
                if (!Wanted && why != null && index == PlayPause)
                    text = $"Play ({why})";
            }
            HandReticle.main.SetText(HandReticle.TextType.Hand, text, false, GameInput.Button.LeftHand);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, sub, false);
            HandReticle.main.SetIcon(HandReticle.IconType.Hand);
        }

        public void PressButton(int index)
        {
            if (!Built || index < 0 || index >= _pressedAt.Count)
                return;
            _pressedAt[index] = Time.unscaledTime;
            MusicLibrary.Refresh();
            if (MusicLibrary.Count == 0)
            {
                ErrorMessage.AddMessage($"No music found: put .mp3, .ogg or .wav files in {MusicLibrary.Folder}");
                return;
            }
            if (MusicLibrary.IndexOf(_track) < 0 && index != Previous && index != Next)
                _track = MusicLibrary.Neighbour(_track, +1).FileName;

            switch (index)
            {
                case Previous:
                    Advance(-1, true);
                    break;
                case Next:
                    Advance(+1, true);
                    break;
                case Volume:
                    VolumeStep = VolumeSteps.Length > 0 ? (VolumeStep + 1) % VolumeSteps.Length : 0;
                    Save();
                    break;
                default:
                    Wanted = !Wanted;
                    _problem = null;
                    _failures = 0;
                    if (Wanted && !Powered)
                        ErrorMessage.AddMessage("The Jukebox has no power: it plays once the base has power");
                    else if (Wanted && LowPower)
                        ErrorMessage.AddMessage("Base power is low: the Jukebox plays once the base has more");
                    Save();
                    break;
            }
        }

        private void Save()
        {
            var id = Id();
            if (id == null || Plugin.ModData == null)
                return;
            if (Plugin.ModData.Jukeboxes == null)
                Plugin.ModData.Jukeboxes = new Dictionary<string, JukeboxSave>();
            Plugin.ModData.Jukeboxes[id] = new JukeboxSave { Track = _track, VolumeStep = VolumeStep, Playing = Wanted };
        }

        private string Id()
        {
            return _identifier != null && !string.IsNullOrEmpty(_identifier.Id) ? _identifier.Id : null;
        }

        // ---- what is seen ----

        private void Show()
        {
            var running = Running;

            // the glow is off without power and breathes gently while music plays
            var breath = running
                ? 1f - GlowBreathDepth * 0.5f * (1f - Mathf.Cos(Time.time * 2f * Mathf.PI / Mathf.Max(GlowBreathSeconds, 0.1f)))
                : 1f;
            _glow?.Set(Powered && !LowPower ? breath : 0f, Powered ? breath : 0f);

            for (var i = 0; i < _buttons.Count; i++)
            {
                if (_buttons[i] == null)
                    continue;
                var pressed = Time.unscaledTime - _pressedAt[i] < ButtonPressSeconds;
                _buttonNow[i] = Mathf.Lerp(_buttonNow[i], pressed ? 1f : 0f, 1f - Mathf.Exp(-18f * Time.unscaledDeltaTime));
                // in, against the button's own outward direction
                var travel = transform.TransformVector(-ButtonOutward[i] * ButtonTravel * _buttonNow[i]);
                var parent = _buttons[i].parent;
                _buttons[i].localPosition = _buttonRest[i] + (parent != null ? parent.InverseTransformVector(travel) : travel);
            }

            _spin = Mathf.MoveTowards(_spin, running ? 1f : 0f, Time.deltaTime / Mathf.Max(SpinUpSeconds, 0.05f));
            if (_carousel != null && _spin > 0f)
            {
                _carouselAngle = Mathf.Repeat(_carouselAngle + CarouselDegreesPerSecond * _spin * Time.deltaTime, 360f);
                _carousel.localRotation = _carouselRest * Quaternion.AngleAxis(_carouselAngle, _carouselAxis);
            }
            if (_platter != null && _spin > 0f)
            {
                _platterAngle = Mathf.Repeat(_platterAngle + PlatterDegreesPerSecond * _spin * Time.deltaTime, 360f);
                _platter.localRotation = _platterRest * Quaternion.AngleAxis(_platterAngle, _platterAxis);
            }
        }
    }

    // One button's own hand target
    public class JukeboxButton : HandTarget, IHandTarget
    {
        public JukeboxController Owner;
        public int Index;

        public void OnHandHover(GUIHand hand)
        {
            if (Owner != null)
                Owner.HoverButton(Index);
        }

        public void OnHandClick(GUIHand hand)
        {
            if (Owner != null)
                Owner.PressButton(Index);
        }
    }
}
