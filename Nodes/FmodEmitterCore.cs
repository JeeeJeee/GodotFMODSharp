using System;
using System.Collections.Generic;
using Godot;

namespace GodotFMODSharp.Emitters;

public delegate void FmodTimelineBeatHandler(Godot.Collections.Dictionary parameters);
public delegate void FmodTimelineMarkerHandler(Godot.Collections.Dictionary parameters);
public delegate void FmodEmitterEventHandler();

/// <summary>
/// Shared FMOD event playback logic for <see cref="Fmod2DEmitter"/> and <see cref="Fmod3DEmitter"/>.
/// Mirrors the FmodEventEmitter CRTP base from utopia-rise/fmod-gdextension (src/nodes/fmod_event_emitter.h),
/// implemented via composition since a C# node can't share a common base below Node2D/Node3D.
/// </summary>
public class FmodEmitterCore
{
    private readonly Node _owner;
    private readonly Func<Fmod3DAttributes> _getAttributes;

    public bool Attached = true;
    public bool Autoplay;
    public bool AutoRelease;
    public bool AllowFadeout = true;
    public float Volume = 1.0f;

    public string EventGuid { get; private set; }
    public EventDescription EventDescription { get; private set; }
    public EventInstance CurrentEventInstance { get; private set; }

    private readonly Dictionary<string, float> _parameters = new();

    public event FmodTimelineBeatHandler TimelineBeat;
    public event FmodTimelineMarkerHandler TimelineMarker;
    public event FmodEmitterEventHandler Started;
    public event FmodEmitterEventHandler Restarted;
    public event FmodEmitterEventHandler Stopped;
    public event FmodEmitterEventHandler StartFailed;

    public FmodEmitterCore(Node owner, Func<Fmod3DAttributes> getAttributes)
    {
        _owner = owner;
        _getAttributes = getAttributes;
    }

    public void Ready()
    {
        if (Engine.IsEditorHint()) { return; }

        if (Autoplay)
        {
            Play();
        }
        else if (!string.IsNullOrEmpty(EventGuid))
        {
            LoadEvent();
        }
    }

    public void Process()
    {
        if (Engine.IsEditorHint() || CurrentEventInstance == null) { return; }

        if (!CurrentEventInstance.IsValid())
        {
            if (AutoRelease)
            {
                if (GodotObject.IsInstanceValid(_owner) && !_owner.IsQueuedForDeletion()) { _owner.QueueFree(); }
                return;
            }
            if (Autoplay) { Play(); }
            return;
        }

        if (Attached)
        {
            UpdateAttributes(CurrentEventInstance);
        }
    }

    public void ExitTree()
    {
        if (Engine.IsEditorHint() || CurrentEventInstance == null) { return; }
        Stop();
    }

    /// <summary>
    /// Stops and unloads any currently playing event and points the emitter at a new one.
    /// Mirrors set_event_guid, minus the C++ base's auto-reload/auto-restart (callers here call Play() explicitly).
    /// </summary>
    public void SetEventGuid(string guid)
    {
        if (guid == EventGuid) { return; }

        Stop();
        CurrentEventInstance = null;
        EventDescription = null;
        EventGuid = guid;

        if (Autoplay) { Play(); }
    }

    public void Play(bool restartIfPlaying = true) => PlayInternal(oneShot: false, shouldStart: restartIfPlaying);

    public void PlayOneShot() => PlayInternal(oneShot: true, shouldStart: true);

    private void PlayInternal(bool oneShot, bool shouldStart)
    {
        EventInstance instance;
        if (oneShot)
        {
            instance = CreateInstance();
        }
        else if (CurrentEventInstance == null || !CurrentEventInstance.IsValid())
        {
            instance = LoadEvent();
        }
        else
        {
            instance = CurrentEventInstance;
        }

        if (instance == null) { return; }

        instance.SetVolume(Volume);
        ApplyParameters(instance);
        UpdateAttributes(instance);

        if (!shouldStart && instance.GetPlaybackState() != FmodPlaybackState.STOPPED) { return; }

        instance.Start();

        if (oneShot) { instance.Release(); }
    }

    public void Stop()
    {
        if (CurrentEventInstance == null || !CurrentEventInstance.IsValid()) { return; }
        CurrentEventInstance.Stop(AllowFadeout ? FmodStopMode.ALLOWFADEOUT : FmodStopMode.IMMIDIATE);
    }

    public void SetParameter(string parameterName, float value)
    {
        _parameters[parameterName] = value;
        if (CurrentEventInstance != null && CurrentEventInstance.IsValid())
        {
            CurrentEventInstance.SetParameterByName(parameterName, value);
        }
    }

    public float GetParameter(string parameterName)
    {
        return _parameters.TryGetValue(parameterName, out float value) ? value : 0f;
    }

    public bool IsPlaying()
    {
        return CurrentEventInstance != null && CurrentEventInstance.IsValid() &&
               CurrentEventInstance.GetPlaybackState() != FmodPlaybackState.STOPPED;
    }

    public void SetPaused(bool paused) => CurrentEventInstance?.SetPaused(paused);

    public bool IsPaused() => CurrentEventInstance != null && CurrentEventInstance.IsValid() && CurrentEventInstance.IsPaused();

    private EventInstance LoadEvent()
    {
        CurrentEventInstance = CreateInstance();
        if (CurrentEventInstance == null) { return null; }

        HookCallbacks(CurrentEventInstance);
        return CurrentEventInstance;
    }

    private EventInstance CreateInstance()
    {
        return LoadEventDescriptionIfNeeded() ? EventDescription.CreateInstance() : null;
    }

    private bool LoadEventDescriptionIfNeeded()
    {
        // IsValid fails once its bank was reloaded
        if (EventDescription != null && EventDescription.IsValid()) { return true; }
        if (string.IsNullOrEmpty(EventGuid)) { return false; }

        if (!FmodServer.FmodStudioSystem.GetEventByGuid(EventGuid, out var description)) { return false; }

        EventDescription = description;
        return true;
    }

    private void UpdateAttributes(EventInstance instance)
    {
        var attributes = _getAttributes();
        instance.Set3DAttributes(ref attributes);
    }

    private void ApplyParameters(EventInstance instance)
    {
        foreach (var (name, value) in _parameters)
        {
            instance.SetParameterByName(name, value);
        }
    }

    private void HookCallbacks(EventInstance instance)
    {
        instance.EnableCallbacks();
        instance.TimelineBeat += dict => TimelineBeat?.Invoke(dict);
        instance.TimelineMarker += dict => TimelineMarker?.Invoke(dict);
        instance.Started += () => Started?.Invoke();
        instance.Restarted += () => Restarted?.Invoke();
        instance.Stopped += () => Stopped?.Invoke();
        instance.StartFailed += () => StartFailed?.Invoke();
    }
}
