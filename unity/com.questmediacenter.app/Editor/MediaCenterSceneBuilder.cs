using System.Collections.Generic;
using System.IO;
using QuestMediaCenter;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.XR.Interaction.Toolkit.UI;

/// <summary>
/// Tools > Media Center > Build Scene
/// Creates Assets/QuestMediaCenter/MediaCenter.unity: XR rig (from XR Interaction Toolkit Starter Assets),
/// event system for laser-pointer UI, dark cinema floor, and the MediaCenter object that builds the rest at runtime.
/// Also sets the two Player Settings the app needs (plain-HTTP to the laptop, internet permission).
/// </summary>
public static class MediaCenterSceneBuilder
{
    const string RootDir = "Assets/QuestMediaCenter";
    const string GeneratedDir = RootDir + "/Generated";
    const string ScenePath = RootDir + "/MediaCenter.unity";

    [MenuItem("Tools/Media Center/Build Scene", priority = 0)]
    public static void BuildScene()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        if (Resources.Load<TMPro.TMP_Settings>("TMP Settings") == null)
        {
            EditorUtility.DisplayDialog(
                "TextMeshPro resources needed",
                "Import them first: Window > TextMeshPro > Import TMP Essential Resources.\n\nThen run Tools > Media Center > Build Scene again.",
                "OK");
            return;
        }

        var rigPrefab = FindRigPrefab();
        if (rigPrefab == null)
        {
            EditorUtility.DisplayDialog(
                "XR rig not found",
                "Couldn't find the \"XR Origin (XR Rig)\" prefab.\n\n" +
                "Window > Package Manager > XR Interaction Toolkit > Samples > Starter Assets > Import.\n\n" +
                "Then run Tools > Media Center > Build Scene again.",
                "OK");
            return;
        }

        EnsureFolder(GeneratedDir);
        var screenMat = CreateOrUpdateMaterial("Screen", Color.white);
        var barMat = CreateOrUpdateMaterial("VisualizerBar", Color.white);
        var floorMat = CreateOrUpdateMaterial("Floor", new Color(0.03f, 0.032f, 0.04f));
        AssetDatabase.SaveAssets();

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        // Dark, unlit cinema: no skybox, no lights needed (everything uses unlit materials).
        RenderSettings.skybox = null;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.02f, 0.02f, 0.03f);
        RenderSettings.fog = false;

        var rig = (GameObject)PrefabUtility.InstantiatePrefab(rigPrefab, scene);
        rig.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        var disabled = DisableSmoothLocomotion(rig);
        foreach (var cam in rig.GetComponentsInChildren<Camera>(true))
        {
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.008f, 0.008f, 0.012f, 1f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 200f;
        }

        var eventSystem = new GameObject("EventSystem", typeof(EventSystem), typeof(XRUIInputModule));
        SceneManager_MoveToScene(eventSystem, scene);

        var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
        floor.name = "Floor";
        floor.transform.localScale = new Vector3(20f, 1f, 20f); // 200 m x 200 m
        floor.GetComponent<Renderer>().sharedMaterial = floorMat;

        var app = new GameObject("MediaCenter");
        var client = app.AddComponent<MediaServerClient>();
        var mc = app.AddComponent<MediaCenterApp>();
        mc.client = client;
        mc.screenMaterial = screenMat;
        mc.barMaterial = barMat;

        EditorSceneManager.MarkSceneDirty(scene);
        if (!EditorSceneManager.SaveScene(scene, ScenePath))
        {
            Debug.LogError("[MediaCenter] Could not save " + ScenePath);
            return;
        }

        AddSceneToBuild();
        var playerChanges = ApplyPlayerSettings();

        Debug.Log("[MediaCenter] Built " + ScenePath +
                  (disabled.Count > 0 ? "\n  Disabled smooth locomotion (seated app): " + string.Join(", ", disabled) : "") +
                  "\n  Player settings: " + string.Join("; ", playerChanges));
        EditorUtility.DisplayDialog("Media Center scene ready",
            "Scene saved to " + ScenePath + " and set as the first scene in the build.\n\n" +
            "Next: File > Build Profiles > Android > Build And Run (headset plugged in).",
            "Nice");
    }

    [MenuItem("Tools/Media Center/Open Server Config Folder", priority = 20)]
    public static void OpenServerFolder()
    {
        string server = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "server"));
        if (Directory.Exists(server)) EditorUtility.RevealInFinder(Path.Combine(server, "config.example.json"));
        else EditorUtility.DisplayDialog("Server folder not found", "Expected it at:\n" + server, "OK");
    }

    static void SceneManager_MoveToScene(GameObject go, UnityEngine.SceneManagement.Scene scene)
    {
        if (go.scene != scene) UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
    }

    static GameObject FindRigPrefab()
    {
        GameObject fallback = null;
        foreach (var guid in AssetDatabase.FindAssets("XR Origin t:Prefab"))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string name = Path.GetFileNameWithoutExtension(path);
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) continue;
            if (name == "XR Origin (XR Rig)") return go;
            if (fallback == null && name.StartsWith("XR Origin") && !name.Contains("Hands") && !name.Contains("AR")) fallback = go;
        }
        return fallback;
    }

    /// <summary>It's a seated media room: turn off thumbstick walking (snap turn + teleport stay).</summary>
    static List<string> DisableSmoothLocomotion(GameObject rig)
    {
        var names = new HashSet<string> { "ContinuousMoveProvider", "DynamicMoveProvider", "GrabMoveProvider", "TwoHandedGrabMoveProvider" };
        var disabled = new List<string>();
        foreach (var mb in rig.GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null || !names.Contains(mb.GetType().Name)) continue;
            mb.enabled = false;
            disabled.Add(mb.GetType().Name);
        }
        return disabled;
    }

    static Material CreateOrUpdateMaterial(string name, Color color)
    {
        string path = $"{GeneratedDir}/{name}.mat";
        var shader = GraphicsSettings.currentRenderPipeline != null ? Shader.Find("Universal Render Pipeline/Unlit") : null;
        if (shader == null) shader = Shader.Find(name == "Screen" ? "Unlit/Texture" : "Unlit/Color");

        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        else if (mat.shader != shader)
        {
            mat.shader = shader;
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        EditorUtility.SetDirty(mat);
        return mat;
    }

    static void EnsureFolder(string assetPath)
    {
        string[] parts = assetPath.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }

    static void AddSceneToBuild()
    {
        var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
        foreach (var s in EditorBuildSettings.scenes)
        {
            if (s.path == ScenePath) continue;
            scenes.Add(new EditorBuildSettingsScene(s.path, false)); // keep others listed, but off
        }
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    static List<string> ApplyPlayerSettings()
    {
        var changes = new List<string>();

        // The headset talks to the laptop over plain http://localhost (through the USB cable).
        if (PlayerSettings.insecureHttpOption != InsecureHttpOption.AlwaysAllowed)
        {
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            changes.Add("Allow downloads over HTTP = Always allowed");
        }
        if (!PlayerSettings.Android.forceInternetPermission)
        {
            PlayerSettings.Android.forceInternetPermission = true;
            changes.Add("Android Internet Access = Require");
        }

        string id = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        if (string.IsNullOrEmpty(id) || id.StartsWith("com.DefaultCompany") || id.StartsWith("com.unity.template"))
        {
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.questmediacenter.app");
            changes.Add("Package name = com.questmediacenter.app");
        }

        if (changes.Count == 0) changes.Add("already set");
        AssetDatabase.SaveAssets();
        return changes;
    }
}
