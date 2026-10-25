using System;
using System.Collections.Generic;
using UnityEngine;

public sealed partial class DreamCellNetwork
{
    private struct AppendagePose
    {
        public DreamCellAppendage gene;
        public int parentCell, signalCells;
        public int[] distalCells;
        public Vector3 anchor, knee, tip, priorTip, tipVelocity, control, hitNormal;
        public float signal, contact, roughness, hitAge;
        public Quaternion first, second;
        public bool hasPriorTip;
    }
    private AppendagePose[] appendagePoses = new AppendagePose[0];
    private readonly Dictionary<int, int> appendageIndices = new Dictionary<int, int>();
    private int[] appendageOrder = new int[0];
    private bool[] appendageActed = new bool[0];
    private int selectedAppendage, probeCursor;
    private float appendageProbeTime, lastMeasuredTurn;
    public int AppendageCount => appendagePoses.Length;
    public int TrainedAppendageCount {
        get { int count = 0; foreach (AppendagePose pose in appendagePoses)
            if (pose.gene.state == DreamAppendageState.Retained && pose.gene.controlAccepted >= 2) count++; return count; }
    }
    public int AppendageUseCount {
        get { long count = 0; foreach (AppendagePose pose in appendagePoses) count += pose.gene.actualUses; return (int)Math.Min(int.MaxValue, count); }
    }
    public float AppendageSpeedMultiplier { get; private set; } = 1f;
    public float AppendageSteering { get; private set; }
    public float AppendageTurnMultiplier { get; private set; } = 1f;
    public int AppendageProbeCount { get; private set; }

    private void CacheAppendageBindings()
    {
        int count = Genome.adaptation?.appendages?.Count ?? 0;
        appendagePoses = new AppendagePose[count]; appendageOrder = new int[count]; appendageActed = new bool[count];
        appendageIndices.Clear();
        var cells = new Dictionary<int, int>(CellCount);
        for (int i = 0; i < CellCount; i++) cells.Add(Genome.cells[i].id, i);
        selectedAppendage = 0;
        for (int i = 0; i < count; i++) {
            DreamCellAppendage gene = Genome.adaptation.appendages[i];
            appendageIndices.Add(gene.id, i); appendageOrder[i] = i;
            var distal = new List<int>();
            for (int cell = 0; cell < CellCount; cell++) if (Genome.cells[cell].appendageId == gene.id &&
                Vector3.Dot(Genome.cells[cell].position - gene.pivot, gene.direction) > gene.length * .65f) distal.Add(cell);
            appendagePoses[i] = new AppendagePose { gene = gene, parentCell = cells[gene.parentCellId], hitAge = 10f,
                distalCells = distal.ToArray() };
            if (gene.evaluation != null && gene.evaluation.active) selectedAppendage = i;
        }
        if (Genome.adaptation?.pending != null && Genome.adaptation.pending.active &&
            appendageIndices.TryGetValue(Genome.adaptation.pending.appendageId, out int pending)) selectedAppendage = pending;
        Array.Sort(appendageOrder, (a, b) => appendagePoses[a].gene.id.CompareTo(appendagePoses[b].gene.id));
        probeCursor = 0; appendageProbeTime = 0f;
    }

    private void UpdateAppendageSignals()
    {
        for (int i = 0; i < appendagePoses.Length; i++) { appendagePoses[i].signal = 0f; appendagePoses[i].signalCells = 0; }
        for (int cell = 0; cell < CellCount; cell++) if (appendageIndices.TryGetValue(Genome.cells[cell].appendageId, out int index)) {
            appendagePoses[index].signal += Activity[cell]; appendagePoses[index].signalCells++;
        }
        for (int i = 0; i < appendagePoses.Length; i++) appendagePoses[i].signal /= Mathf.Max(1, appendagePoses[i].signalCells);
    }

    private void PrepareAppendagePose()
    {
        for (int ordered = 0; ordered < appendageOrder.Length; ordered++) {
            int i = appendageOrder[ordered]; AppendagePose pose = appendagePoses[i];
            DreamCellAppendage gene = pose.gene;
            pose.control = DreamAppendageLearning.ActiveControl(gene, i == selectedAppendage);
            DreamCell parent = Genome.cells[pose.parentCell];
            pose.anchor = ClampVisibleEnvelope(parent.appendageId == 0 ? PoseCell(parent) : PoseAppendageCell(parent), parent.radius);
            Vector3 tip = pose.anchor + gene.direction * gene.length;
            float gain = pose.control.x, phase = (Genome.gaitPhase + pose.control.y) * Mathf.PI * 2f;
            float signal = Mathf.Clamp(pose.signal + motorIntent[gene.id % 4] * .35f, -1f, 1f);
            if (gene.purpose == DreamAppendagePurpose.Support) {
                tip.y = Mathf.Lerp(tip.y, .018f, Mathf.Clamp01(gain * 1.45f));
                // A support organ must tuck its contact inside the curved lower
                // capsule. Greater learned extension brings the foot to the floor.
                tip.x *= Mathf.Lerp(1f, .55f, gain); tip.z *= Mathf.Lerp(1f, .55f, gain);
                tip.z += Mathf.Sin(phase + signal * .25f) * .055f * gain * Genome.walkingAmount;
                tip.y += Mathf.Max(0f, Mathf.Cos(phase)) * .03f * gain * Genome.walkingAmount;
            } else if (gene.purpose == DreamAppendagePurpose.Reach || gene.purpose == DreamAppendagePurpose.Sense) {
                tip += new Vector3(signal * .025f, Mathf.Sin(phase) * .012f * Genome.walkingAmount,
                    (.02f + Mathf.Abs(signal) * .025f)) * gain;
            } else {
                tip = pose.anchor + Quaternion.Euler(0f, (Mathf.Sin(phase) * Genome.walkingAmount * 24f + signal * 16f) * gain, 0f) * (tip - pose.anchor);
            }
            pose.tip = ClampVisibleEnvelope(tip, gene.radius);
            Vector3 axis = pose.tip - pose.anchor;
            Vector3 bendAxis = Vector3.Cross(axis.normalized, Vector3.right);
            if (bendAxis.sqrMagnitude < .01f) bendAxis = Vector3.forward;
            pose.knee = (pose.anchor + pose.tip) * .5f + bendAxis.normalized * gene.length * (.04f + pose.control.z * .16f) * gain;
            Vector3 bindKnee = gene.pivot + gene.direction * gene.length * .5f;
            pose.first = Quaternion.FromToRotation(bindKnee - gene.pivot, pose.knee - pose.anchor);
            pose.second = Quaternion.FromToRotation(gene.direction, pose.tip - pose.knee);
            if (pose.hasPriorTip) {
                Vector3 movement = pose.tip - pose.priorTip;
                if (movement.sqrMagnitude > .0000001f) pose.tipVelocity = Vector3.ClampMagnitude(movement / .05f, 2f);
                else pose.tipVelocity = Vector3.MoveTowards(pose.tipVelocity, Vector3.zero, .08f);
            }
            pose.priorTip = pose.tip; pose.hasPriorTip = true;
            appendagePoses[i] = pose;
        }
    }

    private Vector3 PoseAppendageCell(DreamCell cell)
    {
        if (!appendageIndices.TryGetValue(cell.appendageId, out int index)) return cell.position;
        AppendagePose pose = appendagePoses[index]; DreamCellAppendage gene = pose.gene;
        Vector3 bindKnee = gene.pivot + gene.direction * gene.length * .5f;
        Vector3 bindTip = gene.pivot + gene.direction * gene.length;
        float along = Vector3.Dot(cell.position - gene.pivot, gene.direction) / Mathf.Max(.001f, gene.length);
        return along < .5f ? MapSegment(cell.position, gene.pivot, bindKnee, pose.anchor, pose.knee, pose.first) :
            MapSegment(cell.position, bindKnee, bindTip, pose.knee, pose.tip, pose.second);
    }

    // Two casts per 0.1 seconds, independent of cell count. Rays ignore this
    // creature's layer and test the actual loaded colliders at the organ tip.
    public void ProbeAppendages(Transform bodyRoot, float dt)
    {
        if (bodyRoot == null || appendagePoses.Length == 0 || dt <= 0f) return;
        for (int i = 0; i < appendagePoses.Length; i++) appendagePoses[i].hitAge += dt;
        appendageProbeTime -= dt;
        if (appendageProbeTime <= 0f) {
            appendageProbeTime += .1f;
            for (int budget = 0; budget < Math.Min(2, appendagePoses.Length); budget++) {
                int index = probeCursor++ % appendagePoses.Length; AppendagePose pose = appendagePoses[index];
                float scale = Mathf.Max(.001f, Mathf.Abs(bodyRoot.lossyScale.z));
                Vector3 tip = pose.tip; float probeRadius = .009f;
                if (pose.gene.purpose == DreamAppendagePurpose.Support) {
                    float lowest = float.MaxValue;
                    foreach (int cell in pose.distalCells) {
                        float sole = Positions[cell].y - Radii[cell];
                        if (sole < lowest) { lowest = sole; tip = Positions[cell]; probeRadius = Radii[cell]; }
                    }
                }
                Vector3 origin = bodyRoot.TransformPoint(tip);
                Vector3 direction; float length;
                if (pose.gene.purpose == DreamAppendagePurpose.Support) {
                    origin += bodyRoot.up * (.01f * scale); direction = -bodyRoot.up; length = .05f * scale;
                } else {
                    Vector3 local = Vector3.ProjectOnPlane(pose.gene.direction, Vector3.up);
                    direction = bodyRoot.TransformDirection(local.sqrMagnitude > .001f ? local.normalized : Vector3.forward);
                    length = (pose.gene.purpose == DreamAppendagePurpose.Sense ? .30f : .055f) * scale;
                }
                pose.contact = pose.roughness = 0f; pose.hitAge = 0f;
                if (Physics.SphereCast(origin, probeRadius * scale, direction, out RaycastHit hit, length,
                    Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) {
                    bool support = pose.gene.purpose == DreamAppendagePurpose.Support;
                    if (!support || (hit.normal.y > .55f && hit.distance <= .04f * scale)) {
                        pose.contact = 1f; pose.hitNormal = bodyRoot.InverseTransformDirection(hit.normal);
                        pose.roughness = Mathf.Clamp01(1f - hit.normal.y);
                    }
                }
                AppendageProbeCount++; appendagePoses[index] = pose;
            }
        }
        UpdateAppendageActuation();
    }

    private void UpdateAppendageActuation()
    {
        AppendageSpeedMultiplier = AppendageTurnMultiplier = 1f; AppendageSteering = 0f;
        for (int i = 0; i < appendagePoses.Length; i++) {
            AppendagePose pose = appendagePoses[i];
            Vector3 control = DreamAppendageLearning.ActiveControl(pose.gene, i == selectedAppendage);
            float gain = control.x;
            bool contact = pose.contact > .5f && pose.hitAge < .4f;
            bool used = false;
            if (pose.gene.purpose == DreamAppendagePurpose.Support && contact) {
                float push = Mathf.Clamp01(-pose.tipVelocity.z * 3f);
                float traction = gain * push;
                AppendageSpeedMultiplier += traction * .18f;
                used = traction > .015f && Genome.walkingAmount > .1f;
            } else if ((pose.gene.purpose == DreamAppendagePurpose.Reach || pose.gene.purpose == DreamAppendagePurpose.Sense) && contact) {
                float side = Mathf.Abs(pose.hitNormal.x) > .12f ? pose.hitNormal.x : (pose.gene.pivot.x < 0f ? 1f : -1f);
                AppendageSteering += side * gain * .32f;
                AppendageSpeedMultiplier -= gain * .12f;
                used = gain > .02f;
            } else if (pose.gene.purpose == DreamAppendagePurpose.Balance && Mathf.Abs(lastMeasuredTurn) > .03f) {
                float balance = gain * Mathf.Clamp01(pose.tipVelocity.magnitude * 3f);
                AppendageTurnMultiplier += balance * .20f;
                used = balance > .015f;
            }
            appendageActed[i] = used;
        }
        AppendageSpeedMultiplier = Mathf.Clamp(AppendageSpeedMultiplier, .72f, 1.16f);
        AppendageSteering = Mathf.Clamp(AppendageSteering, -.35f, .35f);
        AppendageTurnMultiplier = Mathf.Clamp(AppendageTurnMultiplier, .8f, 1.20f);
    }

    public void RecordAppendageFeedback(float dt, float rewardRate, float travelled, float actualTurn,
        bool obstructed, int actionSignature, bool learning)
    {
        lastMeasuredTurn = actualTurn;
        if (!learning || dt <= 0f || float.IsNaN(rewardRate) || float.IsInfinity(rewardRate)) return;
        float roughness = 0f;
        foreach (AppendagePose pose in appendagePoses) roughness = Mathf.Max(roughness, pose.roughness);
        DreamAppendageLearning.ObserveEnvironment(Genome, dt, rewardRate, travelled / dt,
            obstructed, roughness, latestSenses.visible, latestSenses.playerApproach, true);
        if (appendagePoses.Length == 0 || !latestSenses.hasWaypoint) return;
        int context = (latestSenses.visible ? 1 : 0) | (latestSenses.grounded ? 2 : 0) |
            (latestSenses.playerApproach > .2f ? 4 : latestSenses.playerApproach < -.2f ? 8 : 0);
        selectedAppendage = Mathf.Clamp(selectedAppendage, 0, appendagePoses.Length - 1);
        DreamCellAppendage gene = appendagePoses[selectedAppendage].gene;
        if (gene.state == DreamAppendageState.Rejected) { selectedAppendage = (selectedAppendage + 1) % appendagePoses.Length; return; }
        if (DreamAppendageLearning.RecordOutcome(gene, dt, Mathf.Clamp(rewardRate, -10f, 10f), travelled,
            appendageActed[selectedAppendage], actionSignature, context, true) && gene.state != DreamAppendageState.Trial)
            selectedAppendage = (selectedAppendage + 1) % appendagePoses.Length;
    }

    private void PreserveAppendageLearning(DreamCellBodyGenome replacement, bool preserve)
    {
        if (!preserve || Genome?.adaptation == null || replacement.adaptation == null) return;
        bool newerFeedback = Genome.adaptation.feedbackSamples > replacement.adaptation.feedbackSamples;
        if (newerFeedback) {
            replacement.adaptation.feedbackSamples = Genome.adaptation.feedbackSamples;
            replacement.adaptation.obstruction = Genome.adaptation.obstruction;
            replacement.adaptation.playerPressure = Genome.adaptation.playerPressure;
            replacement.adaptation.visibility = Genome.adaptation.visibility;
            replacement.adaptation.roughness = Genome.adaptation.roughness;
            replacement.adaptation.meanReward = Genome.adaptation.meanReward;
            replacement.adaptation.travelRate = Genome.adaptation.travelRate;
        }
        // A stale structural proposal cannot overwrite a more recent live control
        // experiment. Explicit rollback bypasses this merge entirely.
        foreach (DreamCellAppendage candidate in replacement.adaptation.appendages) {
            DreamCellAppendage live = DreamAdaptiveMorphologyEvolution.Find(Genome, candidate.id);
            if (live == null || candidate.ageTrials != live.ageTrials || candidate.purpose != live.purpose ||
                candidate.pivot != live.pivot || candidate.direction != live.direction || candidate.length != live.length ||
                live.controlSamples < candidate.controlSamples || live.evaluationCount < candidate.evaluationCount) continue;
            // A newer context can reset elapsed to zero without completing a
            // sample. Its cancellation is still newer evidence than an old window.
            if (!newerFeedback && live.controlSamples == candidate.controlSamples &&
                live.evaluationCount == candidate.evaluationCount && live.evaluation.elapsed <= candidate.evaluation.elapsed) continue;
            candidate.evaluation = DreamAppendageLearning.CloneTrial(live.evaluation);
            candidate.evaluationCount = live.evaluationCount; candidate.successCount = live.successCount;
            candidate.controlTrials = live.controlTrials; candidate.controlAccepted = live.controlAccepted;
            candidate.actualUses = live.actualUses; candidate.rejectedControls = live.rejectedControls;
            candidate.baselineReward = live.baselineReward; candidate.totalReward = live.totalReward;
            candidate.controlReward = live.controlReward; candidate.controlBaseline = live.controlBaseline;
            candidate.controlTrial = live.controlTrial; candidate.controlSamples = live.controlSamples;
            candidate.controlGain = live.controlGain; candidate.phaseOffset = live.phaseOffset; candidate.bend = live.bend;
            candidate.championGain = live.championGain; candidate.championPhase = live.championPhase; candidate.championBend = live.championBend;
            candidate.state = live.state;
        }
    }
}
