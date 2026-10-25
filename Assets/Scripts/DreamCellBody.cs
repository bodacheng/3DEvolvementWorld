using System;
using System.Collections.Generic;
using UnityEngine;

// A cell is simultaneously matter, a local recurrent neuron and a motor attachment.
// Stable IDs, rather than array offsets, keep acquired connections intact during growth.
[Serializable]
public sealed class DreamCell
{
    public int id;
    public Vector3Int site;
    public Vector3 position;
    public Vector3 baselinePosition;
    public int appendageId;
    public float radius = .016f;
    public float bias;
    public float activity;
    public int sensoryChannel = -1;
    public int motorChannel;
    public DreamCellRole role;
}

[Serializable]
public sealed class DreamCellLink
{
    public int from, to;
    public float weight;
    public float eligibility;
    // Migrated learned axons may span reorganized anatomy; their weights are retained.
    public bool inheritedAxon;
}

[Serializable]
public sealed class DreamCellBodyGenome
{
    public int version = 3;
    public DreamAdaptiveMorphology adaptation = new DreamAdaptiveMorphology();
    public DreamCreatureBodyKind anatomy;
    public float maturity;
    public float gaitPhase, walkingAmount, headYaw;
    public int seed, generation, trials, accepted, rejected, nextCellId = 1;
    public int learningUpdates, signalSteps;
    public float elapsedSignalTime;
    public List<DreamCell> cells = new List<DreamCell>();
    public List<DreamCellLink> links = new List<DreamCellLink>();
}

public static class DreamCellBodyEvolution
{
    public const int InitialCells = 600;
    public const int MinimumCells = 64;
    public const int MaximumCells = 1536;
    public const int MaximumLinks = MaximumCells * 3;
    public const int MaximumNeighbors = 6;
    public const float MinimumRadius = .012f;
    public const float MaximumRadius = .022f;
    public const float MaximumDeformation = .018f;
    public const float CollisionRadius = .245f;
    public const float CollisionHeight = .98f;
    public const float Spacing = .026f;
    public const float MaximumLinkDistance = .047f;
    private static readonly Vector3Int[] Directions = {
        Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down,
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1)
    };

    public static DreamCellBodyGenome Create(int seed, AlbumDreamProfile profile = null, DreamCreatureBodyKind anatomy = DreamCreatureBodyKind.Human)
    {
        var body = new DreamCellBodyGenome { seed = seed, anatomy = anatomy, version = 3 };
        DreamCellAnatomy.Populate(body, InitialCells);
        if (!IsValid(body) || body.cells.Count != InitialCells)
            throw new InvalidOperationException("Unable to create a connected anatomical cell organism.");
        return body;
    }

    public static bool UpgradeLegacy(DreamCellBodyGenome body, DreamCreatureBodyKind anatomy)
    {
        if (body == null || !IsValid(body) || (int)anatomy < 0 || (int)anatomy > 2) return false;
        if (body.version == 3) return true;
        if (body.version == 1) {
            body.anatomy = anatomy;
            DreamCellAnatomy.AssignLegacyAnatomy(body);
            body.maturity = Mathf.Clamp01(body.generation / (float)DreamCellAnatomy.AdultGeneration);
            body.gaitPhase = body.walkingAmount = body.headYaw = 0f;
        }
        foreach (DreamCell cell in body.cells) { cell.baselinePosition = cell.position; cell.appendageId = 0; }
        body.adaptation = new DreamAdaptiveMorphology();
        body.version = 3;
        return IsValid(body);
    }

    public static DreamCellBodyGenome Clone(DreamCellBodyGenome source)
    {
        if (!IsValid(source)) return null;
        var copy = new DreamCellBodyGenome { version = source.version, adaptation = DreamAdaptiveMorphologyEvolution.Clone(source.adaptation), anatomy = source.anatomy, maturity = source.maturity,
            gaitPhase = source.gaitPhase, walkingAmount = source.walkingAmount, headYaw = source.headYaw, seed = source.seed, generation = source.generation,
            trials = source.trials, accepted = source.accepted, rejected = source.rejected, nextCellId = source.nextCellId,
            learningUpdates = source.learningUpdates, signalSteps = source.signalSteps, elapsedSignalTime = source.elapsedSignalTime };
        foreach (DreamCell cell in source.cells) copy.cells.Add(new DreamCell { id = cell.id, site = cell.site, position = cell.position, baselinePosition = cell.baselinePosition, appendageId = cell.appendageId,
            radius = cell.radius, bias = cell.bias, activity = cell.activity, sensoryChannel = cell.sensoryChannel, motorChannel = cell.motorChannel, role = cell.role });
        foreach (DreamCellLink edge in source.links) copy.links.Add(new DreamCellLink { from = edge.from, to = edge.to, weight = edge.weight, eligibility = edge.eligibility, inheritedAxon = edge.inheritedAxon });
        return copy;
    }

    public static bool TryEvolve(DreamCellBodyGenome body, int seed)
    {
        if (!IsValid(body)) return false;
        if (body.version < 3 && !UpgradeLegacy(body, body.version == 1 ? DreamCreatureBodyKind.Human : body.anatomy)) return false;
        body.trials = Increment(body.trials);
        DreamCellBodyGenome candidate = Clone(body);
        bool structuralChange = false;
        bool waitingForOutcome = candidate.adaptation.pending.active;
        if (!waitingForOutcome) {
            DreamCellAnatomy.Populate(candidate, Math.Min(MaximumCells, candidate.cells.Count + 96));
            candidate.maturity = Mathf.Clamp01((body.generation + 1) / (float)DreamCellAnatomy.AdultGeneration);
        }
        if (body.maturity >= 1f) structuralChange = DreamAdaptiveMorphologyEvolution.TryChange(candidate, seed);
        if (!waitingForOutcome && candidate.adaptation.appendages.Count > 0 && !structuralChange)
            DreamAdaptiveMorphologyEvolution.Rebuild(candidate);
        bool geometryChanged = Signature(candidate) != Signature(body);
        if (!IsValid(candidate) || (!geometryChanged && !structuralChange)) {
            body.rejected = Increment(body.rejected); return false;
        }
        body.cells = candidate.cells; body.links = candidate.links; body.nextCellId = candidate.nextCellId;
        body.maturity = candidate.maturity; body.adaptation = candidate.adaptation;
        body.generation = Increment(body.generation); body.accepted = Increment(body.accepted);
        return true;
    }

    // Validation is used by snapshots as well as archive loading. Reuse bounded
    // scratch storage instead of allocating one adjacency List for every cell.
    [ThreadStatic] private static ValidationScratch validationScratch;
    private sealed class ValidationScratch
    {
        public readonly Dictionary<int, int> indices = new Dictionary<int, int>(MaximumCells);
        public readonly HashSet<Vector3Int> sites = new HashSet<Vector3Int>();
        public readonly HashSet<ulong> pairs = new HashSet<ulong>();
        public readonly int[] neighbors = new int[MaximumCells * MaximumNeighbors];
        public readonly int[] degree = new int[MaximumCells];
        public readonly int[] queue = new int[MaximumCells];
        public readonly bool[] seen = new bool[MaximumCells];
        public void Clear(int count)
        {
            indices.Clear(); sites.Clear(); pairs.Clear();
            Array.Clear(degree, 0, count); Array.Clear(seen, 0, count);
        }
    }

    public static bool IsValid(DreamCellBodyGenome body)
    {
        if (body == null || (body.version < 1 || body.version > 3) || body.cells == null || body.links == null ||
            body.cells.Count < MinimumCells || body.cells.Count > MaximumCells ||
            body.links.Count < body.cells.Count - 1 || body.links.Count > MaximumLinks ||
            body.generation < 0 || body.trials < 0 || body.accepted < 0 || body.rejected < 0 ||
            body.learningUpdates < 0 || body.signalSteps < 0 || !Range(body.elapsedSignalTime, 0f, 1f) || body.nextCellId < 1) return false;
        if (body.version >= 2 && ((int)body.anatomy < 0 || (int)body.anatomy > 2 || !Range(body.maturity, 0f, 1f) ||
            !Range(body.gaitPhase, 0f, .99999994f) || !Range(body.walkingAmount, 0f, 1f) || !Range(body.headYaw, -40f, 40f))) return false;
        if (body.version == 3 && (body.adaptation?.appendages == null || body.adaptation.appendages.Count > DreamAdaptiveMorphologyEvolution.MaximumAppendages)) return false;
        ValidationScratch scratch = validationScratch ?? (validationScratch = new ValidationScratch());
        int count = body.cells.Count;
        scratch.Clear(count);
        for (int i = 0; i < count; i++) {
            DreamCell cell = body.cells[i];
            if (cell == null || cell.id < 1 || cell.id >= body.nextCellId || scratch.indices.ContainsKey(cell.id) ||
                Math.Abs((long)cell.site.x) > 128 || Math.Abs((long)cell.site.y) > 128 || Math.Abs((long)cell.site.z) > 128 || !scratch.sites.Add(cell.site) ||
                !Range(cell.radius, MinimumRadius, MaximumRadius) || !Contains(cell.position, cell.radius) ||
                !Range(cell.bias, -1f, 1f) || !Range(cell.activity, -1f, 1f) || cell.sensoryChannel < -1 || cell.sensoryChannel > 7 ||
                cell.motorChannel < 0 || cell.motorChannel > 3 ||
                (body.version >= 2 && ((int)cell.role < 0 || (int)cell.role > (int)DreamCellRole.Muzzle))) return false;
            if (body.version == 3 && (!Contains(cell.baselinePosition, cell.radius) || cell.appendageId < 0 ||
                (cell.appendageId > 0 && DreamAdaptiveMorphologyEvolution.Find(body, cell.appendageId) == null))) return false;
            scratch.indices.Add(cell.id, i);
        }
        foreach (DreamCellLink edge in body.links) {
            if (edge == null || edge.from == edge.to || !scratch.indices.TryGetValue(edge.from, out int a) || !scratch.indices.TryGetValue(edge.to, out int b) ||
                !Range(edge.weight, -1.5f, 1.5f) || !Range(edge.eligibility, -1f, 1f) || !scratch.pairs.Add(Pair(edge.from, edge.to)) ||
                (Vector3.SqrMagnitude(body.cells[a].position - body.cells[b].position) > MaximumLinkDistance * MaximumLinkDistance + .000001f &&
                    !(body.version >= 2 && edge.inheritedAxon)) ||
                scratch.degree[a] >= MaximumNeighbors || scratch.degree[b] >= MaximumNeighbors) return false;
            scratch.neighbors[a * MaximumNeighbors + scratch.degree[a]++] = b;
            scratch.neighbors[b * MaximumNeighbors + scratch.degree[b]++] = a;
        }
        int read = 0, write = 1;
        scratch.queue[0] = 0; scratch.seen[0] = true;
        while (read < write) {
            int current = scratch.queue[read++];
            for (int edge = 0; edge < scratch.degree[current]; edge++) {
                int neighbor = scratch.neighbors[current * MaximumNeighbors + edge];
                if (scratch.seen[neighbor]) continue;
                scratch.seen[neighbor] = true; scratch.queue[write++] = neighbor;
            }
        }
        return write == count && (body.version < 3 || DreamAdaptiveMorphologyEvolution.IsValid(body));
    }

    // Geometry-only signature: observing/learning does not masquerade as body growth.
    public static int Signature(DreamCellBodyGenome body)
    {
        if (body == null || body.cells == null || body.cells.Count > MaximumCells) return 0;
        unchecked {
            int hash = 216613626;
            hash = hash * 16777619 ^ body.version;
            hash = hash * 16777619 ^ (int)body.anatomy;
            hash = hash * 16777619 ^ Mathf.RoundToInt(body.maturity * 10000f);
            foreach (DreamCell cell in body.cells) {
                if (cell == null) return 0;
                hash = hash * 16777619 ^ cell.id;
                hash = hash * 16777619 ^ cell.appendageId;
                hash = hash * 16777619 ^ (int)cell.role;
                hash = hash * 16777619 ^ Mathf.RoundToInt(cell.position.x * 100000f);
                hash = hash * 16777619 ^ Mathf.RoundToInt(cell.position.y * 100000f);
                hash = hash * 16777619 ^ Mathf.RoundToInt(cell.position.z * 100000f);
                hash = hash * 16777619 ^ Mathf.RoundToInt(cell.radius * 100000f);
            }
            return hash;
        }
    }

    public static int StructuralSignature(DreamCellBodyGenome body)
    {
        int hash = Signature(body);
        if (body?.version >= 3) hash = unchecked(hash * 16777619 ^ DreamAdaptiveMorphologyEvolution.Signature(body.adaptation));
        if (body == null || body.links == null || body.links.Count > MaximumLinks) return hash;
        unchecked { foreach (DreamCellLink edge in body.links) {
            if (edge == null) return 0;
            hash = hash * 16777619 ^ Math.Min(edge.from, edge.to);
            hash = hash * 16777619 ^ Math.Max(edge.from, edge.to);
        } }
        return hash;
    }

    public static bool Contains(Vector3 position, float radius)
    {
        if (!Finite(position.x) || !Finite(position.y) || !Finite(position.z) || !Range(radius, MinimumRadius, MaximumRadius)) return false;
        Vector3 onAxis = new Vector3(0f, Mathf.Clamp(position.y, CollisionRadius, CollisionHeight - CollisionRadius), 0f);
        float available = CollisionRadius - radius - MaximumDeformation;
        return (position - onAxis).sqrMagnitude <= available * available + .0000001f;
    }

    public static Vector3 ClampToEnvelope(Vector3 position, float radius)
    {
        Vector3 onAxis = new Vector3(0f, Mathf.Clamp(position.y, CollisionRadius, CollisionHeight - CollisionRadius), 0f);
        float available = CollisionRadius - radius - MaximumDeformation - .0001f;
        return onAxis + Vector3.ClampMagnitude(position - onAxis, available);
    }

    internal static ulong Pair(int a, int b) => ((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
    internal static int Increment(int value) => value == int.MaxValue ? value : value + 1;
    internal static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    internal static bool Range(float value, float minimum, float maximum) => Finite(value) && value >= minimum && value <= maximum;

}
