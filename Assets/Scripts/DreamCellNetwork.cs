using System;
using System.Collections.Generic;
using UnityEngine;

// A sparse, physically local recurrent nervous system. Each update is O(cells +
// links), with no tick-time allocations. Learning is called only with measured
// gameplay outcomes; growth never randomizes previously learned synapses.
public sealed partial class DreamCellNetwork
{
    public const float SignalInterval = 1f / 12f;
    public DreamCellBodyGenome Genome { get; private set; }
    public Vector3[] Positions { get; private set; }
    public float[] Activity { get; private set; }
    public float[] Radii { get; private set; }
    public int CellCount => Genome.cells.Count;
    public Vector4 MotorOutput { get; private set; }
    private float[] sums, next;
    private int[] from, to, neighbors;
    private bool allowLearning, flying;
    private Vector4 motorIntent;
    private DreamNeuralSenses latestSenses;
    private readonly Vector3[] bindFeet = new Vector3[4];
    private readonly Vector3[] contactFeet = new Vector3[4];
    private readonly LimbPose[] limbs = new LimbPose[4];
    private readonly Quaternion[] armRotations = new Quaternion[2];
    private Quaternion headRotation, torsoRotation;
    private Vector3 headPivot, torsoPivot;
    private float bodyBob, shapeElapsed;
    public float GaitPhase => Genome.gaitPhase;
    public float PosePhase => Genome.gaitPhase;
    public float WalkingAmount => Genome.walkingAmount;
    // Three gait cycles per second remain readable with the bounded 20 Hz mesh.
    public float MaximumReadableSpeed => Stride() * 2f / .62f * 3f / (1f + MotorOutput.x * .06f);
    public float MaximumFootLift { get; private set; }
    public Vector3 MouthPosition { get; private set; }

    private struct LimbPose
    {
        public Vector3 bindHip, bindKnee, bindFoot, hip, knee, foot;
        public Quaternion upperRotation, lowerRotation;
    }

    public DreamCellNetwork(DreamCellBodyGenome genome) { ApplyGenome(genome, false); }

    public void ApplyGenome(DreamCellBodyGenome candidate, bool preserveLearning = true)
    {
        DreamCellBodyGenome replacement = DreamCellBodyEvolution.Clone(candidate);
        if (replacement == null) throw new ArgumentException("Invalid cell nervous system.", nameof(candidate));
        if (replacement.version < 3) DreamCellBodyEvolution.UpgradeLegacy(replacement, replacement.anatomy);
        if (preserveLearning && Genome != null) {
            replacement.gaitPhase = Genome.gaitPhase;
            replacement.walkingAmount = Genome.walkingAmount;
            replacement.headYaw = Genome.headYaw;
        }
        if (preserveLearning && Genome != null &&
            (Genome.learningUpdates > replacement.learningUpdates || Genome.signalSteps > replacement.signalSteps)) {
            bool preserveWeights = Genome.learningUpdates > replacement.learningUpdates;
            bool preserveActivity = Genome.signalSteps > replacement.signalSteps;
            var oldCells = new Dictionary<int, DreamCell>(Genome.cells.Count);
            var oldLinks = new Dictionary<ulong, DreamCellLink>(Genome.links.Count);
            foreach (DreamCell cell in Genome.cells) oldCells.Add(cell.id, cell);
            foreach (DreamCellLink edge in Genome.links) oldLinks.Add(DreamCellBodyEvolution.Pair(edge.from, edge.to), edge);
            foreach (DreamCell cell in replacement.cells) if (oldCells.TryGetValue(cell.id, out DreamCell old)) {
                if (preserveWeights) cell.bias = old.bias;
                if (preserveActivity) cell.activity = old.activity;
            }
            foreach (DreamCellLink edge in replacement.links) if (oldLinks.TryGetValue(DreamCellBodyEvolution.Pair(edge.from, edge.to), out DreamCellLink old)) {
                if (preserveWeights) edge.weight = old.weight;
                if (preserveActivity) edge.eligibility = old.eligibility;
            }
            replacement.learningUpdates = Math.Max(replacement.learningUpdates, Genome.learningUpdates);
            if (preserveActivity) { replacement.signalSteps = Genome.signalSteps; replacement.elapsedSignalTime = Genome.elapsedSignalTime; }
        }
        PreserveAppendageLearning(replacement, preserveLearning);
        Genome = replacement;
        int count = Genome.cells.Count;
        Positions = new Vector3[count]; Activity = new float[count]; Radii = new float[count];
        sums = new float[count]; next = new float[count]; neighbors = new int[count];
        from = new int[Genome.links.Count]; to = new int[Genome.links.Count];
        var indices = new Dictionary<int, int>(count);
        for (int i = 0; i < count; i++) {
            DreamCell cell = Genome.cells[i]; indices.Add(cell.id, i);
            Positions[i] = cell.position; Activity[i] = cell.activity; Radii[i] = cell.radius;
        }
        for (int edge = 0; edge < Genome.links.Count; edge++) {
            from[edge] = indices[Genome.links[edge].from]; to[edge] = indices[Genome.links[edge].to];
            neighbors[from[edge]]++; neighbors[to[edge]]++;
        }
        CacheAnatomicalBindings();
        CacheAppendageBindings();
        UpdateMotorsAndShape();
    }

    public void Step(DreamNeuralSenses senses, Vector4 brainMotors, float dt, bool learn = true)
    {
        allowLearning = learn;
        if (!DreamCellBodyEvolution.Range(dt, 0f, .5f) || dt == 0f) return;
        latestSenses = senses;
        motorIntent = brainMotors;
        Genome.elapsedSignalTime = Mathf.Min(.25f, Genome.elapsedSignalTime + dt);
        int budget = 3;
        bool propagated = false;
        while (Genome.elapsedSignalTime >= SignalInterval && budget-- > 0) {
            Genome.elapsedSignalTime -= SignalInterval;
            Propagate(senses, brainMotors, learn);
            propagated = true;
        }
        UpdateMotorReadout();
        float targetYaw = Mathf.Clamp((senses.visible ? senses.bearing * 65f : 0f) + MotorOutput.x * 10f + motorIntent.x * 12f, -38f, 38f);
        Genome.headYaw = Mathf.MoveTowards(Genome.headYaw, targetYaw, dt * 75f);
        if (propagated) UpdateShape();
    }

    // Call only after CharacterController.Move, using its measured displacement.
    // A blocked intent cannot advance a walking cycle or make feet run in place.
    public void SetLocomotion(float travelledDistance, float speed, float dt, bool grounded, bool flying = false)
    {
        if (!DreamCellBodyEvolution.Range(dt, 0f, .5f) || dt == 0f ||
            !DreamCellBodyEvolution.Range(travelledDistance, 0f, 10f) || !DreamCellBodyEvolution.Range(speed, 0f, 100f)) return;
        this.flying = flying;
        bool moving = grounded && !flying && travelledDistance > .00002f && speed > .006f;
        float desiredAmount = moving ? Mathf.Clamp01(speed / .14f) : 0f;
        Genome.walkingAmount = Mathf.MoveTowards(Genome.walkingAmount, desiredAmount, dt * (moving ? 5f : 8f));
        if (moving) {
            float stride = Stride();
            float cycleDistance = stride * 2f / .62f;
            Genome.gaitPhase = Mathf.Repeat(Genome.gaitPhase + travelledDistance / cycleDistance * (1f + MotorOutput.x * .06f), 1f);
        }
        shapeElapsed += dt;
        if (shapeElapsed >= .05f) { shapeElapsed %= .05f; UpdateShape(); }
    }

    public void CopyPoseContext(DreamCellNetwork previous)
    {
        if (previous == null) return;
        flying = previous.flying; motorIntent = previous.motorIntent; latestSenses = previous.latestSenses;
        UpdateShape();
    }

    // Reward-modulated Hebbian eligibility: only connections participating in the
    // observed action receive credit or blame. Calling Step alone cannot train them.
    public bool ApplyReward(float actualReward, float seconds = 1f)
    {
        if (!allowLearning || !DreamCellBodyEvolution.Range(actualReward, -100f, 100f) ||
            !DreamCellBodyEvolution.Range(seconds, 0f, 30f) || Mathf.Abs(actualReward) < .00001f || seconds <= 0f) return false;
        float scale = Mathf.Clamp(actualReward, -1f, 1f) * Mathf.Clamp(seconds, .1f, 2f) * .16f;
        bool changed = false;
        foreach (DreamCellLink edge in Genome.links) {
            float change = Mathf.Clamp(scale * edge.eligibility, -.025f, .025f);
            float weight = Mathf.Clamp(edge.weight + change, -1.5f, 1.5f);
            if (Mathf.Abs(weight - edge.weight) > .00000001f) { edge.weight = weight; changed = true; }
            // An outcome consumes the trace; a later outcome cannot reuse full credit.
            edge.eligibility *= .35f;
        }
        if (changed) Genome.learningUpdates = DreamCellBodyEvolution.Increment(Genome.learningUpdates);
        return changed;
    }

    public DreamCellBodyGenome Capture() => DreamCellBodyEvolution.Clone(Genome);

    private void Propagate(DreamNeuralSenses senses, Vector4 brainMotors, bool learn)
    {
        for (int i = 0; i < CellCount; i++) sums[i] = 0f;
        for (int edge = 0; edge < Genome.links.Count; edge++) {
            float weight = Genome.links[edge].weight;
            sums[from[edge]] += Activity[to[edge]] * weight;
            sums[to[edge]] += Activity[from[edge]] * weight;
        }
        for (int i = 0; i < CellCount; i++) {
            DreamCell cell = Genome.cells[i];
            float sensory = cell.sensoryChannel < 0 ? 0f : Sense(senses, cell.sensoryChannel) * .9f;
            // Sparse descending motor terminals, not a broadcast into every cell.
            float motor = cell.id % 7 == 0 ? SafeMotor(brainMotors[cell.motorChannel]) * .65f : 0f;
            float propagated = sums[i] / Mathf.Max(1f, Mathf.Sqrt(neighbors[i])) * 1.3f;
            float target = (float)Math.Tanh(cell.bias + sensory + motor + propagated);
            next[i] = Mathf.Lerp(Activity[i], target, .48f);
        }
        if (learn) for (int edge = 0; edge < Genome.links.Count; edge++) {
            int a = from[edge], b = to[edge];
            float correlation = (Activity[a] * next[b] + Activity[b] * next[a]) * .5f;
            float derivative = 1f - (next[a] * next[a] + next[b] * next[b]) * .5f;
            DreamCellLink link = Genome.links[edge];
            link.eligibility = Mathf.Clamp(link.eligibility * .90f + correlation * derivative * .10f, -1f, 1f);
        }
        for (int i = 0; i < CellCount; i++) { Activity[i] = next[i]; Genome.cells[i].activity = next[i]; }
        Genome.signalSteps = DreamCellBodyEvolution.Increment(Genome.signalSteps);
    }

    private void UpdateMotorsAndShape() { UpdateMotorReadout(); UpdateShape(); }

    private void UpdateMotorReadout()
    {
        Vector4 totals = Vector4.zero, counts = Vector4.zero;
        for (int i = 0; i < CellCount; i++) {
            DreamCell cell = Genome.cells[i];
            totals[cell.motorChannel] += Activity[i]; counts[cell.motorChannel] += 1f;
        }
        MotorOutput = new Vector4(totals.x / Mathf.Max(1f, counts.x), totals.y / Mathf.Max(1f, counts.y),
            totals.z / Mathf.Max(1f, counts.z), totals.w / Mathf.Max(1f, counts.w));
        UpdateAppendageSignals();
    }

    private void CacheAnatomicalBindings()
    {
        var counts = new int[4];
        var soles = new[] { float.MaxValue, float.MaxValue, float.MaxValue, float.MaxValue };
        for (int limb = 0; limb < 4; limb++) bindFeet[limb] = Vector3.zero;
        foreach (DreamCell cell in Genome.cells) {
            int limb = LimbIndex(cell.role);
            if (limb >= 0 && DreamCellAnatomy.IsFoot(cell.role)) {
                bindFeet[limb] += cell.position; counts[limb]++;
                soles[limb] = Mathf.Min(soles[limb], cell.position.y - cell.radius);
            }
        }
        bool quadruped = Genome.anatomy == DreamCreatureBodyKind.Quadruped;
        for (int limb = 0; limb < 4; limb++) {
            DreamCellRole role = LegRole(limb, quadruped);
            Vector3 hip = DreamCellAnatomy.JointPivot(Genome, role);
            bindFeet[limb] = counts[limb] > 0 ? bindFeet[limb] / counts[limb] :
                new Vector3(hip.x * 1.15f, .075f, quadruped ? hip.z * 1.1f : .025f);
            contactFeet[limb] = bindFeet[limb];
            if (counts[limb] > 0) contactFeet[limb].y -= Mathf.Max(0f, soles[limb] - .008f);
            limbs[limb] = new LimbPose { bindHip = hip, bindFoot = bindFeet[limb], bindKnee = Vector3.Lerp(hip, bindFeet[limb], .5f) };
        }
    }

    private float Stride() => (Genome.anatomy == DreamCreatureBodyKind.Quadruped ? .043f : .052f) * (1f + MotorOutput.w * .16f);

    private void PreparePose()
    {
        float walking = Genome.walkingAmount;
        float phase = Genome.gaitPhase * Mathf.PI * 2f;
        bool quadruped = Genome.anatomy == DreamCreatureBodyKind.Quadruped;
        bodyBob = Mathf.Abs(Mathf.Sin(phase)) * .006f * walking;
        torsoPivot = DreamCellAnatomy.JointPivot(Genome, DreamCellRole.Torso);
        headPivot = DreamCellAnatomy.JointPivot(Genome, DreamCellRole.Head);
        torsoRotation = Quaternion.Euler(walking * 3f + MotorOutput.y * 1.5f, 0f, Mathf.Sin(phase) * walking * 1.5f);
        headRotation = Quaternion.Euler(MotorOutput.y * 7f + motorIntent.y * 8f, Genome.headYaw, 0f);
        for (int arm = 0; arm < 2; arm++) {
            float opposite = arm == 0 ? -1f : 1f;
            float swing = Mathf.Sin(phase + MotorOutput.z * .18f) * opposite * walking * (26f + MotorOutput.z * 7f);
            armRotations[arm] = Quaternion.Euler(swing + motorIntent.z * 7f, 0f, opposite * (2f + Mathf.Abs(MotorOutput.z) * 3f));
        }
        MaximumFootLift = 0f;
        int count = quadruped ? 4 : 2;
        for (int limb = 0; limb < count; limb++) {
            LimbPose pose = limbs[limb];
            // Bipeds alternate; quadrupeds use a diagonally coordinated trot.
            float alternate = quadruped ? (limb == 0 || limb == 3 ? 0f : .5f) : limb * .5f;
            float t = Mathf.Repeat(Genome.gaitPhase + alternate + MotorOutput[limb] * .025f, 1f);
            float stride = Stride(), sweep, lift = 0f;
            if (t < .62f) sweep = Mathf.Lerp(stride, -stride, t / .62f);
            else {
                float swing = (t - .62f) / .38f;
                sweep = Mathf.Lerp(-stride, stride, swing * swing * (3f - 2f * swing));
                lift = Mathf.Pow(Mathf.Sin(swing * Mathf.PI), 2f) * (quadruped ? .038f : .052f) * (1f + MotorOutput.y * .16f);
            }
            lift *= walking;
            MaximumFootLift = Mathf.Max(MaximumFootLift, lift);
            pose.hip = pose.bindHip + Vector3.up * bodyBob;
            pose.foot = contactFeet[limb] + new Vector3(0f, lift, sweep * walking);
            Vector3 difference = pose.foot - pose.hip;
            // At rest the limbs stand almost straight. Four-foot bodies retain a
            // modest elbow/hock bend while walking instead of crossing at the belly.
            float bendRatio = Mathf.Lerp(.5005f, quadruped ? .518f : .54f, walking);
            float boneLength = Vector3.Distance(pose.bindHip, contactFeet[limb]) * bendRatio;
            float reach = Mathf.Clamp(difference.magnitude, .03f, boneLength * 2f - .0001f);
            Vector3 axis = difference.sqrMagnitude > .000001f ? difference.normalized : Vector3.down;
            float along = reach * .5f;
            float bend = Mathf.Sqrt(Mathf.Max(0f, boneLength * boneLength - along * along));
            Vector3 forwardKnee = quadruped && limb < 2 ? Vector3.back : Vector3.forward;
            Vector3 bendAxis = Vector3.ProjectOnPlane(forwardKnee, axis).normalized;
            pose.knee = pose.hip + axis * along + bendAxis * bend;
            pose.upperRotation = Quaternion.FromToRotation(pose.bindKnee - pose.bindHip, pose.knee - pose.hip);
            pose.lowerRotation = Quaternion.FromToRotation(pose.bindFoot - pose.bindKnee, pose.foot - pose.knee);
            limbs[limb] = pose;
        }
    }

    private void UpdateShape()
    {
        PreparePose();
        PrepareAppendagePose();
        float maturity = Mathf.SmoothStep(0f, 1f, Genome.maturity);
        float articulation = maturity * maturity;
        Vector3 mouth = Vector3.zero; int mouthCount = 0;
        for (int i = 0; i < CellCount; i++) {
            DreamCell cell = Genome.cells[i];
            Vector3 developed = DreamCellAnatomy.DevelopmentPosition(Genome, cell);
            Vector3 posed = cell.appendageId == 0 ? PoseCell(cell) : PoseAppendageCell(cell);
            // Embryonic matter unfolds into its inherited anatomy; locomotion gains
            // coordinated joints as maturity rises, never a humanoid mesh overlay.
            Vector3 position = developed + (posed - cell.position) * articulation;
            if (cell.appendageId == 0 && (cell.role == DreamCellRole.Torso || cell.role == DreamCellRole.Neck)) {
                Vector3 radial = new Vector3(cell.position.x, 0f, cell.position.z).normalized;
                position += radial * (Activity[i] * .0016f * maturity);
            }
            Positions[i] = ClampVisibleEnvelope(position, cell.radius);
            Radii[i] = cell.radius;
            if (cell.role == DreamCellRole.Muzzle) { mouth += Positions[i]; mouthCount++; }
        }
        MouthPosition = mouthCount > 0 ? mouth / mouthCount : headPivot + new Vector3(0f, .025f, .055f);
    }

    private Vector3 PoseCell(DreamCell cell)
    {
        int limb = LimbIndex(cell.role);
        if (limb >= 0) {
            LimbPose pose = limbs[limb];
            Vector3 animated;
            if (DreamCellAnatomy.IsFoot(cell.role)) animated = pose.foot + cell.position - pose.bindFoot;
            else {
                Vector3 axis = pose.bindFoot - pose.bindHip;
                float t = Vector3.Dot(cell.position - pose.bindHip, axis) / Mathf.Max(.00001f, axis.sqrMagnitude);
                animated = t < .5f ? MapSegment(cell.position, pose.bindHip, pose.bindKnee, pose.hip, pose.knee, pose.upperRotation) :
                    MapSegment(cell.position, pose.bindKnee, pose.bindFoot, pose.knee, pose.foot, pose.lowerRotation);
            }
            return animated;
        }
        if (DreamCellAnatomy.IsArm(cell.role) && cell.role != DreamCellRole.LeftWing && cell.role != DreamCellRole.RightWing) {
            int side = cell.role == DreamCellRole.LeftArm || cell.role == DreamCellRole.LeftHand ? 0 : 1;
            Vector3 shoulder = DreamCellAnatomy.JointPivot(Genome, cell.role);
            return shoulder + armRotations[side] * (cell.position - shoulder) + Vector3.up * bodyBob;
        }
        switch (cell.role) {
            case DreamCellRole.Head: case DreamCellRole.LeftEye: case DreamCellRole.RightEye:
            case DreamCellRole.Muzzle: case DreamCellRole.LeftEar: case DreamCellRole.RightEar:
                return headPivot + headRotation * (cell.position - headPivot) + Vector3.up * bodyBob;
            case DreamCellRole.Neck:
                return Vector3.Lerp(cell.position, headPivot + headRotation * (cell.position - headPivot), .35f) + Vector3.up * bodyBob;
            case DreamCellRole.LeftWing: case DreamCellRole.RightWing:
                float side = cell.role == DreamCellRole.LeftWing ? -1f : 1f;
                Vector3 shoulder = DreamCellAnatomy.JointPivot(Genome, cell.role);
                float beat = flying ? Mathf.Sin((Genome.signalSteps * SignalInterval + Genome.elapsedSignalTime) * 7f) * (24f + MotorOutput.z * 8f) :
                    Mathf.Sin(Genome.gaitPhase * Mathf.PI * 2f) * Genome.walkingAmount * 8f;
                return shoulder + Quaternion.Euler(0f, 0f, side * beat) * (cell.position - shoulder) + Vector3.up * bodyBob;
            case DreamCellRole.Tail:
                Vector3 tail = DreamCellAnatomy.JointPivot(Genome, cell.role);
                return tail + Quaternion.Euler(0f, Mathf.Sin(Genome.gaitPhase * Mathf.PI * 2f) * Genome.walkingAmount * 12f + MotorOutput.x * 8f, 0f) * (cell.position - tail);
            default:
                return torsoPivot + torsoRotation * (cell.position - torsoPivot) + Vector3.up * bodyBob;
        }
    }

    private static Vector3 ClampVisibleEnvelope(Vector3 position, float radius)
    {
        // Gene proposals reserve room for animation. The executed pose may use that
        // reserve, including placing foot soles onto the capsule's ground contact.
        const float r = DreamCellBodyEvolution.CollisionRadius;
        Vector3 axis = new Vector3(0f, Mathf.Clamp(position.y, r, DreamCellBodyEvolution.CollisionHeight - r), 0f);
        return axis + Vector3.ClampMagnitude(position - axis, r - radius - .0005f);
    }

    private static Vector3 MapSegment(Vector3 point, Vector3 bindStart, Vector3 bindEnd, Vector3 start, Vector3 end, Quaternion rotation)
    {
        Vector3 axis = bindEnd - bindStart;
        float along = Vector3.Dot(point - bindStart, axis) / Mathf.Max(.000001f, axis.sqrMagnitude);
        Vector3 radial = point - (bindStart + axis * along);
        return Vector3.LerpUnclamped(start, end, along) + rotation * radial;
    }

    private static int LimbIndex(DreamCellRole role)
    {
        switch (role) {
            case DreamCellRole.LeftLeg: case DreamCellRole.LeftFoot: case DreamCellRole.FrontLeftLeg: case DreamCellRole.FrontLeftFoot: return 0;
            case DreamCellRole.RightLeg: case DreamCellRole.RightFoot: case DreamCellRole.FrontRightLeg: case DreamCellRole.FrontRightFoot: return 1;
            case DreamCellRole.RearLeftLeg: case DreamCellRole.RearLeftFoot: return 2;
            case DreamCellRole.RearRightLeg: case DreamCellRole.RearRightFoot: return 3;
            default: return -1;
        }
    }

    private static DreamCellRole LegRole(int limb, bool quadruped)
    {
        if (!quadruped) return limb == 0 ? DreamCellRole.LeftLeg : DreamCellRole.RightLeg;
        return limb == 0 ? DreamCellRole.FrontLeftLeg : limb == 1 ? DreamCellRole.FrontRightLeg :
            limb == 2 ? DreamCellRole.RearLeftLeg : DreamCellRole.RearRightLeg;
    }

    private static float Sense(DreamNeuralSenses senses, int channel)
    {
        float value;
        switch (channel) {
            case 0: value = senses.visible ? 1f : -1f; break;
            case 1: value = senses.visible ? 1f - senses.distance / 4f : 0f; break;
            case 2: value = senses.stuck; break;
            case 3: value = senses.visible ? senses.bearing : 0f; break;
            case 4: value = senses.speed / 2f; break;
            case 5: value = senses.grounded ? 1f : -1f; break;
            case 6: value = senses.hasWaypoint ? 1f : -1f; break;
            default: value = senses.visible ? senses.playerApproach : 0f; break;
        }
        return DreamCellBodyEvolution.Finite(value) ? Mathf.Clamp(value, -1f, 1f) : 0f;
    }

    private static float SafeMotor(float value) => DreamCellBodyEvolution.Finite(value) ? Mathf.Clamp(value, -1f, 1f) : 0f;
}
