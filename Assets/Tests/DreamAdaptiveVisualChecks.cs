#if UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

// Renders the outcome of the real controller/cast experiment. The captions keep
// failed/inconclusive trials visible; neither this gallery nor the test forces a
// structure to Retained or supplies a synthetic reward to its physical trial.
public static class DreamAdaptiveVisualChecks
{
    private const int Layer = 30;
    public static void CaptureGallery(string directory)
    {
        DreamAppendageRuntimeChecks.Evidence evidence = DreamAppendageRuntimeChecks.LastEvidence ?? DreamAppendageRuntimeChecks.RunPhysicalTrial();
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "appendage-learning-evidence.json"), JsonUtility.ToJson(evidence, true));
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null) { Debug.Log("DREAM_ADAPTIVE_VISUAL_SKIP: null graphics device; physics evidence saved."); return; }
        if (!WorldAssets.IsReady || WorldAssets.GetCellTemplate() == null) throw new InvalidOperationException("Adaptive gallery requires cell Addressables.");
        using (var studio = new Studio(2600, 1550, 1.49f, .43f)) {
            Draw(studio.Root, evidence.before, new Vector3(-1.60f, .5f, 0f), null);
            Draw(studio.Root, evidence.proposed, new Vector3(0f, .5f, 0f), null);
            Draw(studio.Root, evidence.after, new Vector3(1.60f, .5f, 0f), evidence.afterPositions);
            studio.Caption(new Vector3(0f, 1.78f, -.5f), "REAL CONTACT + MOVEMENT / SAME SEED " + evidence.seed, 4.8f, .11f, 40);
            studio.Caption(new Vector3(-1.60f, 1.61f, -.5f), "MATURE / BEFORE", 1.45f, .09f, 32);
            studio.Caption(new Vector3(0f, 1.61f, -.5f), "NEW SUPPORT ORGAN / TRIAL", 1.55f, .09f, 29);
            studio.Caption(new Vector3(1.60f, 1.61f, -.5f), "AFTER / " + evidence.status.ToUpperInvariant(), 1.45f, .09f, 32);
            Describe(studio, evidence.before, -1.60f); Describe(studio, evidence.proposed, 0f); Describe(studio, evidence.after, 1.60f);
            studio.Caption(new Vector3(0f, .12f, -.5f), "ACTUAL CONTROLLER MOTION / LEARNING PAUSED FOR CAPTURE", 4.8f, .09f, 32);
            for (int panel = 0; panel < 4; panel++) {
                int frame = panel * 3; float x = (panel - 1.5f) * 1.18f;
                Draw(studio.Root, evidence.motion[frame], new Vector3(x, -.94f, 0f), evidence.motionPositions[frame]);
                studio.Caption(new Vector3(x, -1.04f, -.5f), (frame * .10f).ToString("0.0") + " SEC", 1.0f, .08f, 28);
            }
            studio.Save(Path.Combine(directory, "cell-open-ended-evolution.png"));
        }
        using (var studio = new Studio(1200, 1000, .68f, .47f)) {
            for (int frame = 0; frame < evidence.motion.Count; frame++) {
                GameObject actor = Draw(studio.Root, evidence.motion[frame], Vector3.zero, evidence.motionPositions[frame]);
                studio.Save(Path.Combine(directory, "cell-appendage-motion-" + frame.ToString("D3") + ".png"));
                UnityEngine.Object.DestroyImmediate(actor);
            }
        }
        Debug.Log("DREAM_ADAPTIVE_VISUAL_PASS: real experiment status=" + evidence.status + " paired comparisons=" + evidence.controlTrials +
            " accepted=" + evidence.accepted + " actualUses=" + evidence.actualUses + " probes=" + evidence.probes + " directory=" + directory);
    }
    private static void Describe(Studio studio, DreamCellBodyGenome body, float x)
    {
        int learned = 0; foreach (DreamCellAppendage limb in body.adaptation.appendages) if (limb.state == DreamAppendageState.Retained) learned++;
        studio.Caption(new Vector3(x, .39f, -.5f), "GEN " + body.generation + " / STRUCTURAL TRIALS " + body.adaptation.structuralTrials +
            "\nEXTRA ORGANS " + body.adaptation.appendages.Count + " / LEARNED " + learned, 1.50f, .14f, 25);
    }
    private static GameObject Draw(Transform parent, DreamCellBodyGenome body, Vector3 location, Vector3[] actualPositions)
    {
        var go = new GameObject("Sphere organism / " + body.generation); go.transform.SetParent(parent, false);
        go.transform.localPosition = location; go.transform.localRotation = Quaternion.Euler(0f, 150f, 0f);
        var network = new DreamCellNetwork(body);
        if (actualPositions != null && actualPositions.Length == network.CellCount) Array.Copy(actualPositions, network.Positions, network.CellCount);
        var renderer = go.AddComponent<DreamCellBodyRenderer>();
        renderer.Initialize(network, new Color(.27f, .60f, .66f), new Color(1f, .71f, .29f)); renderer.Tick(.05f, 0f);
        foreach (Transform child in go.GetComponentsInChildren<Transform>()) child.gameObject.layer = Layer;
        return go;
    }
    private sealed class Studio : IDisposable
    {
        private readonly GameObject root;
        private readonly Camera camera;
        private readonly RenderTexture destination;
        private readonly Texture2D pixels;
        private readonly int width, height;
        public Transform Root => root.transform;
        public Studio(int width, int height, float size, float y)
        {
            this.width = width; this.height = height;
            root = new GameObject("Isolated adaptive body evidence gallery") { hideFlags = HideFlags.HideAndDontSave };
            root.transform.position = new Vector3(450f, 30f, -450f);
            var eye = new GameObject("Evidence camera"); eye.transform.SetParent(root.transform, false);
            camera = eye.AddComponent<Camera>(); camera.enabled = false; camera.orthographic = true;
            camera.orthographicSize = size; camera.aspect = (float)width / height;
            camera.nearClipPlane = .05f; camera.farClipPlane = 12f; camera.cullingMask = 1 << Layer;
            camera.clearFlags = CameraClearFlags.SolidColor; camera.backgroundColor = new Color(.024f, .035f, .052f);
            camera.transform.localPosition = new Vector3(0f, y, -3f);
            var data = camera.GetUniversalAdditionalCameraData(); data.renderPostProcessing = false; data.renderShadows = false; data.volumeLayerMask = 0;
            var lamp = new GameObject("Evidence key light"); lamp.transform.SetParent(root.transform, false);
            lamp.transform.localRotation = Quaternion.Euler(28f, -32f, 0f);
            Light light = lamp.AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.4f;
            light.cullingMask = 1 << Layer; light.shadows = LightShadows.None;
            destination = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32); destination.Create();
            pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
        }
        public void Caption(Vector3 location, string text, float width, float height, int size)
        {
            var go = new GameObject("Evidence caption", typeof(RectTransform), typeof(Canvas));
            go.layer = Layer; go.transform.SetParent(root.transform, false); go.transform.localPosition = location;
            Canvas canvas = go.GetComponent<Canvas>(); canvas.renderMode = RenderMode.WorldSpace; canvas.worldCamera = camera;
            var rect = (RectTransform)go.transform; rect.sizeDelta = new Vector2(width * 1000f, height * 1000f); rect.localScale = Vector3.one * .001f;
            var label = new GameObject("Text", typeof(RectTransform), typeof(CanvasRenderer), typeof(Text));
            label.layer = Layer; label.transform.SetParent(go.transform, false);
            var box = (RectTransform)label.transform; box.anchorMin = Vector2.zero; box.anchorMax = Vector2.one; box.offsetMin = box.offsetMax = Vector2.zero;
            Text value = label.GetComponent<Text>(); value.text = text; value.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            value.fontSize = size; value.alignment = TextAnchor.MiddleCenter; value.color = new Color(.82f, .88f, .94f); value.raycastTarget = false;
        }
        public void Save(string path)
        {
            RenderTexture previous = RenderTexture.active;
            try {
                Canvas.ForceUpdateCanvases(); RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = destination });
                RenderTexture.active = destination; pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0); pixels.Apply();
                File.WriteAllBytes(path, pixels.EncodeToPNG());
            } finally { RenderTexture.active = previous; }
        }
        public void Dispose()
        {
            root.SetActive(false); destination.Release(); UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(destination); UnityEngine.Object.DestroyImmediate(pixels);
        }
    }
}
#endif
