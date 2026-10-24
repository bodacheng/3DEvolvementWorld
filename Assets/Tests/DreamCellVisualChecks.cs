#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Every panel is rendered from the production sphere mesh and developmental
// genome. Fixed seeds, camera scale and lighting make growth comparable.
public static class DreamCellVisualChecks
{
    private const int Layer = 30;
    public static DreamCellBodyGenome AtGeneration(DreamCreatureBodyKind kind, int seed, int generation)
    {
        DreamCellBodyGenome body = DreamCellBodyEvolution.Create(seed, null, kind);
        for (int attempt = 0; body.generation < generation && attempt < 240; attempt++)
            DreamCellBodyEvolution.TryEvolve(body, unchecked(seed * 31 + attempt * 7919));
        if (body.generation != generation || !DreamCellBodyEvolution.IsValid(body))
            throw new InvalidOperationException("Anatomy fixture did not reach generation " + generation + " for " + kind);
        return body;
    }

    public static void CaptureGallery(string directory)
    {
        if (!CanRender()) return;
        using (var studio = new Studio("Cell anatomy development", 2700, 1680, 1.65f, .74f)) {
            int[] generations = { 0, 3, 6 };
            string[] stages = { "JUVENILE", "DEVELOPING", "MATURE" };
            for (int row = 0; row < 2; row++) {
                DreamCreatureBodyKind kind = row == 0 ? DreamCreatureBodyKind.Human : DreamCreatureBodyKind.Quadruped;
                int seed = row == 0 ? 137 : 8713;
                float y = row == 0 ? .98f : -.52f;
                for (int column = 0; column < 3; column++) {
                    DreamCellBodyGenome body = AtGeneration(kind, seed, generations[column]);
                    float x = (column - 1) * 1.65f;
                    AddOrganism(studio.Root, body, new Vector3(x - .34f, y, 0f), 180f, row);
                    AddOrganism(studio.Root, body, new Vector3(x + .34f, y, 0f), 140f, row);
                    studio.Caption(new Vector3(x, y + 1.10f, -.4f),
                        kind.ToString().ToUpperInvariant() + " / " + stages[column], 1.5f, .10f, 35);
                    studio.Caption(new Vector3(x - .34f, y - .075f, -.4f), "FRONT", .58f, .07f, 25);
                    studio.Caption(new Vector3(x + .34f, y - .075f, -.4f), "3/4 VIEW", .58f, .07f, 25);
                    studio.Caption(new Vector3(x, y - .17f, -.4f),
                        "GEN " + body.generation + "  /  " + body.cells.Count + " CELLS  /  SEED " + seed, 1.5f, .09f, 27);
                }
            }
            studio.Caption(new Vector3(0f, 2.27f, -.4f), "ONE CELL LINEAGE  /  THREE DEVELOPMENTAL STAGES", 4.9f, .12f, 44);
            studio.Save(Path.Combine(directory, "cell-evolution.png"));
        }
        using (var studio = new Studio("Mature anatomy closeups", 2200, 1200, .71f, .49f)) {
            for (int row = 0; row < 2; row++) {
                DreamCreatureBodyKind kind = row == 0 ? DreamCreatureBodyKind.Human : DreamCreatureBodyKind.Quadruped;
                DreamCellBodyGenome body = AtGeneration(kind, row == 0 ? 137 : 8713, 6);
                float x = row == 0 ? -.65f : .65f;
                AddOrganism(studio.Root, body, new Vector3(x - .30f, 0f, 0f), 180f, row);
                AddOrganism(studio.Root, body, new Vector3(x + .30f, 0f, 0f), 140f, row);
                studio.Caption(new Vector3(x, 1.08f, -.4f), kind.ToString().ToUpperInvariant() + " / GENERATION 6", 1.15f, .08f, 30);
                studio.Caption(new Vector3(x, -.105f, -.4f), "FRONT                          3/4 VIEW", 1.15f, .08f, 27);
            }
            studio.Save(Path.Combine(directory, "cell-mature-anatomy.png"));
        }
        Debug.Log("DREAM_CELL_VISUAL_PASS: same-seed Human/Quadruped, generations 0/3/6, front and three-quarter sphere-only views: " + directory);
    }

    // A frame sequence from real controller displacement, not an animation-only
    // pose loop. The same fixture checks collision, planted feet and stopped gait.
    public static void CaptureLocomotion(string directory)
    {
        if (!CanRender()) return;
        using (var studio = new Studio("Controller driven cell walking", 1500, 960, .73f, .48f)) {
            var floor = new GameObject("Invisible real locomotion floor");
            floor.transform.SetParent(studio.Root, false);
            floor.transform.localPosition = new Vector3(0f, -.05f, 0f);
            BoxCollider collider = floor.AddComponent<BoxCollider>(); collider.size = new Vector3(24f, .1f, 24f);
            var actors = new DreamMonsterAgent[2];
            var starts = new Vector3[2];
            for (int index = 0; index < actors.Length; index++) {
                DreamCreatureBodyKind kind = index == 0 ? DreamCreatureBodyKind.Human : DreamCreatureBodyKind.Quadruped;
                var go = new GameObject(kind + " actual controller walking");
                go.transform.SetParent(studio.Root, false);
                starts[index] = studio.Root.position + new Vector3(index == 0 ? -.52f : .52f, .025f, 0f);
                actors[index] = go.AddComponent<DreamMonsterAgent>();
                actors[index].Initialize(new DreamCreatureMorphology { kind = kind,
                    cellBody = AtGeneration(kind, index == 0 ? 137 : 8713, 6),
                    bodyColor = BodyColor(index), accentColor = AccentColor(index) },
                    DreamMotionEvolution.CreateDefault(28), starts[index], 31);
                actors[index].enabled = false;
                go.transform.rotation = Quaternion.LookRotation(new Vector3(.9f, 0f, -6f));
                // Preserve the production controller's Ignore Raycast layer. Only
                // mesh children enter the isolated camera's visible layer.
                foreach (Renderer visible in go.GetComponentsInChildren<Renderer>()) visible.gameObject.layer = Layer;
            }
            Physics.SyncTransforms();
            // Listen/observe are legitimate initial behaviors. Begin the film only
            // once the real agents have chosen a locomotor behavior and moved.
            bool ready = false;
            for (int warmup = 0; warmup < 900 && !ready; warmup++) {
                ready = true;
                for (int index = 0; index < actors.Length; index++) {
                    actors[index].Tick(1f / 60f, starts[index] + new Vector3(.9f, 0f, -6f), true,
                        starts[index] + Vector3.right * 9f, false);
                    ready &= actors[index].Speed > .04f && actors[index].CellWalkingAmount > .3f &&
                        Vector3.ProjectOnPlane(actors[index].Position - starts[index], Vector3.up).magnitude > .025f;
                }
            }
            if (!ready) throw new InvalidOperationException("Real cell agents did not begin walking for the film.");
            var distances = new float[actors.Length];
            var steppingFrames = new int[actors.Length];
            // Continuous 20 Hz footage preserves real pauses and action changes.
            for (int frame = 0; frame < 48; frame++) {
                for (int index = 0; index < actors.Length; index++) {
                    Vector3 before = actors[index].Position; float phase = actors[index].CellGaitPhase;
                    for (int tick = 0; tick < 3; tick++)
                        actors[index].Tick(1f / 60f, starts[index] + new Vector3(.9f, 0f, -6f), true,
                            starts[index] + Vector3.right * 9f, false);
                    float moved = Vector3.ProjectOnPlane(actors[index].Position - before, Vector3.up).magnitude;
                    distances[index] += moved;
                    if (moved > .0001f && phase != actors[index].CellGaitPhase && actors[index].CellWalkingAmount > .2f)
                        steppingFrames[index]++;
                }
                Vector3 center = (actors[0].Position + actors[1].Position) * .5f - studio.Root.position;
                studio.Camera.transform.localPosition = new Vector3(center.x, .48f, center.z - 3f);
                studio.Save(Path.Combine(directory, "cell-walk-" + frame.ToString("D3") + ".png"));
            }
            for (int index = 0; index < actors.Length; index++) {
                if (distances[index] < .04f || steppingFrames[index] < 12)
                    throw new InvalidOperationException("Cell walking film " + index + " displacement=" + distances[index] +
                        " steppingFrames=" + steppingFrames[index] + "; insufficient real locomotion.");
                Debug.Log("CELL_WALK_FILM: actor=" + index + " actualDistance=" + distances[index] + " steppingFrames=" + steppingFrames[index]);
            }
        }
        Debug.Log("DREAM_CELL_WALK_VISUAL_PASS: 48 frames at 20 Hz of real Human/Quadruped controller motion: " + directory);
    }

    private static bool CanRender()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) {
            Debug.Log("DREAM_CELL_VISUAL_SKIP: no graphics device"); return false;
        }
        if (!WorldAssets.IsReady || WorldAssets.GetCellTemplate() == null)
            throw new InvalidOperationException("Cell gallery requires initialized local content.");
        return true;
    }
    private static Color BodyColor(int row) => row == 0 ? new Color(.72f, .42f, .22f) : new Color(.20f, .63f, .55f);
    private static Color AccentColor(int row) => row == 0 ? new Color(1f, .80f, .45f) : new Color(.50f, .93f, .81f);
    private static void AddOrganism(Transform parent, DreamCellBodyGenome body, Vector3 position, float yaw, int row)
    {
        var organism = new GameObject(body.anatomy + " / generation " + body.generation + " / " + yaw);
        organism.transform.SetParent(parent, false); organism.transform.localPosition = position;
        organism.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
        var network = new DreamCellNetwork(body);
        // A standing, unforced bind pose reveals real anatomy. Each mesh contains
        // its entire nervous system's spheres, with no hidden preset body parts.
        var renderer = organism.AddComponent<DreamCellBodyRenderer>();
        renderer.Initialize(network, BodyColor(row), AccentColor(row)); renderer.Tick(.05f, 0f);
        foreach (Transform child in organism.GetComponentsInChildren<Transform>()) child.gameObject.layer = Layer;
        if (organism.GetComponentsInChildren<Collider>().Length != 0 || organism.GetComponentsInChildren<Renderer>().Length != 1)
            throw new InvalidOperationException("Cell gallery contains a collider or a legacy renderer.");
    }

    private sealed class Studio : IDisposable
    {
        private readonly GameObject root;
        private readonly RenderTexture destination;
        private readonly Texture2D pixels;
        private readonly int width, height;
        public Transform Root => root.transform;
        public Camera Camera { get; }
        internal Studio(string title, int width, int height, float size, float y)
        {
            this.width = width; this.height = height;
            root = new GameObject("Temporary isolated " + title) { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(400f, 30f, -400f);
            var cameraObject = new GameObject("Cell gallery camera"); cameraObject.transform.SetParent(root.transform, false);
            Camera = cameraObject.AddComponent<Camera>();
            Camera.enabled = false; Camera.orthographic = true; Camera.orthographicSize = size;
            Camera.aspect = (float)width / height; Camera.nearClipPlane = .05f; Camera.farClipPlane = 16f;
            Camera.cullingMask = 1 << Layer; Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = new Color(.025f, .035f, .055f);
            Camera.transform.localPosition = new Vector3(0f, y, -3f);
            UniversalAdditionalCameraData data = Camera.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = false; data.renderShadows = false; data.volumeLayerMask = 0;
            var lightObject = new GameObject("Cell gallery key light"); lightObject.transform.SetParent(root.transform, false);
            lightObject.transform.localRotation = Quaternion.Euler(30f, -28f, 0f);
            Light light = lightObject.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.4f;
            light.color = new Color(.88f, .94f, 1f); light.cullingMask = 1 << Layer; light.shadows = LightShadows.None;
            destination = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32); destination.Create();
            pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        }
        internal void Save(string path)
        {
            RenderTexture previous = RenderTexture.active;
            try {
                Canvas.ForceUpdateCanvases();
                RenderPipeline.SubmitRenderRequest(Camera, new UniversalRenderPipeline.SingleCameraRequest { destination = destination });
                RenderTexture.active = destination; pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllBytes(path, pixels.EncodeToPNG());
            } finally { RenderTexture.active = previous; }
        }
        internal void Caption(Vector3 position, string value, float width, float height, int fontSize)
        {
            var go = new GameObject("Gallery caption", typeof(RectTransform), typeof(Canvas));
            go.layer = Layer; go.transform.SetParent(root.transform, false); go.transform.localPosition = position;
            Canvas canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = Camera;
            var rect = (RectTransform)go.transform; rect.sizeDelta = new Vector2(width * 1000f, height * 1000f); rect.localScale = Vector3.one * .001f;
            var label = new GameObject("Label", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            label.layer = Layer; label.transform.SetParent(go.transform, false);
            var labelRect = (RectTransform)label.transform; labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            Text text = label.GetComponent<Text>(); text.text = value; text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize; text.alignment = TextAnchor.MiddleCenter; text.color = new Color(.78f, .86f, .94f); text.raycastTarget = false;
        }
        public void Dispose()
        {
            root.SetActive(false); destination.Release();
            UnityEngine.Object.DestroyImmediate(root); UnityEngine.Object.DestroyImmediate(destination); UnityEngine.Object.DestroyImmediate(pixels);
        }
    }
}
#endif
