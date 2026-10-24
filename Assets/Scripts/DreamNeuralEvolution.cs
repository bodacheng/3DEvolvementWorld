using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class DreamNeuron
{
    public float bias;
    public float response = .45f;
}

[Serializable]
public sealed class DreamSynapse
{
    public int from, to;
    public float weight;
}

// A bounded recurrent controller trained from observed outcomes. Contextual Q values
// supply the primary policy; these outputs learn a compact value prior and motor state.
// Inputs, behavior outputs and motor outputs have stable addresses; new interneurons are
// appended. Memory is archived alongside weights so the next sensory step can be replayed.
[Serializable]
public sealed class DreamNeuralGenome
{
    public int version = 1;
    public int seed, generation, trials, accepted, rejected, steps;
    public int experienceCount, trainingUpdates;
    public List<DreamNeuron> neurons = new List<DreamNeuron>();
    public List<DreamSynapse> synapses = new List<DreamSynapse>();
    public float[] memory;
}

public struct DreamNeuralSenses
{
    public bool visible, hasWaypoint, grounded;
    public float distance, stuck, speed, bearing, phase, playerApproach, playerSpeed;
}

public static class DreamNeuralEvolution
{
    public const int InputCount = 8;
    public const int BehaviorCount = 12;
    public const int MotorCount = 4;
    public const int HiddenStart = InputCount + BehaviorCount + MotorCount;
    public const int InitialNeurons = HiddenStart + 4;
    public const int MaximumNeurons = 64;
    public const int MaximumSynapses = 256;

    public static DreamNeuralGenome Create(int seed)
    {
        var brain = new DreamNeuralGenome { seed = seed, memory = new float[InitialNeurons] };
        var random = new System.Random(seed);
        for (int i = 0; i < InitialNeurons; i++) brain.neurons.Add(new DreamNeuron { bias = Signed(random) * .08f });
        for (int output = 0; output < BehaviorCount + MotorCount; output++) {
            Link(brain, output % InputCount, InputCount + output, Signed(random) * .6f);
            Link(brain, (output + 3) % InputCount, InputCount + output, Signed(random) * .6f);
            Link(brain, InputCount + output, InputCount + output, .18f);
        }
        // Sensor semantics: visibility, proximity, obstruction, route, speed, grounded,
        // signed observer bearing, slow oscillator. The last is a bounded internal clock.
        Link(brain, 0, InputCount + (int)DreamMonsterBehavior.Approach, .75f);
        Link(brain, 1, InputCount + (int)DreamMonsterBehavior.Retreat, 1.2f);
        Link(brain, 2, InputCount + (int)DreamMonsterBehavior.Avoid, 1.5f);
        Link(brain, 3, InputCount + (int)DreamMonsterBehavior.Explore, .8f);
        Link(brain, 6, InputCount + BehaviorCount, .75f);
        for (int hidden = HiddenStart; hidden < InitialNeurons; hidden++) {
            Link(brain, hidden % InputCount, hidden, .7f);
            Link(brain, hidden, hidden, .3f);
            Link(brain, hidden, InputCount + (hidden - HiddenStart), .45f);
        }
        return brain;
    }

    public static bool IsValid(DreamNeuralGenome brain)
    {
        if (brain == null || brain.version != 1 || brain.neurons == null || brain.synapses == null ||
            brain.neurons.Count < InitialNeurons || brain.neurons.Count > MaximumNeurons ||
            brain.synapses.Count < 1 || brain.synapses.Count > MaximumSynapses ||
            brain.memory == null || brain.memory.Length != brain.neurons.Count ||
            brain.generation < 0 || brain.trials < 0 || brain.accepted < 0 || brain.rejected < 0 || brain.steps < 0 ||
            brain.experienceCount < 0 || brain.trainingUpdates < 0) return false;
        for (int i = 0; i < brain.neurons.Count; i++) {
            DreamNeuron neuron = brain.neurons[i];
            if (neuron == null || !Range(neuron.bias, -2f, 2f) || !Range(neuron.response, .1f, .85f) || !Range(brain.memory[i], -1f, 1f)) return false;
        }
        var pairs = new HashSet<int>();
        foreach (DreamSynapse synapse in brain.synapses)
            if (synapse == null || synapse.from < 0 || synapse.from >= brain.neurons.Count ||
                synapse.to < InputCount || synapse.to >= brain.neurons.Count || !Range(synapse.weight, -2f, 2f) ||
                !pairs.Add(synapse.from * MaximumNeurons + synapse.to)) return false;
        return true;
    }

    public static DreamNeuralGenome Clone(DreamNeuralGenome source)
    {
        if (!IsValid(source)) return null;
        var copy = new DreamNeuralGenome { seed = source.seed, generation = source.generation, trials = source.trials,
            accepted = source.accepted, rejected = source.rejected, steps = source.steps,
            experienceCount = source.experienceCount, trainingUpdates = source.trainingUpdates, memory = (float[])source.memory.Clone() };
        foreach (DreamNeuron neuron in source.neurons) copy.neurons.Add(new DreamNeuron { bias = neuron.bias, response = neuron.response });
        foreach (DreamSynapse synapse in source.synapses) copy.synapses.Add(new DreamSynapse { from = synapse.from, to = synapse.to, weight = synapse.weight });
        return copy;
    }

    public static int AvailableBehaviors(DreamNeuralGenome brain) => brain == null ? 7 : Math.Min(BehaviorCount, 7 + brain.experienceCount / 24);

    public static bool TryEvolve(DreamNeuralGenome brain, int seed, DreamLearningState learning = null)
    {
        if (!IsValid(brain)) return false;
        brain.trials = Increment(brain.trials);
        // No measured validation experience means no evidence for promoting a mutation.
        if (!DreamExperienceLearning.IsValid(learning) || learning.validation.Count < 8 || learning.replay.Count < 24) {
            brain.rejected = Increment(brain.rejected); return false;
        }
        var random = new System.Random(unchecked(seed ^ brain.seed ^ brain.trials * 104729));
        DreamNeuralGenome candidate = Clone(brain);
        for (int growth = 0; growth < 2 && candidate.neurons.Count < MaximumNeurons && candidate.synapses.Count <= MaximumSynapses - 4; growth++) {
            int hidden = candidate.neurons.Count;
            candidate.neurons.Add(new DreamNeuron { bias = Signed(random) * .2f, response = .25f + (float)random.NextDouble() * .35f });
            Array.Resize(ref candidate.memory, hidden + 1);
            Link(candidate, random.Next(InputCount), hidden, .5f + (float)random.NextDouble() * .5f);
            Link(candidate, hidden, hidden, .2f + (float)random.NextDouble() * .3f);
            Link(candidate, random.Next(HiddenStart, hidden), hidden, Signed(random) * .7f);
            Link(candidate, hidden, InputCount + random.Next(BehaviorCount), Signed(random) * .9f);
        }
        if (candidate.neurons.Count == brain.neurons.Count && candidate.synapses.Count < MaximumSynapses) {
            for (int attempt = 0; attempt < 20; attempt++)
                if (Link(candidate, random.Next(candidate.neurons.Count), InputCount + random.Next(BehaviorCount), Signed(random))) break;
        }
        // At the resource ceiling, weights and time constants continue changing without
        // appending more objects. No large neural allocations occur in the live tick.
        for (int mutation = 0; mutation < 3; mutation++) {
            DreamSynapse edge = candidate.synapses[random.Next(candidate.synapses.Count)];
            if (edge.to < InputCount || edge.to >= InputCount + BehaviorCount) continue;
            edge.weight = Mathf.Clamp(edge.weight + Signed(random) * .22f, -2f, 2f);
        }
        DreamNeuron output = candidate.neurons[InputCount + random.Next(BehaviorCount)];
        output.bias = Mathf.Clamp(output.bias + Signed(random) * .15f, -2f, 2f);
        output.response = Mathf.Clamp(output.response + Signed(random) * .04f, .1f, .85f);
        // Fit only the training partition. Held-out transitions are never used in gradients.
        for (int sample = 0; sample < Math.Min(32, learning.replay.Count); sample++)
            TrainObserved(candidate, learning.replay[(int)(((long)sample * 17 + brain.trials) % learning.replay.Count)], .025f);
        if (!CanPromote(brain, candidate, learning, out _, out _)) { brain.rejected = Increment(brain.rejected); return false; }
        brain.neurons = candidate.neurons; brain.synapses = candidate.synapses; brain.memory = candidate.memory;
        brain.trainingUpdates = candidate.trainingUpdates;
        brain.generation = Increment(brain.generation); brain.accepted = Increment(brain.accepted);
        return true;
    }

    // Caller validates once when binding a controller, then supplies a fixed scratch buffer.
    public static void Step(DreamNeuralGenome brain, DreamNeuralSenses senses, float[] sums)
    {
        Forward(brain, senses, brain.memory, sums);
        brain.steps = Increment(brain.steps);
    }

    private static void Forward(DreamNeuralGenome brain, DreamNeuralSenses senses, float[] state, float[] sums)
    {
        state[0] = senses.visible ? 1f : -1f;
        state[1] = Mathf.Clamp(1f - senses.distance / 4f, -1f, 1f);
        state[2] = Mathf.Clamp01(senses.stuck);
        state[3] = senses.hasWaypoint ? 1f : -1f;
        state[4] = Mathf.Clamp01(senses.speed / DreamMotionEvolution.MaximumSpeed);
        state[5] = senses.grounded ? 1f : -1f;
        // Stable addresses retain old genomes. Two composite inputs also communicate
        // observed player approach/speed; the exact approach category lives in the Q table.
        state[6] = Mathf.Clamp(senses.bearing * .4f + senses.playerApproach * .6f, -1f, 1f);
        state[7] = Mathf.Clamp(senses.playerSpeed * .6f + Mathf.Sin(senses.phase) * .15f, -1f, 1f);
        for (int i = InputCount; i < brain.neurons.Count; i++) sums[i] = brain.neurons[i].bias;
        foreach (DreamSynapse edge in brain.synapses) sums[edge.to] += state[edge.from] * edge.weight;
        for (int i = InputCount; i < brain.neurons.Count; i++)
            state[i] = Mathf.Lerp(state[i], (float)Math.Tanh(sums[i]), brain.neurons[i].response);
    }

    public static bool TrainObserved(DreamNeuralGenome brain, DreamLearningExperience experience, float rate = .035f)
    {
        if (!IsValid(brain) || experience == null || experience.behavior < 0 || experience.behavior >= BehaviorCount ||
            !DreamExperienceLearning.ValidObservation(experience.before) || !Range(experience.target, -DreamExperienceLearning.MaximumValue, DreamExperienceLearning.MaximumValue) ||
            !Range(rate, 0f, .1f)) return false;
        var state = new float[brain.neurons.Count]; var sums = new float[MaximumNeurons];
        DreamNeuralSenses senses = DreamExperienceLearning.ToSenses(experience.before);
        for (int i = 0; i < 3; i++) Forward(brain, senses, state, sums);
        int output = InputCount + experience.behavior;
        float expected = experience.target / DreamExperienceLearning.MaximumValue;
        float activation = (float)Math.Tanh(sums[output]);
        // Bounded semi-gradient on the observed action's value output. Other actions
        // receive no invented reward; recurrent hidden/motor parameters are not overwritten.
        float delta = rate * (expected - state[output]) * (1f - activation * activation);
        brain.neurons[output].bias = Mathf.Clamp(brain.neurons[output].bias + delta, -2f, 2f);
        foreach (DreamSynapse edge in brain.synapses) if (edge.to == output)
            edge.weight = Mathf.Clamp(edge.weight + delta * state[edge.from], -2f, 2f);
        brain.trainingUpdates = Increment(brain.trainingUpdates);
        return true;
    }

    public static float EvaluatePolicyLoss(DreamNeuralGenome brain, DreamLearningState learning)
    {
        if (!IsValid(brain) || !DreamExperienceLearning.IsValid(learning) || learning.validation.Count == 0) return float.PositiveInfinity;
        var state = new float[brain.neurons.Count]; var sums = new float[MaximumNeurons];
        float loss = 0f, weight = 0f;
        foreach (DreamLearningExperience experience in learning.validation) {
            Array.Clear(state, 0, state.Length);
            DreamNeuralSenses senses = DreamExperienceLearning.ToSenses(experience.before);
            for (int i = 0; i < 3; i++) Forward(brain, senses, state, sums);
            float error = state[InputCount + experience.behavior] - experience.target / DreamExperienceLearning.MaximumValue;
            float importance = experience.reward > .05f ? 1.5f : 1f;
            loss += error * error * importance; weight += importance;
        }
        return loss / weight;
    }

    public static bool CanPromote(DreamNeuralGenome incumbent, DreamNeuralGenome candidate, DreamLearningState learning,
        out float incumbentLoss, out float candidateLoss)
    {
        incumbentLoss = EvaluatePolicyLoss(incumbent, learning); candidateLoss = EvaluatePolicyLoss(candidate, learning);
        if (!DreamExperienceLearning.IsValid(learning) || learning.validation.Count < 8 || learning.replay.Count < 24 ||
            !Range(incumbentLoss, 0f, 4f) || !Range(candidateLoss, 0f, 4f) || candidateLoss >= incumbentLoss - .0000001f) return false;
        var oldState = new float[incumbent.neurons.Count]; var newState = new float[candidate.neurons.Count];
        var scratch = new float[MaximumNeurons];
        // Averages can hide a regression on a successful behavior. Protect every held-out
        // success's value prediction too, allowing only a tiny numerical/training tolerance.
        foreach (DreamLearningExperience experience in learning.validation) {
            Array.Clear(oldState, 0, oldState.Length); Array.Clear(newState, 0, newState.Length);
            DreamNeuralSenses senses = DreamExperienceLearning.ToSenses(experience.before);
            for (int i = 0; i < 3; i++) { Forward(incumbent, senses, oldState, scratch); Forward(candidate, senses, newState, scratch); }
            // Value prediction is not a motor/physics evaluator. Retain motor responses
            // until a future mechanism can measure candidate motor outcomes directly.
            for (int motor = 0; motor < MotorCount; motor++)
                if (Mathf.Abs(oldState[InputCount + BehaviorCount + motor] - newState[InputCount + BehaviorCount + motor]) > .002f) return false;
            if (experience.reward <= .05f) continue;
            float target = experience.target / DreamExperienceLearning.MaximumValue;
            float oldError = Mathf.Abs(oldState[InputCount + experience.behavior] - target);
            float newError = Mathf.Abs(newState[InputCount + experience.behavior] - target);
            if (newError > oldError + .002f) return false;
        }
        return true;
    }

    public static float Motor(DreamNeuralGenome brain, int index) => brain.memory[InputCount + BehaviorCount + index];

    public static DreamMonsterBehavior SelectBehavior(DreamNeuralGenome brain, DreamMotionLibrary library, DreamNeuralSenses senses, float roll)
    {
        return DreamExperienceLearning.SelectBehavior(library, new DreamLearningObservation {
            visible = senses.visible, hasWaypoint = senses.hasWaypoint, grounded = senses.grounded, distance = senses.distance,
            stuck = senses.stuck, speed = senses.speed, bearing = senses.bearing, phase = senses.phase,
            playerApproach = senses.playerApproach, playerSpeed = senses.playerSpeed }, roll);
    }

    public static int Signature(DreamNeuralGenome brain)
    {
        if (!IsValid(brain)) return 0;
        unchecked {
            int hash = 1913;
            foreach (DreamNeuron neuron in brain.neurons) {
                hash = hash * 397 ^ Mathf.RoundToInt(neuron.bias * 100000f);
                hash = hash * 397 ^ Mathf.RoundToInt(neuron.response * 100000f);
            }
            foreach (DreamSynapse edge in brain.synapses) {
                hash = hash * 397 ^ edge.from; hash = hash * 397 ^ edge.to;
                hash = hash * 397 ^ Mathf.RoundToInt(edge.weight * 100000f);
            }
            return hash == 0 ? 1 : hash;
        }
    }

    private static bool Link(DreamNeuralGenome brain, int from, int to, float weight)
    {
        if (brain.synapses.Exists(edge => edge.from == from && edge.to == to)) return false;
        brain.synapses.Add(new DreamSynapse { from = from, to = to, weight = weight }); return true;
    }
    private static float Signed(System.Random random) => (float)random.NextDouble() * 2f - 1f;
    private static bool Range(float value, float low, float high) => !float.IsNaN(value) && !float.IsInfinity(value) && value >= low && value <= high;
    private static int Increment(int value) => value < int.MaxValue ? value + 1 : value;
}
