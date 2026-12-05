using Godot;
using GodotFMODSharp;

namespace GodotFMODSharp.Emitters;

/// <summary>
/// Global classes can't be subclassed, so instead this class is created as a child of the GlobalClasses 3D listener and 2D listener
/// </summary>
public partial class FmodListener : Node, ISerializationListener
{
    public Node LinkedListenerNode;
    public float Weight = 1;

    public override void _Ready()
    {
        FmodServer.FmodStudioSystem.AddListener(LinkedListenerNode, Weight);
    }

    // Loading a save replaces the level, the new one brings its own listener
    public override void _ExitTree()
    {
        FmodServer.FmodStudioSystem.RemoveListener(LinkedListenerNode);
    }

    public void OnBeforeSerialize() { }

    /// <summary>
    /// FmodServer.Listeners is static, so it resets to empty on every hot reload the same way FmodStudioSystem/
    /// FmodCache do - _Ready() doesn't run again for an already-alive node, so nothing else would re-add this
    /// listener. CallDeferred because hot-reload restores script instances in an unspecified order - this has
    /// to run after FmodServer has already rebuilt FmodStudioSystem, not before.
    /// </summary>
    public void OnAfterDeserialize()
    {
        CallDeferred(nameof(ReregisterListener));
    }

    private void ReregisterListener()
    {
        FmodServer.FmodStudioSystem.AddListener(LinkedListenerNode, Weight);
    }
}