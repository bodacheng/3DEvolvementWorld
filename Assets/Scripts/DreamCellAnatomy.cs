using System;
using System.Collections.Generic;
using UnityEngine;

public enum DreamCellRole
{
    Torso, Neck, Head, LeftArm, RightArm, LeftHand, RightHand,
    LeftLeg, RightLeg, LeftFoot, RightFoot,
    FrontLeftLeg, FrontRightLeg, RearLeftLeg, RearRightLeg,
    FrontLeftFoot, FrontRightFoot, RearLeftFoot, RearRightFoot,
    Tail, LeftEar, RightEar, LeftWing, RightWing, LeftEye, RightEye, Muzzle
}

// Anatomical fields specify occupied material, not a hidden rendered mesh.
// Every occupied site is a small sphere/neuron; empty fields keep limb gaps open.
public static class DreamCellAnatomy
{
    public const int AdultGeneration = 6;
    public const float GridSpacing = .0155f;
    private static readonly Vector3Int[] Directions = { Vector3Int.right, Vector3Int.left, Vector3Int.up, Vector3Int.down,
        new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1) };

    public static bool IsLeg(DreamCellRole role) => role == DreamCellRole.LeftLeg || role == DreamCellRole.RightLeg ||
        role == DreamCellRole.FrontLeftLeg || role == DreamCellRole.FrontRightLeg || role == DreamCellRole.RearLeftLeg || role == DreamCellRole.RearRightLeg;
    public static bool IsFoot(DreamCellRole role) => role == DreamCellRole.LeftFoot || role == DreamCellRole.RightFoot ||
        role == DreamCellRole.FrontLeftFoot || role == DreamCellRole.FrontRightFoot || role == DreamCellRole.RearLeftFoot || role == DreamCellRole.RearRightFoot;
    public static bool IsArm(DreamCellRole role) => role == DreamCellRole.LeftArm || role == DreamCellRole.RightArm ||
        role == DreamCellRole.LeftHand || role == DreamCellRole.RightHand || role == DreamCellRole.LeftWing || role == DreamCellRole.RightWing;
    public static bool IsLeft(DreamCellRole role) => role == DreamCellRole.LeftArm || role == DreamCellRole.LeftHand || role == DreamCellRole.LeftLeg ||
        role == DreamCellRole.LeftFoot || role == DreamCellRole.FrontLeftLeg || role == DreamCellRole.FrontLeftFoot ||
        role == DreamCellRole.RearLeftLeg || role == DreamCellRole.RearLeftFoot || role == DreamCellRole.LeftEar ||
        role == DreamCellRole.LeftWing || role == DreamCellRole.LeftEye;

    public static Vector3 DevelopmentPosition(DreamCellBodyGenome body, DreamCell cell)
    {
        if (body.version < 2) return cell.position;
        float t = Mathf.SmoothStep(0f, 1f, body.maturity);
        Vector3 p = cell.position;
        Vector3 infant = new Vector3(p.x * .72f, .035f + (p.y - .035f) * .40f, p.z * .72f);
        // The embryo has short tucked appendages and a large head; its anatomical
        // proportions unfold into the mature body, instead of random branch swelling.
        if (IsLeg(cell.role) || IsFoot(cell.role)) infant.x *= .70f;
        if (IsArm(cell.role)) infant.x *= .78f;
        return Vector3.Lerp(infant, p, t);
    }

    public static Vector3 JointPivot(DreamCellBodyGenome body, DreamCellRole role)
    {
        float side = IsLeft(role) ? -1f : 1f;
        Vector3 point;
        if (body.anatomy == DreamCreatureBodyKind.Quadruped) {
            if (IsLeg(role) || IsFoot(role)) {
                bool front = role == DreamCellRole.FrontLeftLeg || role == DreamCellRole.FrontRightLeg ||
                    role == DreamCellRole.FrontLeftFoot || role == DreamCellRole.FrontRightFoot;
                point = new Vector3(side * .055f, .36f, front ? .09f : -.09f);
            } else if (role == DreamCellRole.Tail) point = new Vector3(0f, .41f, -.12f);
            else if (role == DreamCellRole.Torso) point = new Vector3(0f, .37f, 0f);
            else point = new Vector3(0f, .43f, .105f);
        } else if (body.anatomy == DreamCreatureBodyKind.Bird) {
            if (IsLeg(role) || IsFoot(role)) point = new Vector3(side * .052f, .33f, 0f);
            else if (IsArm(role)) point = new Vector3(side * .067f, .51f, 0f);
            else if (role == DreamCellRole.Tail) point = new Vector3(0f, .38f, -.08f);
            else if (role == DreamCellRole.Torso) point = new Vector3(0f, .42f, 0f);
            else point = new Vector3(0f, .61f, .035f);
        } else {
            if (IsLeg(role) || IsFoot(role)) point = new Vector3(side * .055f, .37f, 0f);
            else if (IsArm(role)) point = new Vector3(side * .10f, .65f, 0f);
            else if (role == DreamCellRole.Torso) point = new Vector3(0f, .44f, 0f);
            else point = new Vector3(0f, .715f, 0f);
        }
        return Vector3.Scale(point, Proportions(body.seed));
    }

    private static Vector3 Proportions(int seed)
    {
        uint hash = unchecked((uint)seed * 747796405u + 2891336453u);
        return new Vector3(.96f + (hash & 255) / 255f * .08f,
            .96f + ((hash >> 8) & 255) / 255f * .04f,
            .96f + ((hash >> 16) & 255) / 255f * .06f);
    }


    private struct Field
    {
        public Vector3 a, b, axes;
        public float radius;
        public DreamCellRole role;
        public bool segment;
        public float Score(Vector3 point)
        {
            if (!segment) {
                Vector3 d = point - a;
                return Mathf.Sqrt(d.x * d.x / (axes.x * axes.x) + d.y * d.y / (axes.y * axes.y) + d.z * d.z / (axes.z * axes.z));
            }
            Vector3 axis = b - a;
            float t = Mathf.Clamp01(Vector3.Dot(point - a, axis) / Mathf.Max(.000001f, axis.sqrMagnitude));
            return (point - Vector3.Lerp(a, b, t)).magnitude / radius;
        }
    }
    internal struct Site
    {
        public Vector3Int site;
        public Vector3 position;
        public DreamCellRole role;
        public float priority;
    }
    private sealed class Template
    {
        public readonly List<Site> ordered = new List<Site>();
    }
    private static readonly Dictionary<long, Template> Templates = new Dictionary<long, Template>();

    internal static void Populate(DreamCellBodyGenome body, int targetCount)
    {
        Template template = GetTemplate(body.seed, body.anatomy);
        int target = Math.Min(targetCount, Math.Min(DreamCellBodyEvolution.MaximumCells, template.ordered.Count));
        var sites = new Dictionary<Vector3Int, DreamCell>();
        var degrees = new Dictionary<int, int>();
        foreach (DreamCell cell in body.cells) { sites.Add(cell.site, cell); degrees.Add(cell.id, 0); }
        foreach (DreamCellLink edge in body.links) { degrees[edge.from]++; degrees[edge.to]++; }
        var random = new System.Random(unchecked(body.seed ^ body.nextCellId * 104729));
        // Multiple passes permit a newly attached cell to extend into a branch whose
        // parent was encountered later in the template ordering after old-save migration.
        for (int pass = 0; pass < 4 && body.cells.Count < target; pass++) foreach (Site site in template.ordered) {
            if (body.cells.Count >= target || body.nextCellId == int.MaxValue) break;
            if (sites.ContainsKey(site.site)) continue;
            bool attachment = body.cells.Count == 0;
            foreach (Vector3Int direction in Directions) if (sites.TryGetValue(site.site + direction, out DreamCell neighbor) && degrees[neighbor.id] < 6) attachment = true;
            if (!attachment) continue;
            int id = body.nextCellId++;
            var cell = new DreamCell { id = id, site = site.site, position = site.position, baselinePosition = site.position, role = site.role,
                radius = .012f + (float)random.NextDouble() * .0014f,
                bias = ((float)random.NextDouble() - .5f) * .05f,
                sensoryChannel = id % 13 == 0 ? id / 13 % 8 : -1,
                motorChannel = (site.position.x < 0f ? 0 : 1) + (site.position.z < 0f ? 2 : 0) };
            body.cells.Add(cell); sites.Add(site.site, cell); degrees.Add(id, 0);
            foreach (Vector3Int direction in Directions) if (sites.TryGetValue(site.site + direction, out DreamCell neighbor) && degrees[neighbor.id] < 6 && degrees[id] < 6) {
                body.links.Add(new DreamCellLink { from = neighbor.id, to = id, weight = .25f + (float)random.NextDouble() * .45f });
                degrees[neighbor.id]++; degrees[id]++;
            }
        }
    }

    internal static void AssignLegacyAnatomy(DreamCellBodyGenome body)
    {
        Template template = GetTemplate(body.seed, body.anatomy);
        if (template.ordered.Count < body.cells.Count) throw new InvalidOperationException("Anatomy has insufficient bounded sites for this learned organism.");
        // Reuse every old neural identity/port. Existing axons stretch with the
        // new anatomical organization; local connections of new cells remain local.
        for (int i = 0; i < body.cells.Count; i++) {
            DreamCell cell = body.cells[i]; Site site = template.ordered[i];
            cell.site = site.site; cell.position = site.position; cell.role = site.role;
            cell.radius = .012f + (cell.id % 11) * .00012f;
        }
        var ids = new Dictionary<int, DreamCell>();
        foreach (DreamCell cell in body.cells) ids.Add(cell.id, cell);
        foreach (DreamCellLink edge in body.links) edge.inheritedAxon =
            (ids[edge.from].position - ids[edge.to].position).sqrMagnitude > DreamCellBodyEvolution.MaximumLinkDistance * DreamCellBodyEvolution.MaximumLinkDistance;
    }

    private static Template GetTemplate(int seed, DreamCreatureBodyKind kind)
    {
        long key = ((long)seed << 32) | (uint)(int)kind;
        if (Templates.TryGetValue(key, out Template existing)) return existing;
        Template created = BuildTemplate(seed, kind);
        // Templates are immutable and bounded. A long session cannot accumulate
        // one anatomical volume for every seed it has ever encountered.
        if (Templates.Count >= 32) Templates.Clear();
        Templates.Add(key, created); return created;
    }

    private static Template BuildTemplate(int seed, DreamCreatureBodyKind kind)
    {
        List<Field> fields = BuildFields(kind);
        Vector3 proportions = Proportions(seed);
        // At least1536 possible sites are kept even for slim individuals, so a
        // mature v1 saved organism can migrate without dropping learned cells.
        float spacing = GridSpacing;
        for (int resolution = 0; resolution < 4; resolution++, spacing *= .91f) {
            var sites = new List<Site>(); var indices = new Dictionary<Vector3Int, int>();
            int side = Mathf.CeilToInt(.23f / spacing), height = Mathf.CeilToInt(.94f / spacing);
            for (int y = 2; y <= height; y++) for (int x = -side; x <= side; x++) for (int z = -side; z <= side; z++) {
                Vector3 p = new Vector3(x * spacing, y * spacing, z * spacing);
                if (!DreamCellBodyEvolution.Contains(p, .014f)) continue;
                Vector3 q = new Vector3(p.x / proportions.x, p.y / proportions.y, p.z / proportions.z);
                float score = float.PositiveInfinity; DreamCellRole role = DreamCellRole.Torso;
                foreach (Field field in fields) {
                    float current = field.Score(q);
                    if (current < score) { score = current; role = field.role; }
                }
                if (score > 1f) continue;
                role = FacialRole(kind, role, q);
                float featurePriority = role == DreamCellRole.LeftEye || role == DreamCellRole.RightEye || role == DreamCellRole.Muzzle ? -.7f : 0f;
                var site = new Vector3Int(x, y, z);
                indices.Add(site, sites.Count);
                sites.Add(new Site { site = site, position = p, role = role,
                    priority = score + featurePriority + ((x * 17 + y * 29 + z * 13 + seed) & 63) * .0005f });
            }
            Template template = OrderConnectedSites(sites, indices, kind);
            if (template.ordered.Count >= DreamCellBodyEvolution.MaximumCells) return template;
        }
        throw new InvalidOperationException("Anatomical field did not provide a connected complete cellular body.");
    }

    private static Template OrderConnectedSites(List<Site> sites, Dictionary<Vector3Int, int> indices, DreamCreatureBodyKind kind)
    {
        var template = new Template(); if (sites.Count == 0) return template;
        int root = 0; float nearest = float.MaxValue;
        Vector3 center = kind == DreamCreatureBodyKind.Human ? new Vector3(0f, .51f, 0f) : new Vector3(0f, .39f, 0f);
        for (int i = 0; i < sites.Count; i++) { float distance = (sites[i].position - center).sqrMagnitude; if (distance < nearest) { nearest = distance; root = i; } }
        var parents = new int[sites.Count]; for (int i = 0; i < parents.Length; i++) parents[i] = -2;
        var queue = new List<int> { root }; parents[root] = -1;
        for (int cursor = 0; cursor < queue.Count; cursor++) foreach (Vector3Int direction in Directions)
            if (indices.TryGetValue(sites[queue[cursor]].site + direction, out int neighbor) && parents[neighbor] == -2) {
                parents[neighbor] = queue[cursor]; queue.Add(neighbor);
            }
        var scaffold = new HashSet<int> { root };
        // Connect every distinct body region first, before filling any one region.
        // Each path is inside the anatomical material, preserving open limb gaps.
        for (int role = 0; role <= (int)DreamCellRole.Muzzle; role++) {
            int best = -1; float score = float.MaxValue;
            for (int i = 0; i < sites.Count; i++) if (parents[i] != -2 && (int)sites[i].role == role) {
                float candidate = sites[i].priority;
                if (candidate < score) { score = candidate; best = i; }
            }
            while (best >= 0 && scaffold.Add(best)) best = parents[best];
        }
        var used = new bool[sites.Count]; var enqueued = new bool[sites.Count];
        foreach (int index in queue) if (scaffold.Contains(index)) { used[index] = true; template.ordered.Add(sites[index]); }
        var frontier = new List<int>();
        foreach (int index in queue) if (used[index]) AddFrontier(index, sites, indices, used, enqueued, frontier);
        while (frontier.Count > 0) {
            int bestSlot = 0;
            for (int i = 1; i < frontier.Count; i++) if (sites[frontier[i]].priority < sites[frontier[bestSlot]].priority) bestSlot = i;
            int best = frontier[bestSlot]; frontier[bestSlot] = frontier[frontier.Count - 1]; frontier.RemoveAt(frontier.Count - 1);
            if (used[best]) continue;
            used[best] = true; template.ordered.Add(sites[best]);
            AddFrontier(best, sites, indices, used, enqueued, frontier);
        }
        return template;
    }

    private static void AddFrontier(int index, List<Site> sites, Dictionary<Vector3Int, int> indices, bool[] used, bool[] enqueued, List<int> frontier)
    {
        foreach (Vector3Int direction in Directions) if (indices.TryGetValue(sites[index].site + direction, out int neighbor) && !used[neighbor] && !enqueued[neighbor]) {
            enqueued[neighbor] = true; frontier.Add(neighbor);
        }
    }

    private static DreamCellRole FacialRole(DreamCreatureBodyKind kind, DreamCellRole role, Vector3 point)
    {
        if (role != DreamCellRole.Head) return role;
        if (kind == DreamCreatureBodyKind.Human) {
            if (point.z > .034f && point.y > .795f && point.y < .833f && Mathf.Abs(point.x) > .018f && Mathf.Abs(point.x) < .045f)
                return point.x < 0f ? DreamCellRole.LeftEye : DreamCellRole.RightEye;
            if (point.z > .040f && point.y > .758f && point.y < .782f && Mathf.Abs(point.x) < .024f) return DreamCellRole.Muzzle;
        } else if (kind == DreamCreatureBodyKind.Quadruped) {
            if (Mathf.Abs(point.x) > .027f && point.y > .49f && point.y < .527f && point.z > .135f)
                return point.x < 0f ? DreamCellRole.LeftEye : DreamCellRole.RightEye;
        } else if (Mathf.Abs(point.x) > .024f && point.y > .684f && point.y < .722f && point.z > .049f)
            return point.x < 0f ? DreamCellRole.LeftEye : DreamCellRole.RightEye;
        return role;
    }

    private static List<Field> BuildFields(DreamCreatureBodyKind kind)
    {
        var f = new List<Field>();
        if (kind == DreamCreatureBodyKind.Human) {
            Ellipsoid(f, DreamCellRole.Torso, new Vector3(0,.535f,0), new Vector3(.077f,.145f,.049f));
            Ellipsoid(f, DreamCellRole.Torso, new Vector3(0,.389f,0), new Vector3(.082f,.070f,.053f));
            Segment(f, DreamCellRole.Neck, new Vector3(0,.654f,0), new Vector3(0,.758f,0), .029f);
            Ellipsoid(f, DreamCellRole.Head, new Vector3(0,.801f,.003f), new Vector3(.061f,.079f,.057f));
            for (int side = -1; side <= 1; side += 2) {
                DreamCellRole arm = side < 0 ? DreamCellRole.LeftArm : DreamCellRole.RightArm;
                DreamCellRole leg = side < 0 ? DreamCellRole.LeftLeg : DreamCellRole.RightLeg;
                Segment(f, arm, new Vector3(side*.060f,.642f,0), new Vector3(side*.117f,.629f,0), .024f);
                Segment(f, arm, new Vector3(side*.117f,.629f,0), new Vector3(side*.151f,.513f,.003f), .022f);
                Segment(f, arm, new Vector3(side*.151f,.513f,.003f), new Vector3(side*.142f,.402f,.008f), .019f);
                Ellipsoid(f, side < 0 ? DreamCellRole.LeftHand : DreamCellRole.RightHand, new Vector3(side*.141f,.388f,.009f), new Vector3(.024f,.033f,.021f));
                Segment(f, leg, new Vector3(side*.052f,.378f,0), new Vector3(side*.064f,.228f,.005f), .028f);
                Segment(f, leg, new Vector3(side*.064f,.228f,.005f), new Vector3(side*.064f,.091f,.009f), .023f);
                Ellipsoid(f, side < 0 ? DreamCellRole.LeftFoot : DreamCellRole.RightFoot, new Vector3(side*.064f,.078f,.027f), new Vector3(.029f,.019f,.043f));
                Ellipsoid(f, side < 0 ? DreamCellRole.LeftEar : DreamCellRole.RightEar, new Vector3(side*.062f,.806f,0), new Vector3(.012f,.025f,.019f));
            }
        } else if (kind == DreamCreatureBodyKind.Quadruped) {
            Ellipsoid(f, DreamCellRole.Torso, new Vector3(0,.389f,-.006f), new Vector3(.077f,.080f,.138f));
            Segment(f, DreamCellRole.Neck, new Vector3(0,.410f,.091f), new Vector3(0,.478f,.139f), .042f);
            Ellipsoid(f, DreamCellRole.Head, new Vector3(0,.493f,.147f), new Vector3(.055f,.064f,.052f));
            Ellipsoid(f, DreamCellRole.Muzzle, new Vector3(0,.475f,.190f), new Vector3(.034f,.030f,.027f));
            Segment(f, DreamCellRole.Tail, new Vector3(0,.410f,-.117f), new Vector3(0,.465f,-.198f), .016f);
            for (int side = -1; side <= 1; side += 2) {
                Ellipsoid(f, side < 0 ? DreamCellRole.LeftEar : DreamCellRole.RightEar, new Vector3(side*.034f,.556f,.143f), new Vector3(.017f,.039f,.020f));
                for (int end = -1; end <= 1; end += 2) {
                    DreamCellRole leg = end > 0 ? (side < 0 ? DreamCellRole.FrontLeftLeg : DreamCellRole.FrontRightLeg) :
                        (side < 0 ? DreamCellRole.RearLeftLeg : DreamCellRole.RearRightLeg);
                    DreamCellRole foot = end > 0 ? (side < 0 ? DreamCellRole.FrontLeftFoot : DreamCellRole.FrontRightFoot) :
                        (side < 0 ? DreamCellRole.RearLeftFoot : DreamCellRole.RearRightFoot);
                    Segment(f, leg, new Vector3(side*.055f,.370f,end*.090f), new Vector3(side*.061f,.231f,end*.092f), .024f);
                    Segment(f, leg, new Vector3(side*.061f,.231f,end*.092f), new Vector3(side*.061f,.094f,end*.094f), .020f);
                    Ellipsoid(f, foot, new Vector3(side*.061f,.083f,end*.094f+.009f), new Vector3(.025f,.019f,.026f));
                }
            }
        } else {
            Ellipsoid(f, DreamCellRole.Torso, new Vector3(0,.465f,0), new Vector3(.075f,.142f,.065f));
            Segment(f, DreamCellRole.Neck, new Vector3(0,.557f,.018f), new Vector3(0,.654f,.038f), .031f);
            Ellipsoid(f, DreamCellRole.Head, new Vector3(0,.695f,.043f), new Vector3(.056f,.071f,.057f));
            Ellipsoid(f, DreamCellRole.Muzzle, new Vector3(0,.683f,.105f), new Vector3(.027f,.021f,.040f));
            Segment(f, DreamCellRole.Tail, new Vector3(0,.390f,-.044f), new Vector3(0,.328f,-.146f), .025f);
            for (int side = -1; side <= 1; side += 2) {
                DreamCellRole leg = side < 0 ? DreamCellRole.LeftLeg : DreamCellRole.RightLeg;
                Segment(f, leg, new Vector3(side*.047f,.349f,0), new Vector3(side*.054f,.094f,.014f), .023f);
                Ellipsoid(f, side < 0 ? DreamCellRole.LeftFoot : DreamCellRole.RightFoot, new Vector3(side*.054f,.082f,.035f), new Vector3(.027f,.018f,.042f));
                Segment(f, side < 0 ? DreamCellRole.LeftWing : DreamCellRole.RightWing,
                    new Vector3(side*.058f,.520f,0), new Vector3(side*.168f,.395f,-.027f), .027f);
            }
        }
        return f;
    }

    private static void Ellipsoid(List<Field> fields, DreamCellRole role, Vector3 center, Vector3 axes)
        => fields.Add(new Field { a = center, axes = axes, role = role });
    private static void Segment(List<Field> fields, DreamCellRole role, Vector3 a, Vector3 b, float radius)
        => fields.Add(new Field { a = a, b = b, radius = radius, role = role, segment = true });
}
