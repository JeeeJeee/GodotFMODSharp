using Godot;

namespace GodotFMODSharp.Emitters;

[GlobalClass, Icon("res://addons/GodotFMODSharp/icons/fmod_emitter.png")]
public partial class Fmod3DEmitter : Node3D
{
    private readonly FmodEmitterCore _core;

    public Fmod3DEmitter()
    {
        _core = new FmodEmitterCore(this, () => new Fmod3DAttributes(this));
    }

    public Fmod3DEmitter(string eventGuid) : this()
    {
        EventGuid = eventGuid;
    }

    [Export] public string EventGuid { get => _core.EventGuid; set => _core.SetEventGuid(value); }
    [Export] public bool Attached { get => _core.Attached; set => _core.Attached = value; }
    [Export] public bool Autoplay { get => _core.Autoplay; set => _core.Autoplay = value; }
    [Export] public bool AutoRelease { get => _core.AutoRelease; set => _core.AutoRelease = value; }
    [Export] public bool AllowFadeout { get => _core.AllowFadeout; set => _core.AllowFadeout = value; }
    [Export] public float Volume { get => _core.Volume; set => _core.Volume = value; }

    public EventDescription EventDescription => _core.EventDescription;
    public EventInstance CurrentEventInstance => _core.CurrentEventInstance;

    public event FmodTimelineBeatHandler TimelineBeat { add => _core.TimelineBeat += value; remove => _core.TimelineBeat -= value; }
    public event FmodTimelineMarkerHandler TimelineMarker { add => _core.TimelineMarker += value; remove => _core.TimelineMarker -= value; }
    public event FmodEmitterEventHandler Started { add => _core.Started += value; remove => _core.Started -= value; }
    public event FmodEmitterEventHandler Restarted { add => _core.Restarted += value; remove => _core.Restarted -= value; }
    public event FmodEmitterEventHandler Stopped { add => _core.Stopped += value; remove => _core.Stopped -= value; }
    public event FmodEmitterEventHandler StartFailed { add => _core.StartFailed += value; remove => _core.StartFailed -= value; }

    public override void _Ready() => _core.Ready();
    public override void _Process(double delta) => _core.Process();
    public override void _ExitTree() => _core.ExitTree();

    public void Play(bool restartIfPlaying = true) => _core.Play(restartIfPlaying);
    public void PlayOneShot() => _core.PlayOneShot();
    public void Stop() => _core.Stop();
    public void SetParameter(string parameterName, float value) => _core.SetParameter(parameterName, value);
    public float GetParameter(string parameterName) => _core.GetParameter(parameterName);
    public bool IsPlaying() => _core.IsPlaying();
    public void SetPaused(bool paused) => _core.SetPaused(paused);
    public bool IsPaused() => _core.IsPaused();
}
