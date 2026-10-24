using System;
using System.Collections.Generic;
using UnityEngine;

// The generator evolves this small, bounded DSL, never executable C# or downloaded code.
// Existing terrain is immutable: these programs influence future decorative geometry only.
[Serializable]
public sealed class AdaptiveGeneratorInstruction
{
    public int operation; // 0: smooth noise, 1: ridged noise, 2: terrace, 3: damp
    public float frequency;
    public float strength;
    public int salt;
}

[Serializable]
public sealed class AdaptiveGeneratorProgram
{
    public int revision;
    public int detailLevel = 1;
    public float creatureVariation = 0.28f;
    public float exploration = 0.25f;
    public AdaptiveGeneratorInstruction[] instructions;
}

[Serializable]
public sealed class AdaptiveEvolutionMetrics
{
    public float score;
    public float continuity;
    public float variation;
    public float phenotypeDiversity;
    public float complexityCost;
}

[Serializable]
public sealed class AdaptiveEvolutionData
{
    public int version = 1;
    public AdaptiveGeneratorProgram champion;
    public AdaptiveGeneratorProgram previous;
    public int trials;
    public int accepted;
    public int rejected;
    public int rollbacks;
    public int spawnSequence;
    public bool paused;
    public float elapsed;
    public List<int> discoveredPhenotypes = new List<int>();
}

[Serializable]
public sealed class CreatureGenome
{
    public float stature = 1f;
    public float width = 1f;
    public float length = 1f;
    public float headSize = 1f;
    public float tailLength = 1f;
    public float speed = 1f;
    public float range = 1f;
    public int palette;
    public int crest;
    public int temperament; // 0: explorer, 1: homebody, 2: deliberate patrol

    public int Signature(int archetype)
    {
        // A bounded descriptor archive, not a claim that every random seed is a species.
        int sizeBin = stature < 0.94f ? 0 : stature > 1.06f ? 2 : 1;
        int headBin = headSize < 0.94f ? 0 : headSize > 1.06f ? 2 : 1;
        return (((((archetype * 3 + sizeBin) * 3 + headBin) * 4 + palette) * 4 + crest) * 3 + temperament);
    }
}

// Pure deterministic search core, also exercised by the editor regression checks.
public static class AdaptiveGeneratorSearch
{
    public const int MaximumInstructions = 6;

    public static AdaptiveGeneratorProgram CreateDefault()
    {
        return new AdaptiveGeneratorProgram
        {
            instructions = new[]
            {
                new AdaptiveGeneratorInstruction { operation = 0, frequency = 0.12f, strength = 0.28f, salt = 17 },
                new AdaptiveGeneratorInstruction { operation = 0, frequency = 0.33f, strength = 0.09f, salt = 73 }
            }
        };
    }

    public static bool IsValid(AdaptiveGeneratorProgram program)
    {
        if (program == null || program.instructions == null || program.instructions.Length < 1 ||
            program.instructions.Length > MaximumInstructions || program.revision < 0 ||
            program.detailLevel < 1 || program.detailLevel > 3 ||
            !InRange(program.creatureVariation, 0.2f, 0.85f) || !InRange(program.exploration, 0.15f, 0.75f))
            return false;
        foreach (AdaptiveGeneratorInstruction instruction in program.instructions)
        {
            if (instruction == null || instruction.operation < 0 || instruction.operation > 3 ||
                !InRange(instruction.frequency, 0.04f, 0.65f) || !InRange(instruction.strength, 0.035f, 0.65f))
                return false;
        }
        return true;
    }

    public static AdaptiveGeneratorProgram Clone(AdaptiveGeneratorProgram source)
    {
        if (!IsValid(source)) return CreateDefault();
        var copy = new AdaptiveGeneratorProgram
        {
            revision = source.revision, detailLevel = source.detailLevel,
            creatureVariation = source.creatureVariation, exploration = source.exploration,
            instructions = new AdaptiveGeneratorInstruction[source.instructions.Length]
        };
        for (int i = 0; i < copy.instructions.Length; i++)
        {
            AdaptiveGeneratorInstruction item = source.instructions[i];
            copy.instructions[i] = new AdaptiveGeneratorInstruction
            { operation = item.operation, frequency = item.frequency, strength = item.strength, salt = item.salt };
        }
        return copy;
    }

    public static AdaptiveGeneratorProgram Mutate(AdaptiveGeneratorProgram parent, int seed, int trial)
    {
        AdaptiveGeneratorProgram result = Clone(parent);
        var rng = new System.Random(unchecked(seed * 397 ^ trial * 7919 ^ 0x51ED270B));
        int action = rng.Next(7);
        int index = rng.Next(result.instructions.Length);
        AdaptiveGeneratorInstruction instruction = result.instructions[index];
        float delta = (float)(rng.NextDouble() * 2.0 - 1.0);
        switch (action)
        {
            case 0:
                instruction.strength = Clamp(instruction.strength + delta * 0.12f, 0.035f, 0.65f);
                instruction.frequency = Clamp(instruction.frequency + delta * 0.08f, 0.04f, 0.65f);
                break;
            case 1:
                instruction.operation = rng.Next(4);
                instruction.salt = rng.Next(1, 4096);
                break;
            case 2:
                if (result.instructions.Length < MaximumInstructions)
                {
                    Array.Resize(ref result.instructions, result.instructions.Length + 1);
                    result.instructions[result.instructions.Length - 1] = new AdaptiveGeneratorInstruction
                    { operation = rng.Next(4), frequency = 0.08f + (float)rng.NextDouble() * 0.4f,
                        strength = 0.05f + (float)rng.NextDouble() * 0.25f, salt = rng.Next(1, 4096) };
                }
                else instruction.strength = Clamp(instruction.strength + delta * 0.1f, 0.035f, 0.65f);
                break;
            case 3:
                if (result.instructions.Length > 1)
                {
                    var shorter = new List<AdaptiveGeneratorInstruction>(result.instructions);
                    shorter.RemoveAt(index);
                    result.instructions = shorter.ToArray();
                }
                else instruction.frequency = Clamp(instruction.frequency + delta * 0.1f, 0.04f, 0.65f);
                break;
            case 4: result.creatureVariation = Clamp(result.creatureVariation + delta * 0.14f, 0.2f, 0.85f); break;
            case 5: result.exploration = Clamp(result.exploration + delta * 0.12f, 0.15f, 0.75f); break;
            default: result.detailLevel = Math.Max(1, Math.Min(3, result.detailLevel + (delta > 0f ? 1 : -1))); break;
        }
        result.revision = parent.revision == int.MaxValue ? parent.revision : parent.revision + 1;
        return result;
    }

    public static float Evaluate(AdaptiveGeneratorProgram program, float x, float z, int seed)
    {
        // Callers validate once when promoting/restoring a program, not for every vertex.
        float value = 0f;
        for (int i = 0; i < program.instructions.Length; i++)
        {
            AdaptiveGeneratorInstruction op = program.instructions[i];
            float noise = SmoothNoise(x * op.frequency, z * op.frequency, seed ^ op.salt);
            switch (op.operation)
            {
                case 0: value += noise * op.strength; break;
                case 1: value += (1f - Math.Abs(noise) * 2f) * op.strength; break;
                case 2:
                    float steps = 3f + op.frequency * 16f;
                    value += ((float)Math.Round(value * steps) / steps - value) * op.strength;
                    break;
                case 3: value *= 1f - op.strength * 0.7f; break;
            }
        }
        return Clamp(value, -0.85f, 0.85f);
    }

    public static AdaptiveEvolutionMetrics Measure(AdaptiveGeneratorProgram program, int seed, bool holdout)
    {
        // Fixed train/holdout seeds allow comparable scores across all trials and reloads.
        // These are geometric quality proxies, not measured visual realism or intelligence.
        int sampleSeed = unchecked(seed ^ (holdout ? 0x2C9277B5 : 0x165667B1));
        double sum = 0, sumSquares = 0, slopePenalty = 0;
        int count = 0;
        for (int patch = 0; patch < 2; patch++)
        for (int x = 0; x < 8; x++)
        for (int z = 0; z < 8; z++)
        {
            float px = patch * 97f + x * 2.5f;
            float pz = patch * -71f + z * 2.5f;
            float value = Evaluate(program, px, pz, sampleSeed);
            float dx = Math.Abs(value - Evaluate(program, px + 1f, pz, sampleSeed));
            float dz = Math.Abs(value - Evaluate(program, px, pz + 1f, sampleSeed));
            slopePenalty += Math.Max(0f, dx - 0.24f) + Math.Max(0f, dz - 0.24f);
            sum += value;
            sumSquares += value * value;
            count++;
        }
        float deviation = (float)Math.Sqrt(Math.Max(0.0, sumSquares / count - sum * sum / (count * count)));
        float continuity = Clamp(1f - (float)(slopePenalty / count) * 5f, 0f, 1f);
        float variation = Clamp(1f - Math.Abs(deviation - 0.23f) / 0.23f, 0f, 1f);
        var descriptors = new HashSet<int>();
        var phenotypes = new CreatureGenome[32];
        for (int i = 0; i < 32; i++)
        {
            phenotypes[i] = CreateGenome(program, unchecked(sampleSeed + i * 3571));
            descriptors.Add(phenotypes[i].Signature(i % 3));
        }
        float morphologySeparation = 0f;
        for (int i = 0; i < phenotypes.Length; i++)
        {
            float nearest = float.MaxValue;
            for (int j = 0; j < phenotypes.Length; j++)
            {
                if (i == j) continue;
                CreatureGenome a = phenotypes[i], b = phenotypes[j];
                float distance = Math.Abs(a.stature - b.stature) + Math.Abs(a.width - b.width) +
                    Math.Abs(a.length - b.length) + Math.Abs(a.headSize - b.headSize) + Math.Abs(a.tailLength - b.tailLength);
                nearest = Math.Min(nearest, distance / 5f);
            }
            morphologySeparation += nearest;
        }
        float diversity = descriptors.Count / 32f * 0.55f + Clamp(morphologySeparation / 32f * 8f, 0f, 1f) * 0.45f;
        // Extra detail costs more work; only higher variation can justify additional tiers.
        float detailBenefit = variation * (program.detailLevel - 1) * 0.035f;
        float cost = program.instructions.Length * 0.008f + (program.detailLevel - 1) * 0.018f;
        return new AdaptiveEvolutionMetrics
        {
            continuity = continuity, variation = variation, phenotypeDiversity = diversity, complexityCost = cost,
            score = continuity * 0.42f + variation * 0.32f + diversity * 0.22f +
                program.exploration * 0.04f + detailBenefit - cost
        };
    }

    public static bool ShouldAccept(AdaptiveEvolutionMetrics championTrain, AdaptiveEvolutionMetrics championHoldout,
        AdaptiveEvolutionMetrics candidateTrain, AdaptiveEvolutionMetrics candidateHoldout)
    {
        return candidateTrain.score > championTrain.score + 0.0001f &&
               candidateHoldout.score >= championHoldout.score &&
               candidateHoldout.continuity >= championHoldout.continuity &&
               candidateTrain.continuity >= 0.92f && candidateHoldout.continuity >= 0.92f;
    }

    public static CreatureGenome CreateGenome(AdaptiveGeneratorProgram program, int seed)
    {
        var rng = new System.Random(seed);
        float spread = program.creatureVariation;
        return new CreatureGenome
        {
            stature = Trait(rng, spread * 0.28f), width = Trait(rng, spread * 0.38f),
            length = Trait(rng, spread * 0.34f), headSize = Trait(rng, spread * 0.36f),
            tailLength = Trait(rng, spread * 0.52f), speed = Trait(rng, spread * 0.32f),
            range = Trait(rng, spread * 0.42f), palette = rng.Next(4),
            crest = rng.NextDouble() < spread ? 1 + rng.Next(3) : 0,
            temperament = rng.NextDouble() < program.exploration ? 0 : 1 + rng.Next(2)
        };
    }

    private static float Trait(System.Random rng, float spread) => 1f + ((float)rng.NextDouble() * 2f - 1f) * spread;
    private static bool InRange(float value, float min, float max) => !float.IsNaN(value) && value >= min && value <= max;
    private static float Clamp(float value, float min, float max) => Math.Max(min, Math.Min(max, value));
    private static float SmoothNoise(float x, float z, int seed)
    {
        int ix = (int)Math.Floor(x), iz = (int)Math.Floor(z);
        float tx = x - ix, tz = z - iz;
        tx = tx * tx * (3f - 2f * tx);
        tz = tz * tz * (3f - 2f * tz);
        float a = Hash(ix, iz, seed), b = Hash(ix + 1, iz, seed);
        float c = Hash(ix, iz + 1, seed), d = Hash(ix + 1, iz + 1, seed);
        return (a + (b - a) * tx) + ((c + (d - c) * tx) - (a + (b - a) * tx)) * tz;
    }
    private static float Hash(int x, int z, int seed)
    {
        unchecked
        {
            uint value = (uint)(x * 374761393 + z * 668265263) ^ (uint)seed;
            value = (value ^ (value >> 13)) * 1274126177u;
            value ^= value >> 16;
            return (value & 0x00ffffff) / 8388607.5f - 1f;
        }
    }
}

public sealed partial class EvolvingVoxelGame
{
    private const float AdaptiveTrialInterval = 12f;
    private AdaptiveEvolutionData adaptiveEvolution;
    private AdaptiveEvolutionMetrics adaptiveTrainingMetrics;
    private AdaptiveEvolutionMetrics adaptiveHoldoutMetrics;
    private int AdaptiveDetailLevel => adaptiveEvolution?.champion?.detailLevel ?? 1;
    private float AdaptiveCreatureVariation => adaptiveEvolution?.champion?.creatureVariation ?? 0.28f;
    public bool AdaptiveEvolutionPaused
    {
        get => adaptiveEvolution != null && adaptiveEvolution.paused;
        set { EnsureAdaptiveEvolution(); adaptiveEvolution.paused = value; MarkDirty(); }
    }
    public string EvolutionSummary => adaptiveEvolution == null ? "生成规则：等待初始化" :
        $"规则 v{adaptiveEvolution.champion.revision} · 试验 {adaptiveEvolution.trials} · 接受 {adaptiveEvolution.accepted} / 拒绝 {adaptiveEvolution.rejected}\n" +
        $"验证分 {adaptiveHoldoutMetrics.score:F3} · 连续性 {adaptiveHoldoutMetrics.continuity:P0} · 形态档案 {adaptiveEvolution.discoveredPhenotypes.Count}/96";

    private void EnsureAdaptiveEvolution()
    {
        if (adaptiveEvolution == null) ResetAdaptiveEvolution(worldSeed);
    }

    private void ResetAdaptiveEvolution(int seed)
    {
        adaptiveEvolution = new AdaptiveEvolutionData { champion = AdaptiveGeneratorSearch.CreateDefault() };
        adaptiveTrainingMetrics = AdaptiveGeneratorSearch.Measure(adaptiveEvolution.champion, seed, false);
        adaptiveHoldoutMetrics = AdaptiveGeneratorSearch.Measure(adaptiveEvolution.champion, seed, true);
    }

    private void RestoreAdaptiveEvolution(AdaptiveEvolutionData data)
    {
        if (data == null || data.version != 1) { ResetAdaptiveEvolution(worldSeed); return; }
        adaptiveEvolution = data;
        data.rollbacks = Mathf.Clamp(data.rollbacks, 0, int.MaxValue - 1);
        if (!AdaptiveGeneratorSearch.IsValid(data.champion))
        {
            data.champion = AdaptiveGeneratorSearch.IsValid(data.previous)
                ? AdaptiveGeneratorSearch.Clone(data.previous) : AdaptiveGeneratorSearch.CreateDefault();
            data.previous = null;
            data.rollbacks++;
        }
        if (!AdaptiveGeneratorSearch.IsValid(data.previous)) data.previous = null;
        data.trials = Mathf.Clamp(data.trials, 0, int.MaxValue - 1);
        data.accepted = Mathf.Clamp(data.accepted, 0, data.trials);
        data.rejected = Mathf.Clamp(data.rejected, 0, data.trials);
        data.spawnSequence = Mathf.Clamp(data.spawnSequence, 0, int.MaxValue - 1);
        data.elapsed = float.IsNaN(data.elapsed) || float.IsInfinity(data.elapsed) ? 0f : Mathf.Clamp(data.elapsed, 0f, AdaptiveTrialInterval);
        data.discoveredPhenotypes = data.discoveredPhenotypes ?? new List<int>();
        if (data.discoveredPhenotypes.Count > 96) data.discoveredPhenotypes.RemoveRange(96, data.discoveredPhenotypes.Count - 96);
        adaptiveTrainingMetrics = AdaptiveGeneratorSearch.Measure(data.champion, worldSeed, false);
        adaptiveHoldoutMetrics = AdaptiveGeneratorSearch.Measure(data.champion, worldSeed, true);
    }

    private AdaptiveEvolutionData CaptureAdaptiveEvolution()
    {
        EnsureAdaptiveEvolution();
        // JSON roundtrip decouples the snapshot from live mutation without sharing instruction arrays.
        return JsonUtility.FromJson<AdaptiveEvolutionData>(JsonUtility.ToJson(adaptiveEvolution));
    }

    private float AdaptiveTerrainDetail(float x, float z)
    {
        EnsureAdaptiveEvolution();
        return AdaptiveGeneratorSearch.Evaluate(adaptiveEvolution.champion, x, z, worldSeed);
    }

    private void TickAdaptiveEvolution()
    {
        if (!Application.isPlaying || !hasLoadedWorld || isLoadingOrGenerating) return;
        EnsureAdaptiveEvolution();
        if (adaptiveEvolution.paused || adaptiveEvolution.trials >= int.MaxValue - 1) return;
        adaptiveEvolution.elapsed += Time.deltaTime;
        if (adaptiveEvolution.elapsed < AdaptiveTrialInterval) return;
        adaptiveEvolution.elapsed = 0f; // One candidate per tick; no catch-up work after a long frame.
        adaptiveEvolution.trials++;
        AdaptiveGeneratorProgram candidate = AdaptiveGeneratorSearch.Mutate(adaptiveEvolution.champion, worldSeed, adaptiveEvolution.trials);
        AdaptiveEvolutionMetrics training = AdaptiveGeneratorSearch.Measure(candidate, worldSeed, false);
        AdaptiveEvolutionMetrics holdout = AdaptiveGeneratorSearch.Measure(candidate, worldSeed, true);
        if (AdaptiveGeneratorSearch.ShouldAccept(adaptiveTrainingMetrics, adaptiveHoldoutMetrics, training, holdout))
        {
            adaptiveEvolution.previous = AdaptiveGeneratorSearch.Clone(adaptiveEvolution.champion);
            adaptiveEvolution.champion = candidate;
            adaptiveEvolution.accepted++;
            adaptiveTrainingMetrics = training;
            adaptiveHoldoutMetrics = holdout;
        }
        else adaptiveEvolution.rejected++; // Candidate never touches the live world; no destructive rollback.
        MarkDirty();
    }

    public bool RollbackAdaptiveEvolution()
    {
        EnsureAdaptiveEvolution();
        bool restored = RollbackOutdoorCellCreatures();
        if (AdaptiveGeneratorSearch.IsValid(adaptiveEvolution.previous)) {
            adaptiveEvolution.champion = AdaptiveGeneratorSearch.Clone(adaptiveEvolution.previous);
            adaptiveEvolution.previous = null;
            restored = true;
        }
        if (!restored) return false;
        if (adaptiveEvolution.rollbacks < int.MaxValue) adaptiveEvolution.rollbacks++;
        adaptiveEvolution.paused = true;
        adaptiveTrainingMetrics = AdaptiveGeneratorSearch.Measure(adaptiveEvolution.champion, worldSeed, false);
        adaptiveHoldoutMetrics = AdaptiveGeneratorSearch.Measure(adaptiveEvolution.champion, worldSeed, true);
        MarkDirty();
        return true;
    }

    private CreatureGenome CreateAdaptiveCreatureGenome(ScenicMonsterArchetype archetype, out int seed)
    {
        EnsureAdaptiveEvolution();
        adaptiveEvolution.spawnSequence = adaptiveEvolution.spawnSequence >= int.MaxValue - 1 ? 0 : adaptiveEvolution.spawnSequence + 1;
        int baseSeed = unchecked(worldSeed * 397 ^ adaptiveEvolution.spawnSequence * 7919);
        seed = baseSeed;
        // Prefer a new descriptor among four bounded candidates, while retaining deterministic selection.
        CreatureGenome genome = null;
        for (int i = 0; i < 4; i++)
        {
            seed = unchecked(baseSeed + i * 104729);
            genome = AdaptiveGeneratorSearch.CreateGenome(adaptiveEvolution.champion, seed);
            if (!adaptiveEvolution.discoveredPhenotypes.Contains(genome.Signature((int)archetype))) break;
        }
        int signature = genome.Signature((int)archetype);
        if (!adaptiveEvolution.discoveredPhenotypes.Contains(signature))
        {
            if (adaptiveEvolution.discoveredPhenotypes.Count >= 96) adaptiveEvolution.discoveredPhenotypes.RemoveAt(0);
            adaptiveEvolution.discoveredPhenotypes.Add(signature);
        }
        MarkDirty();
        return genome;
    }
}
