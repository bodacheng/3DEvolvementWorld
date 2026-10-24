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
                limbRatio = 1.25f, widthRatio = 1.25f, revision = 18 }, DreamMotionEvolution.CreateDefault(28), origin + Vector3.up * .04f, 31);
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
        Debug.Log("DREAM_MOTION_RUNTIME_PASS: 3 grounded rig types, real doorway clearance, solid-wall collision, contact stance, no root jumps, bounded geometry and origin rebase");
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
