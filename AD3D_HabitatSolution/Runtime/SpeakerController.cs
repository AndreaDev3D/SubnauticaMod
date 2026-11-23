using System.Collections.Generic;
using UnityEngine;

namespace AD3D_HabitatSolution.Runtime
{
    // A Speaker. No controls: it repeats the nearest playing Jukebox of the same base (the same SubRoot; when neither
    // is in a base, one within FollowRange), in step with it, as a 3D sound from its HK_Sound point. It opens its own
    // stream of the jukebox's file (an FMOD stream plays on one channel only). The jukebox starts and pauses its
    // speakers in the same frame as itself; each frame the speaker compares its place in the track with the
    // jukebox's and seeks when they are more than DriftMs apart.
    public class SpeakerController : MonoBehaviour
    {
        public static readonly List<SpeakerController> All = new List<SpeakerController>();

        // set per prefab in Plugin.cs / JukeboxStation
        public float FollowRange = 40f;         // metres, when neither the speaker nor the jukebox is in a base
        public float SearchSeconds = 1f;        // how often it looks for a jukebox to follow
        public float MinDistance = 3f;          // full volume within this, in metres
        public float MaxDistance = 25f;         // silent beyond this
        public float DriftMs = 60f;             // a speaker further than this from its jukebox is put back in step
        public float ResyncCooldown = 1f;       // seconds after a seek before it is checked again (a stream refills after a seek)
        public string SoundName = "HK_Sound";

        public JukeboxController Source { get; private set; }
        public string TrackName => Source != null ? Source.TrackName : null;

        private Constructable _constructable;
        private Transform _sound;
        private MusicStream _stream;
        private int _serial = -1;               // which of the source's tracks the stream holds
        private float _searchAt = -10f;
        private float _seekAt = -10f;
        private bool _running;
        private bool _started;

        public bool Built => _constructable == null || _constructable.constructed;

        private void OnEnable() => All.Add(this);

        private void OnDisable()
        {
            All.Remove(this);
            StopStream();   // unloaded: free FMOD's stream; it joins in again when it comes back
            Source = null;
        }

        private void OnApplicationQuit() => StopStream();   // while FMOD is still running

        private void OnDestroy() => StopStream();

        private void Start()
        {
            _constructable = GetComponent<Constructable>();
            var identifier = GetComponent<PrefabIdentifier>();
            _stream = new MusicStream($"Speaker {(identifier != null ? identifier.Id : name)}");
            _sound = FindPart(SoundName);
            if (_sound == null)
                MusicStream.LogOnce("speaker|part|sound", $"Speaker: '{SoundName}' is not in the model: the music comes from the middle of the piece");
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
            if (!Built)
            {
                StopStream();
                Source = null;
                return;
            }

            // a speaker with nothing to follow looks more often, so it is ready when a jukebox starts
            if (Time.unscaledTime - _searchAt > (Source == null ? Mathf.Min(0.25f, SearchSeconds) : SearchSeconds))
            {
                _searchAt = Time.unscaledTime;
                var found = FindSource();
                if (found != Source)
                {
                    if (found != null)
                        Plugin.Logger.LogInfo($"Speaker: repeating the Jukebox {Vector3.Distance(found.transform.position, transform.position):0.#} m away");
                    StopStream();
                    Source = found;
                }
            }

            if (Source == null || !Source.Broadcasting)
            {
                StopStream();
                return;
            }

            // the source's current track, opened paused; a new number from the jukebox means a new start (a track
            // that ended or failed here is not opened again: the jukebox moves on and gives a new number)
            if (_serial != Source.TrackSerial)
            {
                var path = Source.TrackPath;
                if (string.IsNullOrEmpty(path))
                    return;
                _stream.MinDistance = MinDistance;
                _stream.MaxDistance = MaxDistance;
                _stream.Open(path);
                _serial = Source.TrackSerial;
                _running = false;
            }

            var state = _stream.Poll();
            if (state == MusicStream.State.Failed || state == MusicStream.State.Ended)
            {
                // a failed file waits for the jukebox's next track; an ended one for the jukebox to move on
                _stream.Release();
                return;
            }
            _stream.SetPosition(SoundPoint());
            _stream.SetVolume(Source.ChannelVolume);

            var running = Source.Running;
            if (!running)
            {
                _stream.SetPaused(true);
                return;
            }
            if (state == MusicStream.State.Ready)
            {
                // joining a track already playing (built or loaded while it plays, or slower than the jukebox's wait)
                if (Source.TryGetPosition(out var at))
                {
                    _stream.Play(at);
                    _seekAt = Time.unscaledTime;
                    _running = true;
                }
                return;
            }
            _stream.SetPaused(false);
            KeepInStep();
        }

        private void KeepInStep()
        {
            if (Time.timeScale <= 0f || Time.unscaledTime - _seekAt < ResyncCooldown)
                return;   // nothing moves while the game is paused; a fresh seek needs a moment to settle
            if (!Source.TryGetPosition(out var theirs) || !_stream.TryGetPosition(out var ours))
                return;
            var drift = Mathf.Abs((float)theirs - ours);
            if (drift <= DriftMs)
                return;
            _stream.Seek(theirs);
            _seekAt = Time.unscaledTime;
            if (drift > 1000f)
                Plugin.Logger.LogInfo($"Speaker: was {drift / 1000f:0.0} s out of step with its Jukebox: put back");
        }

        // The nearest playing jukebox of the same base or sub; when neither is in one, the nearest within FollowRange.
        // The one already followed is kept while it plays.
        private JukeboxController FindSource()
        {
            var home = GetComponentInParent<SubRoot>();
            if (Source != null && Source.Broadcasting && SameHome(Source, home))
                return Source;
            JukeboxController best = null;
            var bestDistance = float.MaxValue;
            foreach (var jukebox in JukeboxController.All)
            {
                if (jukebox == null || !jukebox.Broadcasting || !SameHome(jukebox, home))
                    continue;
                var distance = (jukebox.transform.position - transform.position).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = jukebox;
                }
            }
            return best;
        }

        private bool SameHome(JukeboxController jukebox, SubRoot home)
        {
            var theirs = jukebox.GetComponentInParent<SubRoot>();
            if (home != null || theirs != null)
                return home == theirs;
            return (jukebox.transform.position - transform.position).sqrMagnitude <= FollowRange * FollowRange;
        }

        // ---- called by the jukebox, in its own frame, so they start and pause together ----

        public bool IsReadyFor(int serial)
        {
            if (!Built || _stream == null)
                return true;   // nothing to wait for
            if (_serial != serial)
                return false;
            return _stream.Ready || _stream.Now == MusicStream.State.Failed || _stream.Now == MusicStream.State.Closed;
        }

        public bool StartWith(int serial, uint positionMs)
        {
            if (_stream == null || _serial != serial || _stream.Now != MusicStream.State.Ready)
                return false;
            _stream.SetPosition(SoundPoint());
            _stream.Play(positionMs);
            _seekAt = Time.unscaledTime;
            _running = true;
            return true;
        }

        public void SetRunning(bool running, int serial)
        {
            if (_stream == null || _serial != serial || !_stream.Started || running == _running)
                return;
            _running = running;
            _stream.SetPaused(!running);
            if (running)
                _seekAt = Time.unscaledTime - ResyncCooldown;   // check the step at once after a pause
        }

        private void StopStream()
        {
            if (_stream == null)
                return;
            _stream.Release();
            _serial = -1;
            _running = false;
        }

        public Vector3 SoundPoint()
        {
            return _sound != null ? _sound.position : transform.position + transform.up * 0.5f;
        }

        // ---- hover ----

        public void Hover()
        {
            if (!Built)
                return;
            string sub;
            if (Source != null && Source.Running)
                sub = $"Repeating the Jukebox: {Source.TrackName}";
            else if (Source != null)
                sub = "Waiting for the Jukebox";
            else
                sub = "No Jukebox is playing in this base";
            HandReticle.main.SetText(HandReticle.TextType.Hand, "Speaker", false);
            HandReticle.main.SetText(HandReticle.TextType.HandSubscript, sub, false);
        }
    }

    // The speaker's body shows what it repeats on hover; clicking does nothing
    public class SpeakerHover : HandTarget, IHandTarget
    {
        public SpeakerController Owner;

        public void OnHandHover(GUIHand hand)
        {
            if (Owner != null)
                Owner.Hover();
        }

        public void OnHandClick(GUIHand hand)
        {
        }
    }
}
