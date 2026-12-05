#if TOOLS
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;

using GodotFMODSharp;

[Tool]
public partial class FmodBankExplorer : Window
{
    [Export] private Button _closeButton;
    [Export] private Button _refreshBanksButton;
    [Export] private Tree _tree;
    [Export] private LineEdit _treeSearchBar;
    [Export] private Label _guidLabel;
    [Export] private Label _pathLabel;
    [Export] private PanelContainer _pathBg;
    [Export] private Button _copyGuidButton;
    [Export] private Button _copyPathButton;
    [Export] private PanelContainer _eventPlayControls;
    [Export] private Button _playButton;
    [Export] private Button _stopButton;

    private static readonly Texture2D FmodIcon = GD.Load<Texture2D>("res://addons/GodotFMODSharp/icons/fmod_icon.svg");
    private static readonly Texture2D VcaIcon = GD.Load<Texture2D>("res://addons/GodotFMODSharp/icons/vca_icon.svg");
    private static readonly Texture2D BankIcon = GD.Load<Texture2D>("res://addons/GodotFMODSharp/icons/bank_icon.svg");
    private static readonly Texture2D EventIcon = GD.Load<Texture2D>("res://addons/GodotFMODSharp/icons/event_icon.svg");
    private static readonly Texture2D BusIcon = GD.Load<Texture2D>("res://addons/GodotFMODSharp/icons/bus_icon.svg");
    private static readonly Texture2D SnapshotIcon = GD.Load<Texture2D>("res://addons/GodotFMODSharp/icons/snapshot_icon.svg");

    private EventDescription _currentlySelectedEvent;
    private EventInstance _currentEventInstance;
    private bool _hasOpenedBefore;

    // Collapse state from before the search started, restored when the search is cleared.
    private readonly Dictionary<ulong, bool> _collapsedBeforeSearch = new();
    private bool _isSearching;

    public override void _Ready()
    {
        CloseRequested += CloseWindow;
        _closeButton.Pressed += CloseWindow;
        _refreshBanksButton.Pressed += OnRefreshBanksButtonPressed;
        _tree.ItemSelected += OnTreeItemSelected;
        
        Texture2D copyIcon = EditorInterface.Singleton.GetEditorTheme().GetIcon("ActionCopy", "EditorIcons");
        _copyPathButton.Icon = copyIcon;
        _copyPathButton.Pressed += () =>
        {
            DisplayServer.ClipboardSet(_pathLabel.Text);
        };
        _copyGuidButton.Icon = copyIcon;
        _copyGuidButton.Pressed += () =>
        {
            DisplayServer.ClipboardSet(_guidLabel.Text);
        };

        _playButton.Pressed += () =>
        {
            if (_currentlySelectedEvent == null || !_currentlySelectedEvent.IsValid())
            {
                GD.PrintErr("EventDescription is invalid");
                return;
            }
            if(_currentEventInstance != null) { _currentEventInstance.Stop(); }
            _currentEventInstance = _currentlySelectedEvent.CreateInstance();
            _currentEventInstance.Start();
        };
        _stopButton.Pressed += () =>
        {
            if(_currentEventInstance == null) { return; }
            _currentEventInstance.Stop();
            _currentEventInstance.Release();
        };

        _treeSearchBar.TextChanged += UpdateTreeSearch;
    }

    public void ToggleVisible()
    {
        if (Visible)
        {
            CloseWindow();
            return;
        }
        if (_hasOpenedBefore)
        {
            Show();
            return;
        }
        // First open: build the tree and center once, after that the window keeps its tree, size and position.
        _hasOpenedBefore = true;
        RegenerateTree();
        PopupCentered();
    }

    private void UpdateTreeSearch(string query)
    {
        TreeItem root = _tree.GetRoot();
        if (root == null) { return; }

        query = query.Trim();
        if (query.Length == 0)
        {
            if (_isSearching)
            {
                ClearTreeFilter(root);
            }
            return;
        }

        if (!_isSearching)
        {
            _isSearching = true;
            SaveCollapsedState(root);
        }
        // Root is hidden (hide_root), so filter from its children.
        foreach (TreeItem child in root.GetChildren())
        {
            FilterTreeItem(child, query, false);
        }
    }

    // Shows an item if it, an ancestor or a descendant matches. Expands ancestors of matches.
    // Returns whether the item or a descendant matches.
    private bool FilterTreeItem(TreeItem item, string query, bool ancestorMatched)
    {
        bool selfMatched = item.GetText(0).Contains(query, StringComparison.OrdinalIgnoreCase);
        bool descendantMatched = false;
        foreach (TreeItem child in item.GetChildren())
        {
            descendantMatched |= FilterTreeItem(child, query, ancestorMatched || selfMatched);
        }

        item.Visible = ancestorMatched || selfMatched || descendantMatched;
        if (descendantMatched) { item.Collapsed = false; }
        return selfMatched || descendantMatched;
    }

    private void SaveCollapsedState(TreeItem item)
    {
        _collapsedBeforeSearch[item.GetInstanceId()] = item.Collapsed;
        foreach (TreeItem child in item.GetChildren()) { SaveCollapsedState(child); }
    }

    private void ClearTreeFilter(TreeItem root)
    {
        RestoreTreeItem(root);
        _collapsedBeforeSearch.Clear();
        _isSearching = false;
        TreeItem selected = _tree.GetSelected();
        if (selected != null) { _tree.ScrollToItem(selected, true); }
    }

    private void RestoreTreeItem(TreeItem item)
    {
        item.Visible = true;
        if (_collapsedBeforeSearch.TryGetValue(item.GetInstanceId(), out bool collapsed)) { item.Collapsed = collapsed; }
        foreach (TreeItem child in item.GetChildren()) { RestoreTreeItem(child); }
    }

    private void OnTreeItemSelected()
    {
        string metaDataFmodPath = (string)_tree.GetSelected().GetMetadata(0);
        if (string.IsNullOrEmpty(metaDataFmodPath) || metaDataFmodPath.Contains("bus:") || !FmodServer.FmodStudioSystem.GetEventByPath(metaDataFmodPath, out EventDescription eventDescription))
        {
            _pathBg.Visible = false;
            _eventPlayControls.Visible = false;
            _currentlySelectedEvent = null;
            return;
        }
        _pathBg.Visible = true;
        _guidLabel.Text = eventDescription.GetGuid().ToStringExact();
        _pathLabel.Text = metaDataFmodPath;
        _copyGuidButton.Visible = true;
        _copyPathButton.Visible = true;
        _eventPlayControls.Visible = true;
        _currentlySelectedEvent = eventDescription;
    }

    private List<T> GetSortedByPath<T>(T[] items) where T : IFmodPath
    {
        return items.OrderBy(x => x.GetPath()).ToList();
    }
    
    public void RegenerateTree()
    {
        _tree.Clear();
        _collapsedBeforeSearch.Clear();
        _isSearching = false;
        
        TreeItem rootItem = _tree.CreateItem();
        rootItem.SetText(0, "Fmod objects");
        rootItem.SetIcon(0, FmodIcon);
        
        foreach (Bank bank in FmodServer.FmodStudioSystem.GetBanks())
        {
            TreeItem bankItem = _tree.CreateItem(rootItem);
            bankItem.SetText(0, ProjectSettings.LocalizePath(bank.GetPath()));
            bankItem.SetIcon(0, BankIcon);
            
            var busItem = _tree.CreateItem(bankItem);
            busItem.SetText(0, "Busses");
            busItem.SetIcon(0, BusIcon);
            AddItemsToTree(busItem, GetSortedByPath(bank.GetBusses()));
            
            var vcaItem = _tree.CreateItem(bankItem);
            vcaItem.SetText(0, "VCAs");
            vcaItem.SetIcon(0, VcaIcon);
            AddItemsToTree(vcaItem, GetSortedByPath(bank.GetVCAs()));
            
            var eventItem = _tree.CreateItem(bankItem);
            eventItem.SetText(0, "Events");
            eventItem.SetIcon(0, EventIcon);
            AddItemsToTree(eventItem, GetSortedByPath(bank.GetEvents()));
        }

        UpdateTreeSearch(_treeSearchBar.Text);
    }
    
    private void AddItemsToTree<T>(TreeItem topMostItem, List<T> items)
    {
        foreach(T inObject in items)
        {
            string fmodPath = ((IFmodPath)inObject).GetPath();
            
            string[] pathParts = fmodPath.Split('/', StringSplitOptions.RemoveEmptyEntries).ToArray();
            TreeItem currentItem = topMostItem;
            for (int i = 0; i < pathParts.Length; i++)
            {
                string pathPart = pathParts[i] == "bus:" ? "Master" : pathParts[i];
                if (pathPart == "event:") continue;
                
                // find existing nodes
                TreeItem foundItem = null;
                foreach (TreeItem item in currentItem.GetChildren())
                {
                    if (item.GetText(0) == pathPart)
                    {
                        foundItem = item;
                        break;
                    }
                }

                if (foundItem == null)
                {
                    foundItem = currentItem.CreateChild();
                    
                    bool isLeaf = i == pathParts.Length - 1;
                    foundItem.SetText(0, pathPart);
                    foundItem.SetIcon(0, isLeaf ? _GetIconForFmodPath(fmodPath) : null);
                    foundItem.SetMetadata(0, isLeaf ? fmodPath : "");
                }

                currentItem = foundItem;
            }
        }
    }

    /// <summary>
    /// TreeItems, being godot native can't hold C# types inside their metadata.
    /// So we clone the displayed tree here so we can query any information we want from the results.
    /// </summary>
    private void ConstructInternalTree()
    {
        
    }
    
    private Texture2D _GetIconForFmodPath(string path)
    {
        Texture2D icon;
        if (path.EndsWith(".snapshot")) { return SnapshotIcon; }
        if (path.EndsWith(".vca")) { return VcaIcon; }
        if (path.EndsWith(".bank")) { return BankIcon; }
        return null;
    }
    
    private void OnRefreshBanksButtonPressed()
    {
        _currentEventInstance?.Stop();
        _currentEventInstance?.Release();
        _currentEventInstance = null;
        _currentlySelectedEvent = null;
        _pathBg.Visible = false;
        _eventPlayControls.Visible = false;

        FmodServer.ReloadAllBanks();
        RegenerateTree();
    }

    private void CloseWindow()
    {
        _currentEventInstance?.Stop();
        _currentEventInstance?.Release();
        Visible = false;
    }
}
#endif