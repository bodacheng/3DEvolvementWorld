using System;
using System.Collections.Generic;
using UnityEngine;

// A measured decision interval. Positive playerApproach means the player is closing in;
// it must be measured from player motion, not from this creature moving towards them.
[Serializable]
public struct DreamLearningObservation
{
    public bool visible, hasWaypoint, grounded;
    public float distance, playerApproach, playerSpeed, stuck, speed, bearing, phase;
}

[Serializable]
public sealed class DreamLearningExperience
{
    public DreamLearningObservation before, after;
    public int behavior, motionSignature, nextActionMask;
    public float reward, seconds, target;
}

[Serializable]
public sealed class DreamMotionOutcome
{
    public int signature, behavior, trials, successes;
    public float rewardSum;
    public int[] stateVisits = new int[DreamExperienceLearning.StateCount];
    public float[] stateRewards = new float[DreamExperienceLearning.StateCount];
    // Separate duration-normalized evidence keeps old raw statistics intact while
    // allowing fair comparisons when observation windows change length.
    public int rateTrials;
    public float rewardRateSum;
    public int[] stateRateVisits = new int[DreamExperienceLearning.StateCount];
    public float[] stateRewardRates = new float[DreamExperienceLearning.StateCount];
}

[Serializable]
public sealed class DreamLearningState
{
    public int version = 2;
    public int transitions, rewardedTransitions, updates, replayCursor, successCursor, validationCursor;
    public float rewardTotal, lastReward;
    public float[] qValues = new float[DreamExperienceLearning.StateCount * DreamNeuralEvolution.BehaviorCount];
    public int[] visits = new int[DreamExperienceLearning.StateCount * DreamNeuralEvolution.BehaviorCount];
    public List<DreamLearningExperience> replay = new List<DreamLearningExperience>();
    public List<DreamLearningExperience> successes = new List<DreamLearningExperience>();
    public List<DreamLearningExperience> validation = new List<DreamLearningExperience>();
    public List<DreamMotionOutcome> motionOutcomes = new List<DreamMotionOutcome>();
}

// Bounded contextual Q-learning with real transitions, successful-experience rehearsal,
// contextual motion statistics and a separate held-out set for neural regression checks.
public static class DreamExperienceLearning
{
    public const int StateCount = 96;
    public const int MaximumReplay = 192;
    public const int MaximumSuccesses = 48;
    public const int MaximumValidation = 48;
    public const int MaximumMotionOutcomes = 48;
    public const float MaximumReward = 2f;
    public const float MaximumValue = 20f;
    public const int CurrentVersion = 2;
    private const int CounterLimit = 100000000;

    public static DreamLearningState Create() => new DreamLearningState();

    public static int StateIndex(DreamLearningObservation observation)
    {
        int distance = observation.distance < 1.6f ? 0 : observation.distance < 3.2f ? 1 : observation.distance < 6f ? 2 : 3;
        int approach = observation.playerApproach < -.12f ? 0 : observation.playerApproach > .12f ? 2 : 1;
        return (((((observation.visible ? 1 : 0) * 4 + distance) * 3 + approach) * 2 +
            (observation.stuck > .35f ? 1 : 0)) * 2 + (observation.grounded ? 1 : 0));
    }

    public static float ExplorationRate(DreamLearningState state) => state == null ? .3f :
        Mathf.Max(.04f, .3f / Mathf.Sqrt(1f + Mathf.Max(0, state.transitions) / 32f));

    public static float QValue(DreamLearningState state, DreamLearningObservation observation, DreamMonsterBehavior behavior)
    {
        int action = (int)behavior;
        return HasTables(state) && action >= 0 && action < DreamNeuralEvolution.BehaviorCount ?
            state.qValues[StateIndex(observation) * DreamNeuralEvolution.BehaviorCount + action] : 0f;
    }

    public static DreamMonsterBehavior SelectBehavior(DreamMotionLibrary library, DreamLearningObservation observation, float roll)
    {
        if (library == null || library.actions == null || library.actions.Count == 0) return DreamMonsterBehavior.Explore;
        DreamLearningState learning = library.learning;
        int available = DreamNeuralEvolution.AvailableBehaviors(library.brain);
        var choices = new List<int>(available);
        for (int i = 0; i < available; i++) if (library.actions.Exists(a => a != null && (int)a.behavior == i)) choices.Add(i);
        if (choices.Count == 0) return library.actions[0].behavior;
        roll = SafeRoll(roll);
        int offset = StateIndex(observation) * DreamNeuralEvolution.BehaviorCount;
        int observations = 0;
        if (HasTables(learning)) foreach (int action in choices) observations += Math.Min(10000, learning.visits[offset + action]);
        float epsilon = Mathf.Max(ExplorationRate(learning), observations == 0 ? .3f : .04f);
        if (roll < epsilon) return (DreamMonsterBehavior)choices[Math.Min(choices.Count - 1, (int)(roll / epsilon * choices.Count))];
        int best = choices[0]; float bestValue = float.NegativeInfinity;
        foreach (int action in choices) {
            int count = HasTables(learning) ? learning.visits[offset + action] : 0;
            float value = HasTables(learning) ? learning.qValues[offset + action] : 0f;
            // The hand-authored/neural prior fades as measured evidence accumulates.
            value += Prior(library, observation, action) / (1f + count);
            if (value > bestValue) { bestValue = value; best = action; }
        }
        return (DreamMonsterBehavior)best;
    }

    public static DreamMotionGenome SelectMotion(DreamMotionLibrary library, DreamMonsterBehavior behavior,
        DreamLearningObservation observation, float roll)
    {
        if (library == null || library.actions == null || library.actions.Count == 0) return null;
        var choices = library.actions.FindAll(a => a != null && a.behavior == behavior);
        if (choices.Count == 0) return library.actions[0];
        roll = SafeRoll(roll);
        float epsilon = Mathf.Max(.05f, ExplorationRate(library.learning));
        if (roll < epsilon) return choices[Math.Min(choices.Count - 1, (int)(roll / epsilon * choices.Count))];
        int state = StateIndex(observation); DreamMotionGenome best = choices[0]; float score = float.NegativeInfinity;
        foreach (DreamMotionGenome action in choices) {
            DreamMotionOutcome outcome = FindOutcome(library.learning, DreamMotionEvolution.Signature(action));
            int trials = outcome == null ? 0 : outcome.stateVisits[state];
            float value = trials == 0 ? .025f : MotionContextRate(outcome, state);
            if (value > score) { score = value; best = action; }
        }
        return best;
    }

    public static bool RecordTransition(DreamMotionLibrary library, DreamLearningObservation before,
        DreamMonsterBehavior behavior, int motionSignature, float measuredReward,
        DreamLearningObservation after, float elapsedSeconds)
    {
        int action = (int)behavior;
        if (library == null || action < 0 || action >= DreamNeuralEvolution.BehaviorCount ||
            !ValidObservation(before) || !ValidObservation(after) || !Finite(measuredReward) ||
            !Range(elapsedSeconds, .05f, 60f)) return false;
        if (library.learning == null) library.learning = Create();
        else if (!IsValid(library.learning)) return false;
        else if (library.learning.version < CurrentVersion) library.learning = Clone(library.learning);
        DreamLearningState state = library.learning;
        float reward = Mathf.Clamp(measuredReward, -MaximumReward, MaximumReward);
        var experience = new DreamLearningExperience { before = before, after = after,
            behavior = action, motionSignature = motionSignature, reward = reward, seconds = elapsedSeconds };
        int available = DreamNeuralEvolution.AvailableBehaviors(library.brain);
        if (library.actions != null) foreach (DreamMotionGenome motion in library.actions)
            if (motion != null && (int)motion.behavior >= 0 && (int)motion.behavior < available)
                experience.nextActionMask |= 1 << (int)motion.behavior;
        if (experience.nextActionMask == 0) return false;
        experience.target = Target(state, experience);
        state.transitions = Increment(state.transitions);
        state.rewardedTransitions = reward > .05f ? Increment(state.rewardedTransitions) : state.rewardedTransitions;
        state.rewardTotal = Mathf.Clamp(state.rewardTotal + reward, -CounterLimit, CounterLimit);
        state.lastReward = reward;
        if (library.brain != null) library.brain.experienceCount = state.transitions;
        UpdateMotionOutcome(library, experience);
        // Every fifth interval is strictly held out from both Q updates and neural training.
        // Replaying it only measures prediction/policy retention, not counterfactual fitness.
        if (state.transitions % 5 == 0) {
            Append(state.validation, experience, MaximumValidation, ref state.validationCursor);
            return true;
        }
        UpdateQ(state, experience, true);
        Append(state.replay, experience, MaximumReplay, ref state.replayCursor);
        if (reward > .05f) Append(state.successes, CopyExperience(experience), MaximumSuccesses, ref state.successCursor);
        if (DreamNeuralEvolution.IsValid(library.brain)) DreamNeuralEvolution.TrainObserved(library.brain, experience);
        // Fixed work per interval. Rehearsal does not inflate real visit/outcome counts.
        if (state.replay.Count > 1) {
            DreamLearningExperience replay = state.replay[(int)((long)state.transitions * 17 % state.replay.Count)];
            UpdateQ(state, replay, false);
            if (DreamNeuralEvolution.IsValid(library.brain)) DreamNeuralEvolution.TrainObserved(library.brain, replay, .015f);
        }
        if (state.successes.Count > 0) {
            DreamLearningExperience success = state.successes[(int)((long)state.transitions * 13 % state.successes.Count)];
            UpdateQ(state, success, false);
        }
        return true;
    }

    public static float RetentionScore(DreamLearningState learning, DreamMotionGenome action)
    {
        DreamMotionOutcome outcome = FindOutcome(learning, DreamMotionEvolution.Signature(action));
        if (outcome == null || outcome.trials == 0) return -.5f;
        float bestContext = float.NegativeInfinity;
        for (int i = 0; i < StateCount; i++) if (outcome.stateVisits[i] >= 3)
            bestContext = Mathf.Max(bestContext, MotionContextRate(outcome, i));
        float mean = MotionMeanRate(outcome);
        return Mathf.Max(mean, bestContext) + Mathf.Min(.2f, outcome.trials * .004f);
    }

    public static DreamMotionOutcome FindOutcome(DreamLearningState learning, int signature) =>
        learning?.motionOutcomes?.Find(item => item != null && item.signature == signature);

    public static float MotionContextRate(DreamMotionOutcome outcome, int state) =>
        outcome != null && outcome.stateRateVisits != null && outcome.stateRewardRates != null &&
        state >= 0 && state < StateCount && outcome.stateRateVisits.Length == StateCount && outcome.stateRewardRates.Length == StateCount &&
        outcome.stateRateVisits[state] > 0 ? outcome.stateRewardRates[state] / outcome.stateRateVisits[state] : 0f;

    public static float MotionMeanRate(DreamMotionOutcome outcome) =>
        outcome != null && outcome.rateTrials > 0 ? outcome.rewardRateSum / outcome.rateTrials : 0f;

    public static DreamLearningState Clone(DreamLearningState source)
    {
        if (!IsValid(source)) return Create();
        var copy = new DreamLearningState { transitions = source.transitions, rewardedTransitions = source.rewardedTransitions,
            updates = source.updates, rewardTotal = source.rewardTotal, lastReward = source.lastReward,
            replayCursor = source.replayCursor, successCursor = source.successCursor, validationCursor = source.validationCursor,
            qValues = (float[])source.qValues.Clone(), visits = (int[])source.visits.Clone() };
        foreach (DreamLearningExperience item in source.replay) copy.replay.Add(CopyExperience(item));
        foreach (DreamLearningExperience item in source.successes) copy.successes.Add(CopyExperience(item));
        foreach (DreamLearningExperience item in source.validation) copy.validation.Add(CopyExperience(item));
        foreach (DreamMotionOutcome item in source.motionOutcomes) copy.motionOutcomes.Add(new DreamMotionOutcome {
            signature = item.signature, behavior = item.behavior, trials = item.trials, successes = item.successes,
            rewardSum = item.rewardSum, stateVisits = (int[])item.stateVisits.Clone(), stateRewards = (float[])item.stateRewards.Clone(),
            rateTrials = source.version >= CurrentVersion ? item.rateTrials : 0,
            rewardRateSum = source.version >= CurrentVersion ? item.rewardRateSum : 0f,
            stateRateVisits = source.version >= CurrentVersion ? (int[])item.stateRateVisits.Clone() : new int[StateCount],
            stateRewardRates = source.version >= CurrentVersion ? (float[])item.stateRewardRates.Clone() : new float[StateCount] });
        if (source.version < CurrentVersion) RebuildDurationEvidence(copy);
        return copy;
    }

    public static bool IsValid(DreamLearningState state)
    {
        if (!HasTables(state) || (state.version != 1 && state.version != CurrentVersion) || !Counter(state.transitions) || !Counter(state.rewardedTransitions) ||
            state.rewardedTransitions > state.transitions || !Counter(state.updates) || !Range(state.rewardTotal, -CounterLimit, CounterLimit) ||
            !Range(state.lastReward, -MaximumReward, MaximumReward) ||
            !ValidExperiences(state.replay, MaximumReplay) || !ValidExperiences(state.successes, MaximumSuccesses) ||
            !ValidExperiences(state.validation, MaximumValidation) || state.motionOutcomes == null || state.motionOutcomes.Count > MaximumMotionOutcomes ||
            state.replayCursor < 0 || state.replayCursor >= MaximumReplay || state.successCursor < 0 || state.successCursor >= MaximumSuccesses ||
            state.validationCursor < 0 || state.validationCursor >= MaximumValidation) return false;
        for (int i = 0; i < state.qValues.Length; i++) if (!Range(state.qValues[i], -MaximumValue, MaximumValue) || !Counter(state.visits[i])) return false;
        var signatures = new HashSet<int>();
        foreach (DreamMotionOutcome item in state.motionOutcomes) {
            if (item == null || !signatures.Add(item.signature) || item.behavior < 0 || item.behavior >= DreamNeuralEvolution.BehaviorCount ||
                !Counter(item.trials) || !Counter(item.successes) || item.successes > item.trials || !Range(item.rewardSum, -CounterLimit, CounterLimit) ||
                item.stateVisits == null || item.stateVisits.Length != StateCount || item.stateRewards == null || item.stateRewards.Length != StateCount) return false;
            for (int i = 0; i < StateCount; i++) if (!Counter(item.stateVisits[i]) || !Range(item.stateRewards[i], -CounterLimit, CounterLimit)) return false;
            if (state.version >= CurrentVersion) {
                if (!Counter(item.rateTrials) || item.rateTrials > item.trials || !Range(item.rewardRateSum, -CounterLimit, CounterLimit) ||
                    item.stateRateVisits == null || item.stateRateVisits.Length != StateCount ||
                    item.stateRewardRates == null || item.stateRewardRates.Length != StateCount) return false;
                for (int i = 0; i < StateCount; i++)
                    if (!Counter(item.stateRateVisits[i]) || item.stateRateVisits[i] > item.stateVisits[i] ||
                        !Range(item.stateRewardRates[i], -CounterLimit, CounterLimit)) return false;
            }
        }
        return true;
    }

    public static bool ValidObservation(DreamLearningObservation value) =>
        Range(value.distance, 0f, 10000f) && Range(value.playerApproach, -100f, 100f) && Range(value.playerSpeed, 0f, 100f) &&
        Range(value.stuck, 0f, 100f) && Range(value.speed, 0f, 100f) && Range(value.bearing, -1f, 1f) && Finite(value.phase);

    public static DreamNeuralSenses ToSenses(DreamLearningObservation value) => new DreamNeuralSenses {
        visible = value.visible, hasWaypoint = value.hasWaypoint, grounded = value.grounded, distance = value.distance,
        stuck = value.stuck, speed = value.speed, bearing = value.bearing, phase = value.phase,
        playerApproach = value.playerApproach, playerSpeed = value.playerSpeed };

    private static float Prior(DreamMotionLibrary library, DreamLearningObservation observation, int behavior)
    {
        float result = behavior == (int)DreamMonsterBehavior.Explore ? .07f : 0f;
        if (behavior == (int)DreamMonsterBehavior.Retreat && observation.visible && observation.distance < 1.6f) result += .2f;
        if (behavior == (int)DreamMonsterBehavior.Avoid && observation.stuck > .35f) result += .2f;
        if (library.brain?.memory != null && library.brain.memory.Length > DreamNeuralEvolution.InputCount + behavior)
            result += library.brain.memory[DreamNeuralEvolution.InputCount + behavior] * .08f;
        return result;
    }

    private static float Target(DreamLearningState state, DreamLearningExperience experience)
    {
        int offset = StateIndex(experience.after) * DreamNeuralEvolution.BehaviorCount; float next = float.NegativeInfinity;
        for (int i = 0; i < DreamNeuralEvolution.BehaviorCount; i++) if ((experience.nextActionMask & (1 << i)) != 0)
            next = Mathf.Max(next, state.qValues[offset + i]);
        if (!Finite(next)) next = 0f;
        float discount = Mathf.Pow(.9f, Mathf.Max(1f, experience.seconds / 4f));
        return Mathf.Clamp(experience.reward + discount * next, -MaximumValue, MaximumValue);
    }

    private static void UpdateQ(DreamLearningState state, DreamLearningExperience experience, bool observed)
    {
        int index = StateIndex(experience.before) * DreamNeuralEvolution.BehaviorCount + experience.behavior;
        if (observed) state.visits[index] = Increment(state.visits[index]);
        float alpha = Mathf.Max(.08f, .35f / Mathf.Sqrt(1f + state.visits[index] * .03f)) * (observed ? 1f : .25f);
        state.qValues[index] = Mathf.Clamp(Mathf.Lerp(state.qValues[index], Target(state, experience), alpha), -MaximumValue, MaximumValue);
        state.updates = Increment(state.updates);
    }

    private static void UpdateMotionOutcome(DreamMotionLibrary library, DreamLearningExperience experience)
    {
        DreamLearningState state = library.learning;
        DreamMotionOutcome outcome = FindOutcome(state, experience.motionSignature);
        if (outcome == null) {
            if (state.motionOutcomes.Count == MaximumMotionOutcomes) {
                int worst = 0; float score = float.PositiveInfinity;
                var activeSignatures = new HashSet<int>();
                if (library.actions != null) foreach (DreamMotionGenome motion in library.actions)
                    if (motion != null) activeSignatures.Add(DreamMotionEvolution.Signature(motion));
                for (int i = 0; i < state.motionOutcomes.Count; i++) {
                    DreamMotionOutcome item = state.motionOutcomes[i];
                    float value = item.trials == 0 ? -1f : MotionMeanRate(item) + Mathf.Min(.2f, item.trials * .004f);
                    for (int context = 0; context < StateCount; context++) if (item.stateVisits[context] >= 3)
                        value = Mathf.Max(value, MotionContextRate(item, context));
                    // There are at most 24 live variants and 48 history slots. Evict stale
                    // history first so a live contextual champion never loses its evidence.
                    if (activeSignatures.Contains(item.signature)) value += 10f;
                    if (value < score) { score = value; worst = i; }
                }
                state.motionOutcomes.RemoveAt(worst);
            }
            outcome = new DreamMotionOutcome { signature = experience.motionSignature, behavior = experience.behavior };
            state.motionOutcomes.Add(outcome);
        }
        int index = StateIndex(experience.before);
        outcome.trials = Increment(outcome.trials); outcome.stateVisits[index] = Increment(outcome.stateVisits[index]);
        outcome.successes = experience.reward > .05f ? Increment(outcome.successes) : outcome.successes;
        outcome.rewardSum = Mathf.Clamp(outcome.rewardSum + experience.reward, -CounterLimit, CounterLimit);
        outcome.stateRewards[index] = Mathf.Clamp(outcome.stateRewards[index] + experience.reward, -CounterLimit, CounterLimit);
        AddDurationEvidence(outcome, experience);
    }

    private static void AddDurationEvidence(DreamMotionOutcome outcome, DreamLearningExperience experience)
    {
        int context = StateIndex(experience.before);
        // During v1 migration some old outcomes may have been evicted and recreated.
        // Never claim more duration-backed observations than the retained raw totals.
        if (outcome.rateTrials >= outcome.trials || outcome.stateRateVisits[context] >= outcome.stateVisits[context]) return;
        float rate = experience.reward / experience.seconds;
        outcome.rateTrials = Increment(outcome.rateTrials);
        outcome.rewardRateSum = Mathf.Clamp(outcome.rewardRateSum + rate, -CounterLimit, CounterLimit);
        outcome.stateRateVisits[context] = Increment(outcome.stateRateVisits[context]);
        outcome.stateRewardRates[context] = Mathf.Clamp(outcome.stateRewardRates[context] + rate, -CounterLimit, CounterLimit);
    }

    private static void RebuildDurationEvidence(DreamLearningState state)
    {
        // Replay and validation are disjoint observations. Successes duplicate replay,
        // so use one only when that signature/context has no retained duration evidence.
        // Q values, raw totals and all archives remain unchanged. Forgotten durations
        // are unknown: no synthetic elapsed time or invented experiences are inserted.
        foreach (DreamLearningExperience experience in state.replay) {
            DreamMotionOutcome outcome = FindOutcome(state, experience.motionSignature);
            if (outcome != null) AddDurationEvidence(outcome, experience);
        }
        foreach (DreamLearningExperience experience in state.validation) {
            DreamMotionOutcome outcome = FindOutcome(state, experience.motionSignature);
            if (outcome != null) AddDurationEvidence(outcome, experience);
        }
        foreach (DreamLearningExperience experience in state.successes) {
            DreamMotionOutcome outcome = FindOutcome(state, experience.motionSignature);
            if (outcome != null && outcome.stateRateVisits[StateIndex(experience.before)] == 0) AddDurationEvidence(outcome, experience);
        }
    }

    private static void Append(List<DreamLearningExperience> archive, DreamLearningExperience item, int capacity, ref int cursor)
    {
        if (archive.Count < capacity) archive.Add(item);
        else { archive[cursor] = item; cursor = (cursor + 1) % capacity; }
    }
    private static DreamLearningExperience CopyExperience(DreamLearningExperience item) => new DreamLearningExperience {
        before = item.before, after = item.after, behavior = item.behavior, motionSignature = item.motionSignature, nextActionMask = item.nextActionMask,
        reward = item.reward, seconds = item.seconds, target = item.target };
    private static bool ValidExperiences(List<DreamLearningExperience> items, int maximum)
    {
        if (items == null || items.Count > maximum) return false;
        foreach (DreamLearningExperience item in items) if (item == null || !ValidObservation(item.before) || !ValidObservation(item.after) ||
            item.behavior < 0 || item.behavior >= DreamNeuralEvolution.BehaviorCount || !Range(item.reward, -MaximumReward, MaximumReward) ||
            item.nextActionMask < 1 || item.nextActionMask >= (1 << DreamNeuralEvolution.BehaviorCount) ||
            !Range(item.seconds, .05f, 60f) || !Range(item.target, -MaximumValue, MaximumValue)) return false;
        return true;
    }
    private static bool HasTables(DreamLearningState state) => state?.qValues != null && state.visits != null &&
        state.qValues.Length == StateCount * DreamNeuralEvolution.BehaviorCount && state.visits.Length == state.qValues.Length;
    private static int Increment(int value) => Math.Min(CounterLimit, Math.Max(0, value) + 1);
    private static bool Counter(int value) => value >= 0 && value <= CounterLimit;
    private static float SafeRoll(float value) => Finite(value) ? Mathf.Clamp(value, 0f, .999999f) : .5f;
    private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
    private static bool Range(float value, float low, float high) => Finite(value) && value >= low && value <= high;
}
