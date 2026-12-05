using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using FMOD;
using Godot;
using GodotFMODSharp.Editor;

namespace GodotFMODSharp;
    
/// <summary>
/// Added to project autloads by the plugin.
/// Serves as the main way to interact with Fmods API
/// </summary>
[Tool]
public partial class FmodServer : Node, ISerializationListener
{
    private FMOD.System _fmodSystem;
    private FMOD.Studio.System _fmodStudioSystem;

    // FMOD.System/FMOD.Studio.System are plain structs, but they're from a third-party (non-Godot) library, and
    // Godot's hot-reload snapshot only reliably round-trips types it recognizes as a Variant.
    private long _fmodSystemHandle;
    private long _fmodStudioSystemHandle;

    public static FmodStudioSystem FmodStudioSystem;
    public static FmodSystem FmodSystem;

    public static List<FmodListener> Listeners = new();
    public static readonly int MaxListenerCount = 1;
        
    private static List<EventInstance> _runningEventInstances = new();

    // Kept alive for the lifetime of this node: FMOD only holds the raw unmanaged function pointers, so if these
    // delegates aren't rooted somewhere they're eligible for GC as soon as SetFmodFileSystem() returns, and FMOD
    // calling back into a collected delegate crashes the process ("callback was made on a garbage collected delegate").
    private FILE_OPEN_CALLBACK _fileOpenCallback;
    private FILE_CLOSE_CALLBACK _fileCloseCallback;
    private FILE_ASYNCREAD_CALLBACK _fileAsyncReadCallback;
    private FILE_ASYNCCANCEL_CALLBACK _fileAsyncCancelCallback;

    public override void _Ready()
    {
        // FMOD only starts queued sounds and applies parameters on Update(), so keep updating while the tree is paused
        ProcessMode = ProcessModeEnum.Always;

        // Load the FMOD dlls for editor play manually. This way we don't have to clutter up the project root directory with dlls.
        // An exported game will instead have the fmod dlls exported directly next to the executable
        if (OS.HasFeature("editor") || OS.HasFeature("editor_runtime") || OS.HasFeature("editor_hint"))
        {
            FmodDllLoader.LoadFmodDllsForEditor();
        }
        
        // Register the plugin settings again at runtime to make sure the default values are set 
        FmodPluginSettings.RegisterFmodSettings();
        
        InitializeFmodStudio();
    }

    private void InitializeFmodStudio()
    {
        // Start the custom filesystem for loading fmod events from godot packages
        FmodGodotFileSystem.Instance.Start();
        
        // Initialize FMOD Studio & Core
        FMOD.Studio.System.create(out _fmodStudioSystem);
        // Might have to be called after the fmodStudio initialize function? I am not certain
        _fmodStudioSystem.getCoreSystem(out _fmodSystem);
        
        // Initialize FMOD Studio
        int maxChannels = (int)ProjectSettings.GetSetting(FmodPluginSettings.MaxChannels.propertyPath);
        var result = _fmodStudioSystem.initialize(maxChannels, FMOD.Studio.INITFLAGS.NORMAL, FMOD.INITFLAGS.NORMAL, IntPtr.Zero);
        if (result != RESULT.OK)
        {
            GD.PrintErr("Failed to initialize FmodStudio: " + result);
        }
        
        // Set the FMOD file system to be compatible with Godot's filesystem
        SetFmodFileSystem();

        // Initialize the FMOD wrapper classes
        FmodStudioSystem = new FmodStudioSystem(ref _fmodStudioSystem);
        FmodSystem = FmodStudioSystem.GetCoreSystem();
        
        // Set Fmod config based on project settings
        int sampleRate = (int)ProjectSettings.GetSetting(FmodPluginSettings.SampleRate.propertyPath);
        FmodSpeakerMode speakerMode = (FmodSpeakerMode)(int)ProjectSettings.GetSetting(FmodPluginSettings.SpeakerMode.propertyPath);
        int rawSpeakerCount = (int)ProjectSettings.GetSetting(FmodPluginSettings.RawSpeakerCount.propertyPath);
        FmodSystem.SetSoftwareFormat(sampleRate, speakerMode, rawSpeakerCount);
                
        // Fmod in its own documentation states that the master banks should be loaded at the start and usually are never unloaded
        LoadMasterBanks();
        // Load the other banks in the banks folder too, in the editor (for the FmodExplorer) and at runtime.
        LoadAllBanksInProject();
        
        // Listeners aren't needed in the editor
        FmodStudioSystem.SetNumListeners(MaxListenerCount);
        Listeners.Capacity = MaxListenerCount;
    }

    /// <summary>
    /// Sets the Fmod file system to be compatible with Godots filesystem
    /// Basically lets us pass res:\ paths directly to Fmod and it will load the files correctly
    /// </summary>
    private void SetFmodFileSystem()
    {
        _fileOpenCallback = FmodGodotFileSystem.Instance.FmodFileOpenCallback;
        _fileCloseCallback = FmodGodotFileSystem.Instance.FmodFileCloseCallback;
        _fileAsyncReadCallback = FmodGodotFileSystem.Instance.FmodAsyncReadCallback;
        _fileAsyncCancelCallback = FmodGodotFileSystem.Instance.FmodAsyncCancelCallback;
        _fmodSystem.setFileSystem(_fileOpenCallback, _fileCloseCallback, null, null, _fileAsyncReadCallback, _fileAsyncCancelCallback, -1);
    }

    public void OnBeforeSerialize()
    {
        foreach(var b in FmodStudioSystem.GetBanks())
        {
            b.Unload();
        }
        
        FmodGodotFileSystem.Instance.Finish();
        _fileOpenCallback = null;
        _fileCloseCallback = null;
        _fileAsyncReadCallback = null;
        _fileAsyncCancelCallback = null;

        _fmodSystemHandle = _fmodSystem.handle.ToInt64();
        _fmodStudioSystemHandle = _fmodStudioSystem.handle.ToInt64();
    }
    
    public void OnAfterDeserialize()
    {
        _fmodSystem.handle = new IntPtr(_fmodSystemHandle);
        _fmodStudioSystem.handle = new IntPtr(_fmodStudioSystemHandle);

        FmodGodotFileSystem.Instance.Start();
        SetFmodFileSystem();

        FmodStudioSystem = new FmodStudioSystem(ref _fmodStudioSystem);
        FmodSystem = FmodStudioSystem.GetCoreSystem();

        LoadMasterBanks();
        LoadAllBanksInProject();
    }

    /// <summary>
    /// Loads every non-master bank in the banks folder. Only that folder, so a second export elsewhere in the
    /// project can't shadow it (banks are cached by file name and FMOD rejects duplicate bank GUIDs).
    /// </summary>
    private static void LoadAllBanksInProject()
    {
        string banksPath = (string)ProjectSettings.GetSetting(FmodPluginSettings.BanksPath.propertyPath);
        if (string.IsNullOrEmpty(banksPath)) { return; }

        // Filter out "Master" banks. Might be an issue if users name their banks something with "Master" in the name.
        FmodEditorHelpers.GetAllFilesAtPath(banksPath, ".bank", false)
            .Where(x => !x.GetFile().Contains("Master"))
            .ToList()
            .ForEach(x => LoadBankAtPath(x));
    }

    /// <summary>
    /// Unloads every bank and loads them again from disk, re-reading the banks path setting.
    /// Stops any event playing from those banks.
    /// </summary>
    public static void ReloadAllBanks()
    {
        foreach (Bank bank in FmodStudioSystem.GetBanks())
        {
            bank.Unload();
        }
        FmodCache.Clear();
        GodotFmod.ClearEventCache();
        FmodStudioSystem.FlushCommands();

        LoadMasterBanks();
        LoadAllBanksInProject();
    }

    public override void _Process(double delta)
    {
        // Updating FmodStudio also updates the core system under the hood
        if(FmodStudioSystem != null) { FmodStudioSystem.Update(); }

        // Listeners only need to be updated in actual games
        if (!Engine.IsEditorHint())
        {
            UpdateListeners();   
        }
    }

    private static void LoadMasterBanks()
    {
        string banksPath = (string)ProjectSettings.GetSetting(FmodPluginSettings.BanksPath.propertyPath);
        if (string.IsNullOrEmpty(banksPath))
        {
            GD.PrintErr("Banks path is empty in the GodotFMODSharp plugin settings! The plugin wont work correctly! Set the path and restart Godot.");
            return;
        }

        DirAccess banksDir = DirAccess.Open(banksPath);
        if (banksDir == null)
        {
            GD.PrintErr("FMOD: Banks path doesn't exist: " + banksPath);
            return;
        }

        string [] masterBanks = banksDir.GetFiles().Where(x =>
        {
            if(x.EndsWith(".bank") && x.Contains("Master")) { return true; }
            return false;
        }).ToArray();
        
        foreach (var masterBank in masterBanks)
        {
            var resPath = Path.Combine(banksPath, masterBank);
            LoadBankAtPath(resPath);
        }
    }

    public static Bank LoadBankAtPath(string path, FmodLoadBankFlags flags = FmodLoadBankFlags.NORMAL)
    {
        Bank newBank = FmodStudioSystem.LoadBankFile(path, flags);
        return newBank;
    }

    private void UpdateListeners()
    {
        for (int i = 0; i < Listeners.Count; i++)
        {
            var listenerNode = Listeners[i].Node;
            if(listenerNode == null) { continue; }
            var attributes = new Fmod3DAttributes(listenerNode);
            _fmodStudioSystem.setListenerAttributes(i, attributes.ToFmodAttributes());
            _fmodStudioSystem.setListenerWeight(i, Listeners[i].Weight);
        }
    }
}