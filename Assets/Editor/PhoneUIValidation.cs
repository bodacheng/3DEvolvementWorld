using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class PhoneUIValidation
{
    private const string Key = "PhoneUIValidation.Running";
    private const string StageKey = "PhoneUIValidation.Stage";
    private const string ErrorsKey = "PhoneUIValidation.Errors";
    private const string DeadlineKey = "PhoneUIValidation.Deadline";
    private static double next;
    static PhoneUIValidation()
    {
        EditorApplication.update += Update;
        Application.logMessageReceived += (message, trace, type) => {
            if (SessionState.GetBool(Key, false) && (type == LogType.Error || type == LogType.Exception || type == LogType.Assert))
                SessionState.SetInt(ErrorsKey, SessionState.GetInt(ErrorsKey, 0) + 1);
        };
    }
    public static void Run()
    {
        if (EditorApplication.isPlaying) throw new InvalidOperationException("Stop Play Mode before phone validation.");
        EnvTestAddressables.ConfigureLocal();
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        SessionState.SetInt(StageKey, 0);
        SessionState.SetInt(ErrorsKey, 0);
        SessionState.SetFloat(DeadlineKey, (float)(EditorApplication.timeSinceStartup + 90));
        SessionState.SetBool(Key, true);
        EditorApplication.EnterPlaymode();
    }
    private static void Update()
    {
        if (!SessionState.GetBool(Key, false)) return;
        if (EditorApplication.timeSinceStartup > SessionState.GetFloat(DeadlineKey, 0f)) {
            Finish(new TimeoutException("Phone UI validation exceeded 90 seconds.")); return;
        }
        if (!string.IsNullOrEmpty(WorldAssets.Error)) { Finish(new InvalidOperationException(WorldAssets.Error)); return; }
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < next) return;
        EvolvingVoxelGame world = EvolvingVoxelGame.Instance;
        if (world == null || !world.IsContentReady) return;
        try {
            if (SessionState.GetInt(StageKey, 0) == 0) {
                world.ValidateAlbumDreamRuntime();
                world.ValidateWorldUIRuntime();
                MobileControlChecks.ValidateRuntime();
                world.BeginPhoneBackroomsTouchValidation();
                SessionState.SetInt(StageKey, 1);
                next = EditorApplication.timeSinceStartup + .75;
            } else {
                world.CompletePhoneBackroomsTouchValidation();
                world.ValidateAlbumDreamCleanup();
                Finish(null);
            }
        } catch (Exception error) { Finish(error); }
    }
    private static void Finish(Exception error)
    {
        if (error == null && SessionState.GetInt(ErrorsKey, 0) > 0)
            error = new InvalidOperationException("Unexpected runtime errors were logged during phone UI validation.");
        SessionState.SetBool(Key, false);
        if (error != null) Debug.LogException(error);
        else Debug.Log("PHONE_UI_VALIDATION_PASSED");
        if (Application.isBatchMode) EditorApplication.Exit(error == null ? 0 : 1);
        else EditorApplication.ExitPlaymode();
    }
}
