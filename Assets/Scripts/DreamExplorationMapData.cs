using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class DreamMapPoint
{
    public long x, z;
    public float u, v;
    public DreamMapPoint() { }
    public DreamMapPoint(long x, long z, float u = .5f, float v = .5f) { this.x = x; this.z = z; this.u = u; this.v = v; }
    public DreamMapPoint Copy() => new DreamMapPoint(x, z, u, v);
    public static Vector2 Difference(DreamMapPoint a, DreamMapPoint b) =>
        new Vector2((float)((double)(a.x - b.x) + a.u - b.u), (float)((double)(a.z - b.z) + a.v - b.v));
    public static DreamMapPoint Offset(DreamMapPoint point, Vector2 delta)
    {
        float u = point.u + delta.x, v = point.v + delta.y;
        long x = (long)Math.Floor(u), z = (long)Math.Floor(v);
        return new DreamMapPoint(point.x + x, point.z + z, u - x, v - z);
    }
}

[Serializable]
public sealed class DreamMapChunk
{
    public long x, z;
    public int visited;
}

[Serializable]
public sealed class DreamMapTrailEdge
{
    public int a, b;
    public DreamMapTrailEdge(int a, int b) { this.a = a; this.b = b; }
}

[Serializable]
public sealed class DreamExplorationMapData
{
    public int version = 1, seed, layoutVersion;
    public bool indoor;
    public DreamMapPoint spawn, marker;
    public int spawnNode = -1, markerNode = -1, lastNode = -1;
    public List<DreamMapChunk> chunks = new List<DreamMapChunk>();
    public List<DreamMapPoint> trail = new List<DreamMapPoint>();
    public List<DreamMapTrailEdge> edges = new List<DreamMapTrailEdge>();
}

// The archive stores unique explored sectors and a graph of paths actually walked.
// Rendering a nearby window never deletes distant exploration or saved markers.
public sealed class DreamExplorationMapGraph
{
    public DreamExplorationMapData Data { get; }
    private readonly Dictionary<(long, long), DreamMapChunk> chunks = new Dictionary<(long, long), DreamMapChunk>();
    private readonly Dictionary<(long, long, int, int), int> nodes = new Dictionary<(long, long, int, int), int>();
    private readonly HashSet<ulong> pairs = new HashSet<ulong>();
    private readonly List<List<int>> adjacency = new List<List<int>>();
    public int Revision { get; private set; }

    public DreamExplorationMapGraph(DreamExplorationMapData data)
    {
        Data = data;
        foreach (DreamMapChunk chunk in data.chunks) chunks[(chunk.x, chunk.z)] = chunk;
        for (int i = 0; i < data.trail.Count; i++) { nodes[NodeKey(data.trail[i])] = i; adjacency.Add(new List<int>()); }
        foreach (DreamMapTrailEdge edge in data.edges) {
            pairs.Add(Pair(edge.a, edge.b)); adjacency[edge.a].Add(edge.b); adjacency[edge.b].Add(edge.a);
        }
    }

    public bool IsExplored(long x, long z)
    {
        long cx = FloorDiv(x, 4), cz = FloorDiv(z, 4);
        return chunks.TryGetValue((cx, cz), out DreamMapChunk chunk) &&
            (chunk.visited & (1 << ((int)(z - cz * 4) * 4 + (int)(x - cx * 4)))) != 0;
    }

    public bool Reveal(long x, long z)
    {
        long cx = FloorDiv(x, 4), cz = FloorDiv(z, 4);
        if (!chunks.TryGetValue((cx, cz), out DreamMapChunk chunk)) {
            chunk = new DreamMapChunk { x = cx, z = cz }; chunks.Add((cx, cz), chunk); Data.chunks.Add(chunk);
        }
        int bit = 1 << ((int)(z - cz * 4) * 4 + (int)(x - cx * 4));
        if ((chunk.visited & bit) != 0) return false;
        chunk.visited |= bit; Revision++; return true;
    }

    public int FindNearbyNode(DreamMapPoint point, float maxDistance = .7f)
    {
        // Search only nearby quantized buckets; the cost does not grow with the save.
        int found = -1; float distance = maxDistance * maxDistance;
        for (int z = -6; z <= 6; z++) for (int x = -6; x <= 6; x++) {
            DreamMapPoint sample = DreamMapPoint.Offset(point, new Vector2(x / 8f, z / 8f));
            if (!nodes.TryGetValue(NodeKey(sample), out int index)) continue;
            float squared = DreamMapPoint.Difference(Data.trail[index], point).sqrMagnitude;
            if (squared < distance) { found = index; distance = squared; }
        }
        return found;
    }

    public DreamMapPoint RecordedPoint(DreamMapPoint point) => nodes.TryGetValue(NodeKey(point), out int index) ? Data.trail[index] : point;

    public int Record(DreamMapPoint point, bool connectPrevious)
    {
        var key = NodeKey(point);
        if (!nodes.TryGetValue(key, out int index)) {
            index = Data.trail.Count; Data.trail.Add(point.Copy()); nodes.Add(key, index); adjacency.Add(new List<int>()); Revision++;
        }
        int previous = Data.lastNode;
        if (connectPrevious && previous >= 0 && previous != index && pairs.Add(Pair(previous, index))) {
            Data.edges.Add(new DreamMapTrailEdge(previous, index)); adjacency[previous].Add(index); adjacency[index].Add(previous); Revision++;
        }
        if (Data.lastNode != index) Revision++;
        Data.lastNode = index;
        if (Data.spawn == null) { Data.spawn = point.Copy(); Data.spawnNode = index; Revision++; }
        return index;
    }

    public List<int> Route(int from, int to)
    {
        var result = new List<int>();
        if (from < 0 || to < 0 || from >= adjacency.Count || to >= adjacency.Count) return result;
        var queue = new Queue<int>(); var previous = new Dictionary<int, int> { [from] = from }; queue.Enqueue(from);
        while (queue.Count > 0 && !previous.ContainsKey(to)) {
            int node = queue.Dequeue();
            foreach (int next in adjacency[node]) if (!previous.ContainsKey(next)) { previous.Add(next, node); queue.Enqueue(next); }
        }
        if (!previous.ContainsKey(to)) return result;
        for (int node = to; ; node = previous[node]) { result.Add(node); if (node == from) break; }
        result.Reverse(); return result;
    }

    public static bool IsValid(DreamExplorationMapData data, int seed, bool indoor, int layoutVersion)
    {
        if (data == null || data.version != 1 || data.seed != seed || data.indoor != indoor ||
            (indoor && data.layoutVersion != layoutVersion) || data.chunks == null || data.trail == null || data.edges == null ||
            data.chunks.Count > 1000000 || data.trail.Count > 2000000 || data.edges.Count > 8000000 ||
            !ValidPoint(data.spawn, true) || !ValidPoint(data.marker, true)) return false;
        var seen = new HashSet<(long, long)>();
        foreach (DreamMapChunk chunk in data.chunks) if (chunk == null || !SafeChunk(chunk.x) || !SafeChunk(chunk.z) ||
            chunk.visited <= 0 || chunk.visited > 65535 || !seen.Add((chunk.x, chunk.z))) return false;
        var nodeKeys = new HashSet<(long, long, int, int)>();
        foreach (DreamMapPoint point in data.trail) if (!ValidPoint(point, false) || !nodeKeys.Add(NodeKey(point))) return false;
        var pairs = new HashSet<ulong>();
        foreach (DreamMapTrailEdge edge in data.edges) if (edge == null || edge.a < 0 || edge.b < 0 || edge.a == edge.b ||
            edge.a >= data.trail.Count || edge.b >= data.trail.Count || !pairs.Add(Pair(edge.a, edge.b)) ||
            DreamMapPoint.Difference(data.trail[edge.a], data.trail[edge.b]).sqrMagnitude > 4f) return false;
        if (!ValidIndex(data.spawnNode, data.trail.Count) || !ValidIndex(data.markerNode, data.trail.Count) || !ValidIndex(data.lastNode, data.trail.Count)) return false;
        if (data.trail.Count == 0) return data.spawn == null && data.marker == null && data.spawnNode == -1 && data.markerNode == -1 && data.lastNode == -1;
        if (data.spawn == null || data.spawnNode < 0 || data.lastNode < 0 || !SamePoint(data.spawn, data.trail[data.spawnNode])) return false;
        return data.marker == null ? data.markerNode == -1 : data.markerNode >= 0 && SamePoint(data.marker, data.trail[data.markerNode]);
    }

    private static bool SamePoint(DreamMapPoint a, DreamMapPoint b) => a.x == b.x && a.z == b.z && a.u == b.u && a.v == b.v;
    private static bool ValidIndex(int index, int count) => index >= -1 && index < count;
    // Saved backrooms origins can reach MaxValue / 16 chunks. Map sectors use
    // four times those coordinates; allow that range while keeping differences
    // between two valid points and chunk-to-sector conversion overflow-safe.
    private static bool SafeChunk(long value) => value > -long.MaxValue / 12 && value < long.MaxValue / 12;
    private static bool SafePoint(long value) => value > -long.MaxValue / 3 && value < long.MaxValue / 3;
    private static bool ValidPoint(DreamMapPoint point, bool optional) => point == null ? optional :
        SafePoint(point.x) && SafePoint(point.z) && !float.IsNaN(point.u) && !float.IsNaN(point.v) && point.u >= 0f && point.u < 1f && point.v >= 0f && point.v < 1f;
    private static long FloorDiv(long value, int divisor) { long q = value / divisor; return value % divisor < 0 ? q - 1 : q; }
    private static ulong Pair(int a, int b) => ((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
    private static (long, long, int, int) NodeKey(DreamMapPoint point)
    {
        int u = Mathf.FloorToInt(point.u * 8f), v = Mathf.FloorToInt(point.v * 8f);
        return (point.x, point.z, u, v);
    }
}
