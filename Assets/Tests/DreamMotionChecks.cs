#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class DreamMotionChecks
{
    public static void ValidateAlgorithms()
    {
        DreamMotionLibrary library = DreamMotionEvolution.CreateDefault(9123);
        foreach (DreamMotionGenome action in library.actions) Require(DreamMotionEvolution.IsValid(action), "baseline motion failed physics bounds");
        DreamLearningChecks.SeedEvidence(library, 12);
        var signatures = new HashSet<int>();
        for (int i = 0; i < 1400; i++) {
            if (i % 20 == 0) DreamLearningChecks.SeedEvidence(library, 1);
            DreamMotionEvolution.TryEvolve(library, 331 + i * 97);
            Require(library.actions.Count >= 7 && library.actions.Count <= 24, "unbounded action archive");
            foreach (DreamMotionGenome action in library.actions) {
                Require(DreamMotionEvolution.IsValid(action), "unsafe accepted sequence");
                signatures.Add(DreamMotionEvolution.Signature(action));
            }
        }
        Require(library.accepted > 0 && library.rejected > 0 && signatures.Count > 12,
            "evidence-backed motion search did not exercise safe candidates and rejected proposals");
        Require(library.actions.Exists(a => a.neuralGain != Vector4.zero || a.sensoryGain != Vector4.zero || a.motorBias != Vector4.zero),
            "new motion variants contain no executable motor synapse changes");
        DreamMotionGenome plain = DreamMotionEvolution.CreateDefault(12).actions[0];
        DreamMotionGenome rewired = DreamMotionEvolution.CloneAction(plain);
        rewired.sensoryGain = new Vector4(.65f, -.5f, .4f, .6f);
        rewired.motorBias = new Vector4(.15f, 0f, .1f, .2f);
        var motorSenses = new DreamNeuralSenses { bearing = .8f, playerApproach = -.7f, stuck = .5f, hasWaypoint = true };
        Require(DreamMotionEvolution.IsValid(rewired) && DreamMotionEvolution.Signature(plain) != DreamMotionEvolution.Signature(rewired),
            "motor synapses are absent from validated, archived action identity");
        Require(Mathf.Abs(DreamMotionEvolution.MotorResponse(plain, library.brain, motorSenses, 0) -
            DreamMotionEvolution.MotorResponse(rewired, library.brain, motorSenses, 0)) > .3f,
            "motor evolution changed genes without changing response to the same senses");
        DreamMotionLibrary copy = DreamMotionEvolution.Clone(library);
        float original = library.actions[0].sequence[0].headYaw;
        copy.actions[0].sequence[0].headYaw = 999f;
        Require(library.actions[0].sequence[0].headYaw == original, "motion save aliases live sequence");
        Require(!DreamMotionEvolution.IsValid(copy.actions[0]), "impossible joint angle accepted");
        copy = DreamMotionEvolution.Clone(library); copy.actions[0].speed = 12f;
        Require(!DreamMotionEvolution.IsValid(copy.actions[0]), "impossible speed accepted");
        copy = DreamMotionEvolution.Clone(library); copy.actions[0].sequence[0].duration = .01f;
        Require(!DreamMotionEvolution.IsValid(copy.actions[0]), "discontinuous/violent motion accepted");
        copy = DreamMotionEvolution.Clone(library); copy.actions[0].sequence[0].headPitch = float.NaN;
        Require(!DreamMotionEvolution.IsValid(copy.actions[0]), "NaN pose accepted");
        copy = DreamMotionEvolution.Clone(library); copy.actions[0].footLift = 3f;
        Require(!DreamMotionEvolution.IsValid(copy.actions[0]), "airborne gait accepted");
        copy = DreamMotionEvolution.Clone(library); copy.actions[0].sensoryGain = new Vector4(float.NaN, 0f, 0f, 0f);
        Require(!DreamMotionEvolution.IsValid(copy.actions[0]), "nonfinite motor synapse accepted");
        string saved = JsonUtility.ToJson(library);
        DreamMotionLibrary restored = DreamMotionEvolution.Clone(JsonUtility.FromJson<DreamMotionLibrary>(saved));
        Require(restored.accepted == library.accepted && restored.actions.Count == library.actions.Count, "motion archive restore lost generations");
        for (int i = 0; i < restored.actions.Count; i++)
            Require(DreamMotionEvolution.Signature(restored.actions[i]) == DreamMotionEvolution.Signature(library.actions[i]), "motion archive restore changed pose");
        foreach (DreamMotionGenome action in library.actions) {
            const float dt = .005f;
            DreamMotionSample previous = DreamMotionEvolution.Evaluate(action, 0f);
            float velocity = 0f;
            for (int i = 1; i < 3000; i++) {
                DreamMotionSample current = DreamMotionEvolution.Evaluate(action, i * dt);
                float currentVelocity = (current.headYaw - previous.headYaw) / dt;
                Require(Mathf.Abs(currentVelocity) < DreamMotionEvolution.MaximumHeadSpeed + .2f, "interpolated head speed exceeds bound");
                if (i > 1) Require(Mathf.Abs(currentVelocity - velocity) / dt < DreamMotionEvolution.MaximumHeadAcceleration + 3f, "interpolated head acceleration exceeds bound");
                velocity = currentVelocity; previous = current;
            }
        }
        Debug.Log("DREAM_MOTION_ALGORITHMS_PASS: 1400 proposals; " + library.accepted + " accepted, " + library.rejected + " rejected; " + signatures.Count + " distinct motion signatures; inherited sensory motor synapses; bounded interpolation and archive round trip");
    }

    public static void ValidateRuntime()
    {
        for (int kind = 0; kind < 3; kind++) {
            Vector3 origin = new Vector3(4000f + kind * 20f, 0f, 4000f);
            var fixtures = new GameObject("Dream motion synthetic physics checks");
            Box(fixtures.transform, origin + new Vector3(0, -.05f, 1.5f), new Vector3(4, .1f, 8));
            Box(fixtures.transform, origin + new Vector3(-.91f, .725f, 1.3f), new Vector3(1f, 1.45f, .08f));
            Box(fixtures.transform, origin + new Vector3(.91f, .725f, 1.3f), new Vector3(1f, 1.45f, .08f));
            Box(fixtures.transform, origin + new Vector3(0, 1.275f, 1.3f), new Vector3(.82f, .35f, .08f));
            GameObject go = new GameObject("Synthetic grounded monster");
            DreamMonsterAgent agent = go.AddComponent<DreamMonsterAgent>();
            agent.Initialize(new DreamCreatureMorphology { kind = (DreamCreatureBodyKind)kind, bodyRatio = 1.25f, headRatio = 1.25f,
                limbRatio = 1.25f, widthRatio = 1.25f, revision = 18,
                cellBody = DreamCellVisualChecks.AtGeneration((DreamCreatureBodyKind)kind, 31, 6) }, DreamMotionEvolution.CreateDefault(28), origin + Vector3.up * .04f, 31);
            Require(agent.GetComponentsInChildren<Renderer>().Length == 1 && agent.CellCount >= DreamCellBodyEvolution.InitialCells,
                "physics fixture is still a primitive articulated body instead of a cellular organism");
            Physics.SyncTransforms();
            Vector3 target = origin + Vector3.forward * 2.5f;
            float maxStep = 0f;
            for (int i = 0; i < 7000; i++) {
                Vector3 before = go.transform.position;
                agent.Tick(.02f, target, true, origin + Vector3.right * 8f, false);
                float step = Vector3.ProjectOnPlane(go.transform.position - before, Vector3.up).magnitude;
                maxStep = Mathf.Max(maxStep, step);
                Require(step <= DreamMotionEvolution.MaximumSpeed * .02f + .003f, "root teleported or exceeded speed bound");
                Require(go.transform.position.y > -.035f && go.transform.position.y < .08f, "root lost floor or flew");
                if (i % 100 == 0) CheckEnvelope(agent);
                if (Vector3.ProjectOnPlane(target - go.transform.position, Vector3.up).magnitude < .06f) break;
            }
            Require(Vector3.ProjectOnPlane(target - go.transform.position, Vector3.up).magnitude < .08f, "monster could not cross real .82 x 1.10 doorway");
            Require(agent.IsGrounded && agent.ActiveFootContacts >= 1, "stance feet lost ground");
            Require(agent.MotionLibrary.actionsPerformed > 2, "live action repertoire not used");
            // Walk into the solid wall beside the doorway; capsule must stop on the near side.
            Vector3 wallTarget = origin + new Vector3(.75f, 0f, .5f);
            for (int i = 0; i < 5000; i++) agent.Tick(.02f, wallTarget, true, origin + Vector3.right * 8f, false);
            Require(go.transform.position.z > origin.z + 1.3f, "capsule passed through a solid wall");
            Require(go.transform.position.z < origin.z + 1.72f, "monster did not actually approach the solid wall fixture");
            Require(agent.CollisionStops > 0, "solid wall was not detected by the controller or its collision sweep");
            Debug.Log("DREAM_WALL_CONTACT: kind=" + kind + " z=" + (go.transform.position.z - origin.z) +
                " controller=" + agent.ControllerCollisionStops + " predictive=" + agent.SweepCollisionStops);
            Vector3 beforeShift = go.transform.position;
            Vector3 shift = new Vector3(15f, 0f, -18f);
            agent.ShiftOrigin(shift);
            Require(Vector3.Distance(go.transform.position, beforeShift - shift) < .001f, "floating origin rebasing drifted");
            GameObject.DestroyImmediate(go); GameObject.DestroyImmediate(fixtures);
        }
        Debug.Log("DREAM_MOTION_RUNTIME_PASS: 3 sphere-only cellular organisms; real doorway clearance, solid-wall collision, invisible contact support, no root jumps, bounded geometry and origin rebase");
    }

    public static void ValidateCellAnatomyRuntime()
    {
        foreach (DreamCreatureBodyKind kind in new[] { DreamCreatureBodyKind.Human, DreamCreatureBodyKind.Quadruped }) {
            Vector3 origin = new Vector3(5300f + (int)kind * 20f, 0f, 5300f);
            var fixtures = new GameObject("Anatomical cell motion and blocked-foot checks");
            Box(fixtures.transform, origin + new Vector3(0f, -.05f, 0f), new Vector3(8f, .1f, 8f));
            Box(fixtures.transform, origin + new Vector3(0f, .6f, .85f), new Vector3(8f, 1.2f, .10f));
            var go = new GameObject("Measured controller-driven cell nervous system");
            go.transform.position = origin + Vector3.up * .02f;
            var controller = go.AddComponent<CharacterController>();
            controller.height = .98f; controller.radius = .245f; controller.center = Vector3.up * .49f;
            controller.skinWidth = .012f; controller.stepOffset = .035f; controller.minMoveDistance = 0f;
            DreamCellBodyGenome body = DreamCellVisualChecks.AtGeneration(kind, 137 + (int)kind * 71, 6);
            var network = new DreamCellNetwork(body);
            var renderer = go.AddComponent<DreamCellBodyRenderer>(); renderer.Initialize(network, Color.white, Color.cyan);
            DreamCellRole[] feet = kind == DreamCreatureBodyKind.Human ?
                new[] { DreamCellRole.LeftFoot, DreamCellRole.RightFoot } :
                new[] { DreamCellRole.FrontLeftFoot, DreamCellRole.FrontRightFoot, DreamCellRole.RearLeftFoot, DreamCellRole.RearRightFoot };
            Physics.SyncTransforms();
            try {
                float maximumLift = 0f, travelled = 0f, heldPhase = 0f;
                int movingPhases = 0, blockedFrames = 0;
                Vector3 firstFoot = DreamBodyCreationChecks.RoleCenter(body, network.Positions, feet[0]);
                float largestFootTravel = 0f;
                for (int frame = 0; frame < 360; frame++) {
                    Vector3 before = go.transform.position;
                    controller.Move(new Vector3(0f, -.08f, .24f * .02f));
                    float moved = Vector3.ProjectOnPlane(go.transform.position - before, Vector3.up).magnitude;
                    travelled += moved;
                    float priorPhase = network.PosePhase;
                    network.Step(new DreamNeuralSenses { grounded = controller.isGrounded, hasWaypoint = true, speed = moved / .02f,
                        stuck = moved < .00002f ? 1f : 0f }, Vector4.zero, .02f);
                    network.SetLocomotion(moved, moved / .02f, .02f, controller.isGrounded);
                    renderer.Tick(.02f, 0f);
                    if (moved > .00002f && Mathf.Abs(network.PosePhase - priorPhase) > .0001f) movingPhases++;
                    if (frame > 220) {
                        Require(moved < .00002f, "actual controller was not stopped by the anatomical fixture wall");
                        Require(network.PosePhase == priorPhase, "walking phase kept advancing while the real controller was blocked");
                        heldPhase = network.PosePhase; blockedFrames++;
                    }
                    maximumLift = Mathf.Max(maximumLift, network.MaximumFootLift);
                    largestFootTravel = Mathf.Max(largestFootTravel,
                        Vector3.Distance(firstFoot, DreamBodyCreationChecks.RoleCenter(body, network.Positions, feet[0])));
                    if (network.WalkingAmount > .3f) {
                        int supported = 0;
                        foreach (DreamCellRole foot in feet) {
                            float sole = float.MaxValue;
                            for (int cell = 0; cell < body.cells.Count; cell++) if (body.cells[cell].role == foot)
                                sole = Mathf.Min(sole, network.Positions[cell].y - body.cells[cell].radius + go.transform.position.y);
                            if (sole <= .055f) supported++;
                        }
                        Require(supported >= feet.Length / 2, "visible gait lifted every supporting leg away from the real floor");
                    }
                }
                Require(travelled > .35f && movingPhases > 30 && largestFootTravel > .025f && maximumLift > .018f,
                    "real displacement changed only the body root without clear leg articulation");
                Require(blockedFrames > 100 && network.WalkingAmount == 0f && network.MaximumFootLift == 0f,
                    "blocked body kept cycling its legs in place");
                for (int frame = 0; frame < 60; frame++) {
                    network.Step(new DreamNeuralSenses { grounded = true }, Vector4.zero, .02f);
                    network.SetLocomotion(0f, 0f, .02f, true);
                }
                Require(network.PosePhase == heldPhase && network.WalkingAmount == 0f,
                    "stationary neural activity fabricated locomotion without displacement");
                DreamBodyCreationChecks.ValidateAdultAnatomy(network.Capture());
                Require(renderer.Mesh.vertexCount == body.cells.Count * DreamCellBodyRenderer.VerticesPerCell,
                    "articulated motion replaced the actual small-sphere body");
            } finally { GameObject.DestroyImmediate(go); GameObject.DestroyImmediate(fixtures); }
            ValidateLiveAgentCellGait(kind, origin);
        }
        Debug.Log("DREAM_CELL_ANATOMY_MOTION_PASS: Human/Quadruped visible feet, alternating lift and stance, actual CharacterController displacement, grounded support, blocked/stationary phase freeze, production agent gait integration");
    }

    private static void ValidateLiveAgentCellGait(DreamCreatureBodyKind kind, Vector3 origin)
    {
        var fixtures = new GameObject("Real anatomical agent motion fixture");
        Box(fixtures.transform, origin + new Vector3(0f, -.05f, 0f), new Vector3(20f, .1f, 20f));
        var go = new GameObject("Real mature " + kind + " agent");
        var agent = go.AddComponent<DreamMonsterAgent>();
        DreamCellBodyGenome body = DreamCellVisualChecks.AtGeneration(kind, 137 + (int)kind * 71, 6);
        agent.Initialize(new DreamCreatureMorphology { kind = kind, cellBody = body },
            DreamMotionEvolution.CreateDefault(28), origin + Vector3.up * .025f, 31);
        agent.enabled = false; Physics.SyncTransforms();
        float distance = 0f, largestSwing = 0f;
        int gaitUpdates = 0;
        DreamCellRole role = kind == DreamCreatureBodyKind.Human ? DreamCellRole.LeftHand : DreamCellRole.FrontLeftFoot;
        Vector3 initialLimb = MeshRoleCenter(agent, body, role);
        try {
            for (int frame = 0; frame < 450; frame++) {
                Vector3 before = go.transform.position; float phase = agent.CellGaitPhase;
                agent.Tick(.02f, origin + Vector3.forward * 6f, true, origin + Vector3.right * 8f, false);
                float moved = Vector3.ProjectOnPlane(go.transform.position - before, Vector3.up).magnitude;
                distance += moved;
                if (moved > .00005f && phase != agent.CellGaitPhase && agent.CellWalkingAmount > .2f) gaitUpdates++;
                if (frame % 10 == 0) {
                    CheckEnvelope(agent);
                    largestSwing = Mathf.Max(largestSwing, Vector3.Distance(initialLimb, MeshRoleCenter(agent, body, role)));
                }
            }
            Require(distance > .12f && gaitUpdates > 20 && largestSwing > .025f,
                "production " + kind + " root moved without driving its visible cell limbs: distance=" + distance +
                " gaitFrames=" + gaitUpdates + " limbTravel=" + largestSwing);
            Require(agent.IsGrounded && agent.CellLearningUpdates > 0,
                "mature anatomical locomotion lost collision grounding or measured outcome learning");
        } finally { GameObject.DestroyImmediate(go); GameObject.DestroyImmediate(fixtures); }
    }

    private static Vector3 MeshRoleCenter(DreamMonsterAgent agent, DreamCellBodyGenome body, DreamCellRole role)
    {
        Vector3[] vertices = agent.CellRenderer.Mesh.vertices;
        Vector3 center = Vector3.zero; int count = 0;
        for (int cell = 0; cell < body.cells.Count; cell++) if (body.cells[cell].role == role)
            for (int vertex = 0; vertex < DreamCellBodyRenderer.VerticesPerCell; vertex++) {
                center += vertices[cell * DreamCellBodyRenderer.VerticesPerCell + vertex]; count++;
            }
        Require(count > 0, "visible limb has no small sphere vertices: " + role);
        return center / count;
    }

    private static void CheckEnvelope(DreamMonsterAgent agent)
    {
        foreach (MeshFilter filter in agent.GetComponentsInChildren<MeshFilter>()) {
            foreach (Vector3 vertex in filter.sharedMesh.vertices) {
                Vector3 local = agent.transform.InverseTransformPoint(filter.transform.TransformPoint(vertex));
                // Foot soles may touch the floor; all visible moving geometry must fit the body capsule's radial/height envelope.
                Require(local.y > -.035f && local.y < agent.CollisionHeight + .008f, "animated rig escaped floor/ceiling envelope");
                Require(new Vector2(local.x, local.z).magnitude <= agent.CollisionRadius + .015f, "animated limb escaped doorway envelope");
            }
        }
    }

    private static void Box(Transform parent, Vector3 position, Vector3 scale)
    {
        GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
        box.transform.SetParent(parent); box.transform.position = position; box.transform.localScale = scale;
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException("Dream motion: " + message); }
}
#endif
