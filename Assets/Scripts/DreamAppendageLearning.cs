using System;
using UnityEngine;

// A controller experiment uses two baseline/candidate pairs. The second pair is
// a fresh check; changing action or observable context invalidates the comparison.
[Serializable]
public sealed class DreamAppendageTrial
{
    public bool active;
    public int phase, actionSignature, context;
    public float elapsed, reward, travel, effectSeconds;
    public float baselineA, candidateA, baselineB;
    public bool firstCandidateUsed;
}

public static class DreamAppendageLearning
{
    public const float WindowSeconds = .65f;
    private const float Improvement = .0015f;

    public static DreamAppendageTrial CloneTrial(DreamAppendageTrial source)
    {
        if (source == null) return new DreamAppendageTrial();
        return new DreamAppendageTrial { active = source.active, phase = source.phase, actionSignature = source.actionSignature,
            context = source.context, elapsed = source.elapsed, reward = source.reward, travel = source.travel,
            effectSeconds = source.effectSeconds, baselineA = source.baselineA, candidateA = source.candidateA,
            baselineB = source.baselineB, firstCandidateUsed = source.firstCandidateUsed };
    }

    public static bool IsValidTrial(DreamAppendageTrial trial)
    {
        return trial != null && trial.phase >= 0 && trial.phase < 4 && Range(trial.elapsed, 0f, 1f) &&
            Range(trial.reward, -20f, 20f) && Range(trial.travel, 0f, 20f) && Range(trial.effectSeconds, 0f, 1f) &&
            Range(trial.baselineA, -20f, 20f) && Range(trial.candidateA, -20f, 20f) && Range(trial.baselineB, -20f, 20f);
    }

    public static Vector3 ActiveControl(DreamCellAppendage appendage, bool selected)
    {
        bool candidate = selected && appendage.evaluation != null && appendage.evaluation.active && (appendage.evaluation.phase & 1) == 1;
        if (candidate) return new Vector3(appendage.controlGain, appendage.phaseOffset, appendage.bend);
        // Both independent structural checks use a disabled organ as the causal
        // baseline. A promising first controller is re-tested, not forced to beat
        // itself; normal champion-vs-candidate refinement begins after retention.
        return appendage.state == DreamAppendageState.Trial ? new Vector3(0f, 0f, appendage.championBend) :
            new Vector3(appendage.championGain, appendage.championPhase, appendage.championBend);
    }

    // Returns true only after a whole matched experiment. No clock tick alone is
    // counted as use: a candidate must act through a measured contact/probe/torque.
    public static bool RecordOutcome(DreamCellAppendage appendage, float dt, float rewardRate, float travelled,
        bool actedOnEnvironment, int actionSignature, int context, bool learning)
    {
        if (!learning || appendage == null || appendage.state == DreamAppendageState.Rejected ||
            !Range(dt, .000001f, .2f) || !Range(rewardRate, -10f, 10f) || !Range(travelled, 0f, 2f)) return false;
        if (appendage.evaluation == null) appendage.evaluation = new DreamAppendageTrial();
        DreamAppendageTrial trial = appendage.evaluation;
        if (trial.active && (trial.actionSignature != actionSignature || trial.context != context)) {
            // Inconclusive context changes do not establish either success or failure.
            ResetWindow(trial); trial.active = false; trial.phase = 0;
        }
        if (!trial.active) {
            trial.active = true; trial.phase = 0; trial.actionSignature = actionSignature; trial.context = context;
            trial.baselineA = trial.candidateA = trial.baselineB = 0f; trial.firstCandidateUsed = false;
            appendage.controlTrial = true;
            Propose(appendage);
        }
        float portion = Mathf.Min(dt, WindowSeconds - trial.elapsed);
        trial.elapsed += portion; trial.reward += rewardRate * portion; trial.travel += travelled * portion / dt;
        if (actedOnEnvironment) trial.effectSeconds += portion;
        if (trial.elapsed < WindowSeconds - .00001f) return false;
        float score = trial.reward / Mathf.Max(.0001f, trial.elapsed);
        bool used = trial.effectSeconds >= .07f && trial.travel > .001f;
        appendage.controlSamples = Increment(appendage.controlSamples);
        appendage.evaluationCount = Increment(appendage.evaluationCount);
        appendage.totalReward = Mathf.Clamp(appendage.totalReward + trial.reward, -100000f, 100000f);
        if (trial.phase == 0) trial.baselineA = score;
        else if (trial.phase == 1) {
            trial.candidateA = score; trial.firstCandidateUsed = used;
            if (used) appendage.actualUses = Increment(appendage.actualUses);
        } else if (trial.phase == 2) trial.baselineB = score;
        else {
            if (used) appendage.actualUses = Increment(appendage.actualUses);
            appendage.controlTrials = Increment(appendage.controlTrials);
            appendage.controlBaseline = (trial.baselineA + trial.baselineB) * .5f;
            appendage.controlReward = (trial.candidateA + score) * .5f;
            appendage.baselineReward = appendage.controlBaseline;
            bool improved = used && trial.firstCandidateUsed && trial.candidateA > trial.baselineA + Improvement && score > trial.baselineB + Improvement;
            if (improved) {
                appendage.championGain = appendage.controlGain; appendage.championPhase = appendage.phaseOffset;
                appendage.championBend = appendage.bend;
                appendage.controlAccepted = Increment(appendage.controlAccepted);
                appendage.successCount = Increment(Increment(appendage.successCount));
                if (appendage.controlAccepted >= 2 && appendage.successCount >= 4 && appendage.actualUses >= 4)
                    appendage.state = DreamAppendageState.Retained;
            } else {
                appendage.rejectedControls = Increment(appendage.rejectedControls);
                if (appendage.state == DreamAppendageState.Trial && appendage.rejectedControls >= 8)
                    appendage.state = DreamAppendageState.Rejected;
            }
            appendage.controlTrial = false;
            trial.active = false; trial.phase = 0; ResetWindow(trial);
            return true;
        }
        trial.phase++; ResetWindow(trial);
        return false;
    }

    public static void ObserveEnvironment(DreamCellBodyGenome body, float dt, float rewardRate, float speed,
        bool obstructed, float roughness, bool visible, float playerApproach, bool learning)
    {
        if (!learning || body?.adaptation == null || !Range(dt, .000001f, .2f)) return;
        DreamAdaptiveMorphology memory = body.adaptation;
        float amount = 1f - Mathf.Exp(-dt * .65f);
        memory.obstruction = Mathf.Lerp(memory.obstruction, obstructed ? 1f : 0f, amount);
        memory.playerPressure = Mathf.Lerp(memory.playerPressure, visible ? Mathf.Clamp01(playerApproach) : 0f, amount);
        memory.visibility = Mathf.Lerp(memory.visibility, visible ? 1f : 0f, amount);
        memory.roughness = Mathf.Lerp(memory.roughness, Mathf.Clamp01(roughness), amount);
        memory.meanReward = Mathf.Lerp(memory.meanReward, Mathf.Clamp(rewardRate, -2f, 2f), amount);
        memory.travelRate = Mathf.Lerp(memory.travelRate, Mathf.Clamp(speed, 0f, 2f), amount);
        memory.feedbackSamples = Increment(memory.feedbackSamples);
    }

    private static void Propose(DreamCellAppendage appendage)
    {
        // Deterministic coordinate trials survive save/reload and modify one
        // controller at a time; successful champion settings remain the baseline.
        int trial = appendage.controlTrials;
        appendage.controlGain = appendage.championGain;
        appendage.phaseOffset = appendage.championPhase;
        appendage.bend = appendage.championBend;
        if (appendage.state == DreamAppendageState.Trial && appendage.controlAccepted == 1) return;
        if (appendage.championGain <= .001f) {
            appendage.controlGain = .28f + (trial % 4) * .20f;
            appendage.phaseOffset = ((trial / 4) % 2 == 0 ? 0f : .25f);
            appendage.bend = .3f + (trial % 2) * .3f;
        } else {
            float direction = ((trial / 3) & 1) == 0 ? 1f : -1f;
            switch (trial % 3) {
                case 0: appendage.controlGain = Mathf.Clamp01(appendage.championGain + direction * .16f); break;
                case 1: appendage.phaseOffset = Mathf.Clamp(appendage.championPhase + direction * .12f, -.5f, .5f); break;
                default: appendage.bend = Mathf.Clamp01(appendage.championBend + direction * .18f); break;
            }
        }
    }

    private static void ResetWindow(DreamAppendageTrial trial) { trial.elapsed = trial.reward = trial.travel = trial.effectSeconds = 0f; }
    private static int Increment(int value) => value == int.MaxValue ? value : value + 1;
    private static bool Range(float value, float min, float max) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= min && value <= max;
}
