#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class DreamAdaptiveMorphologyChecks
{
    public static void ValidateAlgorithms()
    {
        DreamCellBodyGenome full = Mature(417);
        Require(full.cells.Count == DreamCellBodyEvolution.MaximumCells && full.maturity == 1f, "fixture did not mature to the cell budget");
        int before = DreamCellBodyEvolution.Signature(full);
        for (int i = 0; i < 20; i++) DreamCellBodyEvolution.TryEvolve(full, i * 71);
        Require(full.adaptation.appendages.Count == 0 && full.adaptation.retained == 0 && before == DreamCellBodyEvolution.Signature(full),
            "unobserved adult structure was declared effective");

        // These are controlled measured-outcome fixtures, not direct edits to the
        // retention state: the production ABAB learner must accept/reject them.
        var guided = new int[4];
        for (int purpose = 0; purpose < 4; purpose++) for (int seed = 0; seed < 12; seed++) {
            DreamCellBodyGenome body = DreamCellBodyEvolution.Clone(full);
            Observe(body, (DreamAppendagePurpose)purpose);
            Require(Propose(body, 911 + seed * 101), "feedback did not permit a provisional structure");
            DreamCellAppendage limb = Pending(body);
            if ((int)limb.purpose == purpose) guided[purpose]++;
            Require(limb.state == DreamAppendageState.Trial && limb.championGain == 0f && body.adaptation.retained == 0,
                "new organ skipped disabled-control baseline and measured probation");
        }
        for (int purpose = 0; purpose < 4; purpose++) Require(guided[purpose] >= 7, "different environments did not guide different structural purposes");

        DreamCellBodyGenome rejected = DreamCellBodyEvolution.Clone(full);
        Observe(rejected, DreamAppendagePurpose.Reach);
        int priorGeometry = DreamCellBodyEvolution.Signature(rejected);
        Require(Propose(rejected, 771), "failed to build rejection fixture");
        Train(Pending(rejected), false);
        Require(Pending(rejected).state == DreamAppendageState.Rejected, "repeated harmful physical outcomes did not reject the trial");
        Require(DreamCellBodyEvolution.TryEvolve(rejected, 992), "rejected structure did not return an applyable rollback");
        Require(rejected.adaptation.retracted == 1 && rejected.adaptation.appendages.Count == 0 &&
            DreamCellBodyEvolution.Signature(rejected) == priorGeometry, "failed experiment did not restore its cells and body proportions");

        DreamCellBodyGenome ongoing = DreamCellBodyEvolution.Clone(full);
        var preserved = new Dictionary<ulong, float>();
        var cells = new Dictionary<int, DreamCell>();
        foreach (DreamCell cell in ongoing.cells) cells.Add(cell.id, new DreamCell { id = cell.id, bias = cell.bias, activity = cell.activity,
            sensoryChannel = cell.sensoryChannel, motorChannel = cell.motorChannel });
        foreach (DreamCellLink edge in ongoing.links) preserved.Add(Pair(edge.from, edge.to), edge.weight);
        var shapesAfterHundred = new HashSet<int>(); int proposals = 0, actualBranches = 0;
        for (int experiment = 0; experiment < 80; experiment++) {
            Observe(ongoing, (DreamAppendagePurpose)(experiment % 4));
            Require(Propose(ongoing, experiment * 997 + 113), "saturated mature body stopped exploring structure");
            DreamCellAppendage limb = Pending(ongoing);
            if (limb.parentId > 0) actualBranches++;
            int trialGeometry = DreamCellBodyEvolution.Signature(ongoing);
            Train(limb, true);
            Require(limb.state == DreamAppendageState.Retained && limb.controlAccepted >= 2 && limb.actualUses >= 4,
                "useful organ did not learn and pass repeat controlled outcome comparisons");
            Require(DreamCellBodyEvolution.TryEvolve(ongoing, experiment * 997 + 114), "validated structure was not retained");
            Require(ongoing.cells.Count == full.cells.Count && ongoing.adaptation.appendages.Count <= DreamAdaptiveMorphologyEvolution.MaximumAppendages &&
                DreamCellBodyEvolution.IsValid(ongoing), "continued branching exceeded a body/neural safety budget");
            if (ongoing.generation > 100) shapesAfterHundred.Add(trialGeometry);
            foreach (DreamCell cell in ongoing.cells) {
                DreamCell old = cells[cell.id];
                Require(old.bias == cell.bias && old.activity == cell.activity && old.sensoryChannel == cell.sensoryChannel && old.motorChannel == cell.motorChannel,
                    "reallocated cells lost their acquired neuron identity/ports");
            }
            foreach (DreamCellLink edge in ongoing.links) Require(preserved[Pair(edge.from, edge.to)] == edge.weight, "morphology replaced a learned axon weight");
            proposals++;
        }
        Require(ongoing.generation > 100 && shapesAfterHundred.Count > 15 && proposals == 80 && actualBranches > 0 && ongoing.adaptation.retained == 80,
            "adult growth settled into a fixed template or changed only counters");
        Observe(ongoing, DreamAppendagePurpose.Support); Require(Propose(ongoing, 17111), "could not open resumable late-life trial");
        DreamCellAppendage partial = Pending(ongoing);
        for (int step = 0; step < 11; step++) Feed(partial, true);
        var restored = JsonUtility.FromJson<DreamCellBodyGenome>(JsonUtility.ToJson(ongoing));
        var isolated = DreamCellBodyEvolution.Clone(ongoing);
        Require(DreamCellBodyEvolution.IsValid(restored) && JsonUtility.ToJson(isolated) == JsonUtility.ToJson(ongoing), "adaptive checkpoint failed exact clone/JSON roundtrip");
        isolated.adaptation.appendages[0].controlGain = .999f;
        Require(isolated.adaptation.appendages[0].controlGain != ongoing.adaptation.appendages[0].controlGain, "adaptive clone aliases control learning");
        for (int step = 0; step < 80; step++) { Feed(Pending(ongoing), true); Feed(Pending(restored), true); }
        DreamCellBodyEvolution.TryEvolve(ongoing, 17112); DreamCellBodyEvolution.TryEvolve(restored, 17112);
        Require(JsonUtility.ToJson(ongoing) == JsonUtility.ToJson(restored), "save/reload changed the rest of an in-progress limb experiment");

        DreamCellBodyGenome legacy = Mature(517); legacy.version = 2; legacy.adaptation = null;
        foreach (DreamCell cell in legacy.cells) { cell.baselinePosition = Vector3.zero; cell.appendageId = 0; }
        int[] oldIds = legacy.cells.ConvertAll(cell => cell.id).ToArray();
        Require(DreamCellBodyEvolution.UpgradeLegacy(legacy, legacy.anatomy) && legacy.version == 3, "v2 learned body failed schema upgrade");
        for (int i = 0; i < oldIds.Length; i++) Require(legacy.cells[i].id == oldIds[i] && legacy.cells[i].baselinePosition == legacy.cells[i].position, "upgrade reset existing cell identities");
        var malformed = DreamCellBodyEvolution.Clone(ongoing); malformed.adaptation.appendages[0].direction = Vector3.zero;
        Require(!DreamCellBodyEvolution.IsValid(malformed), "zero-axis dynamic joint accepted");
        malformed = DreamCellBodyEvolution.Clone(ongoing); malformed.cells[0].appendageId = int.MaxValue;
        Require(!DreamCellBodyEvolution.IsValid(malformed), "cell references a nonexistent dynamic organ");
        Debug.Log("DREAM_ADAPTIVE_MORPHOLOGY_PASS: feedback-guided support/reach/sense/balance trials, disabled/active ABAB validation, harmful-organ rollback,80 learned structural experiments beyond100 generations at1536 cells, persistent branching/ports/weights, v2 upgrade and exact mid-trial replay.");
    }

    private static DreamCellBodyGenome Mature(int seed)
    {
        DreamCellBodyGenome body = DreamCellBodyEvolution.Create(seed);
        for (int i = 0; i < 12; i++) DreamCellBodyEvolution.TryEvolve(body, 51 + i * 37);
        return body;
    }
    private static void Observe(DreamCellBodyGenome body, DreamAppendagePurpose purpose)
    {
        for (int sample = 0; sample < 100; sample++) DreamAppendageLearning.ObserveEnvironment(body, .1f, .1f,
            purpose == DreamAppendagePurpose.Balance ? 1.5f : .1f, purpose == DreamAppendagePurpose.Support,
            purpose == DreamAppendagePurpose.Support ? 1f : purpose == DreamAppendagePurpose.Balance ? .8f : 0f,
            purpose != DreamAppendagePurpose.Sense, purpose == DreamAppendagePurpose.Reach ? 1f : 0f, true);
    }
    private static bool Propose(DreamCellBodyGenome body, int seed)
    {
        for (int attempt = 0; attempt < 12; attempt++) if (DreamCellBodyEvolution.TryEvolve(body, seed + attempt * 137) && body.adaptation.pending.active) return true;
        return false;
    }
    private static DreamCellAppendage Pending(DreamCellBodyGenome body) => DreamAdaptiveMorphologyEvolution.Find(body, body.adaptation.pending.appendageId);
    private static void Train(DreamCellAppendage appendage, bool helpful)
    {
        int budget = Mathf.CeilToInt(DreamAppendageLearning.WindowSeconds / .05f) * 4 * 9 + 16;
        for (int step = 0; step < budget && appendage.state == DreamAppendageState.Trial; step++) Feed(appendage, helpful);
    }
    private static void Feed(DreamCellAppendage appendage, bool helpful)
    {
        bool candidate = appendage.evaluation.active && (appendage.evaluation.phase & 1) == 1;
        DreamAppendageLearning.RecordOutcome(appendage, .05f, candidate ? helpful ? .45f : -.25f : .10f,
            candidate && helpful ? .018f : .01f, candidate, 73, 2, true);
    }
    private static ulong Pair(int a, int b) => ((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
    private static void Require(bool value, string message) { if (!value) throw new InvalidOperationException("Adaptive morphology: " + message); }
}
#endif
