using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// The whole visible organism is one mesh of tiny spheres. There are no per-cell
// GameObjects, colliders, Animator bones, or hidden legacy body renderers.
public sealed class DreamCellBodyRenderer : MonoBehaviour
{
    public const int VerticesPerCell = 12;
    public const int TrianglesPerCell = 20;
    public const float RefreshInterval = .05f;
    private const float MorphSeconds = 1.1f;
    private static readonly Vector3[] UnitVertices = MakeSphereVertices();
    private static readonly int[] UnitTriangles = {
        0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11,
        1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
        3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9,
        4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
    };
    private DreamCellNetwork network;
    private Mesh mesh;
    private Material material;
    private MeshRenderer meshRenderer;
    private Vector3[] vertices, normals, displayedPositions, startingPositions;
    private float[] displayedRadii, startingRadii;
    private Vector2[] uv;
    private Color32[] colors;
    private int[] indices, cellIds;
    private Color bodyColor, accentColor;
    private float refreshTime, morphTime;
    public Mesh Mesh => mesh;
    public Material Material => material;
    public float MorphProgress => Mathf.Clamp01(morphTime / MorphSeconds);
    public int CellCount => network?.CellCount ?? 0;
    public int MeshUpdateCount { get; private set; }

    public void Initialize(DreamCellNetwork initial, Color body, Color accent)
    {
        bodyColor = body; accentColor = accent;
        var surface = new GameObject("Generated cellular organism");
        surface.layer = 2; surface.transform.SetParent(transform, false);
        mesh = new Mesh { name = "Combined small sphere organism", indexFormat = IndexFormat.UInt16 };
        mesh.MarkDynamic();
        material = new Material(WorldAssets.GetCellTemplate()) { name = "Dream cellular body / neural activity" };
        material.SetFloat("_GlowStrength", .65f);
        surface.AddComponent<MeshFilter>().sharedMesh = mesh;
        meshRenderer = surface.AddComponent<MeshRenderer>();
        meshRenderer.sharedMaterial = material;
        meshRenderer.shadowCastingMode = ShadowCastingMode.On;
        meshRenderer.receiveShadows = true;
        SetNetwork(initial, true);
    }

    public void SetPalette(Color body, Color accent) { bodyColor = body; accentColor = accent; }

    public void SetNetwork(DreamCellNetwork replacement, bool immediate = false)
    {
        if (replacement == null || ReferenceEquals(network, replacement)) return;
        if (network != null && DreamCellBodyEvolution.Signature(network.Genome) == DreamCellBodyEvolution.Signature(replacement.Genome)) {
            // Control trials and accepted-state bookkeeping do not restart a visual
            // growth transition or recreate the combined mesh buffers.
            network = replacement; RefreshMesh(0f); return;
        }
        var old = new Dictionary<int, int>();
        if (cellIds != null) for (int i = 0; i < cellIds.Length; i++) old[cellIds[i]] = i;
        Vector3[] priorPositions = displayedPositions;
        float[] priorRadii = displayedRadii;
        network = replacement;
        int count = network.CellCount;
        cellIds = new int[count]; displayedPositions = new Vector3[count]; startingPositions = new Vector3[count];
        displayedRadii = new float[count]; startingRadii = new float[count];
        for (int i = 0; i < count; i++) {
            DreamCell cell = network.Genome.cells[i]; cellIds[i] = cell.id;
            if (!immediate && old.TryGetValue(cell.id, out int prior)) {
                startingPositions[i] = priorPositions[prior]; startingRadii[i] = priorRadii[prior];
            } else {
                // New cells bud from their nearest existing sphere, then grow into place.
                int nearest = -1; float distance = float.MaxValue;
                if (!immediate && priorPositions != null) for (int p = 0; p < priorPositions.Length; p++) {
                    float square = (priorPositions[p] - network.Positions[i]).sqrMagnitude;
                    if (square < distance) { distance = square; nearest = p; }
                }
                startingPositions[i] = nearest < 0 ? network.Positions[i] : priorPositions[nearest];
                startingRadii[i] = immediate ? cell.radius : .001f;
            }
        }
        int vertexCount = count * VerticesPerCell;
        if (vertices == null || vertices.Length != vertexCount) {
            vertices = new Vector3[vertexCount]; normals = new Vector3[vertexCount]; uv = new Vector2[vertexCount];
            colors = new Color32[vertexCount]; indices = new int[count * UnitTriangles.Length];
            for (int i = 0; i < count; i++) {
                int start = i * VerticesPerCell;
                for (int v = 0; v < VerticesPerCell; v++) normals[start + v] = UnitVertices[v];
                for (int t = 0; t < UnitTriangles.Length; t++) indices[i * UnitTriangles.Length + t] = start + UnitTriangles[t];
            }
            mesh.Clear(); mesh.vertices = vertices; mesh.normals = normals; mesh.triangles = indices;
        }
        morphTime = immediate ? MorphSeconds : 0f; refreshTime = 0f;
        RefreshMesh(0f);
    }

    public void Tick(float dt, float evolutionPulse)
    {
        if (network == null || mesh == null) return;
        morphTime = Mathf.Min(MorphSeconds, morphTime + dt);
        refreshTime -= dt;
        if (refreshTime > 0f) return;
        refreshTime += RefreshInterval;
        RefreshMesh(evolutionPulse);
    }

    private void RefreshMesh(float pulse)
    {
        float t = MorphProgress; t = t * t * (3f - 2f * t);
        for (int i = 0; i < network.CellCount; i++) {
            DreamCell cell = network.Genome.cells[i];
            float radius = Mathf.Lerp(startingRadii[i], cell.radius, t);
            Vector3 position = Vector3.Lerp(startingPositions[i], network.Positions[i], t);
            // Every intermediate mesh keeps the same conservative collision envelope.
            position.y = Mathf.Clamp(position.y, radius, .98f - radius);
            Vector2 plane = Vector2.ClampMagnitude(new Vector2(position.x, position.z), .242f - radius);
            position.x = plane.x; position.z = plane.y;
            displayedPositions[i] = position; displayedRadii[i] = radius;
            float variation = Mathf.Repeat(cell.id * .6180339f, 1f);
            bool eye = cell.role == DreamCellRole.LeftEye || cell.role == DreamCellRole.RightEye;
            float region = cell.role == DreamCellRole.Head || cell.role == DreamCellRole.Muzzle ? .32f :
                DreamCellAnatomy.IsFoot(cell.role) || cell.role == DreamCellRole.LeftHand || cell.role == DreamCellRole.RightHand ? .12f : .20f;
            if (cell.appendageId > 0) region = .48f;
            Color tint = Color.Lerp(bodyColor, accentColor, region + variation * .10f);
            float brightest = Mathf.Max(tint.r, Mathf.Max(tint.g, tint.b));
            if (brightest > .001f && brightest < .45f) tint *= .45f / brightest;
            if (eye) tint = new Color(.022f, .03f, .038f);
            // Signal is a restrained highlight. Shape, limb gaps and the face remain
            // readable instead of every cell becoming a bright luminous dot.
            tint.a = eye ? 0f : Mathf.Clamp01(Mathf.Abs(network.Activity[i]) * .10f + pulse * .06f);
            Color32 color = tint;
            int start = i * VerticesPerCell;
            Vector2 sample = new Vector2(Mathf.Repeat(cell.position.x * 3f + variation, 1f), Mathf.Repeat(cell.position.y, 1f));
            for (int v = 0; v < VerticesPerCell; v++) {
                vertices[start + v] = position + UnitVertices[v] * radius;
                colors[start + v] = color; uv[start + v] = sample;
            }
        }
        mesh.vertices = vertices; mesh.colors32 = colors; mesh.uv = uv;
        mesh.bounds = new Bounds(new Vector3(0f, .49f, 0f), new Vector3(.49f, .98f, .49f));
        MeshUpdateCount++;
    }

    private static Vector3[] MakeSphereVertices()
    {
        float p = (1f + Mathf.Sqrt(5f)) * .5f;
        var points = new[] { new Vector3(-1,p,0), new Vector3(1,p,0), new Vector3(-1,-p,0), new Vector3(1,-p,0),
            new Vector3(0,-1,p), new Vector3(0,1,p), new Vector3(0,-1,-p), new Vector3(0,1,-p),
            new Vector3(p,0,-1), new Vector3(p,0,1), new Vector3(-p,0,-1), new Vector3(-p,0,1) };
        for (int i = 0; i < points.Length; i++) points[i].Normalize();
        return points;
    }

    private void OnDestroy()
    {
        if (Application.isPlaying) { Destroy(mesh); Destroy(material); }
        else { DestroyImmediate(mesh); DestroyImmediate(material); }
    }
}
