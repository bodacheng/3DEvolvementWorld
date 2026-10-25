#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class DreamCellBodyChecks
{
    public static void ValidateAlgorithms()
    {
        var silhouettes = new HashSet<int>();
        for (int seed = 0; seed < 12; seed++) {
            DreamCreatureBodyKind kind = (DreamCreatureBodyKind)(seed % 3);
            DreamCellBodyGenome a = DreamCellBodyEvolution.Create(131 + seed * 119, null, kind);
            DreamCellBodyGenome b = DreamCellBodyEvolution.Create(131 + seed * 119, null, kind);
            Require(DreamCellBodyEvolution.IsValid(a) && a.cells.Count == DreamCellBodyEvolution.InitialCells, "seed created an invalid/disconnected cell body");
            Require(JsonUtility.ToJson(a) == JsonUtility.ToJson(b), "cell construction is not seeded deterministic");
            silhouettes.Add(DreamCellBodyEvolution.Signature(a));
        }
        Require(silhouettes.Count == 12, "different seeds reused a fixed body silhouette");
        DreamCellBodyGenome original = DreamCellBodyEvolution.Create(913);
        DreamCellBodyGenome evolving = DreamCellBodyEvolution.Clone(original);
        int firstSignature = DreamCellBodyEvolution.Signature(evolving), accepted = 0;
        var inherited = new Dictionary<ulong, float>();
        var bindPositions = new Dictionary<int, Vector3>();
        foreach (DreamCell cell in evolving.cells) bindPositions.Add(cell.id, cell.position);
        foreach (DreamCellLink edge in evolving.links) {
            edge.weight = .8f; edge.eligibility = .02f;
            inherited.Add(Pair(edge.from, edge.to), edge.weight);
        }
        for (int generation = 0; generation < 36; generation++) {
            if (DreamCellBodyEvolution.TryEvolve(evolving, generation * 379 + 7)) accepted++;
            Require(DreamCellBodyEvolution.IsValid(evolving), "structural evolution broke the capsule/link/resource constraints");
            foreach (DreamCellLink edge in evolving.links) if (inherited.TryGetValue(Pair(edge.from, edge.to), out float weight))
                Require(edge.weight == weight, "body growth replaced a retained learned connection");
            foreach (DreamCell cell in evolving.cells) if (bindPositions.TryGetValue(cell.id, out Vector3 position))
                Require(cell.position == position, "growth randomly rearranged an established anatomical binding");
        }
        Require(accepted >= 10 && evolving.cells.Count > original.cells.Count && evolving.cells.Count <= DreamCellBodyEvolution.MaximumCells &&
            DreamCellBodyEvolution.Signature(evolving) != firstSignature, "anatomical development did not reach its bounded cell budget");
        Require(evolving.adaptation.appendages.Count == 0 && evolving.adaptation.retained == 0,
            "unobserved mature anatomy fabricated a useful adaptive appendage");
        Require(evolving.trials == evolving.accepted + evolving.rejected, "cell proposal accounting changed");
        evolving.gaitPhase = .37f; evolving.walkingAmount = .42f; evolving.headYaw = 12f;
        DreamCellBodyGenome isolated = DreamCellBodyEvolution.Clone(evolving);
        Require(isolated.gaitPhase == evolving.gaitPhase && isolated.walkingAmount == evolving.walkingAmount && isolated.headYaw == evolving.headYaw,
            "cloning lost the anatomical locomotion checkpoint");
        isolated.cells[0].bias = .99f; isolated.links[0].weight = -1.2f;
        Require(evolving.cells[0].bias != isolated.cells[0].bias && evolving.links[0].weight != isolated.links[0].weight, "cell clone aliases living state");
        isolated = DreamCellBodyEvolution.Clone(original); isolated.cells[0].position = new Vector3(float.NaN, .5f, 0f);
        Require(!DreamCellBodyEvolution.IsValid(isolated), "nonfinite cell position accepted");
        isolated = DreamCellBodyEvolution.Clone(original); isolated.cells[0].position = new Vector3(.24f, .5f, 0f);
        Require(!DreamCellBodyEvolution.IsValid(isolated), "body omitted sphere radius/motor deformation from capsule safety");
        isolated = DreamCellBodyEvolution.Clone(original); isolated.links.Add(isolated.links[0]);
        Require(!DreamCellBodyEvolution.IsValid(isolated), "duplicate neural connection accepted");
        isolated = DreamCellBodyEvolution.Clone(original); isolated.cells[0].activity = float.PositiveInfinity;
        Require(!DreamCellBodyEvolution.IsValid(isolated), "nonfinite saved activity accepted");
        isolated = DreamCellBodyEvolution.Clone(original); isolated.gaitPhase = float.NaN;
        Require(!DreamCellBodyEvolution.IsValid(isolated), "nonfinite anatomical gait phase accepted");
        isolated = DreamCellBodyEvolution.Clone(original); isolated.cells[1].id = isolated.cells[0].id;
        Require(!DreamCellBodyEvolution.IsValid(isolated), "duplicate stable cell identity accepted");
        isolated = DreamCellBodyEvolution.Clone(original);
        int disconnected = isolated.cells[isolated.cells.Count / 2].id;
        isolated.links.RemoveAll(edge => edge.from == disconnected || edge.to == disconnected);
        Require(!DreamCellBodyEvolution.IsValid(isolated), "disconnected cell accepted as part of a shared nervous system");

        ValidateConduction(original);
        ValidateOutcomeLearning(original);
        ValidateSteadyStateAllocation(original);
        Debug.Log("DREAM_CELL_BODY_ALGORITHMS_PASS: 600–1536 bounded tiny cells, seeded anatomical development, no fabricated useful organs without outcomes, inherited learned edges, localized causal signal propagation, outcome-dependent plasticity/motor response, pause, exact JSON replay and allocation-free steady signal/validation ticks.");
    }

    private static void ValidateConduction(DreamCellBodyGenome source)
    {
        DreamCellBodyGenome body = DreamCellBodyEvolution.Clone(source);
        foreach (DreamCell cell in body.cells) { cell.bias = 0f; cell.activity = 0f; cell.sensoryChannel = -1; }
        foreach (DreamCellLink edge in body.links) { edge.weight = .5f; edge.eligibility = 0f; }
        body.cells[0].sensoryChannel = 0;
        var distance = new Dictionary<int, int> { [body.cells[0].id] = 0 };
        var queue = new Queue<int>(); queue.Enqueue(body.cells[0].id);
        while (queue.Count > 0) {
            int current = queue.Dequeue();
            foreach (DreamCellLink edge in body.links) {
                int neighbor = edge.from == current ? edge.to : edge.to == current ? edge.from : -1;
                if (neighbor >= 0 && !distance.ContainsKey(neighbor)) { distance.Add(neighbor, distance[current] + 1); queue.Enqueue(neighbor); }
            }
        }
        int distant = body.cells.FindIndex(cell => distance[cell.id] == 3);
        Require(distant >= 0, "cell graph has no local propagation distance");
        var network = new DreamCellNetwork(body);
        var senses = new DreamNeuralSenses { visible = true, grounded = true };
        network.Step(senses, Vector4.zero, DreamCellNetwork.SignalInterval, false);
        Require(network.Activity[0] > .1f && network.Activity[distant] == 0f, "sensory stimulus was broadcast instead of localized");
        for (int step = 0; step < 2; step++) network.Step(senses, Vector4.zero, DreamCellNetwork.SignalInterval, false);
        Require(network.Activity[distant] == 0f, "signal crossed several neighbor links in a single synchronous step");
        network.Step(senses, Vector4.zero, DreamCellNetwork.SignalInterval, false);
        Require(network.Activity[distant] > .00001f, "signal never propagated into connected nonsensory cells");
    }

    private static void ValidateOutcomeLearning(DreamCellBodyGenome source)
    {
        var positive = new DreamCellNetwork(source); var negative = new DreamCellNetwork(source);
        var senses = new DreamNeuralSenses { visible = true, distance = 1.4f, grounded = true, hasWaypoint = true,
            speed = .8f, bearing = .5f, playerApproach = .3f };
        Vector4 motors = new Vector4(.7f, .3f, -.2f, .4f);
        for (int interval = 0; interval < 40; interval++) {
            for (int step = 0; step < 9; step++) {
                positive.Step(senses, motors, DreamCellNetwork.SignalInterval);
                negative.Step(senses, motors, DreamCellNetwork.SignalInterval);
            }
            Require(positive.ApplyReward(.9f, .75f) && negative.ApplyReward(-.9f, .75f), "measured outcomes did not train eligible local connections");
        }
        float edgeDifference = 0f;
        for (int edge = 0; edge < positive.Genome.links.Count; edge++) edgeDifference += Mathf.Abs(positive.Genome.links[edge].weight - negative.Genome.links[edge].weight);
        Require(edgeDifference > 1f && (positive.MotorOutput - negative.MotorOutput).magnitude > .02f,
            "opposite observed outcomes changed counters without changing learned motors");
        Require(positive.Genome.learningUpdates == 40 && DreamCellBodyEvolution.Signature(positive.Genome) == DreamCellBodyEvolution.Signature(source),
            "online experience mutated body geometry or lost its measured update count");
        string before = LinkState(positive.Genome);
        positive.Step(senses, motors, DreamCellNetwork.SignalInterval, false);
        Require(!positive.ApplyReward(1f) && LinkState(positive.Genome) == before, "paused learning changed weights or eligibility");
        positive.Step(senses, motors, DreamCellNetwork.SignalInterval, true);
        before = LinkState(positive.Genome);
        Require(!positive.ApplyReward(0f) && before == LinkState(positive.Genome), "unmeasured/zero reward fabricated useful experience");

        DreamCellBodyGenome saved = positive.Capture();
        var restored = new DreamCellNetwork(JsonUtility.FromJson<DreamCellBodyGenome>(JsonUtility.ToJson(saved)));
        for (int step = 0; step < 24; step++) {
            senses.bearing = Mathf.Sin(step * .2f);
            positive.Step(senses, motors, .04f); restored.Step(senses, motors, .04f);
            if (step % 9 == 8) { positive.ApplyReward(.4f, .75f); restored.ApplyReward(.4f, .75f); }
        }
        Require(JsonUtility.ToJson(positive.Capture()) == JsonUtility.ToJson(restored.Capture()), "restoring the cell nervous system changed its next learned responses");
        DreamCellBodyGenome stale = DreamCellBodyEvolution.Clone(source);
        DreamCellBodyEvolution.TryEvolve(stale, 222);
        DreamCellBodyGenome latest = positive.Capture();
        positive.ApplyGenome(stale, true);
        var retained = new Dictionary<ulong, float>();
        foreach (DreamCellLink edge in latest.links) retained.Add(Pair(edge.from, edge.to), edge.weight);
        foreach (DreamCellLink edge in positive.Genome.links) if (retained.TryGetValue(Pair(edge.from, edge.to), out float weight))
            Require(edge.weight == weight, "a stale morphological proposal overwrote newer successful experience");
        Require(positive.Genome.learningUpdates == latest.learningUpdates && positive.CellCount > source.cells.Count,
            "rebinding growth lost learned history or new cells");
    }

    private static string LinkState(DreamCellBodyGenome body)
    {
        var copy = new DreamCellBodyGenome { links = body.links, cells = new List<DreamCell>() };
        return JsonUtility.ToJson(copy);
    }

    private static void ValidateSteadyStateAllocation(DreamCellBodyGenome source)
    {
        var network = new DreamCellNetwork(source);
        var senses = new DreamNeuralSenses { visible = true, grounded = true, distance = 2f, bearing = .25f };
        for (int warmup = 0; warmup < 24; warmup++) {
            network.Step(senses, Vector4.zero, .05f);
            DreamCellBodyEvolution.IsValid(network.Genome);
        }
        bool valid = true;
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int tick = 0; tick < 128; tick++) {
            network.Step(senses, Vector4.zero, .05f);
            valid &= DreamCellBodyEvolution.IsValid(network.Genome);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Require(valid && allocated == 0, "steady cell signaling/validation allocated " + allocated + " managed bytes");
    }
    private static ulong Pair(int a, int b) => ((ulong)(uint)Math.Min(a, b) << 32) | (uint)Math.Max(a, b);
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException("Cell organism: " + message); }
}
#endif
