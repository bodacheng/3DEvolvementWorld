using UnityEngine;
using UnityEngine.Rendering;

// Preserve the winged creatures' existing fire/frost bursts with tiny sphere
// particles, without reintroducing rigid capsule parts or per-particle objects.
public sealed class DreamSphereBreath : MonoBehaviour
{
    private const int ParticleCount = 32, VerticesPerSphere = 12, IndicesPerSphere = 60;
    private Mesh mesh;
    private Material material;
    private Vector3[] unit, vertices, normals;
    private Color32[] colors;
    private bool frost;
    private float phase, refresh;
    public int VisibleSphereCount => gameObject.activeSelf ? ParticleCount : 0;

    public void Initialize(Mesh bodyMesh, bool frozen)
    {
        frost = frozen;
        unit = new Vector3[VerticesPerSphere];
        var bodyNormals = bodyMesh.normals;
        var bodyTriangles = bodyMesh.triangles;
        vertices = new Vector3[ParticleCount * VerticesPerSphere];
        normals = new Vector3[vertices.Length]; colors = new Color32[vertices.Length];
        var triangles = new int[ParticleCount * IndicesPerSphere];
        for (int v = 0; v < unit.Length; v++) unit[v] = bodyNormals[v];
        for (int p = 0; p < ParticleCount; p++) {
            for (int v = 0; v < unit.Length; v++) normals[p * VerticesPerSphere + v] = unit[v];
            for (int t = 0; t < IndicesPerSphere; t++) triangles[p * IndicesPerSphere + t] = p * VerticesPerSphere + bodyTriangles[t];
        }
        mesh = new Mesh { name = frost ? "Frost small-sphere jet" : "Fire small-sphere jet" };
        mesh.MarkDynamic(); mesh.vertices = vertices; mesh.normals = normals; mesh.triangles = triangles;
        material = new Material(WorldAssets.GetCellTemplate()) { name = frost ? "Cellular frost breath" : "Cellular fire breath" };
        gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = gameObject.AddComponent<MeshRenderer>(); renderer.sharedMaterial = material;
        renderer.shadowCastingMode = ShadowCastingMode.Off; renderer.receiveShadows = false;
        gameObject.SetActive(false);
    }

    public void Tick(float dt, bool active)
    {
        if (gameObject.activeSelf != active) gameObject.SetActive(active);
        if (!active) return;
        phase += dt * (frost ? 1.65f : 2.1f);
        refresh -= dt;
        if (refresh > 0f) return;
        refresh = .05f;
        for (int p = 0; p < ParticleCount; p++) {
            float progress = Mathf.Repeat(phase + p / (float)ParticleCount, 1f);
            float angle = p * 2.39996f + phase * 3f;
            float spread = .02f + progress * .12f;
            Vector3 centre = new Vector3(Mathf.Sin(angle) * spread, Mathf.Cos(angle) * spread - progress * .08f, .15f + progress * 1.8f);
            float radius = (.025f + progress * .025f) * Mathf.Sin(Mathf.Clamp01(progress * 8f) * Mathf.PI * .5f);
            Color color = frost ? Color.Lerp(new Color(.25f, .65f, 1f), Color.white, progress) :
                Color.Lerp(new Color(1f, .7f, .08f), new Color(1f, .12f, .015f), progress);
            color.a = .9f;
            for (int v = 0; v < unit.Length; v++) {
                int index = p * VerticesPerSphere + v;
                vertices[index] = centre + unit[v] * radius; colors[index] = color;
            }
        }
        mesh.vertices = vertices; mesh.colors32 = colors;
        mesh.bounds = new Bounds(new Vector3(0, 0, 1f), new Vector3(.6f, .6f, 2.2f));
    }

    private void OnDestroy()
    {
        if (Application.isPlaying) { Destroy(mesh); Destroy(material); }
        else { DestroyImmediate(mesh); DestroyImmediate(material); }
    }
}
