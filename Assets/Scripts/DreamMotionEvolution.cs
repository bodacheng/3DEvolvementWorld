using System;
using System.Collections.Generic;
using UnityEngine;

public enum DreamCreatureBodyKind { Human, Quadruped, Bird }
public enum DreamMonsterBehavior { Explore, Pause, Listen, Inspect, Approach, Retreat, Avoid, Observe, Forage, Stalk, Circle, Display }

[Serializable]
public sealed class DreamCreatureMorphology
{
    public DreamCreatureBodyKind kind;
    public float bodyRatio = 1f;
    public float limbRatio = 1f;
    public float headRatio = 1f;
    public float widthRatio = 1f;
    public Color bodyColor = new Color(0.29f, 0.27f, 0.24f);
    public Color accentColor = new Color(0.61f, 0.52f, 0.32f);
    public int pattern;
    public int seed;
    public int revision;
    public DreamSurfaceGenome surface;
    public DreamBodyPlan bodyPlan; // Retained for legacy save compatibility.
    public DreamCellBodyGenome cellBody;

    public static DreamCreatureMorphology Sanitize(DreamCreatureMorphology source, bool cloneCells = true)
    {
        source = source ?? new DreamCreatureMorphology();
        return new DreamCreatureMorphology {
            kind = (DreamCreatureBodyKind)Mathf.Clamp((int)source.kind, 0, 2),
            bodyRatio = Bound(source.bodyRatio, .7f, 1.25f),
            limbRatio = Bound(source.limbRatio, .7f, 1.25f),
            headRatio = Bound(source.headRatio, .7f, 1.25f),
            widthRatio = Bound(source.widthRatio, .7f, 1.25f),
            bodyColor = SafeColor(source.bodyColor), accentColor = SafeColor(source.accentColor),
            pattern = source.pattern & 7, seed = source.seed, revision = Mathf.Clamp(source.revision, 0, 1000000),
            surface = DreamSurfaceEvolution.Clone(source.surface), bodyPlan = DreamBodyPlanEvolution.Clone(source.bodyPlan),
            cellBody = cloneCells ? DreamCellBodyEvolution.Clone(source.cellBody) : null
        };
    }
    private static float Bound(float v, float low, float high) => float.IsNaN(v) || float.IsInfinity(v) ? Mathf.Clamp(1f, low, high) : Mathf.Clamp(v, low, high);
    private static Color SafeColor(Color c) => new Color(Bound(c.r, .04f, .9f), Bound(c.g, .04f, .9f), Bound(c.b, .04f, .9f), 1f);
}

// A small, serializable motion language: periodic, smooth poses plus a grounded gait.
// It cannot execute code, change gravity, move a root, or grow an unbounded animation archive.
[Serializable]
public sealed class DreamMotionPose
{
    public float duration = 1.5f;
    public float headYaw;
    public float headPitch;
    public float lean;
    public float armSweep;
    public float crouch;
}

[Serializable]
public sealed class DreamMotionGenome
{
    public int id;
    public int generation;
    public DreamMonsterBehavior behavior;
    public float cadence = 1f;
    public float stride = .09f;
    public float speed = .22f;
    public float footLift = .025f;
    public float holdSeconds = 4f;
    // Action-local motor synapses. Zero preserves legacy motor responses/signatures.
    // These are explored as part of the actual executed action, so its measured
    // contextual outcome determines whether the motor variant is retained/reused.
    public Vector4 neuralGain;
    public Vector4 sensoryGain;
    public Vector4 motorBias;
    public DreamMotionPose[] sequence;
}

[Serializable]
public sealed class DreamMotionLibrary
{
    public int version = 1;
    public List<DreamMotionGenome> actions = new List<DreamMotionGenome>();
    public int trials;
    public int accepted;
    public int rejected;
    public int nextId = 7;
    public float curiosity = .5f;
    public float caution = .5f;
    public int actionsPerformed;
    public int[] performedSignatures = new int[0];
    public DreamNeuralGenome brain;
    public DreamLearningState learning;
}

public struct DreamMotionSample
{
    public float headYaw, headPitch, lean, armSweep, crouch;
}

public static class DreamMotionEvolution
{
    public const int MaximumActions = 24;
    public const float MaximumSpeed = .42f;
    public const float MaximumAcceleration = .65f;
    public const float MaximumHeadSpeed = 90f;
    public const float MaximumHeadAcceleration = 280f;

    public static DreamMotionLibrary CreateDefault(int seed)
    {
        var library = new DreamMotionLibrary { brain = DreamNeuralEvolution.Create(seed), learning = DreamExperienceLearning.Create() };
        for (int i = 0; i < 7; i++)
        {
            float amplitude = i == 2 ? 18f : i == 3 ? 12f : 7f;
            library.actions.Add(new DreamMotionGenome {
                id = i, behavior = (DreamMonsterBehavior)i, cadence = .8f + (i % 3) * .12f,
                stride = .10f, speed = .16f + (i % 2) * .02f, holdSeconds = 3.5f + i * .4f,
                sequence = new[] {
                    new DreamMotionPose { duration = 1.8f, headYaw = -amplitude, headPitch = i == 3 ? 13f : 2f, lean = i == 5 ? -2f : 2f, armSweep = -5f, crouch = i == 3 ? .03f : .005f },
                    new DreamMotionPose { duration = 1.8f, headYaw = amplitude, headPitch = i == 3 ? 6f : -2f, lean = 0f, armSweep = 5f, crouch = .005f }
                }
            });
        }
        library.curiosity = .35f + ((uint)seed % 100) * .003f;
        library.caution = .35f + ((uint)(seed >> 8) % 100) * .003f;
        return library;
    }

    public static DreamMotionLibrary Clone(DreamMotionLibrary source)
    {
        if (source == null || source.version != 1) return CreateDefault(0);
        var result = new DreamMotionLibrary {
            trials = Mathf.Clamp(source.trials, 0, int.MaxValue - 1),
            accepted = Mathf.Clamp(source.accepted, 0, int.MaxValue - 1),
            rejected = Mathf.Clamp(source.rejected, 0, int.MaxValue - 1),
            nextId = Mathf.Clamp(source.nextId, 7, int.MaxValue - 1),
            curiosity = Finite(source.curiosity) ? Mathf.Clamp(source.curiosity, .15f, .85f) : .5f,
            caution = Finite(source.caution) ? Mathf.Clamp(source.caution, .15f, .85f) : .5f,
            actionsPerformed = Mathf.Clamp(source.actionsPerformed, 0, int.MaxValue - 1),
            brain = DreamNeuralEvolution.Clone(source.brain) ?? DreamNeuralEvolution.Create(source.brain != null ? source.brain.seed : 0),
            // Older saves have no learning field. They receive empty bounded memory;
            // valid experience, including held-out transitions, is otherwise cloned intact.
            learning = DreamExperienceLearning.Clone(source.learning)
        };
        result.brain.experienceCount = result.learning.transitions;
        if (source.actions != null)
            foreach (DreamMotionGenome action in source.actions)
                if (result.actions.Count < MaximumActions && IsValid(action)) result.actions.Add(CloneAction(action));
        // Retain a safe action for every behavior when restoring damaged/older archives.
        foreach (DreamMotionGenome baseline in CreateDefault(0).actions)
        {
            bool found = result.actions.Exists(a => a.behavior == baseline.behavior);
            if (!found) {
                if (result.actions.Count == MaximumActions) {
                    for (int i = result.actions.Count - 1; i >= 0; i--) {
                        DreamMonsterBehavior behavior = result.actions[i].behavior;
                        if (result.actions.FindAll(a => a.behavior == behavior).Count > 1) { result.actions.RemoveAt(i); break; }
                    }
                }
                result.actions.Add(baseline);
            }
        }
        var signatures = new List<int>();
        if (source.performedSignatures != null)
            for (int i = 0; i < Math.Min(MaximumActions, source.performedSignatures.Length); i++)
                if (!signatures.Contains(source.performedSignatures[i])) signatures.Add(source.performedSignatures[i]);
        result.performedSignatures = signatures.ToArray();
        return result;
    }

    public static DreamMotionGenome CloneAction(DreamMotionGenome action)
    {
        var copy = new DreamMotionGenome { id = action.id, generation = action.generation, behavior = action.behavior,
            cadence = action.cadence, stride = action.stride, speed = action.speed,
            footLift = action.footLift, holdSeconds = action.holdSeconds,
            neuralGain = action.neuralGain, sensoryGain = action.sensoryGain, motorBias = action.motorBias,
            sequence = new DreamMotionPose[action.sequence.Length] };
        for (int i = 0; i < copy.sequence.Length; i++) {
            DreamMotionPose p = action.sequence[i];
            copy.sequence[i] = new DreamMotionPose { duration = p.duration, headYaw = p.headYaw, headPitch = p.headPitch,
                lean = p.lean, armSweep = p.armSweep, crouch = p.crouch };
        }
        return copy;
    }

    public static bool TryEvolve(DreamMotionLibrary library, int seed)
    {
        if (library == null || library.actions == null || library.actions.Count == 0 || library.actions.Count > MaximumActions) return false;
        library.brain = library.brain ?? DreamNeuralEvolution.Create(seed);
        if (library.learning == null) library.learning = DreamExperienceLearning.Create();
        else if (library.learning.version < DreamExperienceLearning.CurrentVersion) library.learning = DreamExperienceLearning.Clone(library.learning);
        DreamNeuralEvolution.TryEvolve(library.brain, seed, library.learning);
        library.trials = Increment(library.trials);
        var random = new System.Random(unchecked(seed ^ library.trials * 7919));
        DreamMotionGenome parent = library.actions[random.Next(library.actions.Count)];
        // Mutate proven motion more often, without excluding untested alternatives.
        if (random.NextDouble() < .7) {
            for (int i = 0; i < library.actions.Count; i++)
                if (DreamExperienceLearning.RetentionScore(library.learning, library.actions[i]) >
                    DreamExperienceLearning.RetentionScore(library.learning, parent)) parent = library.actions[i];
        }
        if (!IsValid(parent)) { library.rejected = Increment(library.rejected); return false; }
        DreamMotionGenome child = CloneAction(parent);
        child.id = library.nextId;
        child.generation = Math.Min(1000000, child.generation + 1);
        int behaviorCount = DreamNeuralEvolution.AvailableBehaviors(library.brain);
        if (random.NextDouble() < .2) child.behavior = (DreamMonsterBehavior)random.Next(behaviorCount);
        // New behavioral skills gain an executable movement sequence, not just an enum/HUD count.
        for (int behavior = 7; behavior < behaviorCount; behavior++)
            if (!library.actions.Exists(a => (int)a.behavior == behavior)) { child.behavior = (DreamMonsterBehavior)behavior; break; }
        child.cadence += Signed(random) * .16f;
        child.stride += Signed(random) * .018f;
        child.speed += Signed(random) * .045f;
        child.footLift += Signed(random) * .009f;
        child.holdSeconds += Signed(random) * .8f;
        int motorChannel = random.Next(DreamNeuralEvolution.MotorCount);
        child.neuralGain[motorChannel] = Mathf.Clamp(child.neuralGain[motorChannel] + Signed(random) * .5f, -.8f, .8f);
        child.sensoryGain[motorChannel] = Mathf.Clamp(child.sensoryGain[motorChannel] + Signed(random) * .6f, -.8f, .8f);
        child.motorBias[motorChannel] = Mathf.Clamp(child.motorBias[motorChannel] + Signed(random) * .35f, -.5f, .5f);
        if (child.sequence.Length < 5 && random.NextDouble() < .36) {
            var sequence = new DreamMotionPose[child.sequence.Length + 1];
            Array.Copy(child.sequence, sequence, child.sequence.Length);
            DreamMotionPose p = child.sequence[random.Next(child.sequence.Length)];
            sequence[sequence.Length - 1] = new DreamMotionPose { duration = p.duration, headYaw = -p.headYaw,
                headPitch = p.headPitch, lean = -p.lean, armSweep = -p.armSweep, crouch = p.crouch };
            child.sequence = sequence;
        }
        foreach (DreamMotionPose p in child.sequence) {
            p.duration += Signed(random) * .25f; p.headYaw += Signed(random) * 9f;
            p.headPitch += Signed(random) * 5f; p.lean += Signed(random) * 2f;
            p.armSweep += Signed(random) * 5f; p.crouch += Signed(random) * .012f;
        }
        // Rejection, not clamping, keeps failed proposals out of live poses.
        int signature = Signature(child);
        if (!IsValid(child) || library.actions.Exists(a => Signature(a) == signature)) { library.rejected = Increment(library.rejected); return false; }
        if (library.actions.Count == MaximumActions) {
            // Keep each original behavior and each proven contextual champion. A trial
            // variant can displace an unproven/weak variant, never an established winner.
            var replaceable = new List<int>();
            for (int i = 0; i < library.actions.Count; i++) {
                DreamMonsterBehavior behavior = library.actions[i].behavior;
                if (library.actions[i].generation > 0 && library.actions.FindAll(a => a.behavior == behavior).Count > 1 &&
                    !IsContextChampion(library, library.actions[i])) replaceable.Add(i);
            }
            if (replaceable.Count == 0) { library.rejected = Increment(library.rejected); return false; }
            int worst = replaceable[0];
            foreach (int index in replaceable)
                if (DreamExperienceLearning.RetentionScore(library.learning, library.actions[index]) <
                    DreamExperienceLearning.RetentionScore(library.learning, library.actions[worst])) worst = index;
            library.actions.RemoveAt(worst);
        }
        library.actions.Add(child);
        library.nextId = library.nextId == int.MaxValue - 1 ? 7 : library.nextId + 1;
        library.accepted = Increment(library.accepted);
        return true;
    }

    private static bool IsContextChampion(DreamMotionLibrary library, DreamMotionGenome action)
    {
        DreamMotionOutcome outcome = DreamExperienceLearning.FindOutcome(library.learning, Signature(action));
        if (outcome == null) return false;
        for (int state = 0; state < DreamExperienceLearning.StateCount; state++) {
            if (outcome.stateVisits[state] < 3 || outcome.stateRewards[state] <= 0f) continue;
            // Legacy positive evidence with an expired replay window remains worth
            // keeping, but cannot be fairly ranked until its duration is observed again.
            if (outcome.stateRateVisits[state] == 0) return true;
            float mean = DreamExperienceLearning.MotionContextRate(outcome, state); bool best = mean > 0f;
            foreach (DreamMotionGenome other in library.actions) {
                if (other == action || other.behavior != action.behavior) continue;
                DreamMotionOutcome comparison = DreamExperienceLearning.FindOutcome(library.learning, Signature(other));
                if (comparison != null && comparison.stateVisits[state] >= 3 &&
                    DreamExperienceLearning.MotionContextRate(comparison, state) > mean + .001f) { best = false; break; }
            }
            if (best) return true;
        }
        return false;
    }

    public static bool IsMovingBehavior(DreamMonsterBehavior behavior) => behavior == DreamMonsterBehavior.Explore ||
        behavior == DreamMonsterBehavior.Approach || behavior == DreamMonsterBehavior.Retreat || behavior == DreamMonsterBehavior.Avoid ||
        behavior == DreamMonsterBehavior.Forage || behavior == DreamMonsterBehavior.Stalk || behavior == DreamMonsterBehavior.Circle;

    public static bool IsValid(DreamMotionGenome action)
    {
        if (action == null || action.sequence == null || action.sequence.Length < 2 || action.sequence.Length > 5 ||
            (int)action.behavior < 0 || (int)action.behavior >= DreamNeuralEvolution.BehaviorCount || action.generation < 0 ||
            !Range(action.cadence, .55f, 1.6f) || !Range(action.stride, .055f, .14f) ||
            !Range(action.speed, .10f, MaximumSpeed) || action.speed > action.stride * action.cadence * 2.35f ||
            !Range(action.footLift, .012f, .05f) || !Range(action.holdSeconds, 2f, 12f)) return false;
        for (int motor = 0; motor < DreamNeuralEvolution.MotorCount; motor++)
            if (!Range(action.neuralGain[motor], -.8f, .8f) || !Range(action.sensoryGain[motor], -.8f, .8f) ||
                !Range(action.motorBias[motor], -.5f, .5f)) return false;
        float energy = 0f, total = 0f;
        for (int i = 0; i < action.sequence.Length; i++) {
            DreamMotionPose p = action.sequence[i], next = action.sequence[(i + 1) % action.sequence.Length];
            if (p == null || next == null || !Range(p.duration, .9f, 3.6f) || !Range(p.headYaw, -38f, 38f) ||
                !Range(p.headPitch, -20f, 26f) || !Range(p.lean, -7f, 7f) || !Range(p.armSweep, -24f, 24f) ||
                !Range(p.crouch, 0f, .075f)) return false;
            // Quintic interpolation has zero velocity AND acceleration at every boundary.
            // Its analytic derivative maxima bound every in-between pose, including wrap-around.
            float headDelta = Mathf.Max(Mathf.Abs(p.headYaw - next.headYaw), Mathf.Abs(p.headPitch - next.headPitch));
            if (headDelta * 1.875f / p.duration > MaximumHeadSpeed ||
                headDelta * 5.774f / (p.duration * p.duration) > MaximumHeadAcceleration ||
                Mathf.Abs(p.lean - next.lean) * 1.875f / p.duration > 24f ||
                Mathf.Abs(p.armSweep - next.armSweep) * 1.875f / p.duration > 65f ||
                Mathf.Abs(p.crouch - next.crouch) * 5.774f / (p.duration * p.duration) > .65f) return false;
            energy += (headDelta * headDelta * .00015f + Mathf.Pow(p.armSweep - next.armSweep, 2) * .0003f) / p.duration;
            total += p.duration;
        }
        // Grounded pendular swing: lift acceleration is bounded below local gravity.
        float swingRate = Mathf.Clamp(action.cadence * 3.2f, 2.2f, 4.5f);
        return energy / total < 1.4f && action.footLift * 2f * Mathf.PI * Mathf.PI * swingRate * swingRate < 8.5f;
    }

    public static DreamMotionSample Evaluate(DreamMotionGenome action, float time)
    {
        if (action == null || action.sequence == null || action.sequence.Length < 2) return default;
        float duration = 0f;
        foreach (DreamMotionPose p in action.sequence) duration += p.duration;
        float t = Mathf.Repeat(time, duration);
        int index = 0;
        while (index < action.sequence.Length - 1 && t > action.sequence[index].duration) t -= action.sequence[index++].duration;
        DreamMotionPose a = action.sequence[index], b = action.sequence[(index + 1) % action.sequence.Length];
        float x = Mathf.Clamp01(t / a.duration);
        float blend = x * x * x * (x * (x * 6f - 15f) + 10f);
        return new DreamMotionSample { headYaw = Mathf.Lerp(a.headYaw, b.headYaw, blend),
            headPitch = Mathf.Lerp(a.headPitch, b.headPitch, blend), lean = Mathf.Lerp(a.lean, b.lean, blend),
            armSweep = Mathf.Lerp(a.armSweep, b.armSweep, blend), crouch = Mathf.Lerp(a.crouch, b.crouch, blend) };
    }

    public static float MotorResponse(DreamMotionGenome action, DreamNeuralGenome brain, DreamNeuralSenses senses, int channel)
    {
        float neural = DreamNeuralEvolution.Motor(brain, channel);
        if (action == null) return neural;
        float sensory = channel == 0 ? senses.bearing : channel == 1 ? senses.playerApproach :
            channel == 2 ? Mathf.Clamp01(senses.stuck) : senses.hasWaypoint ? 1f : -1f;
        return Mathf.Clamp(neural * (1f + action.neuralGain[channel]) +
            Mathf.Clamp(sensory, -1f, 1f) * action.sensoryGain[channel] + action.motorBias[channel], -1f, 1f);
    }

    public static int Signature(DreamMotionGenome action)
    {
        if (action == null || action.sequence == null) return 0;
        unchecked {
            int hash = 17 + (int)action.behavior;
            hash = hash * 31 + Mathf.RoundToInt(action.cadence * 100);
            hash = hash * 31 + Mathf.RoundToInt(action.speed * 1000);
            hash = hash * 31 + Mathf.RoundToInt(action.stride * 1000);
            hash = hash * 31 + Mathf.RoundToInt(action.footLift * 10000);
            hash = hash * 31 + Mathf.RoundToInt(action.holdSeconds * 1000);
            foreach (DreamMotionPose p in action.sequence) {
                if (p == null) return 0;
                hash = hash * 31 + Mathf.RoundToInt(p.duration * 100);
                hash = hash * 31 + Mathf.RoundToInt(p.headYaw * 10);
                hash = hash * 31 + Mathf.RoundToInt(p.headPitch * 10);
                hash = hash * 31 + Mathf.RoundToInt(p.lean * 10);
                hash = hash * 31 + Mathf.RoundToInt(p.armSweep * 10);
                hash = hash * 31 + Mathf.RoundToInt(p.crouch * 1000);
            }
            // Existing saved experience stays attached to unchanged legacy actions.
            if (action.neuralGain != Vector4.zero || action.sensoryGain != Vector4.zero || action.motorBias != Vector4.zero)
                for (int motor = 0; motor < DreamNeuralEvolution.MotorCount; motor++) {
                    hash = hash * 31 + Mathf.RoundToInt(action.neuralGain[motor] * 10000);
                    hash = hash * 31 + Mathf.RoundToInt(action.sensoryGain[motor] * 10000);
                    hash = hash * 31 + Mathf.RoundToInt(action.motorBias[motor] * 10000);
                }
            return hash;
        }
    }

    private static int Increment(int value) => value >= int.MaxValue - 1 ? int.MaxValue - 1 : Math.Max(0, value) + 1;
    private static float Signed(System.Random random) => (float)random.NextDouble() * 2f - 1f;
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool Range(float value, float min, float max) => Finite(value) && value >= min && value <= max;
}
