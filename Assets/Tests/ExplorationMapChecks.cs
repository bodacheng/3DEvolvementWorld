#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.UI;

public sealed partial class EvolvingVoxelGame
{
    public static void ValidateExplorationMapAlgorithms()
    {
        var data = new DreamExplorationMapData { seed = 312, indoor = true, layoutVersion = 2 };
        var graph = new DreamExplorationMapGraph(data);
        long far = long.MaxValue / 5;
        graph.Reveal(far, -far); graph.Reveal(far + 1, -far);
        RequireGeneration(graph.IsExplored(far, -far) && !graph.IsExplored(far, -far + 1), "map fog reveals unvisited sectors");
        int start = graph.Record(new DreamMapPoint(far, -far, .25f, .25f), false);
        int corner = graph.Record(new DreamMapPoint(far, -far, .75f, .25f), true);
        int end = graph.Record(new DreamMapPoint(far, -far, .75f, .75f), true);
        List<int> route = graph.Route(end, start);
        RequireGeneration(route.Count == 3 && route[1] == corner, "map route cuts diagonally through a corner instead of following recorded travel");
        int disconnected = graph.Record(new DreamMapPoint(far + 1, -far, .75f, .75f), false);
        RequireGeneration(graph.Route(disconnected, start).Count == 0, "map teleport created an invented return path");
        data.markerNode = end; data.marker = data.trail[end].Copy();
        string archive = JsonUtility.ToJson(data);
        var restored = JsonUtility.FromJson<DreamExplorationMapData>(archive);
        RequireGeneration(DreamExplorationMapGraph.IsValid(restored, 312, true, 2) &&
            new DreamExplorationMapGraph(restored).Route(end, start).Count == 3 && JsonUtility.ToJson(restored) == archive,
            "explored rooms, exact distant addresses or marker/route failed save replay");
        RequireGeneration(!DreamExplorationMapGraph.IsValid(restored, 313, true, 2) &&
            !DreamExplorationMapGraph.IsValid(restored, 312, false, 2), "map records leaked across worlds");
        RequireGeneration(DreamMapPoint.Difference(new DreamMapPoint(far, -far, .8f, .6f), new DreamMapPoint(far, -far, .2f, .3f)).sqrMagnitude > .4f,
            "distant map coordinates lost local position precision");
        DreamMapPoint marker = restored.marker; restored.marker = null;
        RequireGeneration(!DreamExplorationMapGraph.IsValid(restored, 312, true, 2), "orphaned marker node was accepted");
        restored.marker = marker; restored.marker.u = .13f;
        RequireGeneration(!DreamExplorationMapGraph.IsValid(restored, 312, true, 2), "marker coordinates disagreeing with its route node were accepted");
        data.edges.Add(new DreamMapTrailEdge(0, 500));
        RequireGeneration(!DreamExplorationMapGraph.IsValid(data, 312, true, 2), "corrupt map graph was accepted");
        Debug.Log("EXPLORATION_MAP_ALGORITHMS_PASS: discovered-sector fog, exact 64-bit coordinates, recorded corner-preserving return routes, teleport separation, markers/archive replay and world identity validation");
    }

    public void ValidateExplorationMapRuntime()
    {
        RequireGeneration(IsBackroomsWorld && savePath.StartsWith(albumValidationDirectory, StringComparison.Ordinal),
            "map checks require the isolated synthetic world");
        EnsureWorldUI();
        RequireGeneration(uiView.uiMapRoot != null && uiView.uiOpenMap != null && uiView.uiMapGraphic != null,
            "map viewport/actions are not authored in the Addressables UI prefab");
        string originalWorld = File.ReadAllText(savePath);
        bool oldPreview = uiView.previewTouchControlsInEditor;
        bool oldExpanded = uiHudExpanded;
        bool wasUIActive = uiCanvas.gameObject.activeSelf;
        uiCanvas.gameObject.SetActive(true);
        var inputEnabled = typeof(VoxelPlayerController).GetField("inputEnabled", BindingFlags.NonPublic | BindingFlags.Instance);
        try {
            ResetExplorationMap();
            WalkExplorationMapFixture();
            RequireGeneration(explorationMap.Data.trail.Count > 20 && explorationMap.Data.edges.Count > 18,
                "actual player traversal did not create a navigable trail");
            foreach (DreamMapTrailEdge edge in explorationMap.Data.edges)
                RequireGeneration(ExplorationTrailClear(explorationMap.Data.trail[edge.a], explorationMap.Data.trail[edge.b]),
                    "recorded map path crossed a real wall");
            SetExplorationMapMarker(explorationMap.Data.lastNode);
            DreamMapPoint exactMarker = explorationMap.Data.marker.Copy();
            string saved = JsonUtility.ToJson(CaptureExplorationMap());
            PersistStateIfNeeded(true);
            RequireGeneration(TryLoadPersistentWorld() && JsonUtility.ToJson(CaptureExplorationMap()) == saved,
                "world save/reload lost exploration, route or marker state");
            RequireGeneration(explorationMap.Data.marker.x == exactMarker.x && explorationMap.Data.marker.z == exactMarker.z,
                "map marker moved after world reload");

            // A canonical map point is unchanged by the real floating-origin shift.
            Vector3 before = playerRoot.position;
            MoveBackroomsPlayer(before + new Vector3(BackroomsChunkExtent * 5f, 0f, 0f), 0f);
            DreamMapPoint beforeRebase = GetExplorationMapPlayerPoint();
            RebaseBackroomsOriginIfNeeded();
            DreamMapPoint afterRebase = GetExplorationMapPlayerPoint();
            RequireGeneration(DreamMapPoint.Difference(beforeRebase, afterRebase).sqrMagnitude < .000001f,
                "floating origin made the map/player arrow drift");
            // Reload the same isolated save to return to an actual explored route.
            RequireGeneration(TryLoadPersistentWorld(), "could not restore map fixture after rebase");
            uiView.previewTouchControlsInEditor = true;
            playerController.enabled = true;
            sessionState = WorldSessionState.InWorld; RefreshWorldUI();
            // Start with a real camera view distinct from body yaw and default
            // pitch so closing an overlay cannot silently reset the look angle.
            var yawField = typeof(VoxelPlayerController).GetField("cameraYaw", BindingFlags.NonPublic | BindingFlags.Instance);
            var pitchField = typeof(VoxelPlayerController).GetField("cameraPitch", BindingFlags.NonPublic | BindingFlags.Instance);
            const float viewYaw = 73f, viewPitch = -24f;
            yawField.SetValue(playerMover, viewYaw); pitchField.SetValue(playerMover, viewPitch);
            typeof(VoxelPlayerController).GetMethod("UpdateCamera", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(playerMover, new object[] { true });
            Quaternion originalView = playerCamera.transform.rotation;
            var events = EventSystem.current ?? uiView.GetComponentInChildren<EventSystem>(true);
            ExecuteEvents.Execute(uiView.uiOpenMap.gameObject, new PointerEventData(events), ExecuteEvents.pointerClickHandler);
            RefreshWorldUI(); Canvas.ForceUpdateCanvases();
            RequireGeneration(mapOpen && uiView.uiMapRoot.gameObject.activeInHierarchy && !(bool)inputEnabled.GetValue(playerMover) &&
                !uiView.mobileControls.gameObject.activeInHierarchy, "opening the touch map failed to release/disable player input");
            RequireGeneration(Quaternion.Angle(originalView, playerCamera.transform.rotation) < .02f,
                "opening map changed the actual player view");
            float oldZoom = uiView.uiMapGraphic.zoom;
            ExecuteEvents.Execute(uiView.uiMapZoomIn.gameObject, new PointerEventData(events), ExecuteEvents.pointerClickHandler);
            RequireGeneration(uiView.uiMapGraphic.zoom > oldZoom, "authored map zoom button is not bound");
            ExecuteEvents.Execute(uiView.uiMapHome.gameObject, new PointerEventData(events), ExecuteEvents.pointerClickHandler);
            nextMapRefresh = 0f; RefreshWorldUI();
            RequireGeneration(explorationMap.Data.marker == null && mapRoute.Count > 1, "map could not route to its saved starting point");
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null) {
                WithWorldUIValidationViewport(844, 390, new Rect(40, 0, 764, 390), target => {
                    Canvas.ForceUpdateCanvases(); ValidateUIVisiblePanel(uiView.uiMapRoot);
                    RequireGeneration(uiView.uiMapGraphic.rectTransform.rect.height >= 110f &&
                        uiView.uiCloseMap.GetComponent<RectTransform>().rect.height >= 44f,
                        "landscape map or close button is unusable in phone safe area");
                    ValidateExplorationMapPhoneTouches(target);
                });
            }
            if (mapOpen) ExecuteEvents.Execute(uiView.uiCloseMap.gameObject, new PointerEventData(events), ExecuteEvents.pointerClickHandler);
            RefreshWorldUI();
            RequireGeneration(!mapOpen && !uiView.uiMapRoot.gameObject.activeSelf && (bool)inputEnabled.GetValue(playerMover) &&
                uiView.mobileControls.gameObject.activeInHierarchy, "closing the touch map did not restore controls");
            RequireGeneration(Mathf.Abs(Mathf.DeltaAngle(playerMover.ViewYaw, viewYaw)) < .01f &&
                Mathf.Abs((float)pitchField.GetValue(playerMover) - viewPitch) < .01f &&
                Quaternion.Angle(originalView, playerCamera.transform.rotation) < .02f,
                "closing map reset the player's nonzero yaw/pitch or actual camera view");
            Debug.Log("EXPLORATION_MAP_RUNTIME_PASS: real prefab controls, real wall-safe player trail, visited-room fog, world persistence, marker replay, floating origin, preserved camera view and touch open/close input restoration");
        }
        finally {
            SetExplorationMapOpen(false); uiView.previewTouchControlsInEditor = oldPreview; uiHudExpanded = oldExpanded;
            File.WriteAllText(savePath, originalWorld); TryLoadPersistentWorld();
            playerMover.SetInputEnabled(false); RefreshWorldUI(); uiCanvas.gameObject.SetActive(wasUIActive);
        }
    }

    private void ValidateExplorationMapPhoneTouches(RenderTexture target)
    {
        using (var touch = new QueuedPhoneTouches(EventSystem.current)) {
            RenderPhoneTouchUI(target);
            RequirePhoneButtonVisible(uiView.uiCloseMap);
            touch.Tap(801, PhoneTouchCentre(uiView.uiCloseMap)); RefreshWorldUI();
            RequireGeneration(!mapOpen && uiView.mobileControls.gameObject.activeInHierarchy, "queued phone tap could not close the map");
            RenderPhoneTouchUI(target);
            // The optional information overlay intentionally covers the joystick.
            // Dismiss it through its real action before testing held movement,
            // matching the normal phone control validation flow.
            if (uiHudExpanded) {
                RequirePhoneButtonVisible(uiView.uiToggleWorldInfo);
                touch.Tap(808, PhoneTouchCentre(uiView.uiToggleWorldInfo)); RefreshWorldUI(); RenderPhoneTouchUI(target);
                RequireGeneration(!uiHudExpanded && !uiHudPanel.gameObject.activeSelf,
                    "map touch fixture could not dismiss the information overlay");
            }
            RequirePhoneButtonVisible(uiView.uiOpenMap);
            // A held movement finger is cancelled when another finger opens the map.
            Vector2 joystick = PhoneTouchCentre(uiView.mobileControls.joystick) + new Vector2(50f, 0f);
            touch.Queue(802, UnityEngine.InputSystem.TouchPhase.Began, joystick); touch.Pump();
            RequireGeneration(uiView.mobileControls.MoveInput.x > .5f, "map touch fixture did not acquire movement: " +
                PhoneTouchDiagnostics(joystick, uiView.mobileControls.joystick) + touch.Describe());
            touch.Tap(803, PhoneTouchCentre(uiView.uiOpenMap)); RefreshWorldUI();
            RequireGeneration(mapOpen && uiView.mobileControls.MoveInput == Vector2.zero,
                "opening map with a second real touch retained a held movement finger");
            touch.Queue(802, UnityEngine.InputSystem.TouchPhase.Ended, joystick); touch.Pump();
            RenderPhoneTouchUI(target);
            float previousZoom = uiView.uiMapGraphic.zoom;
            touch.Tap(804, PhoneTouchCentre(uiView.uiMapZoomOut));
            RequireGeneration(uiView.uiMapGraphic.zoom < previousZoom, "queued phone tap did not zoom the actual map");
            touch.Tap(805, PhoneTouchCentre(uiView.uiMapMarker));
            RequireGeneration(explorationMap.Data.marker != null, "queued phone tap did not save a map marker");
            touch.Tap(806, PhoneTouchCentre(uiView.uiCloseMap)); RefreshWorldUI(); RenderPhoneTouchUI(target);
            joystick = PhoneTouchCentre(uiView.mobileControls.joystick) + new Vector2(50f, 0f);
            touch.Queue(807, UnityEngine.InputSystem.TouchPhase.Began, joystick); touch.Pump();
            RequireGeneration(!mapOpen && uiView.mobileControls.MoveInput.x > .5f,
                "closing map left the real joystick unable to acquire a new finger: " +
                PhoneTouchDiagnostics(joystick, uiView.mobileControls.joystick) + touch.Describe());
            touch.Queue(807, UnityEngine.InputSystem.TouchPhase.Ended, joystick); touch.Pump();
            RequireGeneration(uiView.mobileControls.MoveInput == Vector2.zero, "map close/reopen cycle retained touch movement");
        }
        Debug.Log("EXPLORATION_MAP_PHONE_TOUCH_PASS: queued TouchState/raycast opens, closes, zooms and marks map; held movement cancels and fresh controls resume");
    }

    private void WalkExplorationMapFixture()
    {
        // This synchronous fixture does not tick creature avoidance. Isolate
        // movable actors so they cannot stand forever inside the chosen doorway;
        // every generated architectural collider stays enabled throughout.
        var isolated = new List<Collider>();
        if (dreamCreatureRoot != null)
            foreach (Collider collider in dreamCreatureRoot.GetComponentsInChildren<Collider>(true))
                if (collider.enabled) { isolated.Add(collider); collider.enabled = false; }
        try { Physics.SyncTransforms(); WalkExplorationMapArchitectureFixture(); }
        finally {
            foreach (Collider collider in isolated) if (collider != null) collider.enabled = true;
            Physics.SyncTransforms();
        }
    }

    private void WalkExplorationMapArchitectureFixture()
    {
        playerMover.SetInputEnabled(false); playerController.enabled = true;
        DreamMapPoint point = GetExplorationMapPlayerPoint();
        var start = new BackroomsTopology.Key(point.x, point.z);
        var previous = new Dictionary<BackroomsTopology.Key, BackroomsTopology.Key> { [start] = start };
        var queue = new Queue<BackroomsTopology.Key>(); queue.Enqueue(start);
        BackroomsTopology.Key destination = start;
        while (queue.Count > 0 && previous.Count < 28) {
            var current = queue.Dequeue(); destination = current;
            long cx = BackroomsTopology.FloorDiv(current.X, 4), cz = BackroomsTopology.FloorDiv(current.Z, 4);
            BackroomsTopology.Chunk chunk = MapLayout(cx, cz); int x = (int)(current.X - cx * 4), z = (int)(current.Z - cz * 4);
            for (int direction = 0; direction < 4; direction++) {
                var neighbor = new BackroomsTopology.Key(current.X + BackroomsTopology.DeltaX[direction], current.Z + BackroomsTopology.DeltaZ[direction]);
                var chunkKey = new BackroomsTopology.Key(BackroomsTopology.FloorDiv(neighbor.X, 4), BackroomsTopology.FloorDiv(neighbor.Z, 4));
                if (chunk.IsOpen(x, z, direction) && backroomsChunks.ContainsKey(chunkKey) && !previous.ContainsKey(neighbor)) {
                    previous.Add(neighbor, current); queue.Enqueue(neighbor);
                }
            }
        }
        var path = new List<BackroomsTopology.Key>();
        for (var current = destination; ; current = previous[current]) { path.Add(current); if (current.Equals(start)) break; }
        path.Reverse();
        Vector3 center = ExplorationMapToLocal(new DreamMapPoint(start.X, start.Z)); center.y = .025f;
        MoveBackroomsPlayer(center, 0f); Physics.SyncTransforms(); EnsureExplorationMap(); SampleExplorationMap();
        foreach (BackroomsTopology.Key sector in path) {
            Vector3 target = ExplorationMapToLocal(new DreamMapPoint(sector.X, sector.Z)); target.y = playerRoot.position.y;
            Vector3 entered = playerRoot.position;
            CollisionFlags collisions = CollisionFlags.None;
            for (int tick = 0; tick < 100; tick++) {
                Vector3 difference = target - playerRoot.position; difference.y = 0f;
                if (difference.magnitude < .035f) break;
                collisions |= playerController.Move(Vector3.ClampMagnitude(difference, .08f) + Vector3.down * .05f);
                Physics.SyncTransforms(); SampleExplorationMap();
            }
            RequireGeneration(Vector2.Distance(new Vector2(playerRoot.position.x, playerRoot.position.z), new Vector2(target.x, target.z)) < .12f,
                $"map fixture could not physically traverse an open doorway: sector {sector}, from {entered:F3}, target {target:F3}, actual {playerRoot.position:F3}, collisions {collisions}; {ExplorationMapFixtureObstacle(target)}");
        }
    }

    private string ExplorationMapFixtureObstacle(Vector3 target)
    {
        Vector3 start = playerRoot.position + playerController.center;
        Vector3 delta = target - playerRoot.position; delta.y = 0f;
        if (!Physics.SphereCast(start, playerController.radius, delta.normalized, out RaycastHit hit,
            delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return "no forward collider";
        string geometry = hit.collider is BoxCollider box ? $", box center {box.center:F3}, size {box.size:F3}" : string.Empty;
        return $"obstacle {hit.collider.name} ({hit.collider.GetType().Name}) at {hit.point:F3}, distance {hit.distance:F3}{geometry}";
    }

    public void CaptureExplorationMapValidationViews(string directory)
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null || !IsBackroomsWorld) return;
        string originalWorld = File.ReadAllText(savePath);
        bool preview = uiView.previewTouchControlsInEditor;
        bool expanded = uiHudExpanded;
        bool wasUIActive = uiCanvas.gameObject.activeSelf; uiCanvas.gameObject.SetActive(true);
        try {
            ResetExplorationMap(); WalkExplorationMapFixture();
            uiView.previewTouchControlsInEditor = true; uiHudExpanded = false;
            SetExplorationMapOpen(true); nextMapRefresh = 0f; RefreshWorldUI(); Canvas.ForceUpdateCanvases();
            CaptureWorldUIValidationView(directory, "exploration-map-landscape.png", 1280, 720);
            CaptureWorldUIValidationView(directory, "exploration-map-phone.png", 844, 390);
        } finally {
            SetExplorationMapOpen(false); uiView.previewTouchControlsInEditor = preview; uiHudExpanded = expanded;
            File.WriteAllText(savePath, originalWorld); TryLoadPersistentWorld(); playerMover.SetInputEnabled(false); uiCanvas.gameObject.SetActive(wasUIActive);
        }
        Debug.Log("EXPLORATION_MAP_VISUAL_PASS: actual prefab map, discovered floor plan, saved trail and return route captured at desktop/phone landscape sizes");
    }
}
#endif
