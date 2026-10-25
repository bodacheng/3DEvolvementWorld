#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

// The statistical checks are synthetic unit cases. The separate physical trial
// below measures real CharacterController movement and production organ casts.
public static class DreamAppendageRuntimeChecks
{
    [Serializable] public sealed class Evidence
    {
        public int seed, proposalSeed, controlTrials, accepted, rejected, actualUses, probes, frames;
        public float elapsedSeconds, actualDistance, baselineReward, enabledReward;
        public string status;
        public DreamCellBodyGenome before, proposed, after;
        public List<DreamCellBodyGenome> motion = new List<DreamCellBodyGenome>();
        [NonSerialized] public List<Vector3[]> motionPositions = new List<Vector3[]>();
        [NonSerialized] public Vector3[] afterPositions;
    }
    public static Evidence LastEvidence { get; private set; }
    public static void RunAll()
    {
        ValidateMatchedLearning(); ValidatePauseAndRestore(); ValidateStateOnlyApply(); ValidateContextResetPreservation(); ValidateFrequentEvolutionAction();
        Evidence result = RunPhysicalTrial();
        if (result.accepted < 2 || result.actualUses < 4 || result.status != "Retained")
            throw new InvalidOperationException("Physical appendage did not establish replicated benefit: status=" + result.status + " accepted=" + result.accepted + " uses=" + result.actualUses + " probes=" + result.probes + " trials=" + result.controlTrials + " baseline=" + result.baselineReward + " candidate=" + result.enabledReward);
        Debug.Log("DREAM_APPENDAGE_RUNTIME_PASS: probes=" + result.probes + " uses=" + result.actualUses +
            " accepted=" + result.accepted + " rejected=" + result.rejected + " distance=" + result.actualDistance +
            " disabled=" + result.baselineReward + " enabled=" + result.enabledReward);
    }

    private static DreamCellAppendage NewLimb() => new DreamCellAppendage {
        id = 1, state = DreamAppendageState.Trial, championGain = 0f,
        championBend = .25f, evaluation = new DreamAppendageTrial() };
    private static void Feed(DreamCellAppendage limb, bool useful, bool effect, int experiments)
    {
        int target = limb.controlTrials + experiments;
        for (int tick = 0; tick < 20000 && limb.controlTrials < target && limb.state != DreamAppendageState.Rejected; tick++) {
            bool enabled = DreamAppendageLearning.ActiveControl(limb, true).x > .001f;
            DreamAppendageLearning.RecordOutcome(limb, .02f, enabled && useful ? .12f : .1f,
                .003f, enabled && effect, 11, 3, true);
        }
    }
    private static void ValidateMatchedLearning()
    {
        DreamCellAppendage neverUsed = NewLimb(); Feed(neverUsed, true, false, 8);
        Check(neverUsed.state == DreamAppendageState.Rejected && neverUsed.actualUses == 0, "Elapsed time invented organ use.");
        DreamCellAppendage unhelpful = NewLimb(); Feed(unhelpful, false, true, 8);
        Check(unhelpful.state == DreamAppendageState.Rejected && unhelpful.controlAccepted == 0, "Flat outcomes promoted a controller.");
        DreamCellAppendage useful = NewLimb(); Feed(useful, true, true, 1);
        Check(useful.state == DreamAppendageState.Trial && useful.controlAccepted == 1, "One comparison prematurely retained structure.");
        float champion = useful.championGain;
        Feed(useful, true, true, 1);
        Check(useful.state == DreamAppendageState.Retained && useful.controlAccepted == 2 && useful.actualUses >= 4 &&
            useful.championGain == champion, "Independent disabled-vs-champion replication failed.");
        string accepted = useful.championGain + "/" + useful.championPhase + "/" + useful.championBend;
        Feed(useful, false, true, 2);
        Check(useful.state == DreamAppendageState.Retained && accepted == useful.championGain + "/" + useful.championPhase + "/" + useful.championBend,
            "Failed controller refinement overwrote the proven champion.");
    }
    private static void ValidatePauseAndRestore()
    {
        DreamCellAppendage limb = NewLimb();
        for (int i = 0; i < 41; i++) DreamAppendageLearning.RecordOutcome(limb, .02f, .1f, .003f, true, 9, 3, true);
        string snapshot = JsonUtility.ToJson(limb);
        for (int i = 0; i < 200; i++) DreamAppendageLearning.RecordOutcome(limb, .02f, 1f, .01f, true, 9, 3, false);
        Check(snapshot == JsonUtility.ToJson(limb), "Paused organ learned or advanced a trial.");
        DreamCellAppendage resumed = JsonUtility.FromJson<DreamCellAppendage>(snapshot);
        Feed(limb, true, true, 2); Feed(resumed, true, true, 2);
        Check(JsonUtility.ToJson(limb) == JsonUtility.ToJson(resumed), "Mid-trial JSON did not resume exactly.");
        DreamCellAppendage changed = NewLimb();
        for (int i = 0; i < 15; i++) DreamAppendageLearning.RecordOutcome(changed, .02f, .1f, .003f, true, 1, 3, true);
        DreamAppendageLearning.RecordOutcome(changed, .02f, .1f, .003f, true, 2, 3, true);
        Check(changed.evaluation.phase == 0 && changed.evaluation.elapsed < .03f && changed.rejectedControls == 0,
            "Unmatched action was scored as success or failure.");
    }
    private static void ValidateStateOnlyApply()
    {
        DreamCellBodyGenome body = Mature(137);
        var network = new DreamCellNetwork(body);
        DreamCellBodyGenome state = network.Capture(); state.trials += 3; state.adaptation.feedbackSamples = 17;
        network.ApplyGenome(state, false);
        Check(network.Genome.trials == state.trials && network.Genome.adaptation.feedbackSamples == 17, "State-only apply was skipped.");
        DreamCellBodyGenome snapshot = network.Capture();
        for (int i = 0; i < 8; i++) network.RecordAppendageFeedback(.02f, .1f, .002f, 0f, true, 1, true);
        network.ApplyGenome(snapshot, true);
        Check(network.Genome.adaptation.feedbackSamples > snapshot.adaptation.feedbackSamples, "Stale apply erased new environmental learning.");
        network.ApplyGenome(snapshot, false);
        Check(JsonUtility.ToJson(snapshot) == JsonUtility.ToJson(network.Capture()), "Explicit rollback merged live learning.");
    }

    private static void ValidateContextResetPreservation()
    {
        DreamCellBodyGenome body = Mature(137);
        for (int sample = 0; sample < 10; sample++)
            DreamAppendageLearning.ObserveEnvironment(body, .1f, 0f, .1f, true, 0f, true, 0f, true);
        for (int attempt = 0; attempt < 10 && !body.adaptation.pending.active; attempt++)
            DreamCellBodyEvolution.TryEvolve(body, 812 + attempt);
        Check(body.adaptation.pending.active, "Context preservation fixture lacks a pending organ.");
        var network = new DreamCellNetwork(body);
        network.Step(new DreamNeuralSenses { hasWaypoint = true, visible = true, grounded = true }, Vector4.zero, .02f);
        for (int frame = 0; frame < 15; frame++) network.RecordAppendageFeedback(.02f, .1f, .003f, 0f, false, 11, true);
        DreamCellBodyGenome older = network.Capture();
        network.RecordAppendageFeedback(.02f, .1f, .003f, 0f, false, 12, true);
        DreamAppendageTrial reset = DreamAppendageLearning.CloneTrial(network.Genome.adaptation.appendages[0].evaluation);
        Check(reset.actionSignature == 12 && reset.elapsed < .03f, "New action did not invalidate old comparison.");
        network.ApplyGenome(older, true);
        Check(JsonUtility.ToJson(reset) == JsonUtility.ToJson(network.Genome.adaptation.appendages[0].evaluation),
            "A stale snapshot resurrected a comparison canceled by newer context.");
        network.ApplyGenome(older, false);
        Check(JsonUtility.ToJson(older) == JsonUtility.ToJson(network.Capture()), "Explicit rollback unexpectedly retained a later context reset.");
    }

    private static void ValidateFrequentEvolutionAction()
    {
        DreamCellBodyGenome body = Mature(137);
        for (int sample = 0; sample < 10; sample++)
            DreamAppendageLearning.ObserveEnvironment(body, .1f, 0f, .1f, true, 0f, true, 0f, true);
        for (int attempt = 0; attempt < 10 && !body.adaptation.pending.active; attempt++)
            DreamCellBodyEvolution.TryEvolve(body, 812 + attempt);
        Check(body.adaptation.pending.active, "Action-duration fixture lacks a pending organ.");
        var root = new GameObject("Frequent evolution action regression") { hideFlags = HideFlags.HideAndDontSave };
        root.transform.position = new Vector3(750f, 20f, -750f);
        try {
            var ground = new GameObject("Contact floor"); ground.transform.SetParent(root.transform, false);
            ground.transform.localPosition = Vector3.down * .05f;
            ground.AddComponent<BoxCollider>().size = new Vector3(3f, .1f, 3f);
            var actor = new GameObject("Real production agent"); actor.transform.SetParent(root.transform, false);
            DreamMonsterAgent agent = actor.AddComponent<DreamMonsterAgent>();
            DreamMotionLibrary library = DreamMotionEvolution.CreateDefault(43);
            foreach (DreamMotionGenome action in library.actions) action.holdSeconds = 2f;
            agent.Initialize(new DreamCreatureMorphology { cellBody = body }, library, root.transform.position + Vector3.up * .003f, 19);
            agent.enabled = false; agent.LearningEnabled = false; Physics.SyncTransforms();
            int performed = agent.CaptureMotionLibrary().actionsPerformed;
            for (int frame = 0; frame < 134; frame++) {
                agent.Tick(.02f, agent.Position, false, agent.Position + Vector3.forward * 8f, false);
                if (frame % 15 == 14) {
                    DreamCreatureMorphology proposal = agent.CaptureMorphology(); proposal.cellBody.trials++;
                    Check(agent.ApplyEvolution(proposal, agent.CaptureMotionLibrary()), "Frequent state update failed.");
                }
            }
            Check(agent.CaptureMotionLibrary().actionsPerformed == performed,
                "Frequent evolution truncated the action before one matched organ experiment could complete.");
            for (int frame = 0; frame < 15; frame++) agent.Tick(.02f, agent.Position, false, agent.Position, false);
            Check(agent.CaptureMotionLibrary().actionsPerformed > performed, "Organ testing held behavior indefinitely.");
        } finally { root.SetActive(false); UnityEngine.Object.DestroyImmediate(root); }
    }

    public static Evidence RunPhysicalTrial()
    {
        const float dt = .02f;
        var result = new Evidence { seed = 137 };
        var root = new GameObject("Isolated appendage physical learning fixture") { hideFlags = HideFlags.HideAndDontSave };
        root.transform.position = new Vector3(720f, 20f, -720f);
        try {
            var floor = new GameObject("Real contact floor"); floor.transform.SetParent(root.transform, false);
            floor.transform.localPosition = new Vector3(0f, -.1f, 18f);
            floor.AddComponent<BoxCollider>().size = new Vector3(5f, .2f, 50f);
            var wall = new GameObject("Observation wall"); wall.transform.SetParent(root.transform, false);
            wall.transform.localPosition = new Vector3(0f, .5f, .45f);
            wall.AddComponent<BoxCollider>().size = new Vector3(2f, 1f, .1f);
            var actor = new GameObject("Production cell network and real capsule") { layer = 2 };
            actor.transform.SetParent(root.transform, false); actor.transform.localPosition = new Vector3(0f, .003f, 0f);
            var controller = actor.AddComponent<CharacterController>(); controller.radius = .245f; controller.height = .98f;
            controller.center = Vector3.up * .49f; controller.skinWidth = .001f; controller.minMoveDistance = 0f; controller.stepOffset = .08f;
            var network = new DreamCellNetwork(Mature(result.seed));
            Physics.SyncTransforms();
            // Environmental memory comes from measured blocked movement. This is
            // deliberately a support-organ fixture; seed selection controls which
            // proposal is exercised and never edits its controller or success state.
            for (int frame = 0; frame < 150; frame++) Advance(network, actor.transform, controller, dt, true, out _);
            result.before = network.Capture();
            DreamCellBodyGenome proposal = null;
            for (int seed = 100; seed < 300 && proposal == null; seed++) {
                DreamCellBodyGenome candidate = network.Capture();
                if (DreamCellBodyEvolution.TryEvolve(candidate, seed) && candidate.adaptation.pending.active &&
                    candidate.adaptation.appendages[0].purpose == DreamAppendagePurpose.Support) { proposal = candidate; result.proposalSeed = seed; }
            }
            Check(proposal != null, "No support proposal was generated from real obstacle observations.");
            result.proposed = DreamCellBodyEvolution.Clone(proposal); network.ApplyGenome(proposal, false);
            wall.SetActive(false); Physics.SyncTransforms();
            for (int frame = 0; frame < 6000; frame++) {
                Advance(network, actor.transform, controller, dt, true, out float distance);
                result.actualDistance += distance; result.frames++;
                DreamCellAppendage limb = network.Genome.adaptation.appendages[0];
                if (limb.state == DreamAppendageState.Retained || limb.state == DreamAppendageState.Rejected) break;
            }
            DreamCellAppendage trained = network.Genome.adaptation.appendages[0];
            result.controlTrials = trained.controlTrials; result.accepted = trained.controlAccepted;
            result.rejected = trained.rejectedControls; result.actualUses = trained.actualUses;
            result.probes = network.AppendageProbeCount; result.elapsedSeconds = result.frames * dt;
            result.baselineReward = trained.controlBaseline; result.enabledReward = trained.controlReward;
            result.status = trained.state.ToString(); result.after = network.Capture();
            result.afterPositions = (Vector3[])network.Positions.Clone();
            // Footage is the actual post-trial moving controller. Learning is paused
            // so these pictures cannot change the reported trial outcome.
            for (int frame = 0; frame < 12; frame++) {
                for (int tick = 0; tick < 5; tick++) Advance(network, actor.transform, controller, dt, false, out _);
                result.motion.Add(network.Capture());
                result.motionPositions.Add((Vector3[])network.Positions.Clone());
            }
            Check(DreamCellBodyEvolution.IsValid(result.after), "Physical learning produced an invalid saved body.");
            LastEvidence = result; return result;
        } finally { root.SetActive(false); UnityEngine.Object.DestroyImmediate(root); }
    }
    private static void Advance(DreamCellNetwork network, Transform body, CharacterController controller, float dt, bool learn, out float distance)
    {
        var senses = new DreamNeuralSenses { visible = true, hasWaypoint = true, grounded = true, distance = 5f, speed = .23f };
        network.Step(senses, new Vector4(0f, .15f, 0f, .12f), dt, learn);
        network.ProbeAppendages(body, dt);
        Vector3 before = body.position;
        CollisionFlags flags = controller.Move((body.forward * (.23f * network.AppendageSpeedMultiplier) + Vector3.down * .08f) * dt);
        Vector3 moved = Vector3.ProjectOnPlane(body.position - before, Vector3.up); distance = moved.magnitude;
        network.SetLocomotion(distance, distance / dt, dt, true);
        bool blocked = (flags & CollisionFlags.Sides) != 0;
        float reward = Vector3.Dot(moved, body.forward) / dt * .75f - (blocked ? .6f : 0f) - .025f;
        network.RecordAppendageFeedback(dt, reward, distance, 0f, blocked, 41, learn);
    }
    private static DreamCellBodyGenome Mature(int seed)
    {
        DreamCellBodyGenome body = DreamCellBodyEvolution.Create(seed);
        for (int attempt = 0; body.maturity < .999f && attempt < 100; attempt++)
            DreamCellBodyEvolution.TryEvolve(body, unchecked(seed * 31 + attempt * 7919));
        Check(body.maturity >= .999f && DreamCellBodyEvolution.IsValid(body), "Mature physical fixture failed.");
        return body;
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
#endif
