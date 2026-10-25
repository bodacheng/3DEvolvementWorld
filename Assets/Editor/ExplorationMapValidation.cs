using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class ExplorationMapValidation
{
    private const string Key = "ExplorationMapValidation.Running";
    private const string DeadlineKey = "ExplorationMapValidation.Deadline";
    private const string ErrorsKey = "ExplorationMapValidation.Errors";
    private const string StageKey = "ExplorationMapValidation.Stage";
    private static double nextCheck;
    static ExplorationMapValidation()
    {
        EditorApplication.update += Update;
        Application.logMessageReceived += (message, trace, type) => {
            if (SessionState.GetBool(Key, false) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                SessionState.SetInt(ErrorsKey, SessionState.GetInt(ErrorsKey, 0) + 1);
        };
    }
    [MenuItem("Tools/World Generation/Validate Exploration Map")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before map validation.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        DreamRoomUIPrefabAuthoring.UpgradeExplorationMap();
        EnvTestAddressables.ConfigureLocal(); EvolvingVoxelGame.ValidateExplorationMapAlgorithms();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetInt(ErrorsKey, 0); SessionState.SetInt(StageKey, 0);
        SessionState.SetFloat(DeadlineKey, (float)EditorApplication.timeSinceStartup + 120f);
        nextCheck = 0;
        SessionState.SetBool(Key, true); EditorApplication.EnterPlaymode();
    }
    private static void Update()
    {
        if (!SessionState.GetBool(Key, false)) return;
        if (EditorApplication.timeSinceStartup > SessionState.GetFloat(DeadlineKey, 0f)) {
            Finish(new TimeoutException("Exploration map validation exceeded 120 seconds.")); return;
        }
        if (!EditorApplication.isPlaying || EvolvingVoxelGame.Instance == null || !EvolvingVoxelGame.Instance.IsContentReady) return;
        if (EditorApplication.timeSinceStartup < nextCheck) return;
        try {
            EvolvingVoxelGame world = EvolvingVoxelGame.Instance;
            if (SessionState.GetInt(StageKey, 0) == 0) {
                world.ValidateAlbumDreamRuntime();
                // Let deferred destruction remove the previous world's colliders
                // before exercising real CharacterController traversal.
                SessionState.SetInt(StageKey, 1); nextCheck = EditorApplication.timeSinceStartup + .2;
                return;
            }
            world.ValidateExplorationMapRuntime();
            string[] arguments = Environment.GetCommandLineArgs(); int output = Array.IndexOf(arguments, "-mapOutput");
            world.CaptureExplorationMapValidationViews(output >= 0 && output + 1 < arguments.Length ? arguments[output + 1] : Path.Combine(Path.GetTempPath(), "exploration-map-validation"));
            world.ValidateAlbumDreamCleanup(); Finish(null);
        } catch (Exception error) { Finish(error); }
    }
    private static void Finish(Exception error)
    {
        if (error == null && SessionState.GetInt(ErrorsKey, 0) > 0) error = new InvalidOperationException("Unexpected runtime errors occurred during map validation.");
        SessionState.SetBool(Key, false);
        if (error == null) Debug.Log("EXPLORATION_MAP_VALIDATION_PASSED"); else Debug.LogException(error);
        if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1); else EditorApplication.ExitPlaymode();
    }
}
