#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static class DreamNeuralChecks
{
    public static void ValidateAlgorithms()
    {
        DreamMotionLibrary library = DreamMotionEvolution.CreateDefault(1813);
        int originalNeurons = library.brain.neurons.Count, originalEdges = library.brain.synapses.Count;
        int priorSignature = DreamNeuralEvolution.Signature(library.brain);
        var senses = new DreamNeuralSenses { visible = true, distance = 3f, grounded = true, hasWaypoint = true, bearing = .6f };
        var scratch = new float[DreamNeuralEvolution.MaximumNeurons];
        for (int step = 0; step < 30; step++) DreamMotionEvolution.TryEvolve(library, step * 71);
        Require(DreamNeuralEvolution.Signature(library.brain) == priorSignature && library.brain.neurons.Count == originalNeurons,
            "neural evolution accepted novelty before collecting evidence");
        DreamLearningChecks.SeedEvidence(library, 12);
        for (int step = 0; step < 160; step++) {
            if (step % 8 == 0) DreamLearningChecks.SeedEvidence(library, 1);
            DreamMotionEvolution.TryEvolve(library, 131 + step * 71);
            DreamNeuralEvolution.Step(library.brain, senses, scratch);
            Require(DreamNeuralEvolution.IsValid(library.brain), "evolution produced invalid neural state");
            Require(library.brain.neurons.Count >= originalNeurons && library.brain.synapses.Count >= originalEdges, "graph complexity regressed");
        }
        Require(library.brain.neurons.Count <= DreamNeuralEvolution.MaximumNeurons && library.brain.synapses.Count <= DreamNeuralEvolution.MaximumSynapses,
            "experience-driven evolution exceeded its finite resource budget");
        Require(DreamNeuralEvolution.Signature(library.brain) != priorSignature, "measured experience did not alter neural parameters");
        var behaviors = new HashSet<DreamMonsterBehavior>();
        foreach (DreamMotionGenome action in library.actions) behaviors.Add(action.behavior);
        Require(behaviors.Count == DreamNeuralEvolution.BehaviorCount, "neural growth did not unlock executable behavioral skills");
        Require(library.brain.trials == library.brain.accepted + library.brain.rejected, "neural proposal accounting is inconsistent");

        DreamNeuralGenome original = DreamNeuralEvolution.Clone(library.brain);
        DreamNeuralGenome restored = JsonUtility.FromJson<DreamNeuralGenome>(JsonUtility.ToJson(original));
        for (int step = 0; step < 20; step++) {
            senses.phase = step * .25f;
            DreamNeuralEvolution.Step(original, senses, scratch); DreamNeuralEvolution.Step(restored, senses, scratch);
        }
        Require(JsonUtility.ToJson(original) == JsonUtility.ToJson(restored), "JSON reload changed the next recurrent responses");
        DreamNeuralGenome isolated = DreamNeuralEvolution.Clone(original);
        isolated.synapses[0].weight = 1.999f; isolated.memory[0] = .123f;
        Require(original.synapses[0].weight != isolated.synapses[0].weight && original.memory[0] != isolated.memory[0], "graph or memory clone aliases its source");
        isolated.synapses[0].weight = float.NaN;
        Require(!DreamNeuralEvolution.IsValid(isolated), "NaN synapse accepted");
        isolated = DreamNeuralEvolution.Clone(original); isolated.synapses[0].to = int.MaxValue;
        Require(!DreamNeuralEvolution.IsValid(isolated), "out-of-range neural address accepted");
        isolated = DreamNeuralEvolution.Clone(original); isolated.memory = new float[9999];
        Require(!DreamNeuralEvolution.IsValid(isolated), "unbounded recurrent memory accepted");
        isolated = DreamNeuralEvolution.Clone(original); isolated.synapses.Add(isolated.synapses[0]);
        Require(!DreamNeuralEvolution.IsValid(isolated), "over-budget/duplicate synapse accepted");

        DreamMotionLibrary early = DreamMotionEvolution.CreateDefault(77), changed = DreamMotionEvolution.Clone(early);
        DreamLearningChecks.SeedEvidence(changed, 12);
        for (int i = 0; i < 40; i++) DreamMotionEvolution.TryEvolve(changed, i * 91);
        Array.Clear(early.brain.memory, 0, early.brain.memory.Length);
        Array.Clear(changed.brain.memory, 0, changed.brain.memory.Length);
        float responseDifference = 0f;
        for (int step = 0; step < 40; step++) {
            senses.phase = step * .2f; senses.bearing = Mathf.Sin(step * .3f);
            DreamNeuralEvolution.Step(early.brain, senses, scratch); DreamNeuralEvolution.Step(changed.brain, senses, scratch);
            for (int i = DreamNeuralEvolution.InputCount; i < DreamNeuralEvolution.HiddenStart; i++)
                responseDifference += Mathf.Abs(early.brain.memory[i] - changed.brain.memory[i]);
        }
        Require(responseDifference > .1f, "learned parameters changed counters but no sensory response");
        DreamNeuralGenome visible = DreamNeuralEvolution.Clone(early.brain), hidden = DreamNeuralEvolution.Clone(early.brain);
        for (int step = 0; step < 30; step++) {
            senses.visible = true; DreamNeuralEvolution.Step(visible, senses, scratch);
            senses.visible = false; DreamNeuralEvolution.Step(hidden, senses, scratch);
        }
        Require(Mathf.Abs(visible.memory[DreamNeuralEvolution.InputCount + (int)DreamMonsterBehavior.Approach] -
            hidden.memory[DreamNeuralEvolution.InputCount + (int)DreamMonsterBehavior.Approach]) > .1f, "visibility is disconnected from behavioral neural output");

        // Holding stimuli and random rolls fixed isolates the circuit's effect on decisions.
        DreamMotionLibrary explorePrior = DreamMotionEvolution.Clone(early), approachPrior = DreamMotionEvolution.Clone(early);
        DreamNeuralGenome prefersExplore = explorePrior.brain, prefersObserve = approachPrior.brain;
        for (int i = 0; i < DreamNeuralEvolution.BehaviorCount; i++) {
            prefersExplore.memory[DreamNeuralEvolution.InputCount + i] = i == 0 ? 1f : -1f;
            prefersObserve.memory[DreamNeuralEvolution.InputCount + i] = i == (int)DreamMonsterBehavior.Approach ? 1f : -1f;
        }
        int changedDecisions = 0;
        senses.visible = true; senses.distance = 4f; senses.stuck = 0f;
        for (int i = 0; i < 100; i++)
            if (DreamNeuralEvolution.SelectBehavior(prefersExplore, explorePrior, senses, (i + .5f) / 100f) !=
                DreamNeuralEvolution.SelectBehavior(prefersObserve, approachPrior, senses, (i + .5f) / 100f)) changedDecisions++;
        Require(changedDecisions > 30, "neural priors do not affect behavior selection before direct experience");
        DreamMotionLibrary legacy = DreamMotionEvolution.Clone(JsonUtility.FromJson<DreamMotionLibrary>("{\"version\":1}"));
        Require(DreamNeuralEvolution.IsValid(legacy.brain), "legacy motion archives cannot acquire a valid initial brain");
        Debug.Log("DREAM_NEURAL_ALGORITHMS_PASS: experience-gated evolution within64 neurons/256 synapses;12 executable behaviors; learned sensory/decision effects; recurrent JSON replay; clone isolation; malformed archive rejection.");
    }

    public static void ValidateRuntime()
    {
        Vector3 origin = new Vector3(7200f, 0f, 7200f);
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.transform.position = origin + Vector3.down * .05f; floor.transform.localScale = new Vector3(8f, .1f, 8f);
        GameObject actor = new GameObject("Neural controller runtime fixture");
        try {
            var agent = actor.AddComponent<DreamMonsterAgent>();
            agent.Initialize(new DreamCreatureMorphology(), DreamMotionEvolution.CreateDefault(67), origin, 67);
            Physics.SyncTransforms();
            DreamMotionLibrary checkpoint = agent.CaptureMotionLibrary();
            DreamCreatureMorphology morphology = agent.CaptureMorphology();
            DreamMotionLibrary evolved = DreamMotionEvolution.Clone(checkpoint);
            DreamLearningChecks.SeedEvidence(evolved, 12);
            for (int i = 0; i < 100; i++) DreamMotionEvolution.TryEvolve(evolved, i * 137);
            Require(agent.ApplyEvolution(morphology, evolved), "valid evolved brain failed live binding");
            int expectedSignature = DreamNeuralEvolution.Signature(evolved.brain);
            Require(agent.NeuralSignature == expectedSignature && agent.NeuralSignature != DreamNeuralEvolution.Signature(checkpoint.brain),
                "live agent did not adopt the learned circuit");
            Vector4 firstMotor = agent.NeuralMotorOutput;
            var performed = new HashSet<DreamMonsterBehavior>();
            for (int frame = 0; frame < 18000; frame++) {
                agent.Tick(.025f, origin + Vector3.forward, true, origin + Vector3.right * 4f, true);
                performed.Add(agent.CurrentBehavior);
            }
            Require(agent.CaptureMotionLibrary().brain.steps > 1000 && Vector4.Distance(firstMotor, agent.NeuralMotorOutput) > .02f,
                "live recurrent controller did not process sensory input");
            Require(performed.Count > 2, "learned/exploratory behavioral choices did not reach the live actor");
            Require(agent.GetComponent<Animator>() == null, "custom motion unexpectedly relies on an Animator asset");
            expectedSignature = agent.NeuralSignature;
            var invalid = agent.CaptureMotionLibrary(); invalid.brain.synapses[0].weight = float.NaN;
            Require(!agent.ApplyEvolution(morphology, invalid) && agent.NeuralSignature == expectedSignature, "invalid neural proposal modified live state");
            Require(agent.ApplyEvolution(morphology, checkpoint) && agent.NeuralSignature == DreamNeuralEvolution.Signature(checkpoint.brain),
                "rollback did not restore the previous neural topology/weights");
            Require(JsonUtility.ToJson(agent.CaptureMotionLibrary().brain) == JsonUtility.ToJson(checkpoint.brain), "rollback did not restore recurrent memory");
        } finally { UnityEngine.Object.DestroyImmediate(actor); UnityEngine.Object.DestroyImmediate(floor); }
        Debug.Log("DREAM_NEURAL_RUNTIME_PASS: bound evolved graph, sensory-driven motor outputs, expanded live behaviors, invalid proposal rejection and exact brain rollback without Animator.");
    }
    private static void Require(bool condition, string message) { if (!condition) throw new InvalidOperationException("Dream neural: " + message); }
}
#endif
