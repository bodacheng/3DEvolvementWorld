using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>Exercises asynchronous startup and handle release/reload without touching player saves.</summary>
[InitializeOnLoad]
public static class EnvTestAddressablesValidation
{
    private const string RunningKey = "EnvTestAddressablesValidation.Running";
    private const string StageKey = "EnvTestAddressablesValidation.Stage";
    private const string StartedKey = "EnvTestAddressablesValidation.Started";
    private const string ErrorsKey = "EnvTestAddressablesValidation.Errors";

    static EnvTestAddressablesValidation()
    {
        EditorApplication.update += Update;
        Application.logMessageReceived += (message, trace, type) =>
        {
            if (SessionState.GetBool(RunningKey, false) &&
                (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                SessionState.SetInt(ErrorsKey, SessionState.GetInt(ErrorsKey, 0) + 1);
        };
    }

    [MenuItem("Tools/Content/Validate Local Runtime Lifecycle")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before validation.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EnvTestAddressables.ConfigureLocal();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetInt(StageKey, 0);
        SessionState.SetInt(ErrorsKey, 0);
        SessionState.SetFloat(StartedKey, (float)EditorApplication.timeSinceStartup);
        SessionState.SetBool(RunningKey, true);
        EditorApplication.EnterPlaymode();
    }

    private static void Update()
    {
        if (!SessionState.GetBool(RunningKey, false)) return;
        if (EditorApplication.timeSinceStartup - SessionState.GetFloat(StartedKey, 0f) > 90)
        {
            Finish(new InvalidOperationException("Local content lifecycle validation timed out."));
            return;
        }
        if (!EditorApplication.isPlaying) return;
        try
        {
            if (!string.IsNullOrEmpty(WorldAssets.Error)) throw new InvalidOperationException(WorldAssets.Error);
            int stage = SessionState.GetInt(StageKey, 0);
            EvolvingVoxelGame world = EvolvingVoxelGame.Instance;
            if (stage == 1)
            {
                if (world != null) return;
                if (UnityEngine.Object.FindAnyObjectByType<DreamRoomUIView>(FindObjectsInactive.Include) != null)
                    throw new InvalidOperationException("Destroyed world retained its instantiated UI.");
                if (WorldAssets.IsReady) throw new InvalidOperationException("Destroyed world retained Addressables handles.");
                new GameObject("Reloaded world content validation").AddComponent<EvolvingVoxelGame>();
                SessionState.SetInt(StageKey, 2);
                return;
            }
            if (world == null || !world.IsContentReady) return;
            if (!WorldAssets.IsReady || WorldAssets.GetLitTemplate().shader.name != "Universal Render Pipeline/Lit" ||
                WorldAssets.GetCellTemplate().shader.name != "DreamRoom/CellBody" ||
                WorldAssets.UIPrefab == null || WorldAssets.UIPrefab.GetComponent<DreamRoomUIView>() == null ||
                WorldAssets.GetLitTemplate(true).shader != WorldAssets.GetLitTemplate().shader ||
                !WorldAssets.GetLitTemplate(true).IsKeywordEnabled("_EMISSION") || world.OnlineReferencesEnabled)
                throw new InvalidOperationException("Local world templates, shader variants, or offline default are invalid.");
            var ui = UnityEngine.Object.FindAnyObjectByType<DreamRoomUIView>(FindObjectsInactive.Include);
            if (ui == null) return; // Binding completes on the first ready LateUpdate.
            if (UnityEngine.Object.FindObjectsByType<DreamRoomUIView>(FindObjectsInactive.Include, FindObjectsSortMode.None).Length != 1 ||
                ui.transform.parent != world.transform)
                throw new InvalidOperationException("Addressable UI was not instantiated once beneath its owning world.");
            if (stage == 0)
            {
                UnityEngine.Object.Destroy(world.gameObject);
                SessionState.SetInt(StageKey, 1);
                return;
            }
            Finish(null);
        }
        catch (Exception exception) { Finish(exception); }
    }

    private static void Finish(Exception error)
    {
        if (error == null && SessionState.GetInt(ErrorsKey, 0) != 0)
            error = new InvalidOperationException("Unexpected runtime errors were logged during local content validation.");
        SessionState.SetBool(RunningKey, false);
        if (error == null) Debug.Log("ADDRESSABLES_LOCAL_RUNTIME_PASS: asynchronous material/UI prefab load, offline default, shader variants, release and reload.");
        else Debug.LogException(error);
        if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
        else EditorApplication.ExitPlaymode();
    }
}
