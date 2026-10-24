using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity -batchmode -executeMethod CellAnatomyValidation.Run
// A graphics device is needed for PNGs. Optional -cellAnatomyOutput <directory>.
[InitializeOnLoad]
public static class CellAnatomyValidation
{
    private const string Key = "CellAnatomyValidation.Running";
    private const string StageKey = "CellAnatomyValidation.Stage";
    private const string ErrorsKey = "CellAnatomyValidation.Errors";
    private const string DeadlineKey = "CellAnatomyValidation.Deadline";
    private static double next;
    static CellAnatomyValidation()
    {
        EditorApplication.update += Update;
        Application.logMessageReceived += (message, trace, type) => {
            if (SessionState.GetBool(Key, false) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                SessionState.SetInt(ErrorsKey, SessionState.GetInt(ErrorsKey, 0) + 1);
        };
    }
    [MenuItem("Tools/World Generation/Validate Cell Anatomy")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before cell anatomy validation.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        EnvTestAddressables.ConfigureLocal();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetInt(StageKey, 0); SessionState.SetInt(ErrorsKey, 0);
        SessionState.SetFloat(DeadlineKey, (float)(EditorApplication.timeSinceStartup + 120));
        SessionState.SetBool(Key, true); EditorApplication.EnterPlaymode();
    }
    private static void Update()
    {
        if (!SessionState.GetBool(Key, false)) return;
        if (EditorApplication.timeSinceStartup > SessionState.GetFloat(DeadlineKey, 0f)) {
            Finish(new TimeoutException("Cell anatomy validation exceeded 120 seconds.")); return;
        }
        if (!string.IsNullOrEmpty(WorldAssets.Error)) { Finish(new InvalidOperationException(WorldAssets.Error)); return; }
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        EvolvingVoxelGame world = EvolvingVoxelGame.Instance;
        if (world == null || !world.IsContentReady || !WorldAssets.IsReady) return;
        try {
            if (SessionState.GetInt(StageKey, 0) == 0) {
                string output = OutputDirectory();
                // Render first so visual evidence remains available even if a later
                // behavioral assertion fails. No world/menu/player save is opened.
                DreamCellVisualChecks.CaptureGallery(output);
                DreamBodyCreationChecks.ValidateCellAnatomyAlgorithms();
                DreamCellBodyChecks.ValidateAlgorithms();
                DreamMotionChecks.ValidateCellAnatomyRuntime();
                DreamCellVisualChecks.CaptureLocomotion(Path.Combine(output, "walk"));
                DreamBodyCreationChecks.ValidateRuntime();
                SessionState.SetInt(StageKey, 1); next = EditorApplication.timeSinceStartup + .5;
            } else {
                DreamBodyCreationChecks.ValidateCleanup(); Finish(null);
            }
        } catch (Exception error) { Finish(error); }
    }
    private static string OutputDirectory()
    {
        string[] arguments = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(arguments, "-cellAnatomyOutput");
        return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : Path.Combine(Path.GetTempPath(), "cell-anatomy-validation");
    }
    private static void Finish(Exception error)
    {
        if (error == null && SessionState.GetInt(ErrorsKey, 0) > 0)
            error = new InvalidOperationException("Unexpected runtime errors were logged during cell anatomy validation.");
        SessionState.SetBool(Key, false);
        if (error != null) Debug.LogException(error);
        else Debug.Log("CELL_ANATOMY_VALIDATION_PASSED: " + OutputDirectory());
        if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
        else EditorApplication.ExitPlaymode();
    }
}
