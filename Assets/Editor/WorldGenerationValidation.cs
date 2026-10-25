using System;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// Run from Tools/World Generation/Validate, or Unity -batchmode -executeMethod WorldGenerationValidation.Run.
// Uses a temporary save and an unsaved empty scene; never overwrites the player's world.
[InitializeOnLoad]
public static class WorldGenerationValidation
{
    private const string RunningKey = "WorldGenerationValidation.Running";
    private const string StageKey = "WorldGenerationValidation.Stage";
    private const string ErrorsKey = "WorldGenerationValidation.Errors";
    private static double nextCheck;

    static WorldGenerationValidation()
    {
        EditorApplication.update += Update;
        Application.logMessageReceived += (message, trace, type) =>
        {
            if (SessionState.GetBool(RunningKey, false) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                SessionState.SetInt(ErrorsKey, SessionState.GetInt(ErrorsKey, 0) + 1);
        };
    }

    [MenuItem("Tools/World Generation/Validate")]
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before validation.");
        if (!Application.isBatchMode && !EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        try
        {
            DreamRoomUIPrefabAuthoring.UpgradeExplorationMap();
            EnvTestAddressables.ConfigureLocal();
            EvolvingVoxelGame.ValidateGeneratorAlgorithms();
            EvolvingVoxelGame.ValidateAlbumDreamAlgorithms();
            EvolvingVoxelGame.ValidateAlbumSubjectAlgorithms();
            DreamMotionChecks.ValidateAlgorithms();
            DreamNeuralChecks.ValidateAlgorithms();
            DreamLearningChecks.ValidateAlgorithms();
            DreamSurfaceChecks.ValidateAlgorithms();
            DreamBodyCreationChecks.ValidateAlgorithms();
            DreamCellBodyChecks.ValidateAlgorithms();
            DreamAdaptiveMorphologyChecks.ValidateAlgorithms();
            EvolvingVoxelGame.ValidateExplorationMapAlgorithms();
            DreamBodyCreationChecks.ValidateCellAnatomyAlgorithms();
            EvolvingVoxelGame.ValidateDreamSceneCreationAlgorithms();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            SessionState.SetInt(StageKey, 0);
            SessionState.SetInt(ErrorsKey, 0);
            SessionState.SetBool(RunningKey, true);
            EditorApplication.EnterPlaymode();
        }
        catch (Exception exception) { Finish(exception); }
    }

    private static void Update()
    {
        if (!SessionState.GetBool(RunningKey, false) || !EditorApplication.isPlaying ||
            EditorApplication.timeSinceStartup < nextCheck) return;
        var world = EvolvingVoxelGame.Instance;
        if (world == null) return;
        if (!world.IsContentReady)
        {
            if (!string.IsNullOrEmpty(WorldAssets.Error)) Finish(new InvalidOperationException(WorldAssets.Error));
            return;
        }
        try
        {
            int stage = SessionState.GetInt(StageKey, 0);
            if (stage == 0)
            {
                world.ValidateOutdoorRuntime(Path.Combine(Path.GetTempPath(), "evolving-world-validation"));
                world.ValidateOutdoorCellCreatures();
                PrecisionGenerationChecks.Run(world);
                SessionState.SetInt(StageKey, 1);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage == 1)
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureWorld") >= 0)
                {
                    Camera.main.transform.SetPositionAndRotation(new Vector3(15f, 16f, 15f), Quaternion.LookRotation(new Vector3(-15f, -13f, -15f)));
                    CaptureView("outdoor.png");
                }
                world.ValidateBackroomsRuntime();
                SessionState.SetInt(StageKey, 2);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage < 26)
            {
                world.ValidateBackroomsStreamingStep(stage - 2);
                SessionState.SetInt(StageKey, stage + 1);
                nextCheck = EditorApplication.timeSinceStartup + 0.05;
            }
            else if (stage == 26)
            {
                world.ValidateBackroomsFinalSnapshot();
                SessionState.SetInt(StageKey, 27);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage == 27)
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureWorld") >= 0)
                {
                    world.PrepareBackroomsValidationView();
                    CaptureView("backrooms.png");
                }
                world.ValidateAlbumDreamRuntime();
                SessionState.SetInt(StageKey, 28);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage < 38)
            {
                world.ValidateBackroomsStreamingStep(stage - 28);
                SessionState.SetInt(StageKey, stage + 1);
                nextCheck = EditorApplication.timeSinceStartup + 0.05;
            }
            else if (stage == 38)
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureWorld") >= 0)
                {
                    world.PrepareAlbumDreamValidationView();
                    CaptureView("album-dream.png");
                }
                SessionState.SetInt(StageKey, 39);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage == 39)
            {
                DreamMotionChecks.ValidateRuntime();
                DreamMotionChecks.ValidateCellAnatomyRuntime();
                DreamAppendageRuntimeChecks.RunAll();
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureWorld") >= 0)
                    DreamAdaptiveVisualChecks.CaptureGallery(Path.Combine(Path.GetTempPath(), "evolving-world-validation"));
                DreamNeuralChecks.ValidateRuntime();
                DreamLearningChecks.ValidateRuntime();
                DreamBodyCreationChecks.ValidateRuntime();
                world.ValidateDreamCreatureRuntime();
                SessionState.SetInt(StageKey, 40);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage == 40)
            {
                DreamBodyCreationChecks.ValidateCleanup();
                world.ValidateDreamCreationIntegration();
                world.ValidateDreamCreatureArchive();
                world.ValidateExplorationMapRuntime();
                world.ValidateNearbyDreamCellRollback();
                world.ValidateDreamSceneCreationRuntime();
                world.ValidateWorldUIRuntime();
                MobileControlChecks.ValidateRuntime();
                world.BeginPhoneBackroomsTouchValidation();
                SessionState.SetInt(StageKey, 41);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else if (stage == 41)
            {
                world.CompletePhoneBackroomsTouchValidation();
                SessionState.SetInt(StageKey, 42);
                nextCheck = EditorApplication.timeSinceStartup + 0.5;
            }
            else
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-captureWorld") >= 0)
                {
                    world.PrepareDreamCreatureValidationView();
                    CaptureView("dream-creatures.png");
                    world.PrepareDreamSceneCreationValidationView();
                    CaptureView("dream-scene-creation.png");
                    world.CaptureWorldUIValidationViews(Path.Combine(Path.GetTempPath(), "evolving-world-validation"));
                    world.CaptureExplorationMapValidationViews(Path.Combine(Path.GetTempPath(), "evolving-world-validation"));
                    DreamCellVisualChecks.CaptureGallery(Path.Combine(Path.GetTempPath(), "evolving-world-validation"));
                    DreamCellVisualChecks.CaptureLocomotion(Path.Combine(Path.GetTempPath(), "evolving-world-validation", "walk"));
                }
                world.ValidateAlbumDreamCleanup();
                Finish(null);
            }
        }
        catch (Exception exception) { Finish(exception); }
    }

    private static void Finish(Exception error)
    {
        if (error == null && SessionState.GetInt(ErrorsKey, 0) > 0)
            error = new InvalidOperationException("Unexpected runtime errors were logged during validation; inspect the Unity log.");
        SessionState.SetBool(RunningKey, false);
        if (error != null) Debug.LogException(error);
        else Debug.Log("GENERATION_VALIDATION_PASSED");
        if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
        else EditorApplication.ExitPlaymode();
    }

    private static void CaptureView(string name)
    {
        var destination = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
        var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
        RenderTexture previous = RenderTexture.active;
        try
        {
            destination.Create();
            RenderPipeline.SubmitRenderRequest(Camera.main, new UniversalRenderPipeline.SingleCameraRequest { destination = destination });
            RenderTexture.active = destination;
            pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0);
            pixels.Apply();
            File.WriteAllBytes(Path.Combine(Path.GetTempPath(), "evolving-world-validation", name), pixels.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active = previous;
            destination.Release();
            UnityEngine.Object.Destroy(destination);
            UnityEngine.Object.Destroy(pixels);
        }
    }
}
