using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

// Only the map picture is dynamic. Its viewport, buttons and labels are authored
// prefab objects. Coordinates are relative to a 64-bit map center before drawing.
[RequireComponent(typeof(CanvasRenderer))]
public sealed class DreamExplorationMapGraphic : MaskableGraphic, IBeginDragHandler, IDragHandler, IEndDragHandler, IPointerDownHandler, IPointerClickHandler, IScrollHandler
{
    public Color roomColor = new Color(.13f, .23f, .28f);
    public Color wallColor = new Color(.56f, .69f, .72f);
    public Color trailColor = new Color(.23f, .53f, .57f);
    public Color routeColor = new Color(1f, .80f, .29f);
    public Color playerColor = new Color(.35f, .96f, .95f);
    public Color spawnColor = new Color(.42f, .93f, .52f);
    public Color markerColor = new Color(1f, .55f, .25f);
    public float zoom = 1.5f;
    [NonSerialized] public Action<DreamMapPoint> onSelectPoint;
    private DreamExplorationMapGraph graph;
    private DreamMapPoint player, center;
    private float yaw, unit;
    private List<int> route;
    private Func<long, long, BackroomsTopology.Chunk> layout;
    private bool follow = true, dragged;
    private Vector2 dragStart;
    private readonly Vector2[] outline = new Vector2[24];
    private Rect drawRect;
    private float scale;
    public int DrawnRooms { get; private set; }
    public int DrawnTrailSegments { get; private set; }
    public bool FollowsPlayer => follow;

    internal void SetMap(DreamExplorationMapGraph graph, DreamMapPoint player, float yaw, List<int> route,
        float unit, Func<long, long, BackroomsTopology.Chunk> layout)
    {
        this.graph = graph; this.player = player.Copy(); this.yaw = yaw; this.route = route; this.unit = unit; this.layout = layout;
        if (center == null || follow) center = player.Copy();
        SetVerticesDirty();
    }
    public void FollowPlayer() { follow = true; if (player != null) center = player.Copy(); SetVerticesDirty(); }
    public void Zoom(float multiplier) { zoom = Mathf.Clamp(zoom * multiplier, .5f, 8f); SetVerticesDirty(); }
    public DreamMapPoint Center => center?.Copy();

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear(); DrawnRooms = DrawnTrailSegments = 0;
        drawRect = rectTransform.rect;
        AddRect(mesh, drawRect, new Color(.025f, .045f, .06f));
        if (graph == null || center == null || player == null || layout == null) return;
        scale = Mathf.Max(36f * zoom, Mathf.Max(drawRect.width, drawRect.height) / 23f);
        int radiusX = Mathf.CeilToInt(drawRect.width / scale * .5f) + 2;
        int radiusZ = Mathf.CeilToInt(drawRect.height / scale * .5f) + 2;
        for (long z = center.z - radiusZ; z <= center.z + radiusZ; z++)
        for (long x = center.x - radiusX; x <= center.x + radiusX; x++) {
            if (!graph.IsExplored(x, z)) continue;
            Vector2 origin = Project(new DreamMapPoint(x, z, 0f, 0f));
            if (!new Rect(origin, Vector2.one * scale).Overlaps(drawRect)) continue;
            DrawnRooms++;
            if (graph.Data.indoor) DrawRoom(mesh, x, z, origin);
            else AddRect(mesh, new Rect(origin + Vector2.one * 1f, Vector2.one * (scale - 2f)), roomColor);
        }
        foreach (DreamMapTrailEdge edge in graph.Data.edges) {
            Vector2 a = Project(graph.Data.trail[edge.a]), b = Project(graph.Data.trail[edge.b]);
            if (!Visible(a, b)) continue;
            if (mesh.currentVertCount > 58000) break;
            AddLine(mesh, a, b, 1.8f, trailColor); DrawnTrailSegments++;
        }
        if (route != null) for (int i = 1; i < route.Count; i++)
            AddLine(mesh, Project(graph.Data.trail[route[i - 1]]), Project(graph.Data.trail[route[i]]), 3.4f, routeColor);
        if (graph.Data.spawn != null) Marker(mesh, Project(graph.Data.spawn), spawnColor, false);
        if (graph.Data.marker != null) Marker(mesh, Project(graph.Data.marker), markerColor, true);
        Vector2 position = Project(player);
        if (drawRect.Contains(position)) {
            float angle = -yaw * Mathf.Deg2Rad;
            Vector2 forward = new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle)), side = new Vector2(forward.y, -forward.x);
            Triangle(mesh, position + forward * 11f, position - forward * 8f - side * 7f, position - forward * 4f, playerColor);
            Triangle(mesh, position + forward * 11f, position - forward * 4f, position - forward * 8f + side * 7f, playerColor);
        }
    }

    private void DrawRoom(VertexHelper mesh, long gx, long gz, Vector2 origin)
    {
        long cx = BackroomsTopology.FloorDiv(gx, 4), cz = BackroomsTopology.FloorDiv(gz, 4);
        int x = (int)(gx - cx * 4), z = (int)(gz - cz * 4);
        BackroomsTopology.Chunk chunk = layout(cx, cz);
        float e = chunk.WallOffset(x, z, 1), n = chunk.WallOffset(x, z, 0), w = chunk.WallOffset(x, z, 3), s = chunk.WallOffset(x, z, 2);
        float a = BackroomsTopology.WallShoulderFraction, b = 1f - a;
        int count = 0;
        outline[count++] = new Vector2(0, 0); outline[count++] = new Vector2(a, 0); outline[count++] = new Vector2(a, s);
        outline[count++] = new Vector2(b, s); outline[count++] = new Vector2(b, 0); outline[count++] = new Vector2(1, 0);
        outline[count++] = new Vector2(1, a); outline[count++] = new Vector2(1 + e, a); outline[count++] = new Vector2(1 + e, b);
        outline[count++] = new Vector2(1, b); outline[count++] = new Vector2(1, 1); outline[count++] = new Vector2(b, 1);
        outline[count++] = new Vector2(b, 1 + n); outline[count++] = new Vector2(a, 1 + n); outline[count++] = new Vector2(a, 1);
        outline[count++] = new Vector2(0, 1); outline[count++] = new Vector2(0, b); outline[count++] = new Vector2(w, b);
        outline[count++] = new Vector2(w, a); outline[count++] = new Vector2(0, a);
        Color fill = Color.Lerp(roomColor, new Color(.18f, .30f, .34f), (chunk.RoomIds[z * 4 + x] % 4) * .15f);
        int first = mesh.currentVertCount;
        mesh.AddVert(origin + Vector2.one * (scale * .5f), fill, Vector2.zero);
        for (int i = 0; i < count; i++) mesh.AddVert(origin + outline[i] * scale, fill, Vector2.zero);
        for (int i = 0; i < count; i++) mesh.AddTriangle(first, first + i + 1, first + (i + 1) % count + 1);
        for (int direction = 0; direction < 4; direction++) {
            if (chunk.IsMerged(x, z, direction)) continue;
            // Shared explored walls are drawn once, preserving actual door gaps.
            if ((direction == 2 || direction == 3) && graph.IsExplored(gx + BackroomsTopology.DeltaX[direction], gz + BackroomsTopology.DeltaZ[direction])) continue;
            bool vertical = direction == 1 || direction == 3;
            Vector2 normal = new Vector2(BackroomsTopology.DeltaX[direction], BackroomsTopology.DeltaZ[direction]);
            Vector2 along = vertical ? Vector2.up : Vector2.right;
            Vector2 positive = vertical ? Vector2.right : Vector2.up;
            Vector2 midpoint = origin + (Vector2.one * .5f + normal * .5f) * scale;
            float offset = chunk.WallOffset(x, z, direction), middle = .5f;
            if (Mathf.Abs(offset) > .001f) {
                middle = .5f - a;
                for (int sign = -1; sign <= 1; sign += 2) {
                    Vector2 bend = midpoint + along * (sign * middle * scale);
                    AddLine(mesh, midpoint + along * (sign * .5f * scale), bend, 2.2f, wallColor);
                    AddLine(mesh, bend, bend + positive * (offset * scale), 2.2f, wallColor);
                }
                midpoint += positive * (offset * scale);
            }
            if (chunk.IsOpen(x, z, direction)) {
                float doorway = .82f / unit * .5f;
                AddLine(mesh, midpoint - along * (middle * scale), midpoint - along * (doorway * scale), 2.2f, wallColor);
                AddLine(mesh, midpoint + along * (doorway * scale), midpoint + along * (middle * scale), 2.2f, wallColor);
            } else AddLine(mesh, midpoint - along * (middle * scale), midpoint + along * (middle * scale), 2.2f, wallColor);
        }
    }

    private Vector2 Project(DreamMapPoint point) => drawRect.center + DreamMapPoint.Difference(point, center) * scale;
    private bool Visible(Vector2 a, Vector2 b) => !(Mathf.Max(a.x, b.x) < drawRect.xMin || Mathf.Min(a.x, b.x) > drawRect.xMax ||
        Mathf.Max(a.y, b.y) < drawRect.yMin || Mathf.Min(a.y, b.y) > drawRect.yMax);
    private void AddLine(VertexHelper mesh, Vector2 a, Vector2 b, float width, Color color)
    {
        if (!Visible(a, b) || mesh.currentVertCount > 62000 || (b - a).sqrMagnitude < .00001f) return;
        Vector2 normal = new Vector2(-(b - a).y, (b - a).x).normalized * width * .5f;
        Quad(mesh, a - normal, a + normal, b + normal, b - normal, color);
    }
    private void Marker(VertexHelper mesh, Vector2 center, Color color, bool diamond)
    {
        if (!drawRect.Contains(center)) return;
        if (diamond) Quad(mesh, center + Vector2.up * 9f, center + Vector2.right * 9f, center + Vector2.down * 9f, center + Vector2.left * 9f, color);
        else { AddRect(mesh, new Rect(center - Vector2.one * 6f, Vector2.one * 12f), color); }
    }
    private static void AddRect(VertexHelper mesh, Rect rectangle, Color color) => Quad(mesh,
        new Vector2(rectangle.xMin, rectangle.yMin), new Vector2(rectangle.xMin, rectangle.yMax),
        new Vector2(rectangle.xMax, rectangle.yMax), new Vector2(rectangle.xMax, rectangle.yMin), color);
    private static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        int start = mesh.currentVertCount; mesh.AddVert(a, color, Vector2.zero); mesh.AddVert(b, color, Vector2.zero); mesh.AddVert(c, color, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2);
    }
    private static void Quad(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color color)
    {
        int start = mesh.currentVertCount;
        mesh.AddVert(a, color, Vector2.zero); mesh.AddVert(b, color, Vector2.zero); mesh.AddVert(c, color, Vector2.zero); mesh.AddVert(d, color, Vector2.zero);
        mesh.AddTriangle(start, start + 1, start + 2); mesh.AddTriangle(start, start + 2, start + 3);
    }
    public void OnPointerDown(PointerEventData data) { dragStart = data.position; dragged = false; }
    public void OnBeginDrag(PointerEventData data) { dragStart = data.position; dragged = false; }
    public void OnDrag(PointerEventData data)
    {
        if (center == null || scale <= 0f) return;
        if ((data.position - dragStart).sqrMagnitude > 16f) dragged = true;
        if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position, data.pressEventCamera, out Vector2 current) ||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position - data.delta, data.pressEventCamera, out Vector2 previous)) return;
        center = DreamMapPoint.Offset(center, -(current - previous) / scale); follow = false; SetVerticesDirty();
    }
    public void OnEndDrag(PointerEventData data) { }
    public void OnPointerClick(PointerEventData data)
    {
        if (dragged || center == null || scale <= 0f) { dragged = false; return; }
        if (RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform, data.position, data.pressEventCamera, out Vector2 local))
            onSelectPoint?.Invoke(DreamMapPoint.Offset(center, (local - drawRect.center) / scale));
    }
    public void OnScroll(PointerEventData data) => Zoom(Mathf.Pow(1.15f, Mathf.Clamp(data.scrollDelta.y, -3f, 3f)));
}
