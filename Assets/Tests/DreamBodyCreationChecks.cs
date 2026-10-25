#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class DreamBodyCreationChecks
{
    private static readonly List<UnityEngine.Object> retiredResources = new List<UnityEngine.Object>();

    public static void ValidateAlgorithms()
    {
        var signatures = new HashSet<int>(); var shapes = new HashSet<DreamBodyShape>();
        int accepted = 0, rejected = 0;
        for (int kind = 0; kind < 3; kind++) {
            DreamBodyPlan plan = DreamBodyPlanEvolution.Create((DreamCreatureBodyKind)kind, SyntheticProfile(), 817 + kind);
            Require(DreamBodyPlanEvolution.IsValid(plan), "initial structural recipe escaped its envelope");
            var counts = new HashSet<int>();
            int previousDetails = plan.instructions.Count, previousLevel = plan.detailLevel;
            for (int generation = 0; generation < 300; generation++) {
                DreamBodyPlanEvolution.TryEvolve(plan, 11317 + generation * 23);
                Require(DreamBodyPlanEvolution.IsValid(plan), "unsafe structural mutation accepted");
                Require(plan.instructions.Count <= 24 && plan.recentSignatures.Length <= 24, "structural budget grew without bound");
                Require(plan.instructions.Count >= previousDetails && plan.detailLevel >= previousLevel, "appearance detail regressed during refinement");
                previousDetails = plan.instructions.Count; previousLevel = plan.detailLevel;
                signatures.Add(DreamBodyPlanEvolution.Signature(plan)); counts.Add(plan.instructions.Count);
                foreach (DreamBodyInstruction item in plan.instructions) shapes.Add(item.shape);
                if (plan.generation >= 9) Require(plan.detailLevel == 3, "fine geometry still waits longer than nine accepted generations");
            }
            Require(plan.instructions.Count == DreamBodyPlanEvolution.MaximumDetails && plan.detailLevel == 3, "appearance did not reach its finer bounded mesh tier");
            accepted += plan.accepted; rejected += plan.rejected;
            Require(counts.Count > 3, "structural search only recoloured a fixed number of parts");
            DreamBodyPlan copy = DreamBodyPlanEvolution.Clone(plan);
            copy.instructions[0].position += Vector3.right;
            Require(!DreamBodyPlanEvolution.IsValid(copy) && DreamBodyPlanEvolution.IsValid(plan), "structure clone aliases source or outside geometry was accepted");
            copy = DreamBodyPlanEvolution.Clone(plan); copy.instructions[0].size.x = float.NaN;
            Require(!DreamBodyPlanEvolution.IsValid(copy), "NaN structure accepted");
            copy = DreamBodyPlanEvolution.Clone(plan); copy.instructions[0].facets = 100000;
            Require(!DreamBodyPlanEvolution.IsValid(copy), "unbounded mesh topology accepted");
            copy = DreamBodyPlanEvolution.Clone(plan);
            while (copy.instructions.Count < 25) copy.instructions.Add(copy.instructions[0]);
            Require(!DreamBodyPlanEvolution.IsValid(copy), "unbounded attachment count accepted");
            DreamBodyPlan restored = JsonUtility.FromJson<DreamBodyPlan>(JsonUtility.ToJson(plan));
            Require(DreamBodyPlanEvolution.IsValid(restored) && DreamBodyPlanEvolution.Signature(plan) == DreamBodyPlanEvolution.Signature(restored), "saved geometry recipe did not round-trip");
        }
        Require(accepted > 300 && signatures.Count > 300 && shapes.Count == 5, "structural grammar did not create diverse accepted bodies");
        var legacy = DreamCreatureMorphology.Sanitize(JsonUtility.FromJson<DreamCreatureMorphology>("{\"kind\":0,\"bodyRatio\":1}"));
        Require(legacy.surface == null, "old morphology unexpectedly acquired a fake surface");
        Debug.Log("DREAM_BODY_ALGORITHMS_PASS: 900 proposals; " + accepted + " accepted, " + rejected + " rejected; " + signatures.Count + " structures with variable topology/count, bounded vertices and archive round trip");
    }

    public static void ValidateCellAnatomyAlgorithms()
    {
        foreach (DreamCreatureBodyKind kind in new[] { DreamCreatureBodyKind.Human, DreamCreatureBodyKind.Quadruped }) {
            foreach (int seed in new[] { 137, 8713, 50221 }) {
                DreamCellBodyGenome infant = DreamCellVisualChecks.AtGeneration(kind, seed, 0);
                DreamCellBodyGenome middle = DreamCellVisualChecks.AtGeneration(kind, seed, 3);
                DreamCellBodyGenome adult = DreamCellVisualChecks.AtGeneration(kind, seed, 6);
                Require(infant.anatomy == kind && adult.anatomy == kind && infant.maturity == 0f &&
                    middle.maturity == .5f && adult.maturity == 1f, "development stage or inherited anatomy was lost");
                float initialHeight = DisplayHeight(infant), middleHeight = DisplayHeight(middle), adultHeight = DisplayHeight(adult);
                Require(middleHeight > initialHeight * 1.15f && adultHeight > middleHeight * 1.15f,
                    "three generations of growth changed counts without unfolding anatomical proportions");
                Require(DreamCellBodyEvolution.Signature(infant) != DreamCellBodyEvolution.Signature(middle) &&
                    DreamCellBodyEvolution.Signature(middle) != DreamCellBodyEvolution.Signature(adult),
                    "developmental maturity is absent from the visible body signature");
                ValidateAdultAnatomy(adult);
            }
        }
        Debug.Log("DREAM_CELL_ANATOMY_ALGORITHMS_PASS: three seeds, Human/Quadruped, generation 0/3/6 development, separated arms/legs, four cardinal feet, head/tail and visible grounded soles");
    }

    public static void ValidateAdultAnatomy(DreamCellBodyGenome body)
    {
        Require(body != null && body.maturity == 1f, "anatomical acceptance requires a mature body");
        var network = new DreamCellNetwork(body);
        Vector3 head = RoleCenter(body, network.Positions, DreamCellRole.Head);
        Vector3 torso = RoleCenter(body, network.Positions, DreamCellRole.Torso);
        RoleCenter(body, network.Positions, DreamCellRole.LeftEye);
        RoleCenter(body, network.Positions, DreamCellRole.RightEye);
        DreamCellRole[] feet;
        if (body.anatomy == DreamCreatureBodyKind.Human) {
            Vector3 left = RoleCenter(body, network.Positions, DreamCellRole.LeftArm);
            Vector3 right = RoleCenter(body, network.Positions, DreamCellRole.RightArm);
            Vector3 leftLeg = RoleCenter(body, network.Positions, DreamCellRole.LeftLeg);
            Vector3 rightLeg = RoleCenter(body, network.Positions, DreamCellRole.RightLeg);
            Require(head.y > torso.y + .18f && left.x < -.10f && right.x > .10f &&
                rightLeg.x - leftLeg.x > .065f, "mature human has no recognizable head, two arms and separate legs");
            // Check actual empty space in the front silhouette, not role labels.
            foreach (DreamCell cell in body.cells) if (cell.position.y > .14f && cell.position.y < .29f)
                Require(Mathf.Abs(cell.position.x) - cell.radius > .010f, "human legs merged across their visible front gap");
            feet = new[] { DreamCellRole.LeftFoot, DreamCellRole.RightFoot };
        } else if (body.anatomy == DreamCreatureBodyKind.Quadruped) {
            Vector3 tail = RoleCenter(body, network.Positions, DreamCellRole.Tail);
            Require(head.z > torso.z + .09f && tail.z < torso.z - .11f,
                "mature quadruped lost its forward head or rear tail");
            feet = new[] { DreamCellRole.FrontLeftFoot, DreamCellRole.FrontRightFoot,
                DreamCellRole.RearLeftFoot, DreamCellRole.RearRightFoot };
            for (int index = 0; index < feet.Length; index++) {
                Vector3 point = RoleCenter(body, network.Positions, feet[index]);
                Require((index % 2 == 0 ? point.x < -.035f : point.x > .035f) &&
                    (index < 2 ? point.z > .055f : point.z < -.055f), "quadruped has fewer than four spatially distinct feet");
            }
        } else return;
        foreach (DreamCellRole foot in feet) {
            RoleCenter(body, network.Positions, foot);
            float sole = float.MaxValue;
            for (int cell = 0; cell < body.cells.Count; cell++) if (body.cells[cell].role == foot)
                sole = Mathf.Min(sole, network.Positions[cell].y - body.cells[cell].radius);
            Require(sole >= -.002f && sole <= .045f, "mature visible foot floats above the ground: " + foot + " sole=" + sole);
        }
    }

    public static Vector3 RoleCenter(DreamCellBodyGenome body, Vector3[] positions, DreamCellRole role)
    {
        Vector3 center = Vector3.zero; int count = 0;
        for (int index = 0; index < body.cells.Count; index++) if (body.cells[index].role == role) {
            center += positions[index]; count++;
        }
        Require(count > 0, "missing anatomical cell group " + role);
        return center / count;
    }
    private static float DisplayHeight(DreamCellBodyGenome body)
    {
        var network = new DreamCellNetwork(body); float bottom = float.MaxValue, top = float.MinValue;
        for (int index = 0; index < body.cells.Count; index++) {
            bottom = Mathf.Min(bottom, network.Positions[index].y - body.cells[index].radius);
            top = Mathf.Max(top, network.Positions[index].y + body.cells[index].radius);
        }
        return top - bottom;
    }

    public static void ValidateRuntime()
    {
        retiredResources.Clear();
        for (int kind = 0; kind < 3; kind++) {
            Vector3 origin = new Vector3(6500f + kind * 12f, 0f, 6500f);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            floor.name = "Generated body test floor"; floor.transform.position = origin + Vector3.down * .05f; floor.transform.localScale = new Vector3(8f, .1f, 8f);
            var go = new GameObject("Generated body physics fixture");
            var phenotype = new DreamCreatureMorphology { kind = (DreamCreatureBodyKind)kind, bodyRatio = 1.25f, headRatio = 1.25f, widthRatio = 1.25f, limbRatio = 1.25f,
                surface = DreamSurfaceEvolution.Create(SyntheticProfile(), 137, new Color(.4f, .3f, .2f), new Color(.8f, .55f, .2f)),
                bodyPlan = DreamBodyPlanEvolution.Create((DreamCreatureBodyKind)kind, SyntheticProfile(), 418 + kind),
                cellBody = DreamCellBodyEvolution.Create(418 + kind, SyntheticProfile(), (DreamCreatureBodyKind)kind) };
            var agent = go.AddComponent<DreamMonsterAgent>();
            var motion = DreamMotionEvolution.CreateDefault(118);
            for (int i = 0; i < 160; i++) DreamMotionEvolution.TryEvolve(motion, 17 + i * 109);
            agent.Initialize(phenotype, motion, origin + Vector3.up * .025f, 13);
            // This fixture checks nine anatomical/material rebuilds and their
            // visible transitions. Its stationary render-wait frames provide no
            // usable appendage trials, so keep outcome learning isolated here.
            // DreamAppendageRuntimeChecks exercises actual contact/movement and
            // measured retention; it must not be bypassed by fabricated feedback.
            agent.LearningEnabled = false;
            Physics.SyncTransforms();
            Require(agent.SurfaceTexture != null && agent.SurfaceTexture.width == 128 && agent.SurfaceTexture.height == 128, "runtime generated texture is missing or unbounded");
            Require(agent.SurfaceSignature == DreamSurfaceEvolution.Signature(phenotype.surface), "runtime texture used another recipe");
            CheckMaterials(agent); CheckEnvelope(agent);
            Texture2D priorTexture = agent.SurfaceTexture;
            Mesh priorMesh = GeneratedMesh(agent);
            Require(priorMesh != null && priorMesh.vertexCount == agent.CellCount * DreamCellBodyRenderer.VerticesPerCell,
                "visible creature is not entirely a combined small-sphere mesh");
            Require(agent.GetComponentsInChildren<Renderer>().Length == 1 && agent.GetComponentsInChildren<Collider>().Length == 1,
                "legacy body renderers or per-cell colliders survived the cellular conversion");
            Require(agent.CellCount == DreamCellBodyEvolution.InitialCells && agent.CellLinkCount >= agent.CellCount - 1,
                "new body has no connected physical cell network");
            Require(agent.ApplyEvolution(phenotype, motion), "identical safe state rejected");
            Require(agent.SurfaceTexture == priorTexture && GeneratedMesh(agent) == priorMesh, "unchanged recipe regenerated resources");
            int firstVertexHash = VertexHash(agent);
            bool changedVertices = false;
            for (int change = 0; change < 9; change++) {
                DreamCreatureMorphology next = agent.CaptureMorphology();
                int beforeCellSignature = agent.CellBodySignature;
                bool grew = false;
                for (int attempt = 0; attempt < 20 && !grew; attempt++)
                    grew = DreamCellBodyEvolution.TryEvolve(next.cellBody, 913 + change * 31 + attempt);
                Require(grew && DreamCellBodyEvolution.Signature(next.cellBody) != beforeCellSignature,
                    "cellular evolution did not change the physical silhouette");
                for (int attempt = 0; attempt < 10 && !DreamSurfaceEvolution.TryEvolve(next.surface, 331 + change * 71 + attempt); attempt++) { }
                RecordGeneratedResources(agent, false);
                Require(agent.ApplyEvolution(next, motion), "safe generated material/mesh rejected");
                agent.Tick(.02f, origin + Vector3.forward, true, origin + Vector3.right * 8f, false);
                Require(agent.GeneratedDetailCount == next.cellBody.cells.Count && agent.CellCount <= DreamCellBodyEvolution.MaximumCells,
                    "live cellular topology does not match the bounded genome");
                Require(agent.CellBodySignature == DreamCellBodyEvolution.Signature(next.cellBody), "live mesh did not adopt cell genome");
                Require(agent.CellMorphProgress < .1f, "cell growth snapped instantly instead of visibly budding");
                for (int frame = 0; frame < 30; frame++) agent.Tick(.02f, origin, false, origin + Vector3.right * 8f, false);
                Require(agent.EvolutionPulse > .9f && agent.CellMorphProgress > .4f && agent.CellMorphProgress < .8f,
                    "accepted cell growth has no readable bounded transition");
                for (int frame = 0; frame < 30; frame++) agent.Tick(.02f, origin, false, origin + Vector3.right * 8f, false);
                CheckMaterials(agent); CheckEnvelope(agent);
                changedVertices |= VertexHash(agent) != firstVertexHash;
                int activeMeshes = 0;
                foreach (MeshFilter filter in agent.GetComponentsInChildren<MeshFilter>()) if (filter.gameObject.name.StartsWith("Generated ", StringComparison.Ordinal)) activeMeshes++;
                Require(activeMeshes == 1, "cellular body created extra renderers after growth");
            }
            Require(changedVertices && agent.SurfaceTexture != priorTexture, "creation changed counters but no visible geometry/material");
            Require(agent.CellMorphProgress == 1f, "cell morphology never completed its transition");
            if (kind < 2) ValidateAdultAnatomy(agent.CaptureMorphology().cellBody);
            Color32[] activityColors = GeneratedMesh(agent).colors32;
            bool distinctActivity = false;
            for (int cell = 1; cell < agent.CellCount; cell++)
                if (activityColors[cell * DreamCellBodyRenderer.VerticesPerCell].a != activityColors[0].a) { distinctActivity = true; break; }
            Require(distinctActivity, "local neural conduction never reached per-cell visible activity");
            DreamCreatureMorphology invalid = agent.CaptureMorphology(); invalid.bodyPlan.instructions[0].position = Vector3.one * 5f;
            int oldSignature = agent.BodyPlanSignature;
            Require(!agent.ApplyEvolution(invalid, motion) && agent.BodyPlanSignature == oldSignature, "unsafe structure proposal altered live body");
            invalid = agent.CaptureMorphology(); invalid.cellBody.cells[0].position = Vector3.one * 5f;
            int oldCellSignature = agent.CellBodySignature;
            Require(!agent.ApplyEvolution(invalid, motion) && agent.CellBodySignature == oldCellSignature,
                "unsafe cell geometry altered the live collision envelope");
            invalid = agent.CaptureMorphology(); invalid.surface.instructions[0].weight = float.NaN;
            Require(!agent.ApplyEvolution(invalid, motion), "unsafe surface proposal accepted");
            int meshUpdatesBefore = agent.CellRenderer.MeshUpdateCount;
            agent.LearningEnabled = true;
            for (int frame = 0; frame < 750; frame++) {
                Vector3 waypoint = origin + new Vector3(Mathf.Sin(frame * .006f), 0f, Mathf.Cos(frame * .006f));
                agent.Tick(.02f, waypoint, true, origin + Vector3.right * 8f, false);
                if (frame % 30 == 0) CheckEnvelope(agent);
            }
            Require(agent.EvolutionPulse == 0f, "evolution pulse did not settle after its bounded transition");
            Require(agent.CellRenderer.MeshUpdateCount - meshUpdatesBefore <= 302,
                "cell mesh updates exceeded their independent 20 Hz mobile budget");
            Require(agent.CellLearningUpdates > 0, "real locomotion outcomes never trained the cellular synapses");
            DreamCreatureMorphology learned = agent.CaptureMorphology();
            int learnedUpdates = agent.CellLearningUpdates;
            int learnedWeights = LearnedCellWeights(learned.cellBody);
            agent.LearningEnabled = false;
            for (int frame = 0; frame < 80; frame++) agent.Tick(.02f, origin, true, origin + Vector3.right * 8f, false);
            Require(agent.CellLearningUpdates == learnedUpdates && LearnedCellWeights(agent.CaptureMorphology().cellBody) == learnedWeights,
                "paused evolution still trained cellular weights");
            agent.LearningEnabled = true;
            Require(agent.ApplyEvolution(learned, motion) && agent.CellLearningUpdates == learnedUpdates,
                "reapplying the same body reset acquired cellular learning");
            RecordGeneratedResources(agent, true);
            GameObject.DestroyImmediate(go); GameObject.DestroyImmediate(floor);
        }
        Debug.Log("DREAM_BODY_RUNTIME_PASS: 3 cellular organisms; sphere-only single meshes, visible bounded growth, per-cell conduction colors, texture binding, unchanged-resource reuse and door envelope safety");
    }

    // Invoke on a later editor/play frame after ValidateRuntime; Destroy is deliberately deferred in play mode.
    public static void ValidateCleanup()
    {
        foreach (UnityEngine.Object resource in retiredResources) Require(resource == null, "replaced generated texture, mesh or material leaked after destruction");
        int count = retiredResources.Count; retiredResources.Clear();
        Debug.Log("DREAM_BODY_CLEANUP_PASS: " + count + " retired procedural resources released");
    }

    private static void CheckMaterials(DreamMonsterAgent agent)
    {
        foreach (Renderer renderer in agent.GetComponentsInChildren<Renderer>()) {
            Material material = renderer.sharedMaterial;
            Require(material.shader.name == "DreamRoom/CellBody", "a visible legacy body material remains");
            Require(material.mainTexture == agent.SurfaceTexture, "new surface was never bound to visible material");
            if (material.HasProperty("_BaseMap")) Require(material.GetTexture("_BaseMap") == agent.SurfaceTexture, "URP base map is not generated surface");
            Require(material.color == Color.white, "generated surface was darkened by old palette multiplication");
        }
    }

    private static void CheckEnvelope(DreamMonsterAgent agent)
    {
        foreach (MeshFilter filter in agent.GetComponentsInChildren<MeshFilter>()) foreach (Vector3 vertex in filter.sharedMesh.vertices) {
            Vector3 local = agent.transform.InverseTransformPoint(filter.transform.TransformPoint(vertex));
            Require(local.y > -.035f && local.y < agent.CollisionHeight + .008f, "generated moving geometry escaped floor/ceiling envelope");
            Require(new Vector2(local.x, local.z).magnitude <= agent.CollisionRadius + .015f, "generated moving geometry escaped doorway envelope");
        }
    }

    private static void RecordGeneratedResources(DreamMonsterAgent agent, bool materials)
    {
        if (agent.SurfaceTexture != null && !retiredResources.Contains(agent.SurfaceTexture)) retiredResources.Add(agent.SurfaceTexture);
        foreach (MeshFilter filter in agent.GetComponentsInChildren<MeshFilter>())
            if (filter.gameObject.name.StartsWith("Generated ", StringComparison.Ordinal) && !retiredResources.Contains(filter.sharedMesh)) retiredResources.Add(filter.sharedMesh);
        if (materials) foreach (Renderer renderer in agent.GetComponentsInChildren<Renderer>())
            if (!retiredResources.Contains(renderer.sharedMaterial)) retiredResources.Add(renderer.sharedMaterial);
    }
    private static Mesh GeneratedMesh(DreamMonsterAgent agent) { foreach (MeshFilter filter in agent.GetComponentsInChildren<MeshFilter>()) if (filter.gameObject.name.StartsWith("Generated ", StringComparison.Ordinal)) return filter.sharedMesh; return null; }
    private static int VertexHash(DreamMonsterAgent agent)
    {
        unchecked {
            int hash = 71;
            foreach (MeshFilter filter in agent.GetComponentsInChildren<MeshFilter>()) {
                if (!filter.gameObject.name.StartsWith("Generated ", StringComparison.Ordinal)) continue;
                foreach (Vector3 point in filter.sharedMesh.vertices) { hash = hash * 31 + Mathf.RoundToInt(point.x * 100000f); hash = hash * 31 + Mathf.RoundToInt(point.y * 100000f); hash = hash * 31 + Mathf.RoundToInt(point.z * 100000f); }
            }
            return hash;
        }
    }
    private static int LearnedCellWeights(DreamCellBodyGenome body)
    {
        unchecked {
            int hash = 17;
            foreach (DreamCell cell in body.cells) hash = hash * 31 + Mathf.RoundToInt(cell.bias * 1000000f);
            foreach (DreamCellLink link in body.links) hash = hash * 31 + Mathf.RoundToInt(link.weight * 1000000f);
            return hash;
        }
    }
    private static AlbumDreamProfile SyntheticProfile()
    {
        var profile = new AlbumDreamProfile { sourcePhotoCount = 1, edgeComplexity = .7f, contrast = .6f, symmetry = .4f, meanLuminance = .5f, saturation = .5f, signature = 771,
            paletteR = new[] { .15f, .7f, .85f }, paletteG = new[] { .3f, .55f, .3f }, paletteB = new[] { .25f, .3f, .1f } };
        for (int i = 0; i < 64; i++) { profile.spatialLuma[i] = i % 4; profile.spatialPalette[i] = i % 3; }
        return profile;
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException("Dream creation: " + message); }
}
#endif
