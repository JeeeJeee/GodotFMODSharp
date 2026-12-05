using System.Collections.Generic;
using Godot;
using GodotFMODSharp.Emitters;

namespace GodotFMODSharp;

/// <summary>
/// Static helpers for playing FMOD events from game code
/// </summary>
public static class GodotFmod
{
    // Looked up once per GUID. Null for one that wasn't found, so a bad GUID only logs once
    private static readonly Dictionary<string, EventDescription> FmodEventsByGuid = new();

    /// <summary>
    /// Plays a one shot sound effect using an FMOD Guid. PlayOneShot() releases the instance back to FMOD immediately
    /// after starting it, so unlike Autoplay/Play() there's no callback to hook and nothing to wait on before freeing this node
    /// </summary>
    public static void PlayOneShotFmodEvent(this Node n, string eventGuid) => n.PlayOneShotFmodEvent(eventGuid, 1f, null, 0f);

    /// <summary>
    /// Like <see cref="PlayOneShotFmodEvent(Node, string)"/> with a volume, and a parameter set when <paramref name="parameterName"/> isn't empty
    /// </summary>
    public static void PlayOneShotFmodEvent(this Node n, string eventGuid, float volume, string parameterName, float parameterValue)
    {
        if (string.IsNullOrEmpty(eventGuid))
        {
            return;
        }

        // Guid is assigned after AddChild, not via the constructor, so _Ready() doesn't eagerly LoadEvent() a persistent instance we don't want
        Fmod3DEmitter eventEmitter3D = new Fmod3DEmitter();
        n.AddChild(eventEmitter3D);
        eventEmitter3D.EventGuid = eventGuid;
        eventEmitter3D.Volume = volume;
        if (!string.IsNullOrEmpty(parameterName)) { eventEmitter3D.SetParameter(parameterName, parameterValue); }
        eventEmitter3D.PlayOneShot();
        eventEmitter3D.QueueFree();
    }

    /// <summary>
    /// Plays a one shot FMOD event with no position, for UI and other sounds that aren't in the world. Adds no node
    /// </summary>
    public static void PlayOneShot2DFmodEvent(string eventGuid)
    {
        if (string.IsNullOrEmpty(eventGuid) || FmodServer.FmodStudioSystem == null)
        {
            return;
        }

        if (!FmodEventsByGuid.TryGetValue(eventGuid, out EventDescription description))
        {
            FmodServer.FmodStudioSystem.GetEventByGuid(eventGuid, out description);
            FmodEventsByGuid[eventGuid] = description;
        }

        if (description == null)
        {
            return;
        }

        // Released straight away, FMOD frees it once it finishes playing
        EventInstance instance = description.CreateInstance();
        instance.Start();
        instance.Release();
    }

    /// <summary>
    /// Forgets cached event lookups. Their handles die when banks are reloaded
    /// </summary>
    public static void ClearEventCache()
    {
        FmodEventsByGuid.Clear();
    }
}
