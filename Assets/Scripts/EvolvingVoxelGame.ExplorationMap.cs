using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public sealed partial class EvolvingVoxelGame
{
    private DreamExplorationMapGraph explorationMap;
    private bool mapOpen;
    private float nextMapSample, nextMapRefresh;
    private readonly RaycastHit[] mapRayHits = new RaycastHit[24];
    private readonly Dictionary<BackroomsTopology.Key, BackroomsTopology.Chunk> mapLayouts = new Dictionary<BackroomsTopology.Key, BackroomsTopology.Chunk>();
    private readonly List<int> mapRoute = new List<int>();
    private int mapRouteRevision = -1, mapRouteTarget = -2, mapRouteFrom = -2;
    private float MapUnit => IsBackroomsWorld ? BackroomsRoomSize : BlockSize * 8f;

    private void ResetExplorationMap()
    {
        SetExplorationMapOpen(false);
        explorationMap = null; mapLayouts.Clear(); mapRoute.Clear();
        mapRouteRevision = mapRouteFrom = -1; mapRouteTarget = -2;
        nextMapSample = nextMapRefresh = 0f;
    }

    private void EnsureExplorationMap()
    {
        if (explorationMap != null || playerRoot == null) return;
        var data = new DreamExplorationMapData { seed = worldSeed, indoor = IsBackroomsWorld, layoutVersion = backroomsLayoutVersion };
        explorationMap = new DreamExplorationMapGraph(data);
        SampleExplorationMap();
    }

    private DreamExplorationMapData CaptureExplorationMap()
    {
        if (!hasLoadedWorld || playerRoot == null) return null;
        EnsureExplorationMap(); SampleExplorationMap();
        // The snapshot is detached so a later marker edit cannot alter a pending save.
        return JsonUtility.FromJson<DreamExplorationMapData>(JsonUtility.ToJson(explorationMap.Data));
    }

    private void RestoreExplorationMap(DreamExplorationMapData data)
    {
        ResetExplorationMap();
        if (DreamExplorationMapGraph.IsValid(data, worldSeed, IsBackroomsWorld, backroomsLayoutVersion))
            explorationMap = new DreamExplorationMapGraph(JsonUtility.FromJson<DreamExplorationMapData>(JsonUtility.ToJson(data)));
        EnsureExplorationMap();
    }

    private void TickExplorationMap()
    {
        if (playerRoot == null || !hasLoadedWorld || sessionState != WorldSessionState.InWorld) return;
        EnsureExplorationMap();
        Keyboard keyboard = Keyboard.current;
        bool editing = EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
            EventSystem.current.currentSelectedGameObject.GetComponent<InputField>() != null;
        if (!editing && keyboard != null && keyboard.mKey.wasPressedThisFrame) SetExplorationMapOpen(!mapOpen);
        else if (mapOpen && keyboard != null && keyboard.escapeKey.wasPressedThisFrame) SetExplorationMapOpen(false);
        if (Time.unscaledTime >= nextMapSample) {
            SampleExplorationMap(); nextMapSample = Time.unscaledTime + .10f;
        }
    }

    private DreamMapPoint GetExplorationMapPlayerPoint()
    {
        Vector3 local = playerRoot != null ? playerRoot.position : Vector3.zero;
        float x = local.x / MapUnit, z = local.z / MapUnit;
        long cellX = (long)Math.Floor(x), cellZ = (long)Math.Floor(z);
        return new DreamMapPoint(cellX + (IsBackroomsWorld ? backroomsOrigin.X * 4 : 0),
            cellZ + (IsBackroomsWorld ? backroomsOrigin.Z * 4 : 0), x - cellX, z - cellZ);
    }

    private Vector3 ExplorationMapToLocal(DreamMapPoint point)
    {
        long originX = IsBackroomsWorld ? backroomsOrigin.X * 4 : 0, originZ = IsBackroomsWorld ? backroomsOrigin.Z * 4 : 0;
        return new Vector3(((float)(point.x - originX) + point.u) * MapUnit,
            (playerRoot != null ? playerRoot.position.y : 0f) + .36f,
            ((float)(point.z - originZ) + point.v) * MapUnit);
    }

    private bool ExplorationTrailClear(DreamMapPoint from, DreamMapPoint to)
    {
        if (DreamMapPoint.Difference(from, to).sqrMagnitude > 1f) return false;
        if (!IsBackroomsWorld) return true;
        Vector3 start = ExplorationMapToLocal(from), delta = ExplorationMapToLocal(to) - start;
        if (delta.sqrMagnitude < .000001f) return true;
        int hits = Physics.RaycastNonAlloc(start, delta.normalized, mapRayHits, delta.magnitude, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (hits == mapRayHits.Length) return false;
        for (int i = 0; i < hits; i++)
            if (mapRayHits[i].transform != null && !mapRayHits[i].transform.IsChildOf(playerRoot)) return false;
        return true;
    }

    private void SampleExplorationMap()
    {
        if (explorationMap == null || playerRoot == null) return;
        DreamMapPoint point = GetExplorationMapPlayerPoint(); int revision = explorationMap.Revision;
        if (IsBackroomsWorld && backroomsInitialized) {
            BackroomsTopology.Key architecturalRoom = GetBackroomsArchitecturalRoom(playerRoot.position);
            long cx = BackroomsTopology.FloorDiv(architecturalRoom.X, 4), cz = BackroomsTopology.FloorDiv(architecturalRoom.Z, 4);
            BackroomsTopology.Chunk layout = MapLayout(cx, cz);
            int x = (int)(architecturalRoom.X - cx * 4), z = (int)(architecturalRoom.Z - cz * 4);
            int room = layout.RoomIds[z * 4 + x];
            for (int i = 0; i < 16; i++) if (layout.RoomIds[i] == room) explorationMap.Reveal(cx * 4 + i % 4, cz * 4 + i / 4);
        } else explorationMap.Reveal(point.x, point.z);
        int last = explorationMap.Data.lastNode;
        DreamMapPoint stored = explorationMap.RecordedPoint(point);
        bool connect = last >= 0 && ExplorationTrailClear(explorationMap.Data.trail[last], stored);
        explorationMap.Record(point, connect);
        if (explorationMap.Revision != revision) { MarkDirty(); nextMapRefresh = 0f; }
    }

    private BackroomsTopology.Chunk MapLayout(long cx, long cz)
    {
        var key = new BackroomsTopology.Key(cx, cz);
        if (mapLayouts.TryGetValue(key, out BackroomsTopology.Chunk layout)) return layout;
        if (mapLayouts.Count >= 128) mapLayouts.Clear();
        layout = BackroomsTopology.Generate(worldSeed, key, backroomsLayoutVersion); mapLayouts.Add(key, layout); return layout;
    }

    private void BindExplorationMapUI()
    {
        if (uiView.uiOpenMap == null || uiView.uiMapGraphic == null) return;
        BindUI(uiView.uiOpenMap, () => SetExplorationMapOpen(!mapOpen));
        BindUI(uiView.uiCloseMap, () => SetExplorationMapOpen(false));
        BindUI(uiView.uiMapZoomIn, () => uiView.uiMapGraphic.Zoom(1.35f));
        BindUI(uiView.uiMapZoomOut, () => uiView.uiMapGraphic.Zoom(1f / 1.35f));
        BindUI(uiView.uiMapCenter, () => uiView.uiMapGraphic.FollowPlayer());
        BindUI(uiView.uiMapMarker, () => {
            EnsureExplorationMap(); SampleExplorationMap();
            SetExplorationMapMarker(explorationMap.Data.lastNode);
        });
        BindUI(uiView.uiMapClearMarker, () => {
            if (explorationMap == null) return;
            explorationMap.Data.marker = null; explorationMap.Data.markerNode = -1;
            mapRouteTarget = -2; nextMapRefresh = 0f; MarkDirty();
        });
        BindUI(uiView.uiMapHome, () => {
            if (explorationMap == null) return;
            explorationMap.Data.marker = null; explorationMap.Data.markerNode = -1;
            uiView.uiMapGraphic.FollowPlayer(); mapRouteTarget = -2; nextMapRefresh = 0f; MarkDirty();
        });
        uiView.uiMapGraphic.onSelectPoint = point => {
            if (explorationMap == null) return;
            int nearest = explorationMap.FindNearbyNode(point, .45f);
            if (nearest >= 0) SetExplorationMapMarker(nearest);
        };
        uiUnbindActions.Add(() => { if (uiView != null && uiView.uiMapGraphic != null) uiView.uiMapGraphic.onSelectPoint = null; });
    }

    private void SetExplorationMapMarker(int node)
    {
        if (explorationMap == null || node < 0 || node >= explorationMap.Data.trail.Count) return;
        explorationMap.Data.marker = explorationMap.Data.trail[node].Copy(); explorationMap.Data.markerNode = node;
        mapRouteTarget = -2; nextMapRefresh = 0f; MarkDirty();
    }

    private void SetExplorationMapOpen(bool open)
    {
        open &= hasLoadedWorld && sessionState == WorldSessionState.InWorld && uiView != null && uiView.uiMapRoot != null;
        if (mapOpen == open) return;
        mapOpen = open; nextMapRefresh = 0f;
        if (uiView != null) uiView.mobileControls.ResetInput();
        if (playerMover != null) playerMover.SetInputEnabled(!open && sessionState == WorldSessionState.InWorld, preserveView: true);
        if (uiView != null && uiView.uiMapRoot != null) uiView.uiMapRoot.gameObject.SetActive(open);
        if (open) { EnsureExplorationMap(); uiView.uiMapGraphic.FollowPlayer(); uiView.uiMapRoot.SetAsLastSibling(); }
    }

    private void RefreshExplorationMapUI(bool inWorld)
    {
        if (uiView.uiMapRoot == null || uiView.uiMapGraphic == null) return;
        if (!inWorld && mapOpen) SetExplorationMapOpen(false);
        uiView.uiMapRoot.gameObject.SetActive(inWorld && mapOpen);
        if (!inWorld || !mapOpen || Time.unscaledTime < nextMapRefresh) return;
        EnsureExplorationMap();
        if (explorationMap == null) return;
        DreamExplorationMapData data = explorationMap.Data;
        DreamMapPoint point = GetExplorationMapPlayerPoint();
        int target = data.marker != null ? data.markerNode : data.spawnNode;
        if (mapRouteRevision != explorationMap.Revision || mapRouteTarget != target || mapRouteFrom != data.lastNode) {
            mapRoute.Clear(); mapRoute.AddRange(explorationMap.Route(data.lastNode, target));
            mapRouteRevision = explorationMap.Revision; mapRouteTarget = target; mapRouteFrom = data.lastNode;
        }
        uiView.uiMapGraphic.SetMap(explorationMap, point, playerMover != null ? playerMover.ViewYaw : playerRoot.eulerAngles.y,
            mapRoute, MapUnit, MapLayout);
        float distance = 0f;
        for (int i = 1; i < mapRoute.Count; i++) distance += DreamMapPoint.Difference(data.trail[mapRoute[i]], data.trail[mapRoute[i - 1]]).magnitude * MapUnit;
        string destination = data.marker != null ? "路标" : "起点";
        string route = mapRoute.Count > 0 ? $"沿已走路线到{destination}：{distance:0.0} 米" : $"{destination}与当前位置之间没有记录到连续路线";
        uiView.uiMapStatus.text = $"{(IsBackroomsWorld ? "后室探索图" : "户外足迹图")}   坐标 {point.x}, {point.z}   北 ↑\n{route}";
        uiView.uiMapLegend.text = "青色箭头：你   绿色：起点   橙色：路标   黄色：返回路线\n拖动查看 · 点击已走路线设置路标 · 黑色区域尚未探索";
        uiView.uiMapClearMarker.interactable = data.marker != null;
        nextMapRefresh = Time.unscaledTime + .15f;
    }
}
