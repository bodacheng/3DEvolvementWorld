using System;
using System.Collections.Generic;
using UnityEngine;

public enum DreamBodyAnchor { Body, Head }
public enum DreamBodyShape { Shell, Rib, Fin, Thorn, Nodule }

// Bounded design instructions create actual geometry. No saved executable code or
// imported source-photo pixels are required to reconstruct a body after loading.
[Serializable]
public sealed class DreamBodyInstruction
{
    public DreamBodyAnchor anchor;
    public DreamBodyShape shape;
    public Vector3 position;
    public Vector3 rotation;
    public Vector3 size;
    public int facets = 5;
    public float taper = .5f;
}

[Serializable]
public sealed class DreamBodyPlan
{
    public int version = 1;
    public DreamCreatureBodyKind kind;
    public int seed, generation, trials, accepted, rejected, sourceSignature;
    public int detailLevel;
    public List<DreamBodyInstruction> instructions = new List<DreamBodyInstruction>();
    public int[] recentSignatures = new int[0];
}

public static class DreamBodyPlanEvolution
{
    public const int MaximumDetails = 24;
    public const float MaximumHeadRadius = .112f;
    public const float MaximumBodyRadius = .205f;

    public static DreamBodyPlan Create(DreamCreatureBodyKind kind, AlbumDreamProfile profile, int seed)
    {
        var plan = new DreamBodyPlan { kind = (DreamCreatureBodyKind)Mathf.Clamp((int)kind, 0, 2), seed = seed,
            sourceSignature = profile != null ? profile.signature : 0 };
        var random = new System.Random(unchecked(seed ^ plan.sourceSignature));
        float complexity = profile == null || !Finite(profile.edgeComplexity) ? .3f : Mathf.Clamp01(profile.edgeComplexity);
        int count = Mathf.Clamp(8 + Mathf.RoundToInt(complexity * 9f) + random.Next(4), 8, 20);
        for (int i = 0; i < count; i++) plan.instructions.Add(NewInstruction(random, plan.kind, i < 3 ? DreamBodyAnchor.Head : DreamBodyAnchor.Body));
        plan.recentSignatures = new[] { Signature(plan) };
        return plan;
    }

    public static DreamBodyPlan Clone(DreamBodyPlan source)
    {
        if (source == null) return null;
        var copy = new DreamBodyPlan { version = source.version, kind = source.kind, seed = source.seed,
            generation = source.generation, trials = source.trials, accepted = source.accepted, rejected = source.rejected,
            sourceSignature = source.sourceSignature, detailLevel = source.detailLevel, instructions = new List<DreamBodyInstruction>() };
        if (source.instructions != null) {
            // Preserve invalidity without allocating an attacker-controlled list when restoring a damaged archive.
            if (source.instructions.Count > MaximumDetails) { copy.version = -1; return copy; }
            foreach (DreamBodyInstruction item in source.instructions) copy.instructions.Add(CloneInstruction(item));
        }
        int count = source.recentSignatures == null ? 0 : Math.Min(MaximumDetails, source.recentSignatures.Length);
        copy.recentSignatures = new int[count];
        if (count > 0) Array.Copy(source.recentSignatures, copy.recentSignatures, count);
        return copy;
    }

    public static bool TryEvolve(DreamBodyPlan plan, int seed)
    {
        if (!IsValid(plan)) return false;
        plan.trials = Increment(plan.trials);
        var random = new System.Random(unchecked(seed ^ plan.seed ^ plan.trials * 104729));
        DreamBodyPlan candidate = Clone(plan);
        int change = random.Next(5);
        int index = random.Next(candidate.instructions.Count);
        if (candidate.instructions.Count < MaximumDetails) {
            int additions = Math.Min(2, MaximumDetails - candidate.instructions.Count);
            for (int addition = 0; addition < additions; addition++)
                candidate.instructions.Add(NewInstruction(random, candidate.kind, random.Next(3) == 0 ? DreamBodyAnchor.Head : DreamBodyAnchor.Body));
        }
        else if (change == 1) candidate.instructions[index] = NewInstruction(random, candidate.kind, candidate.instructions[index].anchor);
        else if (change == 2) {
            DreamBodyInstruction item = candidate.instructions[index];
            item.shape = (DreamBodyShape)random.Next(5); item.facets = random.Next(3, 9); item.taper = Range(random, .2f, .9f);
        } else if (change == 3) {
            DreamBodyInstruction item = candidate.instructions[index];
            item.rotation += new Vector3(Range(random, -25f, 25f), Range(random, -35f, 35f), Range(random, -25f, 25f));
            item.size *= Range(random, .84f, 1.18f);
        } else candidate.instructions[index] = NewInstruction(random, candidate.kind, candidate.instructions[index].anchor);
        candidate.detailLevel = Math.Max(plan.detailLevel, Math.Min(3, (plan.generation + 1) / 3));
        int signature = Signature(candidate);
        if (!IsValid(candidate) || signature == Signature(plan) || Array.IndexOf(plan.recentSignatures ?? new int[0], signature) >= 0) {
            plan.rejected = Increment(plan.rejected); return false;
        }
        plan.instructions = candidate.instructions; plan.detailLevel = candidate.detailLevel;
        plan.generation = Increment(plan.generation); plan.accepted = Increment(plan.accepted);
        var history = new List<int>(plan.recentSignatures ?? new int[0]);
        if (history.Count >= MaximumDetails) history.RemoveAt(0);
        history.Add(signature); plan.recentSignatures = history.ToArray();
        return true;
    }

    public static bool IsValid(DreamBodyPlan plan)
    {
        if (plan == null || plan.version != 1 || (int)plan.kind < 0 || (int)plan.kind > 2 ||
            plan.instructions == null || plan.instructions.Count < 1 || plan.instructions.Count > MaximumDetails ||
            plan.detailLevel < 0 || plan.detailLevel > 3 || plan.generation < 0 || plan.trials < 0 || plan.accepted < 0 || plan.rejected < 0 ||
            plan.recentSignatures == null || plan.recentSignatures.Length > MaximumDetails) return false;
        foreach (DreamBodyInstruction item in plan.instructions) {
            if (item == null || (int)item.anchor < 0 || (int)item.anchor > 1 || (int)item.shape < 0 || (int)item.shape > 4 ||
                item.facets < 3 || item.facets > 8 || !Finite(item.taper) || item.taper < .15f || item.taper > 1f ||
                !Finite(item.position) || !Finite(item.rotation) || !Finite(item.size) ||
                item.size.x < .004f || item.size.y < .004f || item.size.z < .004f ||
                item.size.x > .16f || item.size.y > .16f || item.size.z > .16f || item.rotation.sqrMagnitude > 2000000f) return false;
            List<Vector3> vertices = InstructionVertices(item, 3);
            foreach (Vector3 vertex in vertices) {
                if (item.anchor == DreamBodyAnchor.Head) {
                    // Includes every possible head rotation and the live head's maximum scale of 1.1.
                    if (vertex.magnitude > MaximumHeadRadius) return false;
                } else if (new Vector2(vertex.x, vertex.z).magnitude > MaximumBodyRadius || vertex.y < -.14f || vertex.y > .19f) return false;
            }
        }
        return true;
    }

    public static int Signature(DreamBodyPlan plan)
    {
        if (plan == null || plan.instructions == null) return 0;
        unchecked {
            int hash = 216613626;
            hash = hash * 16777619 ^ (int)plan.kind;
            hash = hash * 16777619 ^ plan.detailLevel;
            int count = Math.Min(MaximumDetails, plan.instructions.Count);
            hash = hash * 16777619 ^ plan.instructions.Count;
            for (int i = 0; i < count; i++) {
                DreamBodyInstruction item = plan.instructions[i];
                if (item == null) { hash = hash * 16777619; continue; }
                hash = hash * 16777619 ^ (int)item.anchor; hash = hash * 16777619 ^ (int)item.shape;
                hash = VectorHash(hash, item.position, 100000f); hash = VectorHash(hash, item.rotation, 100f);
                hash = VectorHash(hash, item.size, 100000f); hash = hash * 16777619 ^ item.facets;
                hash = hash * 16777619 ^ Mathf.RoundToInt(item.taper * 10000f);
            }
            return hash;
        }
    }

    // Each returned Mesh is owned by its agent. Two merged meshes replace up to 24 separate renderers.
    public static Mesh CreateMesh(DreamBodyPlan plan, DreamBodyAnchor anchor)
    {
        if (!IsValid(plan)) throw new ArgumentException("Unsafe dream body plan.", nameof(plan));
        var vertices = new List<Vector3>(); var uv = new List<Vector2>();
        foreach (DreamBodyInstruction item in plan.instructions) {
            if (item.anchor != anchor) continue;
            List<Vector3> shape = InstructionVertices(item, plan.detailLevel);
            foreach (Vector3 point in shape) {
                vertices.Add(point);
                // Coherent local triplanar-style unwrap: every new surface samples the generated material.
                uv.Add(new Vector2(point.x * 4f + point.z * 2f + .5f, point.y * 4f + .5f));
            }
        }
        if (vertices.Count == 0) return null;
        var mesh = new Mesh { name = "Generated dream " + anchor + " structure / " + Signature(plan) };
        mesh.SetVertices(vertices); mesh.SetUVs(0, uv);
        var triangles = new int[vertices.Count]; for (int i = 0; i < triangles.Length; i++) triangles[i] = i;
        mesh.SetTriangles(triangles, 0); mesh.RecalculateNormals(); mesh.RecalculateBounds();
        return mesh;
    }

    private static DreamBodyInstruction NewInstruction(System.Random random, DreamCreatureBodyKind kind, DreamBodyAnchor anchor)
    {
        var item = new DreamBodyInstruction { anchor = anchor, facets = random.Next(3, 9), taper = Range(random, .25f, .85f) };
        item.shape = (DreamBodyShape)random.Next(5);
        float angle = Range(random, -Mathf.PI, Mathf.PI);
        if (anchor == DreamBodyAnchor.Head) {
            // A crown, cheek, mask or side shell can appear in any azimuth; it always stays inside a small rotating sphere.
            item.position = new Vector3(Mathf.Sin(angle) * .060f, Range(random, -.035f, .070f), Mathf.Cos(angle) * .060f);
            item.size = new Vector3(Range(random, .018f, .042f), Range(random, .018f, .052f), Range(random, .012f, .038f));
        } else {
            float x = kind == DreamCreatureBodyKind.Bird ? .115f : .098f;
            item.position = new Vector3(Mathf.Sin(angle) * x, Range(random, -.075f, .115f), Mathf.Cos(angle) * .080f);
            item.size = new Vector3(Range(random, .022f, .073f), Range(random, .025f, .095f), Range(random, .014f, .060f));
        }
        item.rotation = new Vector3(Range(random, -35f, 35f), angle * Mathf.Rad2Deg, Range(random, -25f, 25f));
        // Small shrink-to-fit steps are used only during creation; malformed saved plans are rejected, never silently repaired live.
        for (int pass = 0; pass < 8; pass++) {
            bool safe = true;
            foreach (Vector3 point in InstructionVertices(item, 3))
                if (anchor == DreamBodyAnchor.Head ? point.magnitude > MaximumHeadRadius : new Vector2(point.x, point.z).magnitude > MaximumBodyRadius || point.y < -.14f || point.y > .19f) { safe = false; break; }
            if (safe) break;
            item.position *= .93f; item.size *= .93f;
        }
        return item;
    }

    private static DreamBodyInstruction CloneInstruction(DreamBodyInstruction item) => item == null ? null : new DreamBodyInstruction {
        anchor = item.anchor, shape = item.shape, position = item.position, rotation = item.rotation, size = item.size, facets = item.facets, taper = item.taper
    };

    private static List<Vector3> InstructionVertices(DreamBodyInstruction item, int detailLevel = 0)
    {
        // Increasing tessellation refines the generated silhouette within the same collision envelope.
        if (detailLevel > 0) { item = CloneInstruction(item); item.facets += detailLevel * 2; }
        var points = new List<Vector3>();
        switch (item.shape) {
            case DreamBodyShape.Nodule:
                RingShape(points, item.facets, new[] { -.5f, -.23f, .23f, .5f }, new[] { .05f, .45f, .45f, .05f }); break;
            case DreamBodyShape.Thorn:
                RingShape(points, item.facets, new[] { -.5f, -.28f, .5f }, new[] { .44f, .5f, .015f * item.taper }); break;
            case DreamBodyShape.Shell:
                RingShape(points, item.facets, new[] { -.5f, -.2f, .15f, .5f }, new[] { .25f, .5f, .5f * item.taper, .2f * item.taper }); break;
            case DreamBodyShape.Fin:
                // A closed tapered blade, not a paper-thin two-sided visual with a missing underside.
                Vector3 a = new Vector3(-.5f, -.5f, -.12f), b = new Vector3(.5f, -.5f, -.12f), c = new Vector3(0f, .5f, -.04f * item.taper);
                Vector3 d = new Vector3(-.5f, -.5f, .12f), e = new Vector3(.5f, -.5f, .12f), f = new Vector3(0f, .5f, .04f * item.taper);
                Triangle(points, a, c, b); Triangle(points, d, e, f);
                Quad(points, a, b, e, d); Quad(points, b, c, f, e); Quad(points, c, a, d, f); break;
            default:
                // An open arched rib with a closed rectangular cross-section.
                for (int segment = 0; segment < item.facets; segment++) {
                    float a0 = Mathf.Lerp(-1.25f, 1.25f, (float)segment / item.facets);
                    float a1 = Mathf.Lerp(-1.25f, 1.25f, (float)(segment + 1) / item.facets);
                    Vector3[] ring0 = RibSection(a0, item.taper), ring1 = RibSection(a1, item.taper);
                    for (int i = 0; i < 4; i++) Quad(points, ring0[i], ring0[(i + 1) % 4], ring1[(i + 1) % 4], ring1[i]);
                    if (segment == 0) Quad(points, ring0[3], ring0[2], ring0[1], ring0[0]);
                    if (segment == item.facets - 1) Quad(points, ring1[0], ring1[1], ring1[2], ring1[3]);
                }
                break;
        }
        Quaternion rotation = Quaternion.Euler(item.rotation);
        for (int i = 0; i < points.Count; i++) points[i] = item.position + rotation * Vector3.Scale(points[i], item.size);
        return points;
    }

    private static Vector3[] RibSection(float angle, float taper)
    {
        Vector3 center = new Vector3(Mathf.Sin(angle) * .43f, Mathf.Cos(angle) * .43f - .2f, 0f);
        Vector3 radial = new Vector3(Mathf.Sin(angle), Mathf.Cos(angle), 0f) * .065f;
        Vector3 depth = Vector3.forward * (.10f + .08f * taper);
        return new[] { center - radial - depth, center + radial - depth, center + radial + depth, center - radial + depth };
    }

    private static void RingShape(List<Vector3> points, int facets, float[] heights, float[] radii)
    {
        for (int ring = 0; ring < heights.Length - 1; ring++)
            for (int side = 0; side < facets; side++) {
                float a = side * Mathf.PI * 2f / facets, b = (side + 1) * Mathf.PI * 2f / facets;
                Quad(points, RingPoint(a, heights[ring], radii[ring]), RingPoint(b, heights[ring], radii[ring]),
                    RingPoint(b, heights[ring + 1], radii[ring + 1]), RingPoint(a, heights[ring + 1], radii[ring + 1]));
            }
        for (int side = 0; side < facets; side++) {
            float a = side * Mathf.PI * 2f / facets, b = (side + 1) * Mathf.PI * 2f / facets;
            Triangle(points, new Vector3(0, heights[0], 0), RingPoint(b, heights[0], radii[0]), RingPoint(a, heights[0], radii[0]));
            int last = heights.Length - 1;
            Triangle(points, new Vector3(0, heights[last], 0), RingPoint(a, heights[last], radii[last]), RingPoint(b, heights[last], radii[last]));
        }
    }
    private static Vector3 RingPoint(float angle, float height, float radius) => new Vector3(Mathf.Sin(angle) * radius, height, Mathf.Cos(angle) * radius);
    private static void Triangle(List<Vector3> p, Vector3 a, Vector3 b, Vector3 c) { p.Add(a); p.Add(b); p.Add(c); }
    private static void Quad(List<Vector3> p, Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Triangle(p, a, b, c); Triangle(p, a, c, d); }
    private static int VectorHash(int hash, Vector3 v, float precision) { unchecked { hash = hash * 16777619 ^ Mathf.RoundToInt(v.x * precision); hash = hash * 16777619 ^ Mathf.RoundToInt(v.y * precision); return hash * 16777619 ^ Mathf.RoundToInt(v.z * precision); } }
    private static int Increment(int value) => value < int.MaxValue - 1 ? value + 1 : int.MaxValue - 1;
    private static float Range(System.Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);
    private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    private static bool Finite(Vector3 v) => Finite(v.x) && Finite(v.y) && Finite(v.z);
}
