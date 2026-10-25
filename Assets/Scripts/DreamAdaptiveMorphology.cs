using System;
using System.Collections.Generic;
using UnityEngine;

public enum DreamAppendagePurpose { Support, Reach, Sense, Balance }
public enum DreamAppendageState { Trial, Retained, Rejected }

[Serializable]
public sealed class DreamCellAppendage
{
    public int id, parentId, parentCellId;
    public DreamAppendagePurpose purpose;
    public DreamAppendageState state;
    public Vector3 pivot, direction;
    public float length, radius = .024f;
    public int ageTrials, evaluationCount, successCount, controlTrials, controlAccepted, actualUses, rejectedControls;
    public float baselineReward, totalReward, controlReward, controlBaseline;
    public float controlGain = .35f, phaseOffset, bend = .25f;
    public float championGain, championPhase, championBend = .25f;
    public bool controlTrial;
    public int controlSamples;
    public DreamAppendageTrial evaluation = new DreamAppendageTrial();
}

[Serializable]
public sealed class DreamStructuralTrial
{
    public bool active, newAppendage;
    public int appendageId, startedSamples;
    public Vector3 previousProportions = Vector3.one;
    public DreamCellAppendage previousAppendage;
}

[Serializable]
public sealed class DreamAdaptiveMorphology
{
    public int nextAppendageId = 1;
    public int structuralTrials, retained, retracted, feedbackSamples;
    public float obstruction, playerPressure, visibility, roughness, meanReward, travelRate;
    public Vector3 proportions = Vector3.one;
    public List<DreamCellAppendage> appendages = new List<DreamCellAppendage>();
    public DreamStructuralTrial pending = new DreamStructuralTrial();
}

// The anatomical seed is a starting body, not a lifetime morphology. Structural
// experiments are displayed provisionally and must pass measured control trials.
// Every cell/neural ID survives remodelling, including at the finite cell budget.
public static class DreamAdaptiveMorphologyEvolution
{
    public const int MaximumAppendages = 6;
    public const int CellsPerAppendage = 56;
    public const int MinimumFeedbackSamples = 4;

    public static DreamAdaptiveMorphology Clone(DreamAdaptiveMorphology source)
    {
        if (source == null) return null;
        var copy = new DreamAdaptiveMorphology { nextAppendageId = source.nextAppendageId, structuralTrials = source.structuralTrials,
            retained = source.retained, retracted = source.retracted, feedbackSamples = source.feedbackSamples,
            obstruction = source.obstruction, playerPressure = source.playerPressure, visibility = source.visibility,
            roughness = source.roughness, meanReward = source.meanReward, travelRate = source.travelRate, proportions = source.proportions,
            pending = source.pending == null ? null : new DreamStructuralTrial { active = source.pending.active, newAppendage = source.pending.newAppendage,
                appendageId = source.pending.appendageId, startedSamples = source.pending.startedSamples,
                previousProportions = source.pending.previousProportions, previousAppendage = CloneAppendage(source.pending.previousAppendage) } };
        if (source.appendages == null || source.appendages.Count > MaximumAppendages) { copy.appendages = null; return copy; }
        foreach (DreamCellAppendage appendage in source.appendages) copy.appendages.Add(CloneAppendage(appendage));
        return copy;
    }

    public static DreamCellAppendage CloneAppendage(DreamCellAppendage a) => a == null ? null : new DreamCellAppendage {
        id = a.id, parentId = a.parentId, parentCellId = a.parentCellId, purpose = a.purpose, state = a.state,
        pivot = a.pivot, direction = a.direction, length = a.length, radius = a.radius,
        ageTrials = a.ageTrials, evaluationCount = a.evaluationCount, successCount = a.successCount,
        controlTrials = a.controlTrials, controlAccepted = a.controlAccepted, actualUses = a.actualUses, rejectedControls = a.rejectedControls,
        baselineReward = a.baselineReward, totalReward = a.totalReward, controlReward = a.controlReward, controlBaseline = a.controlBaseline,
        controlGain = a.controlGain, phaseOffset = a.phaseOffset, bend = a.bend,
        championGain = a.championGain, championPhase = a.championPhase, championBend = a.championBend,
        controlTrial = a.controlTrial, controlSamples = a.controlSamples, evaluation = DreamAppendageLearning.CloneTrial(a.evaluation)
    };

    public static DreamCellAppendage Find(DreamCellBodyGenome body, int id)
    {
        if (id <= 0 || body?.adaptation?.appendages == null) return null;
        foreach (DreamCellAppendage appendage in body.adaptation.appendages) if (appendage != null && appendage.id == id) return appendage;
        return null;
    }

    public static bool IsValid(DreamCellBodyGenome body)
    {
        DreamAdaptiveMorphology a = body.adaptation;
        if (a == null || a.nextAppendageId < 1 || a.structuralTrials < 0 || a.retained < 0 || a.retracted < 0 || a.feedbackSamples < 0 ||
            !Unit(a.obstruction) || !Unit(a.playerPressure) || !Unit(a.visibility) || !Unit(a.roughness) ||
            !Range(a.meanReward, -100f, 100f) || !Range(a.travelRate, 0f, 100f) || !ValidProportions(a.proportions) ||
            a.appendages == null || a.appendages.Count > MaximumAppendages || a.pending == null || a.pending.startedSamples < 0 ||
            !ValidProportions(a.pending.previousProportions)) return false;
        for (int i = 0; i < a.appendages.Count; i++) {
            DreamCellAppendage limb = a.appendages[i];
            if (!ValidAppendage(limb) || limb.id >= a.nextAppendageId) return false;
            for (int j = 0; j < i; j++) if (a.appendages[j].id == limb.id) return false;
            if (limb.parentId != 0 && (limb.parentId >= limb.id || Find(body, limb.parentId) == null)) return false;
            bool anchor = false;
            foreach (DreamCell cell in body.cells) if (cell.id == limb.parentCellId) { anchor = true; break; }
            if (!anchor) return false;
        }
        if (a.pending.active && (Find(body, a.pending.appendageId) == null ||
            (!a.pending.newAppendage && (!ValidAppendage(a.pending.previousAppendage) || a.pending.previousAppendage.id != a.pending.appendageId)))) return false;
        return true;
    }

    private static bool ValidAppendage(DreamCellAppendage a) => a != null && a.id > 0 && a.parentId >= 0 && a.parentCellId > 0 &&
        (int)a.purpose >= 0 && (int)a.purpose <= 3 && (int)a.state >= 0 && (int)a.state <= 2 &&
        DreamCellBodyEvolution.Contains(a.pivot, DreamCellBodyEvolution.MinimumRadius) &&
        Range(a.direction.sqrMagnitude, .98f, 1.02f) && Range(a.length, .025f, .40f) && Range(a.radius, .012f, .04f) &&
        DreamCellBodyEvolution.Contains(a.pivot + a.direction * a.length, DreamCellBodyEvolution.MinimumRadius) &&
        a.ageTrials >= 0 && a.evaluationCount >= 0 && a.successCount >= 0 && a.controlTrials >= 0 && a.controlAccepted >= 0 &&
        a.actualUses >= 0 && a.rejectedControls >= 0 && a.controlSamples >= 0 &&
        Range(a.baselineReward, -100f, 100f) && Range(a.totalReward, -1e9f, 1e9f) && Range(a.controlReward, -1e9f, 1e9f) && Range(a.controlBaseline, -100f, 100f) &&
        Unit(a.controlGain) && Range(a.phaseOffset, -.5f, .5f) && Unit(a.bend) && Unit(a.championGain) && Range(a.championPhase, -.5f, .5f) && Unit(a.championBend) &&
        DreamAppendageLearning.IsValidTrial(a.evaluation);

    // True means a structural state transition must be applied (including a
    // rejected experiment's rollback). False never promotes an untested limb.
    public static bool TryChange(DreamCellBodyGenome body, int seed)
    {
        DreamAdaptiveMorphology a = body.adaptation;
        if (a.pending.active) return ResolveTrial(body);
        if (a.feedbackSamples < MinimumFeedbackSamples || a.nextAppendageId == int.MaxValue) return false;
        var random = new System.Random(unchecked(seed ^ body.seed ^ a.structuralTrials * 104729 ^ body.trials * 7919));
        DreamAppendagePurpose purpose = ChoosePurpose(a, random);
        bool newLimb = a.appendages.Count < MaximumAppendages;
        DreamCellAppendage prior = newLimb ? null : PickRemodellingTarget(a, random);
        DreamCellAppendage limb = prior == null ? new DreamCellAppendage { id = a.nextAppendageId++ } : CloneAppendage(prior);
        DreamStructuralTrial checkpoint = new DreamStructuralTrial { active = true, newAppendage = newLimb,
            appendageId = limb.id, startedSamples = a.feedbackSamples, previousProportions = a.proportions, previousAppendage = CloneAppendage(prior) };
        if (prior != null) {
            // A changed limb gets a new disabled-vs-active structural evaluation,
            // while the checkpoint retains its proven controller for rollback.
            limb.state = DreamAppendageState.Trial; limb.purpose = purpose;
            limb.controlGain = .35f; limb.championGain = 0f;
            limb.evaluationCount = limb.successCount = limb.controlTrials = limb.controlAccepted = limb.actualUses = limb.rejectedControls = 0;
            limb.totalReward = limb.controlReward = 0f; limb.controlTrial = false; limb.controlSamples = 0;
            limb.evaluation = new DreamAppendageTrial();
        }
        limb.purpose = purpose; limb.state = DreamAppendageState.Trial; limb.baselineReward = a.meanReward;
        limb.ageTrials = DreamCellBodyEvolution.Increment(limb.ageTrials);
        ConfigureGeometry(body, limb, prior, random);
        if (limb.length < .025f) { if (newLimb) a.nextAppendageId--; return false; }
        a.pending = checkpoint;
        a.proportions = ProposeProportions(a, random);
        if (newLimb) a.appendages.Add(limb);
        else a.appendages[a.appendages.IndexOf(prior)] = limb;
        if (newLimb && !AssignCells(body, limb)) {
            a.appendages.Remove(limb); a.proportions = checkpoint.previousProportions; a.pending = new DreamStructuralTrial();
            return false;
        }
        a.structuralTrials = DreamCellBodyEvolution.Increment(a.structuralTrials);
        Rebuild(body);
        return true;
    }

    private static bool ResolveTrial(DreamCellBodyGenome body)
    {
        DreamAdaptiveMorphology a = body.adaptation;
        DreamCellAppendage limb = Find(body, a.pending.appendageId);
        if (limb == null || limb.state == DreamAppendageState.Trial) return false;
        if (limb.state == DreamAppendageState.Retained) {
            // Only the live outcome learner can set this state after matched tests.
            if (limb.controlAccepted < 2 || limb.successCount < 4 || limb.actualUses < 4) return false;
            a.retained = DreamCellBodyEvolution.Increment(a.retained);
        } else {
            a.proportions = a.pending.previousProportions;
            if (a.pending.newAppendage) {
                foreach (DreamCell cell in body.cells) if (cell.appendageId == limb.id) { cell.appendageId = 0; cell.position = cell.baselinePosition; }
                a.appendages.Remove(limb);
            } else a.appendages[a.appendages.IndexOf(limb)] = CloneAppendage(a.pending.previousAppendage);
            a.retracted = DreamCellBodyEvolution.Increment(a.retracted);
        }
        a.pending = new DreamStructuralTrial(); Rebuild(body); return true;
    }

    private static DreamAppendagePurpose ChoosePurpose(DreamAdaptiveMorphology a, System.Random random)
    {
        // Mostly feedback-directed, with seeded exploration to avoid one permanent
        // species endpoint. No observation is interpreted as proof of usefulness.
        if (random.NextDouble() < .20) return (DreamAppendagePurpose)random.Next(4);
        float support = a.obstruction * .8f + a.roughness * .7f;
        float reach = a.playerPressure * .9f + a.visibility * .25f;
        float sense = (1f - a.visibility) * .7f + a.obstruction * .2f;
        float balance = a.roughness * .9f + Mathf.Clamp01(a.travelRate) * .3f;
        float best = Mathf.Max(Mathf.Max(support, reach), Mathf.Max(sense, balance));
        return best == support ? DreamAppendagePurpose.Support : best == reach ? DreamAppendagePurpose.Reach : best == sense ? DreamAppendagePurpose.Sense : DreamAppendagePurpose.Balance;
    }

    private static DreamCellAppendage PickRemodellingTarget(DreamAdaptiveMorphology a, System.Random random)
    {
        // Keep the strongest recently useful organs stable more often, while even
        // a saturated finite body can explore a replacement under a checkpoint.
        DreamCellAppendage chosen = a.appendages[random.Next(a.appendages.Count)];
        foreach (DreamCellAppendage candidate in a.appendages)
            if ((candidate.successCount + 1f) / (candidate.evaluationCount + 2f) < (chosen.successCount + 1f) / (chosen.evaluationCount + 2f)) chosen = candidate;
        return chosen;
    }

    private static void ConfigureGeometry(DreamCellBodyGenome body, DreamCellAppendage limb, DreamCellAppendage prior, System.Random random)
    {
        float side = random.Next(2) == 0 ? -1f : 1f;
        DreamCellAppendage branch = null;
        if (body.adaptation.appendages.Count > 0 && random.NextDouble() < .40) {
            for (int attempt = 0; attempt < MaximumAppendages; attempt++) {
                DreamCellAppendage choice = body.adaptation.appendages[random.Next(body.adaptation.appendages.Count)];
                if (choice.id < limb.id && choice.state == DreamAppendageState.Retained && choice.parentId == 0) { branch = choice; break; }
            }
        }
        limb.parentId = branch?.id ?? prior?.parentId ?? 0;
        Vector3 desired = limb.purpose == DreamAppendagePurpose.Support ? new Vector3(side * .05f, .35f, 0f) :
            limb.purpose == DreamAppendagePurpose.Sense ? new Vector3(side * .035f, body.anatomy == DreamCreatureBodyKind.Human ? .70f : .47f, .035f) :
            new Vector3(side * .055f, body.anatomy == DreamCreatureBodyKind.Human ? .52f : .40f, 0f);
        if (branch != null) desired = branch.pivot + branch.direction * branch.length * .65f;
        if (prior != null && branch == null) desired = prior.pivot;
        DreamCell anchor = null; float distance = float.MaxValue;
        foreach (DreamCell cell in body.cells) {
            if (cell.appendageId != limb.parentId || cell.appendageId == limb.id) continue;
            float candidate = (cell.position - desired).sqrMagnitude;
            if (candidate < distance) { distance = candidate; anchor = cell; }
        }
        if (anchor == null) anchor = body.cells[0];
        limb.parentCellId = anchor.id; limb.pivot = anchor.position;
        Vector3 tip;
        float y = limb.pivot.y;
        if (limb.purpose == DreamAppendagePurpose.Support) tip = new Vector3(side * (.07f + (float)random.NextDouble() * .045f), .105f + (float)random.NextDouble() * .05f, Signed(random) * .095f);
        else if (limb.purpose == DreamAppendagePurpose.Reach) tip = new Vector3(side * (.12f + (float)random.NextDouble() * .05f), y + Signed(random) * .10f, .105f + (float)random.NextDouble() * .075f);
        else if (limb.purpose == DreamAppendagePurpose.Sense) tip = new Vector3(side * (.065f + (float)random.NextDouble() * .10f), y + .12f + (float)random.NextDouble() * .08f, Signed(random) * .105f);
        else tip = new Vector3(side * (.10f + (float)random.NextDouble() * .08f), y + Signed(random) * .12f, -.10f - (float)random.NextDouble() * .09f);
        tip = DreamCellBodyEvolution.ClampToEnvelope(tip, .016f);
        Vector3 axis = tip - limb.pivot;
        limb.length = Mathf.Min(.39f, axis.magnitude); limb.direction = axis.normalized;
        limb.radius = .019f + (float)random.NextDouble() * .009f;
    }

    private static Vector3 ProposeProportions(DreamAdaptiveMorphology a, System.Random random)
    {
        Vector3 target = a.proportions;
        target.x += (a.obstruction > .45f ? -.035f : Signed(random) * .035f);
        target.y += a.playerPressure > .5f ? .025f : Signed(random) * .025f;
        target.z += a.roughness > .4f ? .025f : Signed(random) * .035f;
        return new Vector3(Mathf.Clamp(target.x, .82f, 1.12f), Mathf.Clamp(target.y, .86f, 1.08f), Mathf.Clamp(target.z, .82f, 1.12f));
    }

    private static bool AssignCells(DreamCellBodyGenome body, DreamCellAppendage limb)
    {
        // Prefer cells in the dense torso. Eyes, hands, feet and the original limbs
        // remain legible while their neural neighbours can grow new appendages.
        var eligible = new List<DreamCell>();
        foreach (DreamCell cell in body.cells) if (cell.appendageId == 0 && cell.role == DreamCellRole.Torso) {
            bool anchor = false;
            foreach (DreamCellAppendage other in body.adaptation.appendages) if (other.parentCellId == cell.id) { anchor = true; break; }
            if (!anchor) eligible.Add(cell);
        }
        if (eligible.Count < 24) return false;
        eligible.Sort((a, b) => {
            float da = (a.position - limb.pivot).sqrMagnitude + Mathf.Abs(a.activity) * .003f;
            float db = (b.position - limb.pivot).sqrMagnitude + Mathf.Abs(b.activity) * .003f;
            int order = da.CompareTo(db); return order != 0 ? order : a.id.CompareTo(b.id);
        });
        int count = Math.Min(CellsPerAppendage, Math.Max(24, eligible.Count / 3));
        for (int i = 0; i < count; i++) eligible[i].appendageId = limb.id;
        return true;
    }

    public static void Rebuild(DreamCellBodyGenome body)
    {
        DreamAdaptiveMorphology a = body.adaptation;
        foreach (DreamCell cell in body.cells) if (cell.appendageId == 0) {
            Vector3 p = cell.baselinePosition;
            p = new Vector3(p.x * a.proportions.x, .055f + (p.y - .055f) * a.proportions.y, p.z * a.proportions.z);
            cell.position = DreamCellBodyEvolution.ClampToEnvelope(p, cell.radius);
        }
        foreach (DreamCellAppendage limb in a.appendages) {
            DreamCell anchor = null;
            foreach (DreamCell cell in body.cells) if (cell.id == limb.parentCellId) { anchor = cell; break; }
            if (anchor != null) limb.pivot = anchor.position;
            Vector3 tip = DreamCellBodyEvolution.ClampToEnvelope(limb.pivot + limb.direction * limb.length, .016f);
            Vector3 axis = tip - limb.pivot;
            limb.length = Mathf.Max(.025f, axis.magnitude); limb.direction = axis.sqrMagnitude > .000001f ? axis.normalized : Vector3.up;
            Vector3 tangent = Vector3.Cross(limb.direction, Mathf.Abs(limb.direction.y) > .85f ? Vector3.right : Vector3.up).normalized;
            Vector3 bitangent = Vector3.Cross(limb.direction, tangent).normalized;
            int count = 0; foreach (DreamCell cell in body.cells) if (cell.appendageId == limb.id) count++;
            int index = 0;
            foreach (DreamCell cell in body.cells) if (cell.appendageId == limb.id) {
                int ring = index / 4, rings = Math.Max(1, (count + 3) / 4);
                float t = rings <= 1 ? .5f : ring / (float)(rings - 1);
                float angle = (index % 4) * Mathf.PI * .5f + ring * .25f;
                float width = limb.radius * (.75f + Mathf.Sin(t * Mathf.PI) * .25f);
                Vector3 p = limb.pivot + limb.direction * (limb.length * t) + (tangent * Mathf.Cos(angle) + bitangent * Mathf.Sin(angle)) * width;
                cell.radius = Mathf.Min(cell.radius, .0134f);
                cell.position = DreamCellBodyEvolution.ClampToEnvelope(p, cell.radius); index++;
            }
        }
        var ids = new Dictionary<int, DreamCell>(body.cells.Count);
        foreach (DreamCell cell in body.cells) ids.Add(cell.id, cell);
        foreach (DreamCellLink edge in body.links)
            if ((ids[edge.from].position - ids[edge.to].position).sqrMagnitude > DreamCellBodyEvolution.MaximumLinkDistance * DreamCellBodyEvolution.MaximumLinkDistance)
                edge.inheritedAxon = true;
    }

    public static int Signature(DreamAdaptiveMorphology a)
    {
        if (a?.appendages == null) return 0;
        unchecked {
            int hash = a.pending != null && a.pending.active ? a.pending.appendageId : 0;
            foreach (DreamCellAppendage limb in a.appendages) {
                hash = hash * 16777619 ^ limb.id; hash = hash * 16777619 ^ limb.parentId;
                hash = hash * 16777619 ^ (int)limb.purpose; hash = hash * 16777619 ^ (int)limb.state;
                hash = hash * 16777619 ^ Mathf.RoundToInt(limb.length * 100000f);
            }
            return hash;
        }
    }

    private static bool Unit(float value) => Range(value, 0f, 1f);
    private static bool Range(float value, float low, float high) => DreamCellBodyEvolution.Range(value, low, high);
    private static bool ValidProportions(Vector3 p) => Range(p.x, .8f, 1.2f) && Range(p.y, .8f, 1.2f) && Range(p.z, .8f, 1.2f);
    private static float Signed(System.Random random) => (float)random.NextDouble() * 2f - 1f;
}
