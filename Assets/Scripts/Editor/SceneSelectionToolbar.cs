using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Paps.UnityToolbarExtenderUIToolkit;

[Paps.UnityToolbarExtenderUIToolkit.MainToolbarElement("SceneSelectionToolbar")]
public class SceneSelectionToolbar : VisualElement
{
    private static List<SceneInfo> _scenes = new List<SceneInfo>();
    private static SceneInfo _sceneOpened;

    private DropdownField _dropdown;
    private Button _addButton;
    private Button _removeButton;

    // Registers the element in the Unity 6 toolbar system.
    // Placed in the Middle dock where your old script naturally rested.
    [UnityEditor.Toolbars.MainToolbarElement("SceneSelectionToolbar", defaultDockPosition = MainToolbarDockPosition.Middle)]
    public static UnityEditor.Toolbars.MainToolbarElement CreateDummy()
    {
        return null; // The Paps Toolbar Extender will swap this with our VisualElement
    }

    public void InitializeElement()
    {
        // 1. Setup layout styling
        style.flexDirection = FlexDirection.Row;
        style.alignItems = Align.Center;
        style.height = 20;

        // 2. Create the Dropdown
        _dropdown = new DropdownField();
        _dropdown.style.width = 220;
        _dropdown.style.marginTop = 0;
        _dropdown.style.marginBottom = 0;
        
        // Listen for user scene selections
        _dropdown.RegisterValueChangedCallback(evt => OnDropdownValueChanged(evt.newValue));

        // 3. Create the Add (+) Button
        _addButton = new Button(() => AddScene(_sceneOpened)) { text = "+" };
        _addButton.tooltip = "Add current scene to quick selector list";
        _addButton.style.height = 20;
        _addButton.style.width = 20;
        _addButton.style.paddingLeft = 0;
        _addButton.style.paddingRight = 0;

        // 4. Create the Remove (-) Button
        _removeButton = new Button(() => RemoveScene(_sceneOpened)) { text = "-" };
        _removeButton.tooltip = "Remove current scene from quick selector list";
        _removeButton.style.height = 20;
        _removeButton.style.width = 20;
        _removeButton.style.paddingLeft = 0;
        _removeButton.style.paddingRight = 0;

        // 5. Append elements to our main container
        Add(_dropdown);
        Add(_addButton);
        Add(_removeButton);

        // 6. Initialize Data & Subscriptions
        LoadFromPlayerPrefs();
        EditorSceneManager.sceneOpened += HandleSceneOpened;
        
        // Match state with the currently active scene
        SetOpenedScene(SceneManager.GetActiveScene());
    }

    private void OnDropdownValueChanged(string selectedName)
    {
        if (string.IsNullOrEmpty(selectedName)) return;

        // First index is the placeholder prompt
        if (selectedName == "Click on '+' to add current scene") return;

        var targetScene = _scenes.FirstOrDefault(s => s.Name == selectedName);
        if (targetScene != null && !string.IsNullOrEmpty(targetScene.Path))
        {
            EditorSceneManager.OpenScene(targetScene.Path);
        }
    }

    private void RefreshDisplayedOptions()
    {
        var options = new List<string> { "Click on '+' to add current scene" };
        options.AddRange(_scenes.Select(s => s.Name));
        
        _dropdown.choices = options;

        // Update button states depending on selected items
        bool isPlaceholder = _dropdown.value == "Click on '+' to add current scene";
        _addButton.SetEnabled(isPlaceholder);
        _removeButton.SetEnabled(!isPlaceholder && _dropdown.value != null);
    }

    private void HandleSceneOpened(Scene scene, OpenSceneMode mode) => SetOpenedScene(scene);

    private void SetOpenedScene(SceneInfo scene)
    {
        if (scene == null || string.IsNullOrEmpty(scene.Path)) return;

        _sceneOpened = scene;

        var existing = _scenes.FirstOrDefault(s => s.Path == scene.Path);
        if (existing != null)
        {
            _dropdown.SetValueWithoutNotify(existing.Name);
            _addButton.SetEnabled(false);
            _removeButton.SetEnabled(true);
        }
        else
        {
            _dropdown.SetValueWithoutNotify("Click on '+' to add current scene");
            _addButton.SetEnabled(true);
            _removeButton.SetEnabled(false);
        }

        SaveToPlayerPrefs(true);
    }

    private void SetOpenedScene(Scene scene) => SetOpenedScene(new SceneInfo(scene));

    private void AddScene(SceneInfo scene)
    {
        if (scene == null || string.IsNullOrEmpty(scene.Path)) return;

        if (_scenes.Any(s => s.Path == scene.Path))
            RemoveScene(scene);

        _scenes.Add(scene);
        RefreshDisplayedOptions();
        SetOpenedScene(scene);
        SaveToPlayerPrefs();
    }

    private void RemoveScene(SceneInfo scene)
    {
        _scenes.RemoveAll(s => s.Path == scene.Path);
        RefreshDisplayedOptions();
        SetOpenedScene(SceneManager.GetActiveScene());
        SaveToPlayerPrefs();
    }

    private void SaveToPlayerPrefs(bool onlyLatestOpenedScene = false)
    {
        if (!onlyLatestOpenedScene)
        {
            var serialized = string.Join(";", _scenes.Where(s => !string.IsNullOrEmpty(s.Path)).Select(s => s.Path));
            SetPref("SceneSelectionToolbar.Scenes", serialized);
        }

        if (_sceneOpened != null)
            SetPref("SceneSelectionToolbar.LatestOpenedScene", _sceneOpened.Path);
    }

    private void LoadFromPlayerPrefs()
    {
        var serialized = GetPref("SceneSelectionToolbar.Scenes");
        _scenes = serialized.Split(new char[] { ';' }, StringSplitOptions.RemoveEmptyEntries)
                            .Select(path => new SceneInfo(path))
                            .ToList();

        serialized = GetPref("SceneSelectionToolbar.LatestOpenedScene");

        RefreshDisplayedOptions();

        if (!string.IsNullOrEmpty(serialized))
            SetOpenedScene(new SceneInfo(serialized));
    }

    private static void SetPref(string name, string value) => EditorPrefs.SetString($"{Application.productName}_{name}", value);
    private static string GetPref(string name) => EditorPrefs.GetString($"{Application.productName}_{name}", "");

    [Serializable]
    public class SceneInfo
    {
        public string Name;
        public string Path;

        public SceneInfo(Scene scene)
        {
            Name = scene.name;
            Path = scene.path;
        }

        public SceneInfo(string path)
        {
            Name = System.IO.Path.GetFileNameWithoutExtension(path);
            Path = path;
        }
    }
}
