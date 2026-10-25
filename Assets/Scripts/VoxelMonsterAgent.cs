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
    private const float MinRetargetTime = 2.6f, MaxRetargetTime = 6.4f;
    private EvolvingVoxelGame world;
    private ScenicMonsterArchetype archetype;
    private CharacterController controller;
    private Transform visualRoot;
    private Vector3 homePosition, targetPosition;
    private float retargetTimer, verticalVelocity, idleOffset, stuckTimer, hoverHeight, hoverJitter;
    private bool canFly, isInitialized;
    private CreatureGenome genome;
    private System.Random behaviorRandom;
    private int targetSequence, cellSeed, cellEvolutionBranchSeed, appendageGoalSequence;
    private DreamCellNetwork cellNetwork;
    private DreamCellBodyRenderer cellRenderer;
    private DreamCellBodyGenome previousCellBody;
    private DreamSphereBreath breathSurface;
    private float breathCooldownTimer, breathBurstTimer;
    public bool CanEmitBreath => canFly;
    public bool BreathIsFrost => archetype == ScenicMonsterArchetype.Frostwing;
    public bool IsBreathing => breathBurstTimer > 0f;
    public int BreathBurstCount { get; private set; }
    private readonly Vector4 baselineMotors = new Vector4(.3f, .2f, 0f, .1f);
    private float cellEvolutionTimer, cellRewardTimer, cellRewardTotal, cellRewardElapsed, evolutionPulse;
    private float priorSpeed;
    private DreamNeuralSenses currentSenses;
    private Vector3 observedPlayerDirection;
    private float WorldScale => world != null ? world.WorldUnitScale : 1f;
    public ScenicMonsterArchetype Archetype => archetype;
    public int PhenotypeSignature => genome != null ? genome.Signature((int)archetype) : (int)archetype;
    public int CellCount => cellNetwork?.CellCount ?? 0;
    public int AppendageCount => cellNetwork?.AppendageCount ?? 0;
    public int TrainedAppendageCount => cellNetwork?.TrainedAppendageCount ?? 0;
    public int AppendageUseCount => cellNetwork?.AppendageUseCount ?? 0;
    public int AppendageProbeCount => cellNetwork?.AppendageProbeCount ?? 0;
    public void SetCellEvolutionBranchSeed(int seed) => cellEvolutionBranchSeed = seed;
    public int CellGeneration => cellNetwork?.Genome.generation ?? 0;
    public int CellLearningUpdates => cellNetwork?.Genome.learningUpdates ?? 0;
    public Vector4 CellMotorOutput => cellNetwork?.MotorOutput ?? Vector4.zero;
    public DreamCellBodyRenderer CellRenderer => cellRenderer;
    public float CellGaitPhase => cellNetwork?.GaitPhase ?? 0f;
    public float CellWalkingAmount => cellNetwork?.WalkingAmount ?? 0f;
    public float CellFootLift => cellNetwork?.MaximumFootLift ?? 0f;
    public float CellMaturity => cellNetwork?.Genome.maturity ?? 0f;
    private DreamCreatureBodyKind CellAnatomyKind => canFly ? DreamCreatureBodyKind.Bird :
        archetype == ScenicMonsterArchetype.Stalker || archetype == ScenicMonsterArchetype.Warden || archetype == ScenicMonsterArchetype.Brute ?
        DreamCreatureBodyKind.Human : DreamCreatureBodyKind.Quadruped;

    public void Initialize(EvolvingVoxelGame owningWorld, ScenicMonsterArchetype monsterArchetype, Vector3 spawnPosition, int seed)
        => Initialize(owningWorld, monsterArchetype, spawnPosition, seed,
            AdaptiveGeneratorSearch.CreateGenome(AdaptiveGeneratorSearch.CreateDefault(), seed));

    public void Initialize(EvolvingVoxelGame owningWorld, ScenicMonsterArchetype monsterArchetype, Vector3 spawnPosition, int seed, CreatureGenome phenotype)
    {
        world = owningWorld; archetype = monsterArchetype; genome = phenotype ?? new CreatureGenome();
        behaviorRandom = new System.Random(seed); cellSeed = seed;
        gameObject.layer = LayerMask.NameToLayer("Ignore Raycast");
        canFly = archetype == ScenicMonsterArchetype.Flamewing || archetype == ScenicMonsterArchetype.Frostwing;
        hoverHeight = canFly ? Mathf.Lerp(2.2f, 3.1f, Mathf.Repeat(seed * .071f, 1f)) : 0f;
        hoverJitter = canFly ? .24f : 0f;
        idleOffset = Mathf.Repeat(seed * .173f, Mathf.PI * 2f);
        transform.position = spawnPosition + (canFly ? Vector3.up * (hoverHeight * .36f * WorldScale) : Vector3.zero);
        transform.rotation = Quaternion.Euler(0f, Mathf.Repeat(seed * 37f, 360f), 0f);
        controller = gameObject.AddComponent<CharacterController>();
        ConfigureController();
        BuildCellBody(seed);
        homePosition = targetPosition = spawnPosition;
        PickNewTarget(true);
        isInitialized = true;
    }

    private void BuildCellBody(int seed)
    {
        visualRoot = new GameObject("VisualRoot").transform;
        visualRoot.SetParent(transform, false);
        // One connected sphere organism is the entire visible body. Existing
        // locomotion colliders retain their terrain/flight clearance envelope.
        visualRoot.localScale = new Vector3(controller.radius / DreamCellBodyEvolution.CollisionRadius,
            controller.height / DreamCellBodyEvolution.CollisionHeight,
            controller.radius / DreamCellBodyEvolution.CollisionRadius);
        cellNetwork = new DreamCellNetwork(DreamCellBodyEvolution.Create(seed, anatomy: CellAnatomyKind));
        cellRenderer = visualRoot.gameObject.AddComponent<DreamCellBodyRenderer>();
        Color body = Color.HSVToRGB(Mathf.Repeat(seed * .037f + genome.palette * .18f, 1f), .55f, .64f);
        Color accent = Color.HSVToRGB(Mathf.Repeat(seed * .037f + .28f, 1f), .6f, 1f);
        cellRenderer.Initialize(cellNetwork, body, accent);
        if (canFly) {
            var breath = new GameObject(BreathIsFrost ? "Frost sphere breath" : "Fire sphere breath");
            breath.layer = 2; breath.transform.SetParent(transform, false);
            breath.transform.localPosition = new Vector3(0f, controller.center.y + controller.height * .12f, controller.radius * .7f);
            breath.transform.localScale = Vector3.one * WorldScale;
            breathSurface = breath.AddComponent<DreamSphereBreath>();
            breathSurface.Initialize(cellRenderer.Mesh, BreathIsFrost);
        }
        cellEvolutionTimer = 1.5f + Mathf.Repeat(seed * .13f, 3.5f);
    }

    public DreamCellBodyGenome CaptureCellBody() => cellNetwork?.Capture();

    public DreamCellBodyGenome CapturePreviousCellBody() => DreamCellBodyEvolution.Clone(previousCellBody);

    public bool TryRollbackCellBody()
    {
        if (!DreamCellBodyEvolution.IsValid(previousCellBody)) return false;
        DreamCellBodyGenome restored = previousCellBody;
        if (!RestoreCellBody(restored)) return false;
        evolutionPulse = 1f;
        cellRewardTimer = cellRewardTotal = cellRewardElapsed = 0f;
        return true;
    }

    public bool RestoreCellBody(DreamCellBodyGenome body, DreamCellBodyGenome previous = null)
    {
        if (cellRenderer == null || !DreamCellBodyEvolution.IsValid(body)) return false;
        DreamCellBodyGenome restored = DreamCellBodyEvolution.Clone(body);
        DreamCellBodyEvolution.UpgradeLegacy(restored, CellAnatomyKind);
        cellNetwork = new DreamCellNetwork(restored);
        previousCellBody = DreamCellBodyEvolution.Clone(previous);
        if (previousCellBody != null) DreamCellBodyEvolution.UpgradeLegacy(previousCellBody, CellAnatomyKind);
        cellRenderer.SetNetwork(cellNetwork);
        return true;
    }

    private void Update() => Tick(Time.deltaTime);

    public void Tick(float dt)
    {
        if (!isInitialized || world == null || controller == null || !controller.enabled ||
            float.IsNaN(dt) || float.IsInfinity(dt) || dt <= 0f) return;
        dt = Mathf.Min(dt, .1f);
        bool learn = world.OutdoorCreatureLearningActive;
        SenseAndSignal(dt, learn);
        cellNetwork.ProbeAppendages(visualRoot, dt);
        retargetTimer -= dt;
        MoveAgent(dt, learn);
        evolutionPulse = Mathf.Max(0f, evolutionPulse - dt * .65f);
        if (learn) {
            cellEvolutionTimer -= dt;
            if (cellEvolutionTimer <= 0f) {
                cellEvolutionTimer = 5f;
                DreamCellBodyGenome checkpoint = CaptureCellBody();
                DreamCellBodyGenome candidate = DreamCellBodyEvolution.Clone(checkpoint);
                if (DreamCellBodyEvolution.TryEvolve(candidate, unchecked((cellSeed + candidate.generation * 7919) ^ cellEvolutionBranchSeed))) {
                    RestoreCellBody(candidate, checkpoint);
                    evolutionPulse = 1f;
                    world.NotifyOutdoorCellLearning();
                }
            }
        }
        cellRenderer.Tick(dt, evolutionPulse);
    }

    private void SenseAndSignal(float dt, bool learn)
    {
        Vector3 eye = transform.position + controller.center;
        bool visible = world.TryObserveOutdoorPlayer(eye, out Vector3 observer, out Vector3 playerVelocity);
        Vector3 difference = observer - eye;
        if (visible && Vector3.Dot(transform.forward, difference.normalized) < -.25f) visible = false;
        observedPlayerDirection = visible ? Vector3.ProjectOnPlane(difference, Vector3.up).normalized : Vector3.zero;
        bool obstacle = Physics.SphereCast(eye, controller.radius * .6f, transform.forward,
            out _, Mathf.Max(.25f, controller.radius * 2.5f), Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        currentSenses = new DreamNeuralSenses { visible = visible, distance = visible ? difference.magnitude / WorldScale : 0f,
            grounded = controller.isGrounded, hasWaypoint = true, stuck = obstacle ? 1f : Mathf.Clamp01(stuckTimer),
            speed = priorSpeed / WorldScale, bearing = visible ? Vector3.SignedAngle(transform.forward, observedPlayerDirection, Vector3.up) / 180f : 0f,
            playerSpeed = visible ? playerVelocity.magnitude / WorldScale : 0f,
            playerApproach = visible ? Mathf.Clamp(-Vector3.Dot(playerVelocity, difference.normalized) / (4f * WorldScale), -1f, 1f) : 0f };
        cellNetwork.Step(currentSenses, baselineMotors, dt, learn);
    }

    private void MoveAgent(float dt, bool learn)
    {
        Vector3 toTarget = targetPosition - transform.position;
        if (!canFly) toTarget.y = 0f;
        float distance = toTarget.magnitude;
        if (distance < .9f * WorldScale || retargetTimer <= 0f || stuckTimer > 1.4f) {
            PickNewTarget(false); toTarget = targetPosition - transform.position;
            if (!canFly) toTarget.y = 0f;
            distance = toTarget.magnitude;
        }
        if (breathSurface != null)
            breathSurface.transform.localPosition = Vector3.Scale(cellNetwork.MouthPosition, visualRoot.localScale);
        TickBreath(dt, distance);
        Vector4 motor = cellNetwork.MotorOutput;
        Vector3 direction = distance > .01f ? toTarget / distance : Vector3.zero;
        // The locally learned motor readout controls heading and speed. A nearby,
        // visible approaching player elicits a bounded personal-space response.
        if (currentSenses.visible && currentSenses.distance < 4f)
            direction -= observedPlayerDirection * (.22f + Mathf.Max(0f, currentSenses.playerApproach) * .45f) * (1f + motor.w);
        direction = Quaternion.Euler(0f, motor.z * 38f + cellNetwork.AppendageSteering * 40f, 0f) * direction.normalized;
        float speed = GetWalkSpeed() * Mathf.Clamp(1f + motor.y * .55f, .45f, 1.55f);
        if (!canFly) {
            // The old large-creature speed made a small cellular stride cycle at
            // 8–15 Hz. Bound measured travel to an anatomically readable cadence.
            float readableSpeed = cellNetwork.MaximumReadableSpeed * Mathf.Max(.001f, visualRoot.localScale.z);
            speed = Mathf.Min(speed, readableSpeed * Mathf.Lerp(.72f, 1f, (motor.y + 1f) * .5f));
            speed = Mathf.Min(readableSpeed, speed * cellNetwork.AppendageSpeedMultiplier);
        }
        Vector3 velocity = direction * speed;
        if (canFly) {
            float ground = TrySampleGround(transform.position, out RaycastHit hit) ? hit.point.y : homePosition.y;
            float desired = ground + hoverHeight * WorldScale + Mathf.Sin(Time.time * 1.9f + idleOffset) * hoverJitter * WorldScale;
            velocity.y += Mathf.Clamp((desired - transform.position.y) * 1.8f + motor.w * .4f * WorldScale, -2.4f * WorldScale, 3.1f * WorldScale);
        } else {
            verticalVelocity = controller.isGrounded && verticalVelocity < 0f ? -2f * WorldScale :
                Mathf.Max(-12f * WorldScale, verticalVelocity + Gravity * WorldScale * dt);
            velocity.y = verticalVelocity;
        }
        Vector3 before = transform.position;
        float previousYaw = transform.eulerAngles.y;
        CollisionFlags collisions = controller.Move(velocity * dt);
        if (!canFly && (collisions & CollisionFlags.Below) != 0 && verticalVelocity < 0f) verticalVelocity = -2f * WorldScale;
        Vector3 displacement = transform.position - before;
        Vector3 planar = Vector3.ProjectOnPlane(displacement, Vector3.up);
        priorSpeed = planar.magnitude / Mathf.Max(.0001f, dt);
        // Feed measured movement in the cell body's normalized local coordinates;
        // no target speed or wall-blocked intent can animate a walking cycle.
        float normalizedScale = Mathf.Max(.001f, visualRoot.localScale.z);
        cellNetwork.SetLocomotion(planar.magnitude / normalizedScale, priorSpeed / normalizedScale, dt, controller.isGrounded, canFly);
        Vector3 facing = Vector3.ProjectOnPlane(direction, Vector3.up);
        if (facing.sqrMagnitude > .001f)
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(facing), dt * Mathf.Min(8f, (6f + motor.x * 2f) * cellNetwork.AppendageTurnMultiplier));
        stuckTimer = distance > WorldScale && priorSpeed < .12f * WorldScale ? stuckTimer + dt : Mathf.Max(0f, stuckTimer - dt * 2f);
        float appendageReward = Vector3.Dot(planar, Vector3.ProjectOnPlane(toTarget.normalized, Vector3.up)) /
            Mathf.Max(.0001f, normalizedScale * dt) * .75f - ((collisions & CollisionFlags.Sides) != 0 ? .6f : 0f) - .025f;
        if (currentSenses.visible && currentSenses.distance < 4f && currentSenses.playerApproach > .2f)
            appendageReward -= Vector3.Dot(planar, observedPlayerDirection) / Mathf.Max(.0001f, normalizedScale * dt) * .3f;
        cellNetwork.RecordAppendageFeedback(dt, appendageReward, planar.magnitude / normalizedScale,
            Mathf.DeltaAngle(previousYaw, transform.eulerAngles.y) * Mathf.Deg2Rad / dt,
            (collisions & CollisionFlags.Sides) != 0 || currentSenses.stuck > .5f,
            unchecked((int)archetype * 397 ^ appendageGoalSequence), learn);
        if (!learn) { cellRewardTimer = cellRewardTotal = cellRewardElapsed = 0f; return; }
        float progress = Vector3.Dot(planar, Vector3.ProjectOnPlane(toTarget.normalized, Vector3.up)) / Mathf.Max(.001f, speed * dt);
        float penalty = (collisions & (CollisionFlags.Sides | CollisionFlags.Above)) != 0 ? .9f : 0f;
        // Credit is measured movement toward a sampled reachable destination, less
        // collisions/stalling. Random growth does not generate learning rewards.
        float reward = Mathf.Clamp(progress - penalty - (priorSpeed < .05f * WorldScale ? .25f : 0f), -1f, 1f);
        cellRewardTotal += reward * dt; cellRewardElapsed += dt; cellRewardTimer += dt;
        if (cellRewardTimer >= .75f) {
            if (cellNetwork.ApplyReward(cellRewardTotal / Mathf.Max(.001f, cellRewardElapsed), cellRewardElapsed))
                world.NotifyOutdoorCellLearning();
            cellRewardTimer = cellRewardTotal = cellRewardElapsed = 0f;
        }
    }

    public bool TryEmitBreath()
    {
        if (!canFly || breathSurface == null || breathCooldownTimer > 0f || breathBurstTimer > 0f) return false;
        breathBurstTimer = BehaviorRange(.75f, 1.35f);
        breathCooldownTimer = BehaviorRange(4.2f, 7.2f);
        BreathBurstCount++;
        return true;
    }

    private void TickBreath(float dt, float distance)
    {
        if (!canFly) return;
        breathCooldownTimer = Mathf.Max(0f, breathCooldownTimer - dt);
        breathBurstTimer = Mathf.Max(0f, breathBurstTimer - dt);
        if (distance >= 2.8f * WorldScale && behaviorRandom.NextDouble() < (BreathIsFrost ? .24f : .3f) * dt)
            TryEmitBreath();
        breathSurface.Tick(dt, IsBreathing);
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

    private void PickNewTarget(bool immediate)
    {
        appendageGoalSequence = appendageGoalSequence == int.MaxValue ? 0 : appendageGoalSequence + 1;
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

    private bool TrySampleGround(Vector3 samplePosition, out RaycastHit hit)
    {
        Vector3 origin = samplePosition + Vector3.up * (16f * WorldScale);
        return Physics.Raycast(origin, Vector3.down, out hit, 40f * WorldScale, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
    }
}
