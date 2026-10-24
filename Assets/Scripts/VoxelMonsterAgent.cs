using System;
using UnityEngine;

public enum ScenicMonsterArchetype
{
    Lupine,
    Tusk,
    Antler,
    Brute,
    Stalker,
    Warden,
    Crawler,
    Flamewing,
    Frostwing
}

public sealed class VoxelMonsterAgent : MonoBehaviour
{
    private const float Gravity = -20f;
    private const float MinRetargetTime = 2.6f;
    private const float MaxRetargetTime = 6.4f;

    private EvolvingVoxelGame world;
    private ScenicMonsterArchetype archetype;
    private CharacterController controller;
    private Transform visualRoot;
    private Transform bodyPivot;
    private Transform headPivot;
    private Transform tailPivot;
    private Transform leftWingPivot;
    private Transform rightWingPivot;
    private Transform breathPivot;
    private Transform frontLeftLegPivot;
    private Transform frontRightLegPivot;
    private Transform backLeftLegPivot;
    private Transform backRightLegPivot;
    private Transform leftArmPivot;
    private Transform rightArmPivot;
    private GameObject[] breathSegments;
    private Vector3 bodyBaseLocalPosition;
    private Vector3 visualBaseLocalPosition;
    private Vector3 homePosition;
    private Vector3 targetPosition;
    private float retargetTimer;
    private float verticalVelocity;
    private float gaitPhase;
    private float idleOffset;
    private float stuckTimer;
    private float breathCooldownTimer;
    private float breathBurstTimer;
    private float hoverHeight;
    private float hoverJitter;
    private bool isQuadruped;
    private bool canFly;
    private bool canUseBreath;
    private bool breathIsFrost;
    private bool isInitialized;
    private CreatureGenome genome;
    private System.Random behaviorRandom;
    private int targetSequence;
    private float WorldScale => world != null ? world.WorldUnitScale : 1f;
    public ScenicMonsterArchetype Archetype => archetype;
    public int PhenotypeSignature => genome != null ? genome.Signature((int)archetype) : (int)archetype;

    public void Initialize(EvolvingVoxelGame owningWorld, ScenicMonsterArchetype monsterArchetype, Vector3 spawnPosition, int seed)
    {
        Initialize(owningWorld, monsterArchetype, spawnPosition, seed,
            AdaptiveGeneratorSearch.CreateGenome(AdaptiveGeneratorSearch.CreateDefault(), seed));
    }

    public void Initialize(EvolvingVoxelGame owningWorld, ScenicMonsterArchetype monsterArchetype, Vector3 spawnPosition, int seed, CreatureGenome phenotype)
    {
        world = owningWorld;
        archetype = monsterArchetype;
        genome = phenotype ?? new CreatureGenome();
        behaviorRandom = new System.Random(seed);
        // Ground probes must not hit this creature's own controller or another creature.
        // Ignore Raycast still participates in normal controller/terrain collisions.
        gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        ConfigureArchetypeAbilities(seed);
        idleOffset = Mathf.Repeat(seed * 0.173f, Mathf.PI * 2f);
        transform.position = spawnPosition + (canFly ? Vector3.up * (hoverHeight * 0.36f * WorldScale) : Vector3.zero);
        transform.rotation = Quaternion.Euler(0f, Mathf.Repeat(seed * 37f, 360f), 0f);

        controller = gameObject.AddComponent<CharacterController>();
        ConfigureController();
        BuildRig(new System.Random(seed));

        homePosition = spawnPosition;
        targetPosition = spawnPosition;
        PickNewTarget(true);
        isInitialized = true;
    }

    private void Update()
    {
        if (!isInitialized || world == null || controller == null)
        {
            return;
        }

        MoveAgent();
    }

    private void ConfigureArchetypeAbilities(int seed)
    {
        canFly = archetype == ScenicMonsterArchetype.Flamewing || archetype == ScenicMonsterArchetype.Frostwing;
        canUseBreath = canFly;
        breathIsFrost = archetype == ScenicMonsterArchetype.Frostwing;
        float seedFactor = Mathf.Repeat(seed * 0.071f, 1f);
        hoverHeight = canFly ? Mathf.Lerp(2.2f, 3.1f, seedFactor) : 0f;
        hoverJitter = canFly ? Mathf.Lerp(0.18f, 0.42f, seedFactor) : 0f;
    }

    private void ConfigureController()
    {
        float worldScale = WorldScale;
        switch (archetype)
        {
            case ScenicMonsterArchetype.Flamewing:
            case ScenicMonsterArchetype.Frostwing:
                controller.radius = 0.34f * worldScale;
                controller.height = 1.84f * worldScale;
                controller.center = new Vector3(0f, 0.92f * worldScale, 0f);
                controller.stepOffset = 0.18f * worldScale;
                break;
            case ScenicMonsterArchetype.Warden:
                controller.radius = 0.35f * worldScale;
                controller.height = 2.18f * worldScale;
                controller.center = new Vector3(0f, 1.09f * worldScale, 0f);
                controller.stepOffset = 0.28f * worldScale;
                break;
            case ScenicMonsterArchetype.Brute:
                controller.radius = 0.34f * worldScale;
                controller.height = 2.1f * worldScale;
                controller.center = new Vector3(0f, 1.05f * worldScale, 0f);
                controller.stepOffset = 0.28f * worldScale;
                break;
            case ScenicMonsterArchetype.Stalker:
                controller.radius = 0.27f * worldScale;
                controller.height = 1.76f * worldScale;
                controller.center = new Vector3(0f, 0.88f * worldScale, 0f);
                controller.stepOffset = 0.24f * worldScale;
                break;
            case ScenicMonsterArchetype.Antler:
                controller.radius = 0.29f * worldScale;
                controller.height = 1.6f * worldScale;
                controller.center = new Vector3(0f, 0.8f * worldScale, 0f);
                controller.stepOffset = 0.24f * worldScale;
                break;
            case ScenicMonsterArchetype.Crawler:
                controller.radius = 0.31f * worldScale;
                controller.height = 1.18f * worldScale;
                controller.center = new Vector3(0f, 0.59f * worldScale, 0f);
                controller.stepOffset = 0.18f * worldScale;
                break;
            default:
                controller.radius = 0.28f * worldScale;
                controller.height = 1.32f * worldScale;
                controller.center = new Vector3(0f, 0.66f * worldScale, 0f);
                controller.stepOffset = 0.22f * worldScale;
                break;
        }

        controller.radius *= Mathf.Max(genome.width, genome.length);
        controller.height *= genome.stature;
        controller.center = Vector3.Scale(controller.center, new Vector3(1f, genome.stature, 1f));
        controller.stepOffset *= genome.stature;
        controller.skinWidth = Mathf.Min(0.025f * worldScale, controller.radius * 0.1f);
        controller.slopeLimit = 48f;
        controller.minMoveDistance = 0f;
    }

    private void BuildRig(System.Random localRandom)
    {
        visualRoot = new GameObject("VisualRoot").transform;
        visualRoot.SetParent(transform, false);
        visualBaseLocalPosition = Vector3.zero;
        visualRoot.localScale = new Vector3(genome.width, genome.stature, genome.length) * WorldScale;

        switch (archetype)
        {
            case ScenicMonsterArchetype.Lupine:
                BuildLupineRig(localRandom);
                break;
            case ScenicMonsterArchetype.Tusk:
                BuildTuskRig(localRandom);
                break;
            case ScenicMonsterArchetype.Antler:
                BuildAntlerRig(localRandom);
                break;
            case ScenicMonsterArchetype.Stalker:
                BuildStalkerRig(localRandom);
                break;
            case ScenicMonsterArchetype.Warden:
                BuildWardenRig(localRandom);
                break;
            case ScenicMonsterArchetype.Crawler:
                BuildCrawlerRig(localRandom);
                break;
            case ScenicMonsterArchetype.Flamewing:
                BuildWingedDrakeRig(localRandom, false);
                break;
            case ScenicMonsterArchetype.Frostwing:
                BuildWingedDrakeRig(localRandom, true);
                break;
            default:
                BuildBruteRig(localRandom);
                break;
        }
        ApplyGenomeMorphology();
    }

    private void ApplyGenomeMorphology()
    {
        if (headPivot != null) headPivot.localScale = Vector3.one * genome.headSize;
        if (tailPivot != null) tailPivot.localScale = new Vector3(1f, 1f, genome.tailLength);
        if (leftWingPivot != null) leftWingPivot.localScale = new Vector3(genome.tailLength, 1f, 1f);
        if (rightWingPivot != null) rightWingPivot.localScale = new Vector3(genome.tailLength, 1f, 1f);
        // A bounded grammar adds paired horns, a dorsal sail, or a neck frill.
        if (genome.crest == 1 && headPivot != null)
        {
            for (int side = -1; side <= 1; side += 2)
                CreatePart(PrimitiveType.Capsule, headPivot, new Vector3(side * 0.16f, 0.3f, -0.05f),
                    new Vector3(0.065f, 0.3f, 0.065f), VoxelBlockType.Marble, Quaternion.Euler(-18f, 0f, side * -22f));
        }
        else if (genome.crest == 2 && bodyPivot != null)
        {
            for (int i = 0; i < 4; i++)
                CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.34f, -0.36f + i * 0.21f),
                    new Vector3(0.065f, 0.15f + (i % 2) * 0.12f, 0.16f), VoxelBlockType.Slate, Quaternion.Euler(-12f, 0f, 0f));
        }
        else if (genome.crest == 3 && headPivot != null)
        {
            for (int i = 0; i < 5; i++)
            {
                float angle = (i - 2) * 32f * Mathf.Deg2Rad;
                CreatePart(PrimitiveType.Capsule, headPivot, new Vector3(Mathf.Sin(angle) * 0.3f, Mathf.Cos(angle) * 0.24f, -0.16f),
                    new Vector3(0.055f, 0.22f, 0.075f), VoxelBlockType.Moss, Quaternion.Euler(0f, 0f, -(i - 2) * 32f));
            }
        }
    }

    private VoxelBlockType GenomeMaterial(VoxelBlockType type)
    {
        // Retain luminous eyes/breath and light horns; vary the broad body surfaces.
        if (type == VoxelBlockType.Crystal || type == VoxelBlockType.Glowstone || type == VoxelBlockType.Bloom || type == VoxelBlockType.Marble)
            return type;
        if (genome.palette == 1) return type == VoxelBlockType.Slate || type == VoxelBlockType.Basalt ? VoxelBlockType.Moss : VoxelBlockType.Wood;
        if (genome.palette == 2) return type == VoxelBlockType.Wood || type == VoxelBlockType.Brick ? VoxelBlockType.Slate : VoxelBlockType.Sand;
        if (genome.palette == 3) return type == VoxelBlockType.Moss || type == VoxelBlockType.Sand ? VoxelBlockType.Brick : VoxelBlockType.Basalt;
        return type;
    }

    private void BuildWingedDrakeRig(System.Random localRandom, bool frosty)
    {
        isQuadruped = true;
        VoxelBlockType bodyMaterial = frosty ? VoxelBlockType.Slate : VoxelBlockType.Basalt;
        VoxelBlockType chestMaterial = frosty ? VoxelBlockType.Marble : VoxelBlockType.Brick;
        VoxelBlockType accentMaterial = frosty ? VoxelBlockType.Crystal : VoxelBlockType.Glowstone;
        VoxelBlockType wingMaterial = frosty ? VoxelBlockType.Marble : VoxelBlockType.Brick;

        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 1.08f, -0.04f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Capsule, bodyPivot, new Vector3(0f, 0.04f, -0.04f), new Vector3(0.72f, 1.18f, 0.72f), bodyMaterial, Quaternion.Euler(90f, 0f, 0f));
        CreatePart(PrimitiveType.Sphere, bodyPivot, new Vector3(0f, 0.18f, 0.1f), new Vector3(0.86f, 0.48f, 1.14f), chestMaterial);
        CreatePart(PrimitiveType.Sphere, bodyPivot, new Vector3(0f, 0.34f, -0.16f), new Vector3(0.68f, 0.34f, 0.84f), frosty ? VoxelBlockType.Crystal : VoxelBlockType.Marble);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 1.44f, 0.9f));
        CreatePart(PrimitiveType.Sphere, headPivot, Vector3.zero, new Vector3(0.5f, 0.42f, 0.58f), frosty ? VoxelBlockType.Marble : VoxelBlockType.Brick);
        CreatePart(PrimitiveType.Capsule, headPivot, new Vector3(0f, -0.03f, 0.24f), new Vector3(0.24f, 0.72f, 0.24f), chestMaterial, Quaternion.Euler(90f, 0f, 0f));
        CreatePart(PrimitiveType.Sphere, headPivot, new Vector3(-0.11f, 0.06f, 0.18f), new Vector3(0.08f, 0.08f, 0.12f), accentMaterial);
        CreatePart(PrimitiveType.Sphere, headPivot, new Vector3(0.11f, 0.06f, 0.18f), new Vector3(0.08f, 0.08f, 0.12f), accentMaterial);
        CreatePart(PrimitiveType.Capsule, headPivot, new Vector3(-0.18f, 0.18f, 0.04f), new Vector3(0.08f, 0.36f, 0.08f), accentMaterial, Quaternion.Euler(-16f, 0f, -34f));
        CreatePart(PrimitiveType.Capsule, headPivot, new Vector3(0.18f, 0.18f, 0.04f), new Vector3(0.08f, 0.36f, 0.08f), accentMaterial, Quaternion.Euler(-16f, 0f, 34f));
        breathPivot = CreatePivot("BreathPivot", headPivot, new Vector3(0f, -0.02f, 0.48f));
        CreateBreathSegments(breathIsFrost ? VoxelBlockType.Crystal : VoxelBlockType.Glowstone);

        tailPivot = CreatePivot("TailPivot", visualRoot, new Vector3(0f, 1.02f, -0.96f));
        CreatePart(PrimitiveType.Capsule, tailPivot, new Vector3(0f, 0f, -0.28f), new Vector3(0.14f, 0.86f, 0.14f), bodyMaterial, Quaternion.Euler(72f, 0f, 0f));
        CreatePart(PrimitiveType.Capsule, tailPivot, new Vector3(0f, -0.08f, -0.68f), new Vector3(0.1f, 0.66f, 0.1f), accentMaterial, Quaternion.Euler(82f, 0f, 0f));

        leftWingPivot = CreatePivot("LeftWingPivot", visualRoot, new Vector3(-0.44f, 1.34f, -0.02f));
        CreatePart(PrimitiveType.Capsule, leftWingPivot, new Vector3(-0.26f, 0f, 0.02f), new Vector3(0.12f, 0.82f, 0.12f), bodyMaterial, Quaternion.Euler(0f, 0f, 90f));
        CreatePart(PrimitiveType.Capsule, leftWingPivot, new Vector3(-0.64f, -0.04f, 0.1f), new Vector3(0.1f, 0.72f, 0.1f), chestMaterial, Quaternion.Euler(8f, 0f, 62f));
        CreatePart(PrimitiveType.Cube, leftWingPivot, new Vector3(-0.5f, -0.14f, 0.14f), new Vector3(0.74f, 0.04f, 0.56f), wingMaterial, Quaternion.Euler(0f, 0f, 12f));
        CreatePart(PrimitiveType.Cube, leftWingPivot, new Vector3(-0.26f, -0.22f, -0.08f), new Vector3(0.42f, 0.03f, 0.48f), wingMaterial, Quaternion.Euler(0f, 0f, -8f));

        rightWingPivot = CreatePivot("RightWingPivot", visualRoot, new Vector3(0.44f, 1.34f, -0.02f));
        CreatePart(PrimitiveType.Capsule, rightWingPivot, new Vector3(0.26f, 0f, 0.02f), new Vector3(0.12f, 0.82f, 0.12f), bodyMaterial, Quaternion.Euler(0f, 0f, 90f));
        CreatePart(PrimitiveType.Capsule, rightWingPivot, new Vector3(0.64f, -0.04f, 0.1f), new Vector3(0.1f, 0.72f, 0.1f), chestMaterial, Quaternion.Euler(8f, 0f, -62f));
        CreatePart(PrimitiveType.Cube, rightWingPivot, new Vector3(0.5f, -0.14f, 0.14f), new Vector3(0.74f, 0.04f, 0.56f), wingMaterial, Quaternion.Euler(0f, 0f, -12f));
        CreatePart(PrimitiveType.Cube, rightWingPivot, new Vector3(0.26f, -0.22f, -0.08f), new Vector3(0.42f, 0.03f, 0.48f), wingMaterial, Quaternion.Euler(0f, 0f, 8f));

        frontLeftLegPivot = CreateLegPivot(new Vector3(-0.18f, 0.72f, 0.24f), 0.12f, 0.52f, chestMaterial);
        frontRightLegPivot = CreateLegPivot(new Vector3(0.18f, 0.72f, 0.24f), 0.12f, 0.52f, chestMaterial);
        backLeftLegPivot = CreateLegPivot(new Vector3(-0.22f, 0.68f, -0.34f), 0.14f, 0.58f, bodyMaterial);
        backRightLegPivot = CreateLegPivot(new Vector3(0.22f, 0.68f, -0.34f), 0.14f, 0.58f, bodyMaterial);
    }

    private void BuildLupineRig(System.Random localRandom)
    {
        isQuadruped = true;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 0.9f, 0f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(0.92f, 0.46f, 1.14f), VoxelBlockType.Slate);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.12f, -0.12f), new Vector3(0.78f, 0.24f, 0.88f), VoxelBlockType.Basalt);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 1.02f, 0.64f));
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0f, 0f, 0.16f), new Vector3(0.44f, 0.36f, 0.52f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.11f, 0.18f, 0.05f), new Vector3(0.08f, 0.16f, 0.08f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.11f, 0.18f, 0.05f), new Vector3(0.08f, 0.16f, 0.08f), VoxelBlockType.Marble);

        tailPivot = CreatePivot("TailPivot", visualRoot, new Vector3(0f, 1.02f, -0.6f));
        CreatePart(PrimitiveType.Cube, tailPivot, new Vector3(0f, 0f, -0.16f), new Vector3(0.1f, 0.1f, 0.48f), VoxelBlockType.Wood);

        frontLeftLegPivot = CreateLegPivot(new Vector3(-0.22f, 0.62f, 0.3f), 0.16f, 0.62f, VoxelBlockType.Marble);
        frontRightLegPivot = CreateLegPivot(new Vector3(0.22f, 0.62f, 0.3f), 0.16f, 0.62f, VoxelBlockType.Marble);
        backLeftLegPivot = CreateLegPivot(new Vector3(-0.22f, 0.62f, -0.34f), 0.16f, 0.62f, VoxelBlockType.Marble);
        backRightLegPivot = CreateLegPivot(new Vector3(0.22f, 0.62f, -0.34f), 0.16f, 0.62f, VoxelBlockType.Marble);
    }

    private void BuildTuskRig(System.Random localRandom)
    {
        isQuadruped = true;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 0.84f, 0f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(1.02f, 0.58f, 1.1f), VoxelBlockType.Brick);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.12f, -0.1f), new Vector3(0.78f, 0.26f, 0.82f), VoxelBlockType.Slate);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 0.96f, 0.64f));
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0f, 0f, 0.08f), new Vector3(0.52f, 0.4f, 0.62f), VoxelBlockType.Brick);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.18f, -0.06f, 0.28f), new Vector3(0.06f, 0.06f, 0.24f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.18f, -0.06f, 0.28f), new Vector3(0.06f, 0.06f, 0.24f), VoxelBlockType.Marble);

        tailPivot = CreatePivot("TailPivot", visualRoot, new Vector3(0f, 0.98f, -0.58f));
        CreatePart(PrimitiveType.Cube, tailPivot, new Vector3(0f, 0f, -0.12f), new Vector3(0.08f, 0.08f, 0.34f), VoxelBlockType.Wood);

        frontLeftLegPivot = CreateLegPivot(new Vector3(-0.26f, 0.56f, 0.28f), 0.18f, 0.52f, VoxelBlockType.Basalt);
        frontRightLegPivot = CreateLegPivot(new Vector3(0.26f, 0.56f, 0.28f), 0.18f, 0.52f, VoxelBlockType.Basalt);
        backLeftLegPivot = CreateLegPivot(new Vector3(-0.26f, 0.56f, -0.28f), 0.18f, 0.52f, VoxelBlockType.Basalt);
        backRightLegPivot = CreateLegPivot(new Vector3(0.26f, 0.56f, -0.28f), 0.18f, 0.52f, VoxelBlockType.Basalt);
    }

    private void BuildAntlerRig(System.Random localRandom)
    {
        isQuadruped = true;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 0.98f, 0f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(0.84f, 0.52f, 1.08f), VoxelBlockType.Wood);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 1.36f, 0.62f));
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0f, -0.08f, 0.14f), new Vector3(0.34f, 0.34f, 0.52f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.18f, 0.18f, 0.02f), new Vector3(0.06f, 0.42f, 0.06f), VoxelBlockType.Wood);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.18f, 0.18f, 0.02f), new Vector3(0.06f, 0.42f, 0.06f), VoxelBlockType.Wood);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.24f, 0.32f, 0.02f), new Vector3(0.18f, 0.06f, 0.06f), VoxelBlockType.Wood);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.24f, 0.32f, 0.02f), new Vector3(0.18f, 0.06f, 0.06f), VoxelBlockType.Wood);

        tailPivot = CreatePivot("TailPivot", visualRoot, new Vector3(0f, 1.02f, -0.52f));
        CreatePart(PrimitiveType.Cube, tailPivot, new Vector3(0f, 0f, -0.1f), new Vector3(0.08f, 0.08f, 0.22f), VoxelBlockType.Wood);

        frontLeftLegPivot = CreateLegPivot(new Vector3(-0.2f, 0.68f, 0.28f), 0.14f, 0.82f, VoxelBlockType.Wood);
        frontRightLegPivot = CreateLegPivot(new Vector3(0.2f, 0.68f, 0.28f), 0.14f, 0.82f, VoxelBlockType.Wood);
        backLeftLegPivot = CreateLegPivot(new Vector3(-0.2f, 0.68f, -0.28f), 0.14f, 0.82f, VoxelBlockType.Wood);
        backRightLegPivot = CreateLegPivot(new Vector3(0.2f, 0.68f, -0.28f), 0.14f, 0.82f, VoxelBlockType.Wood);
    }

    private void BuildBruteRig(System.Random localRandom)
    {
        isQuadruped = false;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 1.2f, 0f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(0.84f, 1.1f, 0.48f), VoxelBlockType.Basalt);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.34f, 0.04f), new Vector3(0.68f, 0.32f, 0.26f), VoxelBlockType.Marble);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 1.9f, 0.08f));
        CreatePart(PrimitiveType.Cube, headPivot, Vector3.zero, new Vector3(0.42f, 0.42f, 0.42f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.08f, 0.06f, 0.22f), new Vector3(0.06f, 0.06f, 0.12f), VoxelBlockType.Glowstone);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.08f, 0.06f, 0.22f), new Vector3(0.06f, 0.06f, 0.12f), VoxelBlockType.Glowstone);

        leftArmPivot = CreatePivot("LeftArmPivot", visualRoot, new Vector3(-0.5f, 1.54f, 0f));
        CreatePart(PrimitiveType.Cube, leftArmPivot, new Vector3(0f, -0.42f, 0f), new Vector3(0.24f, 0.84f, 0.24f), VoxelBlockType.Basalt);
        rightArmPivot = CreatePivot("RightArmPivot", visualRoot, new Vector3(0.5f, 1.54f, 0f));
        CreatePart(PrimitiveType.Cube, rightArmPivot, new Vector3(0f, -0.42f, 0f), new Vector3(0.24f, 0.84f, 0.24f), VoxelBlockType.Basalt);

        backLeftLegPivot = CreateLegPivot(new Vector3(-0.18f, 0.72f, 0f), 0.22f, 0.8f, VoxelBlockType.Slate);
        backRightLegPivot = CreateLegPivot(new Vector3(0.18f, 0.72f, 0f), 0.22f, 0.8f, VoxelBlockType.Slate);
    }

    private void BuildStalkerRig(System.Random localRandom)
    {
        isQuadruped = false;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 1.08f, -0.02f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(0.62f, 0.98f, 0.34f), VoxelBlockType.Slate);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.18f, 0.05f), new Vector3(0.38f, 0.28f, 0.2f), VoxelBlockType.Marble);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 1.74f, 0.08f));
        CreatePart(PrimitiveType.Cube, headPivot, Vector3.zero, new Vector3(0.36f, 0.38f, 0.32f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0f, -0.06f, 0.18f), new Vector3(0.18f, 0.12f, 0.16f), VoxelBlockType.Basalt);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.09f, 0.04f, 0.17f), new Vector3(0.05f, 0.05f, 0.12f), VoxelBlockType.Glowstone);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.09f, 0.04f, 0.17f), new Vector3(0.05f, 0.05f, 0.12f), VoxelBlockType.Glowstone);

        leftArmPivot = CreatePivot("LeftArmPivot", visualRoot, new Vector3(-0.4f, 1.46f, 0.02f));
        CreatePart(PrimitiveType.Cube, leftArmPivot, new Vector3(0f, -0.5f, 0f), new Vector3(0.16f, 1f, 0.16f), VoxelBlockType.Basalt);
        rightArmPivot = CreatePivot("RightArmPivot", visualRoot, new Vector3(0.4f, 1.46f, 0.02f));
        CreatePart(PrimitiveType.Cube, rightArmPivot, new Vector3(0f, -0.5f, 0f), new Vector3(0.16f, 1f, 0.16f), VoxelBlockType.Basalt);

        backLeftLegPivot = CreateLegPivot(new Vector3(-0.14f, 0.66f, 0f), 0.14f, 0.82f, VoxelBlockType.Marble);
        backRightLegPivot = CreateLegPivot(new Vector3(0.14f, 0.66f, 0f), 0.14f, 0.82f, VoxelBlockType.Marble);
    }

    private void BuildWardenRig(System.Random localRandom)
    {
        isQuadruped = false;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 1.28f, 0f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(0.92f, 1.22f, 0.52f), VoxelBlockType.Brick);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.26f, 0.06f), new Vector3(0.68f, 0.34f, 0.26f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(-0.42f, 0.18f, 0f), new Vector3(0.18f, 0.26f, 0.42f), VoxelBlockType.Basalt);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0.42f, 0.18f, 0f), new Vector3(0.18f, 0.26f, 0.42f), VoxelBlockType.Basalt);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 2.06f, 0.02f));
        CreatePart(PrimitiveType.Cube, headPivot, Vector3.zero, new Vector3(0.44f, 0.48f, 0.36f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0f, 0.12f, -0.04f), new Vector3(0.5f, 0.08f, 0.42f), VoxelBlockType.Basalt);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.11f, 0.02f, 0.18f), new Vector3(0.06f, 0.06f, 0.12f), VoxelBlockType.Glowstone);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.11f, 0.02f, 0.18f), new Vector3(0.06f, 0.06f, 0.12f), VoxelBlockType.Glowstone);

        leftArmPivot = CreatePivot("LeftArmPivot", visualRoot, new Vector3(-0.56f, 1.62f, 0f));
        CreatePart(PrimitiveType.Cube, leftArmPivot, new Vector3(0f, -0.46f, 0f), new Vector3(0.24f, 0.92f, 0.24f), VoxelBlockType.Basalt);
        rightArmPivot = CreatePivot("RightArmPivot", visualRoot, new Vector3(0.56f, 1.62f, 0f));
        CreatePart(PrimitiveType.Cube, rightArmPivot, new Vector3(0f, -0.46f, 0f), new Vector3(0.24f, 0.92f, 0.24f), VoxelBlockType.Basalt);

        backLeftLegPivot = CreateLegPivot(new Vector3(-0.18f, 0.78f, 0f), 0.2f, 0.92f, VoxelBlockType.Slate);
        backRightLegPivot = CreateLegPivot(new Vector3(0.18f, 0.78f, 0f), 0.2f, 0.92f, VoxelBlockType.Slate);
    }

    private void BuildCrawlerRig(System.Random localRandom)
    {
        isQuadruped = true;
        bodyPivot = CreatePivot("BodyPivot", visualRoot, new Vector3(0f, 0.66f, -0.02f));
        bodyBaseLocalPosition = bodyPivot.localPosition;
        CreatePart(PrimitiveType.Cube, bodyPivot, Vector3.zero, new Vector3(1.14f, 0.34f, 1.36f), VoxelBlockType.Basalt);
        CreatePart(PrimitiveType.Cube, bodyPivot, new Vector3(0f, 0.12f, -0.12f), new Vector3(0.82f, 0.18f, 0.96f), VoxelBlockType.Slate);

        headPivot = CreatePivot("HeadPivot", visualRoot, new Vector3(0f, 0.78f, 0.84f));
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0f, -0.02f, 0.08f), new Vector3(0.48f, 0.24f, 0.66f), VoxelBlockType.Marble);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(-0.1f, 0.02f, 0.26f), new Vector3(0.06f, 0.06f, 0.14f), VoxelBlockType.Glowstone);
        CreatePart(PrimitiveType.Cube, headPivot, new Vector3(0.1f, 0.02f, 0.26f), new Vector3(0.06f, 0.06f, 0.14f), VoxelBlockType.Glowstone);

        tailPivot = CreatePivot("TailPivot", visualRoot, new Vector3(0f, 0.78f, -0.88f));
        CreatePart(PrimitiveType.Cube, tailPivot, new Vector3(0f, 0f, -0.26f), new Vector3(0.1f, 0.1f, 0.72f), VoxelBlockType.Wood);

        frontLeftLegPivot = CreateLegPivot(new Vector3(-0.3f, 0.46f, 0.38f), 0.14f, 0.46f, VoxelBlockType.Basalt);
        frontRightLegPivot = CreateLegPivot(new Vector3(0.3f, 0.46f, 0.38f), 0.14f, 0.46f, VoxelBlockType.Basalt);
        backLeftLegPivot = CreateLegPivot(new Vector3(-0.3f, 0.46f, -0.42f), 0.14f, 0.46f, VoxelBlockType.Basalt);
        backRightLegPivot = CreateLegPivot(new Vector3(0.3f, 0.46f, -0.42f), 0.14f, 0.46f, VoxelBlockType.Basalt);
    }

    private Transform CreateLegPivot(Vector3 localPosition, float width, float height, VoxelBlockType materialType)
    {
        Transform pivot = CreatePivot("LegPivot", visualRoot, localPosition);
        CreatePart(PrimitiveType.Capsule, pivot, new Vector3(0f, -height * 0.5f, 0f), new Vector3(width, height, width), materialType);
        CreatePart(PrimitiveType.Sphere, pivot, new Vector3(0f, -height + width * 0.28f, 0.04f), new Vector3(width * 1.18f, width * 0.42f, width * 1.42f), materialType);
        return pivot;
    }

    private Transform CreatePivot(string name, Transform parent, Vector3 localPosition)
    {
        Transform pivot = new GameObject(name).transform;
        pivot.SetParent(parent, false);
        pivot.localPosition = localPosition;
        return pivot;
    }

    private GameObject CreatePart(PrimitiveType primitiveType, Transform parent, Vector3 localPosition, Vector3 localScale, VoxelBlockType materialType)
    {
        return CreatePart(primitiveType, parent, localPosition, localScale, materialType, Quaternion.identity);
    }

    private GameObject CreatePart(PrimitiveType primitiveType, Transform parent, Vector3 localPosition, Vector3 localScale, VoxelBlockType materialType, Quaternion localRotation)
    {
        GameObject part = GameObject.CreatePrimitive(primitiveType);
        part.layer = gameObject.layer;
        part.transform.SetParent(parent, false);
        part.transform.localPosition = localPosition;
        part.transform.localScale = localScale;
        part.transform.localRotation = localRotation;
        part.name = $"{archetype}_{primitiveType}";

        if (part.TryGetComponent(out Collider collider))
        {
            collider.enabled = false;
            Destroy(collider);
        }

        if (part.TryGetComponent(out Renderer renderer))
        {
            renderer.sharedMaterial = world.GetSharedMaterial(GenomeMaterial(materialType));
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            renderer.receiveShadows = true;
        }

        return part;
    }

    private void MoveAgent()
    {
        breathCooldownTimer = Mathf.Max(0f, breathCooldownTimer - Time.deltaTime);
        breathBurstTimer = Mathf.Max(0f, breathBurstTimer - Time.deltaTime);
        retargetTimer -= Time.deltaTime;
        if (canFly)
        {
            MoveFlyingAgent();
            return;
        }

        MoveGroundAgent();
    }

    private void MoveGroundAgent()
    {
        Vector3 toTarget = targetPosition - transform.position;
        Vector3 planarTarget = Vector3.ProjectOnPlane(toTarget, Vector3.up);
        float distanceToTarget = planarTarget.magnitude;

        if (distanceToTarget < 0.9f || retargetTimer <= 0f || stuckTimer > 1.35f)
        {
            PickNewTarget(false);
            planarTarget = Vector3.ProjectOnPlane(targetPosition - transform.position, Vector3.up);
            distanceToTarget = planarTarget.magnitude;
        }

        Vector3 previousPosition = transform.position;
        Vector3 moveDirection = distanceToTarget > 0.01f ? planarTarget / distanceToTarget : Vector3.zero;
        float worldScale = WorldScale;
        if (controller.isGrounded && verticalVelocity < 0f)
        {
            verticalVelocity = -2f * worldScale;
        }
        else
        {
            verticalVelocity = Mathf.Max(-12f * worldScale, verticalVelocity + Gravity * worldScale * Time.deltaTime);
        }

        float speed = GetWalkSpeed();
        Vector3 velocity = moveDirection * speed;
        velocity.y = verticalVelocity;
        CollisionFlags collisionFlags = controller.Move(velocity * Time.deltaTime);

        if ((collisionFlags & CollisionFlags.Below) != 0 && verticalVelocity < 0f)
        {
            verticalVelocity = -2f * worldScale;
        }

        float movedDistance = Vector3.ProjectOnPlane(transform.position - previousPosition, Vector3.up).magnitude;
        if (moveDirection.sqrMagnitude > 0.001f)
        {
            float targetYaw = Mathf.Atan2(moveDirection.x, moveDirection.z) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, targetYaw, 0f), 8f * Time.deltaTime);
        }

        if (distanceToTarget > 1.1f * worldScale && movedDistance < 0.008f * worldScale)
        {
            stuckTimer += Time.deltaTime;
        }
        else
        {
            stuckTimer = Mathf.Max(0f, stuckTimer - Time.deltaTime * 2f);
        }

        TryStartBreath(distanceToTarget);
        UpdateBreathVisuals();
        Animate(movedDistance / Mathf.Max(0.0001f, Time.deltaTime));
    }

    private void MoveFlyingAgent()
    {
        Vector3 toTarget = targetPosition - transform.position;
        float distanceToTarget = toTarget.magnitude;
        if (distanceToTarget < 1f * WorldScale || retargetTimer <= 0f || stuckTimer > 1.6f)
        {
            PickNewTarget(false);
            toTarget = targetPosition - transform.position;
            distanceToTarget = toTarget.magnitude;
        }

        Vector3 previousPosition = transform.position;
        Vector3 moveDirection = distanceToTarget > 0.01f ? toTarget / distanceToTarget : transform.forward;
        float worldScale = WorldScale;

        float groundHeight = homePosition.y;
        if (TrySampleGround(transform.position, out RaycastHit groundHit))
        {
            groundHeight = groundHit.point.y;
        }

        float desiredAltitude = groundHeight + hoverHeight * worldScale + Mathf.Sin(Time.time * 1.9f + idleOffset) * hoverJitter * worldScale;
        float verticalCorrection = Mathf.Clamp((desiredAltitude - transform.position.y) * 1.8f, -2.4f * worldScale, 3.1f * worldScale);
        float speed = GetWalkSpeed() * 1.08f;
        Vector3 velocity = moveDirection * speed;
        velocity.y += verticalCorrection;
        controller.Move(velocity * Time.deltaTime);

        Vector3 movement = transform.position - previousPosition;
        float movedDistance = movement.magnitude;
        Vector3 facingDirection = Vector3.ProjectOnPlane(moveDirection, Vector3.up);
        if (facingDirection.sqrMagnitude > 0.001f)
        {
            float targetYaw = Mathf.Atan2(facingDirection.x, facingDirection.z) * Mathf.Rad2Deg;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.Euler(0f, targetYaw, 0f), 7f * Time.deltaTime);
        }

        if (distanceToTarget > 1.5f * worldScale && movedDistance < 0.012f * worldScale)
        {
            stuckTimer += Time.deltaTime;
        }
        else
        {
            stuckTimer = Mathf.Max(0f, stuckTimer - Time.deltaTime * 2.2f);
        }

        TryStartBreath(distanceToTarget);
        UpdateBreathVisuals();
        Animate(movedDistance / Mathf.Max(0.0001f, Time.deltaTime));
    }

    private void PickNewTarget(bool immediate)
    {
        float wanderRadius = GetWanderRadius();
        for (int attempt = 0; attempt < 18; attempt++)
        {
            float angle = genome.temperament == 2
                ? (++targetSequence * 1.256637f + idleOffset)
                : (float)behaviorRandom.NextDouble() * Mathf.PI * 2f;
            float radius = genome.temperament == 2 ? wanderRadius * 0.72f
                : Mathf.Sqrt((float)behaviorRandom.NextDouble()) * wanderRadius;
            Vector2 disc = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius;
            Vector3 sampleOrigin = homePosition + new Vector3(disc.x, 12f * WorldScale, disc.y);
            float rayDistance = canFly ? 44f * WorldScale : 30f * WorldScale;
            if (Physics.Raycast(sampleOrigin, Vector3.down, out RaycastHit hit, rayDistance, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                if (!canFly && hit.normal.y < 0.55f)
                {
                    continue;
                }

                targetPosition = hit.point + Vector3.up * (canFly
                    ? Mathf.Max(1.1f * WorldScale, hoverHeight * WorldScale + BehaviorRange(-hoverJitter, hoverJitter) * WorldScale)
                    : 0.05f * WorldScale);
                retargetTimer = BehaviorRange(MinRetargetTime, MaxRetargetTime) * (genome.temperament == 1 ? 1.35f : 1f);
                stuckTimer = 0f;
                return;
            }
        }

        targetPosition = canFly
            ? homePosition + Vector3.up * (hoverHeight * WorldScale)
            : homePosition;
        retargetTimer = immediate ? 1.2f : 2.2f;
        stuckTimer = 0f;
    }

    private void Animate(float planarSpeed)
    {
        float normalizedSpeed = Mathf.Clamp01(planarSpeed / Mathf.Max(0.01f, GetWalkSpeed()));
        gaitPhase += Time.deltaTime * Mathf.Lerp(canFly ? 3.2f : 1.5f, canFly ? 8.8f : (isQuadruped ? 7.5f : 5.8f), normalizedSpeed);

        if (canFly)
        {
            float flap = Mathf.Sin(gaitPhase * 2.2f + idleOffset);
            float glideBob = Mathf.Sin(gaitPhase * 0.52f + idleOffset) * 0.05f;
            if (visualRoot != null)
            {
                visualRoot.localPosition = visualBaseLocalPosition + new Vector3(0f, 0.08f + glideBob, 0f);
            }

            if (bodyPivot != null)
            {
                bodyPivot.localPosition = bodyBaseLocalPosition + new Vector3(0f, Mathf.Abs(glideBob) * 0.06f, 0f);
                bodyPivot.localRotation = Quaternion.Euler(-8f + normalizedSpeed * 12f, 0f, flap * 3.5f);
            }

            if (headPivot != null)
            {
                float headPitch = breathBurstTimer > 0.01f ? -18f : -6f;
                headPivot.localRotation = Quaternion.Euler(headPitch + Mathf.Sin(gaitPhase * 0.42f + idleOffset) * 4f, 0f, 0f);
            }

            if (tailPivot != null)
            {
                tailPivot.localRotation = Quaternion.Euler(12f + Mathf.Sin(gaitPhase * 1.3f + idleOffset) * 18f, 0f, 0f);
            }

            if (leftWingPivot != null)
            {
                leftWingPivot.localRotation = Quaternion.Euler(0f, 0f, -22f - flap * 34f);
            }

            if (rightWingPivot != null)
            {
                rightWingPivot.localRotation = Quaternion.Euler(0f, 0f, 22f + flap * 34f);
            }

            SetSwing(frontLeftLegPivot, 26f + flap * 8f);
            SetSwing(frontRightLegPivot, 26f - flap * 8f);
            SetSwing(backLeftLegPivot, 34f + flap * 6f);
            SetSwing(backRightLegPivot, 34f - flap * 6f);
            UpdateBreathVisuals();
            return;
        }

        float swingA = Mathf.Sin(gaitPhase + idleOffset);
        float swingB = Mathf.Sin(gaitPhase + idleOffset + Mathf.PI);
        float bob = Mathf.Abs(Mathf.Sin(gaitPhase * 0.5f + idleOffset)) * 0.04f * normalizedSpeed;

        if (visualRoot != null)
        {
            visualRoot.localPosition = visualBaseLocalPosition + Vector3.up * bob;
        }

        if (bodyPivot != null)
        {
            bodyPivot.localPosition = bodyBaseLocalPosition + Vector3.up * bob;
            bodyPivot.localRotation = Quaternion.Euler(0f, 0f, Mathf.Sin(gaitPhase * 0.5f + idleOffset) * 2.4f * normalizedSpeed);
        }

        if (headPivot != null)
        {
            headPivot.localRotation = Quaternion.Euler(-4f + Mathf.Sin(gaitPhase * 0.32f + idleOffset) * 4f, 0f, 0f);
        }

        if (tailPivot != null)
        {
            tailPivot.localRotation = Quaternion.Euler(18f + Mathf.Sin(gaitPhase * 1.4f + idleOffset) * 18f, 0f, 0f);
        }

        if (isQuadruped)
        {
            SetSwing(frontLeftLegPivot, swingA * 30f * normalizedSpeed);
            SetSwing(backRightLegPivot, swingA * 30f * normalizedSpeed);
            SetSwing(frontRightLegPivot, swingB * 30f * normalizedSpeed);
            SetSwing(backLeftLegPivot, swingB * 30f * normalizedSpeed);
        }
        else
        {
            SetSwing(leftArmPivot, swingB * 34f * normalizedSpeed);
            SetSwing(rightArmPivot, swingA * 34f * normalizedSpeed);
            SetSwing(backLeftLegPivot, swingA * 28f * normalizedSpeed);
            SetSwing(backRightLegPivot, swingB * 28f * normalizedSpeed);
        }

        UpdateBreathVisuals();
    }

    private static void SetSwing(Transform pivot, float angle)
    {
        if (pivot != null)
        {
            pivot.localRotation = Quaternion.Euler(angle, 0f, 0f);
        }
    }

    private float GetWalkSpeed()
    {
        float baseSpeed = archetype switch
        {
            ScenicMonsterArchetype.Lupine => 2.4f,
            ScenicMonsterArchetype.Tusk => 1.8f,
            ScenicMonsterArchetype.Antler => 2.1f,
            ScenicMonsterArchetype.Stalker => 2.25f,
            ScenicMonsterArchetype.Warden => 1.5f,
            ScenicMonsterArchetype.Crawler => 2.6f,
            ScenicMonsterArchetype.Flamewing => 3.35f,
            ScenicMonsterArchetype.Frostwing => 3.15f,
            _ => 1.65f
        };

        return baseSpeed * WorldScale * genome.speed * (genome.temperament == 1 ? 0.72f : 1f);
    }

    private float GetWanderRadius()
    {
        float baseRadius = archetype switch
        {
            ScenicMonsterArchetype.Lupine => 8f,
            ScenicMonsterArchetype.Tusk => 6.5f,
            ScenicMonsterArchetype.Antler => 8.5f,
            ScenicMonsterArchetype.Stalker => 7.4f,
            ScenicMonsterArchetype.Warden => 5.8f,
            ScenicMonsterArchetype.Crawler => 8.2f,
            ScenicMonsterArchetype.Flamewing => 12.5f,
            ScenicMonsterArchetype.Frostwing => 13.5f,
            _ => 5.4f
        };

        return baseRadius * WorldScale * genome.range * (genome.temperament == 1 ? 0.55f : genome.temperament == 0 ? 1.18f : 1f);
    }

    private float BehaviorRange(float minimum, float maximum)
    {
        return Mathf.Lerp(minimum, maximum, (float)behaviorRandom.NextDouble());
    }

    private void CreateBreathSegments(VoxelBlockType materialType)
    {
        if (!canUseBreath || breathPivot == null)
        {
            return;
        }

        breathSegments = new GameObject[4];
        for (int i = 0; i < breathSegments.Length; i++)
        {
            VoxelBlockType segmentMaterial = i == breathSegments.Length - 1
                ? (breathIsFrost ? VoxelBlockType.Marble : VoxelBlockType.Bloom)
                : materialType;
            GameObject segment = CreatePart(
                PrimitiveType.Capsule,
                breathPivot,
                new Vector3(0f, 0f, 0.34f + i * 0.28f),
                new Vector3(0.16f + i * 0.04f, 0.36f + i * 0.14f, 0.16f + i * 0.04f),
                segmentMaterial,
                Quaternion.Euler(90f, 0f, 0f));
            segment.name = $"{archetype}_Breath_{i}";
            segment.SetActive(false);
            breathSegments[i] = segment;
        }
    }

    private void TryStartBreath(float distanceToTarget)
    {
        if (!canUseBreath || breathCooldownTimer > 0f || breathBurstTimer > 0f)
        {
            return;
        }

        float minimumDistance = canFly ? 2.8f * WorldScale : 2.1f * WorldScale;
        if (distanceToTarget < minimumDistance)
        {
            return;
        }

        float chancePerSecond = breathIsFrost ? 0.24f : 0.3f;
        if (behaviorRandom.NextDouble() < chancePerSecond * Time.deltaTime)
        {
            breathBurstTimer = BehaviorRange(0.75f, 1.35f);
            breathCooldownTimer = BehaviorRange(4.2f, 7.2f);
        }
    }

    private void UpdateBreathVisuals()
    {
        bool active = canUseBreath && breathPivot != null && breathSegments != null && breathBurstTimer > 0.01f;
        if (breathPivot != null)
        {
            breathPivot.localRotation = Quaternion.Euler(active ? (breathIsFrost ? -14f : -10f) : 0f, 0f, 0f);
        }

        if (breathSegments == null)
        {
            return;
        }

        float pulse = 0.88f + Mathf.Sin(Time.time * (breathIsFrost ? 11f : 15f) + idleOffset) * 0.16f;
        for (int i = 0; i < breathSegments.Length; i++)
        {
            GameObject segment = breathSegments[i];
            if (segment == null)
            {
                continue;
            }

            if (segment.activeSelf != active)
            {
                segment.SetActive(active);
            }

            if (!active)
            {
                continue;
            }

            float width = (0.12f + i * 0.045f) * pulse;
            float length = (0.3f + i * 0.16f) * (breathIsFrost ? 1.08f : 1.24f);
            segment.transform.localScale = new Vector3(width, length, width);
            segment.transform.localPosition = new Vector3(
                Mathf.Sin(Time.time * 10f + i * 0.7f) * 0.03f * (breathIsFrost ? 1.2f : 0.7f),
                Mathf.Cos(Time.time * 9f + i * 0.45f) * 0.02f * (breathIsFrost ? 0.9f : 0.45f),
                0.34f + i * 0.28f + pulse * 0.05f);
        }
    }

    private bool TrySampleGround(Vector3 samplePosition, out RaycastHit hit)
    {
        Vector3 origin = samplePosition + Vector3.up * (16f * WorldScale);
        return Physics.Raycast(origin, Vector3.down, out hit, 40f * WorldScale, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }
}
